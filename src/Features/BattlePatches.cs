using System;
using System.Linq;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;

namespace BattleShrimpPlus
{
    internal static class BattlePatches
    {
        // ゲームのロビー復帰後、今回だけ追加したCPUを解除する。
        // オンラインでは元ゲームが先にCPUを解除する場合があるので状態を確認する。
        internal static void EnterLobby(object __instance)
        {
            var state = Plugin.State(__instance);
            bool authority = Game.Call<bool>(__instance,"get_Authority");
            if (Plugin.Enabled && authority && state.AutoCpuSlot.HasValue)
            {
                int id = state.AutoCpuSlot.Value;
                var cpu = Game.Players(__instance).FirstOrDefault(p => Game.Id(p)==id && Game.Get<bool>(p,"cpu"));
                if (cpu != null)
                {
                    Game.Call(__instance,"ToggleCpu",id);
                    Game.Set(cpu,"netName","");
                }
            }
            Plugin.Clear(__instance);
        }

        // チーム戦では元ゲームの全枠CPU補充を抑え、必要な1体だけを追加する。
        internal static bool AllowQuickFill(object __instance) =>
            !Plugin.Enabled || !Plugin.Teams || Game.Get<bool>(__instance,"_challengeLobby") ||
            Game.Get<bool>(__instance,"_trainingLobby");

        private static readonly System.Random TeamRandom = new System.Random();

