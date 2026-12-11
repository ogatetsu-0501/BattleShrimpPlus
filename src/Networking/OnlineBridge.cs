using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Linq.Expressions;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using UnityEngine;

namespace BattleShrimpPlus
{
    // ゲームが使用するNetcodeの既存接続に、MOD専用の小さなメッセージを追加する。
    // 通常の位置・弾・マップ・勝敗同期はゲーム本体に任せ、MOD状態はホストだけが変更する。
    internal static class OnlineBridge
    {
        private const string Channel = "BattleShrimpPlus/" + Wire.Version;
        private const ulong ServerId = 0;
        private const float SendInterval = 0.2f;
        private static object game, manager, messaging;
        private static MethodInfo send, write, read, unregister;
        private static ConstructorInfo writerConstructor;
        private static Type allocator, delivery, readerType, writerType;
        private static float nextSend;
        private static Guid remoteMatch;
        private static int remoteRound;
        internal static MatchState RemoteState { get; private set; }
        internal static bool HasActiveRound => RemoteState!=null && RemoteState.RoundNumber>0 && RemoteState.Participants.Count>=2;

        internal static void ClearRound()
        {
            RemoteState=null;
            remoteMatch=default;
            remoteRound=0;
        }

        internal static void Install(Plugin plugin)
        {
            // 公開クイックマッチには参加しない。オンラインは明示的に有効化したルームだけ。
            plugin.Patch("TitleChoose",typeof(OnlineBridge),prefix:nameof(RouteOnlineMenu));
            plugin.Patch("BeginOnlineSearch",typeof(OnlineBridge),prefix:nameof(BlockPublicSearch));
            plugin.Patch("StartFriendBattle",typeof(OnlineBridge),prefix:nameof(PreparePrivateRoom));
            plugin.Patch("BeginJoinByCode",typeof(OnlineBridge),prefix:nameof(PreparePrivateRoom));
            plugin.Patch("CreateSteamLobbyAndHost",typeof(OnlineBridge),prefix:nameof(AllowRoom),transpiler:Plugin.Online ? nameof(LobbyCapacity) : null);
            plugin.Patch("StartNetHost",typeof(OnlineBridge),prefix:nameof(AllowHost));
            plugin.Patch("StartNetClient",typeof(OnlineBridge),prefix:nameof(AllowClient));
            if (!Plugin.Online) return;

            // 実ゲームのNetcodeアセンブリにある公開型・メソッドの形状を検証する。
            // 不一致なら起動時にMODを停止し、途中で半分だけ適用しない。
            readerType=RequireType("Unity.Netcode.FastBufferReader");
            writerType=RequireType("Unity.Netcode.FastBufferWriter");
            allocator=RequireType("Unity.Collections.Allocator");
            delivery=RequireType("Unity.Netcode.NetworkDelivery");
            var messageType=RequireType("Unity.Netcode.CustomMessagingManager");
            writerConstructor=writerType.GetConstructor(new[]{typeof(int),allocator,typeof(int)}) ?? throw new MissingMethodException("FastBufferWriter constructor");
            write=RequireMethod(writerType,"WriteBytesSafe",typeof(byte[]),typeof(int),typeof(int));
            read=RequireMethod(readerType,"ReadBytesSafe",typeof(byte[]).MakeByRefType(),typeof(int),typeof(int));
            send=RequireMethod(messageType,"SendNamedMessage",typeof(string),typeof(ulong),writerType,delivery);
            unregister=RequireMethod(messageType,"UnregisterNamedMessageHandler",typeof(string));
            plugin.Patch("get_NetBuildTag",typeof(OnlineBridge),postfix:nameof(BuildTag));
            plugin.Patch("OnLobbyList",typeof(OnlineBridge),transpiler:nameof(LobbyCapacity));
            plugin.Patch("QuickMatch",typeof(OnlineBridge),prefix:nameof(AllowCodeSearch));
            plugin.Patch("get_JoinableMidMatch",typeof(OnlineBridge),postfix:nameof(NoMidMatchJoin));
            plugin.Patch("OnNetworkSpawn",typeof(OnlineBridge),postfix:nameof(Attach));
            plugin.Patch("OnNetworkDespawn",typeof(OnlineBridge),prefix:nameof(Detach));
        }