        private static bool RejectStart(object instance,string reason)
        {
            foreach(var p in Game.Entered(instance)) Game.Set(p,"ready",false);
            Game.Set(instance,"_battleStartPending",-1f);
            Plugin.Log.LogWarning(reason);
            return false;
        }
        internal static void ResetRound(object __instance)
        {
            if (!Game.Active(__instance)) return;
            var state = Plugin.State(__instance);
            state.NewRound();
            foreach (var p in Game.Entered(__instance)) state.Participants.Add(Game.Id(p));
        }
        internal static void ScaleMap(object __instance)
        {
            if (!Game.Active(__instance)) return;
            int count = Game.Entered(__instance).Count();
            if (count < 2) return;
            // 2人用のバニラ面積を基準に、縦横は面積倍率の平方根だけ拡張する。
            Game.Set(__instance,"_areaHalf",MatchState.AreaHalf(count, Plugin.ManualArea));
        }
        internal static bool CheckRoundEnd(object __instance)
        {
            if (!Game.Active(__instance) || !Plugin.Teams) return true;
            if (Game.Call<bool>(__instance,"get_ResultActive")) return false;
            var entered = Game.Entered(__instance).ToArray();
            var state = Plugin.State(__instance);
            if (state.HasEnded) return false;
            foreach (var p in entered) state.Participants.Add(Game.Id(p));
            if (!state.HasTeams) return true;
            var alive = entered.Where(p => Game.Get<bool>(p,"alive")).Select(Game.Id);
            int? winner = state.ResolveWinner(alive, true, state.TeamAssignment);
            if (winner.HasValue) Game.Call(__instance,"BeginRoundResult",winner.Value);
            return false;
        }
        // ホスト（ローカルではゲーム自身）が開始直前に編成し、全ラウンドで固定する。
        internal static bool BeginBattle(object __instance)
        {
            if (!Plugin.Enabled || !Plugin.Teams || Game.Get<bool>(__instance,"_challenge") ||
                Game.Get<bool>(__instance,"_challengeLobby") || Game.Get<bool>(__instance,"_trainingLobby")) return true;
            if (!Game.Call<bool>(__instance,"get_Authority")) return true;
            var state=Plugin.State(__instance);
            if (state.HasTeams) return true;

            var entered=Game.Entered(__instance).Select(Game.Id).ToArray();
            if (!entered.Any()) return RejectStart(__instance,"No players entered.");
            var reserved=new HashSet<int>();
            if (Game.Call<bool>(__instance,"get_NetActive"))
            {
                // 元ゲームのQuickFillCpusと同じ予約枠を除外する。
                var slots=Game.Get<IDictionary>(__instance,"_clientSlots");
                foreach(DictionaryEntry pair in slots)
                    if (pair.Value is IEnumerable owned)
                        reserved.UnionWith(owned.Cast<int>());
            }
            if (entered.Length % TeamDraft.TeamCount != 0)
            {
                var free=Game.Players(__instance)
                    .Where(p=>!Game.Get<bool>(p,"entered") && !Game.Get<bool>(p,"cpu"))
                    .Select(Game.Id).Where(id=>!reserved.Contains(id));
                int? cpuSlot=TeamDraft.PickCpuSlot(entered,free,Plugin.PlayerCapacity);
                if (!cpuSlot.HasValue) return RejectStart(__instance,"No free slot for the balancing CPU.");
                var cpu=Game.Players(__instance).First(p=>Game.Id(p)==cpuSlot.Value);
                Game.Set(cpu,"cpuLevel",2);
                Game.Call(__instance,"ToggleCpu",cpuSlot.Value);
                if (!Game.Get<bool>(cpu,"cpu") || !Game.Get<bool>(cpu,"entered"))
                    return RejectStart(__instance,"Failed to add balancing CPU.");
                Game.Set(cpu,"netName","CPU"+(cpuSlot.Value+1));
                state.AutoCpuSlot=cpuSlot;
                entered=Game.Entered(__instance).Select(Game.Id).ToArray();
            }
            state.Participants.Clear();
            state.Participants.UnionWith(entered);
            var assignment=TeamDraft.Create(entered,TeamRandom);
            if (!state.AssignTeams(assignment)) return RejectStart(__instance,"Unable to assign balanced teams.");
            Plugin.Log.LogInfo("Random teams: "+string.Join(",",entered.Select(id=>"P"+(id+1)+"=T"+(state.TeamOf(id)+1))));
            return true;
        }
        internal static bool TeamScore(object __instance,int winnerIdx)
        {
            if (!Game.Active(__instance)) return true;
            var state = Plugin.State(__instance);
            if (!state.TryEndRound()) return false;
            if (!Plugin.Teams || winnerIdx < 0) return true;
            int[] wins = Game.Get<int[]>(__instance,"_roundWins");
            // オリジナルの処理が代表者の1勝を加算する前に、ほかの味方の勝数も同じにする。
            foreach (var p in Game.Entered(__instance))
            {
                int id = Game.Id(p);
                if (id != winnerIdx && MatchState.Allies(id,winnerIdx,true,state.TeamAssignment)) wins[id]++;
            }
            return true;
        }
        internal static void RoundResult(object __instance,int winnerIdx)
        {
            if (!Game.Active(__instance) || !Plugin.Buffs || Game.Get<bool>(__instance,"_champion")) return;
            var state = Plugin.State(__instance);
            state.Offer(winnerIdx,Plugin.Teams,state.TeamAssignment);
            // CPUは現在の強化数が最も少ない項目を自動で選ぶ。
            foreach (var p in Game.Entered(__instance).Where(p => Game.Get<bool>(p,"cpu")))
            {
                int id = Game.Id(p);
                var r = state.Records[id];
                var options = state.Options(id);
                if (!options.Any()) continue;
                var buff = options.OrderBy(r.Level).First();
                state.Choose(id,buff);
            }
        }
        internal static bool WaitForChoices(object __instance,ref bool __result)
        {
            if (!Game.Active(__instance) || !Plugin.Buffs || !Game.Call<bool>(__instance,"get_ResultActive")) return true;
            if (Plugin.State(__instance).Pending.Count == 0) return true;
            __result = true;
            return false;
        }
        internal static void Death(object __instance,object victim,int killer)
        {
            if (!Game.Active(__instance)) return;
            var state = Plugin.State(__instance);
            state.RecordDeath(Game.Id(victim),killer,Plugin.Teams,state.TeamAssignment);
        }
        internal static void Size(object __instance,object p,ref float __result)
        {
            if (Game.Active(__instance) && Plugin.Buffs) __result *= Plugin.State(__instance).Records[Game.Id(p)].SizeMultiplier;
        }
        internal static void Range(object __instance,object p,ref float __result)
        {
            // 元の弾の速度減衰式 exp(-drag*dt) を利用する。発射速度自体は変更しない。
            if (Game.Active(__instance) && Plugin.Buffs) __result /= Plugin.State(__instance).Records[Game.Id(p)].RangeMultiplier;
        }
        // 弾速は弾生成時の速度ベクトルだけを変更する。移動・タックル共通の倍率は触らない。
        internal static void BulletSpeed(object __instance, object p, ref Vector2 vel)
        {
            if (Game.Active(__instance) && Plugin.Buffs)
                vel *= Plugin.State(__instance).Records[Game.Id(p)].BulletSpeedMultiplier;
        }

        // 既存のクールダウン減算速度を上げる。リロードやビーム充電の時間は直接変更しない。
        internal static void FireRate(object __instance, object p, ref float __result)
        {
            if (Game.Active(__instance) && Plugin.Buffs)
                __result *= Plugin.State(__instance).Records[Game.Id(p)].FireRateMultiplier;
        }

        private static string BuffLabel(Buff buff)
        {
            switch (buff)
            {
                case Buff.Range: return $"Range +{Plugin.Tuning.RangePercent}%";
                case Buff.Size: return $"Size +{Plugin.Tuning.SizePercent}%";
                case Buff.Shield: return "Shield";
                case Buff.BulletSpeed: return $"Bullet speed +{Plugin.Tuning.BulletSpeedPercent}%";
                case Buff.FireRate: return $"Fire rate +{Plugin.Tuning.FireRatePercent}%";
                default: throw new ArgumentOutOfRangeException(nameof(buff));
            }
        }

        private static readonly Key[] ShieldKeys = {Key.F1,Key.F2,Key.F3,Key.F4,Key.F5,Key.F6,Key.F7,Key.F8,Key.F9,Key.F10};
        internal static void Tick(object __instance)
        {
            SettingsMenu.Tick(__instance);
            OnlineBridge.Tick(__instance);
            if (!Game.DisplayActive(__instance) || !Plugin.Buffs) return;
            bool authority = Game.Active(__instance);
            var state = authority ? Plugin.State(__instance) : OnlineBridge.RemoteState;
            if (state == null) return;
            if (authority)
            {
                var entered = Game.Entered(__instance).Select(Game.Id).ToArray();
                state.Pending.IntersectWith(entered);
            }
            if (Game.Call<bool>(__instance,"get_ResultActive"))
            {
                // パッドの十字キーで敗者強化を選択する。マウス操作も併用可能。
                foreach(var p in Game.Entered(__instance).Where(p=>OnlineBridge.IsLocal(__instance,Game.Id(p))))
                {
                    int id=Game.Id(p);
                    if(!state.Pending.Contains(id))continue;
                    var pad=Game.Call<object>(__instance,"PadOf",p) as Gamepad;
                    if(pad==null)continue;
                    var options = state.Options(id);
                    if (options.Length != MatchState.OfferCount) continue;
                    if (pad.dpad.left.wasPressedThisFrame) OnlineBridge.Submit(__instance,id,Wire.ToAction(options[0]));
                    else if (pad.dpad.up.wasPressedThisFrame) OnlineBridge.Submit(__instance,id,Wire.ToAction(options[1]));
                    else if (pad.dpad.right.wasPressedThisFrame) OnlineBridge.Submit(__instance,id,Wire.ToAction(options[2]));
                    else if (pad.dpad.down.wasPressedThisFrame) OnlineBridge.Submit(__instance,id,WireAction.SkipBuff);
                }
                return;
            }
            if (!Game.Call<bool>(__instance,"get_NavInBattle")) return;
            foreach (var p in Game.Entered(__instance).Where(p => Game.Get<bool>(p,"alive")))
            {
                int id = Game.Id(p);
                if (!state.Participants.Contains(id) || state.Records[id].Shield == 0) continue;
                bool cpu = Game.Get<bool>(p,"cpu");
                bool local = Game.Get<int>(p,"localIndex") >= 0;
                if (!local && !cpu) continue;
                var pad = local ? Game.Call<object>(__instance,"PadOf",p) as Gamepad : null;
                bool pressed = local && ((Keyboard.current != null && Keyboard.current[ShieldKeys[id]].wasPressedThisFrame) ||
                    (pad != null && pad.rightStickButton.wasPressedThisFrame));
                if (cpu) pressed = authority && BulletPatches.ThreatNearby(__instance,p);
                if (pressed) OnlineBridge.Submit(__instance,id,WireAction.Shield);
            }
        }
        private static Vector2 scroll;
        internal static void Draw(object __instance)
        {
            if (SettingsMenu.Draw(__instance)) return;
            if (Plugin.Enabled && Game.Get<bool>(__instance,"_lobby") && !Game.Get<bool>(__instance,"_challengeLobby") && !Game.Get<bool>(__instance,"_trainingLobby") && !Game.Call<bool>(__instance,"get_TitleActive"))
            {
                DrawLobbyControls(__instance);
                return;
            }
            if (!Game.DisplayActive(__instance) || Game.Call<bool>(__instance,"get_ReplayPlaying")) return;
            var state = Game.Active(__instance) ? Plugin.State(__instance) : OnlineBridge.RemoteState;
            if (state == null || state.Participants.Count == 0) return;
            // 元の結果画面と独立したIMGUIパネル。レイアウトは実機で調整する。
            bool result = Game.Call<bool>(__instance,"get_ResultActive");
            bool champion = Game.Get<bool>(__instance,"_champion");
            if (!result && !Plugin.Buffs && !Plugin.Teams) return;
            float width = Mathf.Min(340f,Screen.width-16f);
            var matrix=GUI.matrix;
            GUI.matrix=Matrix4x4.identity;
            GUILayout.BeginArea(new Rect(8,8,width,Mathf.Max(100,Screen.height-16)),GUI.skin.box);
            scroll=GUILayout.BeginScrollView(scroll);
            GUILayout.Label(Game.Call<bool>(__instance,"get_NetActive") ? "BATTLE SHRIMP PLUS / ROOM" : "BATTLE SHRIMP PLUS / LOCAL");
            if (result && champion)
            {
                int winner = Game.Get<int>(__instance,"_roundWinner");
                if (Plugin.Teams && state.TeamOf(winner)>=0) GUILayout.Label("WINNER: TEAM " + (state.TeamOf(winner)+1));
                if (Plugin.ShowKd) GUILayout.Label("BEST K/D: " + string.Join(", ",state.Leaders().Select(i=>"P"+(i+1)+" "+state.Records[i].Kd.ToString("0.00"))));
            }
            foreach (int id in state.Participants.OrderBy(i=>i))
            {
                var r=state.Records[id];
                string team = Plugin.Teams && state.TeamOf(id)>=0 ? " T"+(state.TeamOf(id)+1) : "";
                string shield = r.Shield == 0 ? "--" : Time.time < r.ShieldUntil ? "ACTIVE" : Mathf.Max(0,r.ReadyAt-Time.time).ToString("0.0")+"s";
                string kd = Plugin.ShowKd ? $"  K/D {r.Kills}/{r.Deaths} ({r.Kd:0.00})" : "";
                GUILayout.Label($"P{id+1}{team}{kd}" + (Plugin.Buffs ? $"  R{r.Range} B{r.Size} S{r.Shield} V{r.BulletSpeed} F{r.FireRate} [{shield}]" : ""));
            }
            if (result && !champion)
            {
                foreach (int id in state.Pending.OrderBy(i=>i).Where(i=>OnlineBridge.IsLocal(__instance,i)).ToArray())
                {
                    GUILayout.Label($"P{id+1}: Choose one upgrade");
                    var options = state.Options(id);
                    string[] directions = { "Left", "Up", "Right" };
                    for (int i = 0; i < options.Length; i++)
                    {
                        Buff buff = options[i];
                        if (GUILayout.Button(directions[i] + ": " + BuffLabel(buff)))
                            OnlineBridge.Submit(__instance,id,Wire.ToAction(buff));
                    }
                    if (GUILayout.Button("Down: Skip / No upgrade")) OnlineBridge.Submit(__instance,id,WireAction.SkipBuff);
                }
            }
            GUILayout.EndScrollView();
            GUILayout.EndArea();
            GUI.matrix=matrix;
        }