        private static Type RequireType(string name) => AccessTools.TypeByName(name) ?? throw new TypeLoadException(name);
        private static MethodInfo RequireMethod(Type t,string name,params Type[] parameters) =>
            t.GetMethod(name,BindingFlags.Instance|BindingFlags.Public,null,parameters,null) ?? throw new MissingMethodException(t.FullName,name);
        private static object Property(object obj,string name) =>
            AccessTools.Property(obj.GetType(),name).GetValue(obj);
        internal static bool Ready(object instance) => ReferenceEquals(instance,game) && messaging != null;
        private static bool IsNetwork(object instance) => Game.Call<bool>(instance,"get_NetActive");

        // 試合途中に別人が同じスロットを再利用して戦績・強化を引き継がないようにする。
        internal static void NoMidMatchJoin(ref bool __result) { if(Plugin.Enabled && Plugin.Online)__result=false; }
        // 元DLLのTitleChooseはオンラインページ2で公開検索を開始し、
        // プライベート対戦ページ13からStartFriendBattle / BeginJoinByCodeを呼ぶ。
        // TitleEnterより前に入口を切り替え、検索だけを拒否して空のロビーに取り残さない。
        private const int OnlinePage=2, PrivatePage=13, CodePage=3;
        internal static bool RouteOnlineMenu(object __instance,int item)
        {
            if(!Plugin.Enabled)return true;
            int page=Game.Get<int>(__instance,"_titlePage");
            if(page==OnlinePage && Game.Call<int>(__instance,"OnlineKind",item)==0)
            {
                // Steam準備不足時は元ゲームの案内を表示する。
                if(!string.IsNullOrEmpty(Game.Call<string>(__instance,"SteamOnlineBlock")))return true;
                Game.Call(__instance,"TitleGo",PrivatePage,0);
                Plugin.Log.LogInfo("[BSP NET] public search redirected to private menu");
                if(!Plugin.Online)ShowDisabled(__instance);
                return false;
            }
            if(!Plugin.Online && (page==PrivatePage || page==CodePage) && (item==0 || item==1))
            {
                ShowDisabled(__instance);
                return false;
            }
            return true;
        }

        private static void ShowDisabled(object instance)
        {
            Game.Set(instance,"_titleNote","MOD設定(F10)でプライベートオンラインを有効化し、保存・再起動してください。");
            Plugin.Log.LogWarning("[BSP NET] private online disabled; enable PrivateOnline and restart");
        }

        private static bool PrepareRoster(object instance)
        {
            ExtendedSlots.EnsureRoster(instance);
            int generated=Game.Players(instance).Count();
            bool ready=generated==Plugin.PlayerCapacity;
            if(!ready)Plugin.Log.LogWarning($"[BSP NET] roster mismatch generated={generated} configured={Plugin.PlayerCapacity}");
            return ready;
        }

        internal static bool PreparePrivateRoom(object __instance)
        {
            if(!Plugin.Enabled)return true;
            if(!Plugin.Online){ShowDisabled(__instance);return false;}
            bool ready=PrepareRoster(__instance);
            Plugin.Log.LogInfo("[BSP NET] private room entry; roster ready="+ready);
            if(!ready)Game.Call(__instance,"ReturnToTitle");
            return ready;
        }

        internal static bool BlockPublicSearch()
        {
            if(!Plugin.Enabled)return true;
            Plugin.Log.LogWarning("[BSP NET] public matchmaking blocked; use private room");
            return false;
        }
        internal static bool AllowRoom(bool friendRoom)
        {
            bool allow=!Plugin.Enabled || (Plugin.Online && friendRoom);
            if(Plugin.Enabled)Plugin.Log.LogInfo($"[BSP NET] create lobby friend={friendRoom} allowed={allow}");
            return allow;
        }
        internal static bool AllowHost(object __instance,bool useSteam)
        {
            if(!Plugin.Enabled)return true;
            bool allow=Plugin.Online && useSteam && Game.Get<bool>(__instance,"_friendLobby") && PrepareRoster(__instance);
            Plugin.Log.LogInfo($"[BSP NET] start host steam={useSteam} allowed={allow}");
            return allow;
        }
        internal static bool AllowClient(object __instance,bool useSteam)
        {
            if(!Plugin.Enabled)return true;
            bool allow=Plugin.Online && useSteam && PrepareRoster(__instance);
            Plugin.Log.LogInfo($"[BSP NET] start client steam={useSteam} allowed={allow}");
            return allow;
        }
        internal static bool AllowCodeSearch(object __instance,string __0)
        {
            bool allow=!Plugin.Enabled || (Plugin.Online && !string.IsNullOrWhiteSpace(__0) && Game.Get<bool>(__instance,"_codeJoin"));
            if(Plugin.Enabled)Plugin.Log.LogInfo("[BSP NET] room code search allowed="+allow);
            return allow;
        }