        // オフラインのロビーでルールを変更し、8枠目までCPUを追加できる。
        // オンライン有効時は接続タグと設定を一致させるため設定ファイルで固定する。
        private static void DrawLobbyControls(object instance)
        {
            if (Game.Call<bool>(instance,"get_NetActive") && !Game.Call<bool>(instance,"get_Authority")) return;
            var matrix=GUI.matrix;
            GUI.matrix=Matrix4x4.identity;
            GUILayout.BeginArea(new Rect(8,8,Mathf.Min(300f,Screen.width-16),Mathf.Max(100,Screen.height-16)),GUI.skin.box);
            GUILayout.Label("BATTLE SHRIMP PLUS / LOBBY");
            GUILayout.Label("Players: "+Game.Entered(instance).Count()+" / "+ExtendedSlots.Capacity());
            // ルールの編集は保存付きMODメニューに集約する。
            GUILayout.Label("Area: "+(Plugin.ManualArea==0?"Auto":Plugin.ManualArea+"x"));
            if(Plugin.Teams)
                GUILayout.Label("Random balanced teams at start; +1 CPU if odd.");
            foreach(var p in Game.Players(instance))
            {
                int id=Game.Id(p);
                if(id<0 || id>=ExtendedSlots.Capacity())continue;
                GUILayout.BeginHorizontal();
                GUILayout.Label("P"+(id+1)+(Game.Get<bool>(p,"entered")?" JOINED":" OPEN"));
                bool cpu=Game.Get<bool>(p,"cpu");
                bool entered=Game.Get<bool>(p,"entered");
                if(!Game.Call<bool>(instance,"get_NetActive") && (cpu || !entered))
                    if(GUILayout.Button(cpu?"Remove CPU":"Add CPU"))Game.Call(instance,"ToggleCpu",id);
                GUILayout.EndHorizontal();
            }
            GUILayout.EndArea();
            GUI.matrix=matrix;
        }
    }
}