        // ゲーム自身がSteamルームとNetcode ProtocolVersionの両方でこのタグを使っている。
        // 同じMOD版・人数・ルール設定でない接続は既存の互換性チェックで拒否する。
        internal static void BuildTag(ref string __result)
        {
            if (!Plugin.Enabled || !Plugin.Online) return;
            __result += "-" + Wire.Version + "-" + ExtendedSlots.Capacity() + "-" +
                (Plugin.Teams ? "t" : "f") + (Plugin.Buffs ? "b" : "n") + (Plugin.Replay ? "r" : "n") + "-" +
                Plugin.ManualArea + "-" + Plugin.Settings.TeamOneColor + "-" + Plugin.Settings.TeamTwoColor + "-" +
                (Plugin.Teams?Plugin.Settings.TeamCount:0) + "-" + Plugin.Settings.EffectiveBuffMask + "-" + Plugin.Tuning.CompatibilityKey;
        }

        // 4を一括置換せず、Steamの作成上限・満員判定だけを識別して変更する。
        internal static IEnumerable<CodeInstruction> LobbyCapacity(IEnumerable<CodeInstruction> instructions,MethodBase __originalMethod)
        {
            var code=instructions.ToList();
            int index=-1;
            if (__originalMethod.Name=="CreateSteamLobbyAndHost")
            {
                int call=code.FindIndex(i=>i.operand is MethodInfo m && m.Name=="CreateLobby");
                if(call>0)index=call-1;
            }
            else
            {
                int call=code.FindIndex(i=>i.operand is MethodInfo m && m.Name=="LobbyMembersOf");
                if(call>=0 && call+1<code.Count)index=call+1;
            }
            if(index<0 || code[index].opcode!=OpCodes.Ldc_I4_4) throw new InvalidOperationException("Unexpected Steam capacity IL");
            code[index].opcode=OpCodes.Call;
            code[index].operand=AccessTools.Method(typeof(ExtendedSlots),nameof(ExtendedSlots.Capacity));
            return IlTools.LongBranches(code);
        }

        internal static void Attach(object __instance)
        {
            if (!Plugin.Enabled || !Plugin.Online) return;
            try
            {
                Detach();
                game=__instance;
                var networkType=RequireType("Unity.Netcode.NetworkManager");
                manager=AccessTools.Property(networkType,"Singleton").GetValue(null);
                messaging=Property(manager,"CustomMessagingManager");
                var register=messaging.GetType().GetMethod("RegisterNamedMessageHandler");
                var callbackType=register.GetParameters()[1].ParameterType;
                // FastBufferReaderは値型。ゲームの実際のデリゲート型に合わせ、ボックス化して受け取る。
                var sender=Expression.Parameter(typeof(ulong),"sender");
                var buffer=Expression.Parameter(readerType,"buffer");
                var handler=Expression.Lambda(callbackType,
                    Expression.Call(AccessTools.Method(typeof(OnlineBridge),nameof(Receive)),
                        sender,Expression.Convert(buffer,typeof(object))),sender,buffer).Compile();
                register.Invoke(messaging,new object[]{Channel,handler});
                nextSend=0;
                Plugin.Log.LogInfo("Experimental room state channel attached.");
            }
            catch(Exception ex) { Fail(ex); }
        }

        internal static void Detach()
        {
            try { if(messaging!=null)unregister?.Invoke(messaging,new object[]{Channel}); }
            catch(Exception ex) { Plugin.Log?.LogWarning("Room channel detach: "+ex.Message); }
            finally { game=null;manager=null;messaging=null;RemoteState=null;remoteMatch=default;remoteRound=0; }
        }

        private static void Fail(Exception ex)
        {
            Plugin.Log.LogError("Experimental room sync failed: "+ex);
            var current=manager;
            Detach();
            // 同期障害を無視してバニラと異なる状態で対戦を継続しない。
            try
            {
                if(current!=null) RequireMethod(current.GetType(),"Shutdown",typeof(bool)).Invoke(current,new object[]{true});
            }
            catch(Exception stopError) { Plugin.Log.LogError("Disconnect failed: "+stopError); }
        }

        internal static bool IsLocal(object instance,int id) =>
            Game.Entered(instance).Any(p=>Game.Id(p)==id && !Game.Get<bool>(p,"cpu") && Game.Get<int>(p,"localIndex")>=0);

        // CPU・ローカル操作はホストで直接処理し、クライアントの操作はサーバー宛に送る。
        internal static void Submit(object instance,int slot,WireAction action)
        {
            if (!Game.DisplayActive(instance) || !Plugin.Buffs) return;
            if(Game.Active(instance)) { Apply(instance,Plugin.State(instance),slot,action); return; }
            if(!Ready(instance) || RemoteState==null || !IsLocal(instance,slot))return;
            try { Send(ServerId,Wire.Encode(new WireCommand(remoteMatch,remoteRound,slot,action))); }
            catch(Exception ex) { Fail(ex); }
        }

        private static void Apply(object instance,MatchState state,int slot,WireAction action)
        {
            if(!state.Valid(slot) || !state.Participants.Contains(slot))return;
            if(action==WireAction.Shield)
            {
                if(Game.Call<bool>(instance,"get_ResultActive") || !Game.Call<bool>(instance,"get_NavInBattle"))return;
                if(Game.Entered(instance).Any(p=>Game.Id(p)==slot && Game.Get<bool>(p,"alive")) &&
                    state.Records[slot].Activate(Time.time)) Diagnostics.Shield(state,slot);
                return;
            }
            if(!Game.Call<bool>(instance,"get_ResultActive") || Game.Get<bool>(instance,"_champion"))return;
            if (action == WireAction.SkipBuff)
            {
                if(state.Skip(slot)) Diagnostics.Choice(state,slot,"skip");
            }
            else if (Wire.TryBuff(action,out var buff) && state.Choose(slot,buff))
                Diagnostics.Choice(state,slot,buff.ToString());
        }

        internal static void Tick(object instance)
        {
            if(!Plugin.Enabled || !Plugin.Online || !Ready(instance) || !IsNetwork(instance))return;
            if(!Game.Call<bool>(instance,"get_Authority") || Time.unscaledTime<nextSend)return;
            nextSend=Time.unscaledTime+SendInterval;
            try
            {
                var packet=Wire.Snapshot(Plugin.State(instance),Time.time);
                foreach(ulong client in (IEnumerable)Property(manager,"ConnectedClientsIds"))
                    if(client!=ServerId)Send(client,packet);
            }
            catch(Exception ex) { Fail(ex); }
        }

        private static void Send(ulong client,byte[] packet)
        {
            var writer=writerConstructor.Invoke(new object[]{packet.Length,Enum.Parse(allocator,"Temp"),packet.Length});
            try
            {
                write.Invoke(writer,new object[]{packet,packet.Length,0});
                send.Invoke(messaging,new object[]{Channel,client,writer,Enum.Parse(delivery,"ReliableSequenced")});
            }
            finally { ((IDisposable)writer).Dispose(); }
        }

        private static void Receive(ulong sender,object buffer)
        {
            if(game==null || messaging==null)return;
            try
            {
                int size=(int)Property(buffer,"Length")-(int)Property(buffer,"Position");
                if(size<=0 || size>Wire.MaxPacketSize)return;
                // ReadBytesSafeは渡された配列へ書き込むため、サイズ検証後に確保する。
                object[] args={new byte[size],size,0};
                read.Invoke(buffer,args);
                var bytes=(byte[])args[0];
                if(Game.Call<bool>(game,"get_Authority"))
                {
                    if(sender==ServerId || !Game.Active(game) || !Plugin.Buffs || !Wire.TryCommand(bytes,out var cmd))return;
                    var slots=Game.Get<IDictionary>(game,"_clientSlots");
                    if(!slots.Contains(sender) || !(slots[sender] is IEnumerable owned))return;
                    var state=Plugin.State(game);
                    if(Wire.Authorized(cmd,state,owned.Cast<int>()))Apply(game,state,cmd.Slot,cmd.Action);
                }
                else if(sender==ServerId && Wire.TrySnapshot(bytes,Time.time,out var match,out var round,out var state,Plugin.Tuning,
                    Plugin.Settings.EffectiveBuffMask,Plugin.Teams?Plugin.Settings.TeamCount:0))
                {
                    remoteMatch=match;remoteRound=round;RemoteState=state;
                    if(Game.DisplayActive(game))TeamColors.Apply(game,state);
                }
            }
            catch(Exception ex) { Plugin.Log.LogWarning("Rejected room packet: "+ex.Message); }
        }
    }
}
