using System;
using System.Collections;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using UnityEngine;

namespace BattleShrimpPlus
{
    // 最大10人化の実験用パッチ。ローカルの生成・配列・スポーンのみを対象とする。
    // ロビーUI、操作割り当て、全ゲームモード、ネットワークは別途検証が必要。
    internal static class ExtendedSlots
    {
        private static readonly string[] PerPlayerFields = {
            "_hitSeAt","_stageInst","_bossHpMax","_bossRaged","_bossBarShown","_bossLastHitAt",
            "_challengeWeapon","_challengeHat","_challengeEnemyNo","_challengeRearmT","_reinforceEnterT","_reinforceDir","_reinforceWait","_reinforceT","_reinforceNo",
            "_charSelK","_echoT","_echoLeft","_titleStickPrev","_titleStickPrevX","_titleDemo","_remoteInputs","_inputAcc","_ghostWait","_mpBeamQ","_mpPoolQ",
            "_lastKillAt","_killStreak","_wakePrev","_wakeAcc","_wakeHad","_dyingAt","_poolQ","_roundWins","_firstKillAt","_pointsAtRoundStart","_designColors"
        };
        internal static void Install(Plugin plugin)
        {
            // パッチの形状チェックを先に行い、実行時まで失敗を持ち越さない。
            foreach(string name in PerPlayerFields) Game.Field(Game.Type,name);
            foreach(string name in new[]{"KeySets","FallbackColors","CudColors"}) Game.Field(Game.Type,name);
            plugin.Patch("BuildPlayers",typeof(ExtendedSlots),prefix:nameof(PrepareArrays),transpiler:nameof(BuildPlayers));
            plugin.Patch("EnterLobby",typeof(ExtendedSlots),prefix:nameof(BeforeLobby));
            plugin.Patch("ResetRound",typeof(ExtendedSlots),transpiler:nameof(ResetRound));
            plugin.Patch("SpawnOf",typeof(ExtendedSlots),prefix:nameof(SpawnOf));
            plugin.Patch("BuildRocks",typeof(ExtendedSlots),transpiler:nameof(BuildRocks));
            plugin.Patch("get_LocalNames",typeof(ExtendedSlots),transpiler:nameof(LocalNames));
        }
        private sealed class RosterAttempt { internal bool Attempted; }
        private static readonly ConditionalWeakTable<object,RosterAttempt> Attempts=new ConditionalWeakTable<object,RosterAttempt>();

        // 元ゲームの初回生成がMOD起動より先だった場合、通常ロビーで不足枠だけ追加する。
        // 既存プレイヤーやデバイス割当は保持し、生成結果が不正なら追加したオブジェクトだけ破棄する。
        internal static void EnsureRoster(object instance)
        {
            if(!Plugin.Enabled || Plugin.PlayerCapacity<=4 || Game.Call<bool>(instance,"get_NetActive"))return;
            if(Game.Get<bool>(instance,"_challengeLobby") || Game.Get<bool>(instance,"_trainingLobby"))return;
            var list=Game.Get<IList>(instance,"_players");
            int originalCount=list.Count;
            if(originalCount==0 || originalCount>=Capacity())return;
            if(Game.Get<GameObject>(instance,"_root")==null)return;
            var attempt=Attempts.GetValue(instance,_=>new RosterAttempt());
            if(attempt.Attempted)return;
            attempt.Attempted=true;
            Plugin.Log.LogInfo($"[BSP DEBUG] roster-repair begin original={originalCount} target={Capacity()}");
            try
            {
                PrepareArrays(instance);
                LogBuildArrays(instance);
                Game.Call(instance,"BuildPlayers");
                bool valid=list.Count==Capacity() && Game.Players(instance).Select(Game.Id).SequenceEqual(Enumerable.Range(0,Capacity()));
                if(!valid)throw new InvalidOperationException("BuildPlayers did not append the expected contiguous slots.");
                for(int i=originalCount;i<list.Count;i++)
                {
                    var p=list[i];
                    Game.Set(p,"kbSet",-1);
                    Game.Set(p,"padId",0);
                    Game.Call(instance,"ResetPlayerState",p);
                    Game.Get<GameObject>(p,"root").SetActive(false);
                }
                TeamColors.ApplyLobby(instance);
                Diagnostics.Roster(instance,"roster-repair-complete");
            }
            catch(Exception ex)
            {
                while(list.Count>originalCount)
                {
                    var p=list[list.Count-1];
                    list.RemoveAt(list.Count-1);
                    var root=Game.Get<GameObject>(p,"root");
                    if(root!=null){root.SetActive(false);UnityEngine.Object.Destroy(root);}
                }
                Plugin.Log.LogError("[BSP DEBUG] roster-repair failed: "+ex);
                Diagnostics.Roster(instance,"roster-repair-rollback");
            }
        }

        // タイトル初期化中には追加生成せず、通常ロビーのUpdateから実行する。
        internal static void BeforeLobby(object __instance)
        {
            if (Plugin.HasStarted(__instance)) EnsureRoster(__instance);
        }
        internal static int FirstNewSlot(object instance) => Plugin.Enabled ? Game.Get<IList>(instance,"_players").Count : 0;

        private static Array Expand(Array original,bool repeat)
        {
            int capacity=Capacity();
            if (original.Length>=capacity) return original;
            var result=Array.CreateInstance(original.GetType().GetElementType(),capacity);
            Array.Copy(original,result,original.Length);
            if (original.Length>0 && repeat)
                for(int i=original.Length;i<result.Length;i++) result.SetValue(original.GetValue(i%original.Length),i);
            return result;
        }
        internal static void PrepareArrays(object __instance)
        {
            if (!Plugin.Enabled) return;
            // 元の配列は保持したまま新規枠を追加する。ゲームが使う初期値は先頭4枠を踏襲する。
            foreach(string name in PerPlayerFields)
            {
                var field=Game.Field(Game.Type,name);
                if (field.GetValue(__instance) is Array source && source.Length<Capacity())
                    field.SetValue(__instance,Expand(source,source.GetType().GetElementType().IsValueType));
            }
            foreach(string name in new[]{"FallbackColors","CudColors"})
            {
                var field=Game.Field(Game.Type,name);
                if (!(field.GetValue(null) is Color[] source)) continue;
                var colors=(Color[])Expand(source,true);
                for(int i=4;i<Math.Min(colors.Length,MatchState.Capacity);i++) colors[i]=TeamColors.Individual(i);
                if(!ReferenceEquals(source,colors))field.SetValue(null,colors);
            }
            TeamColors.InitializeExtraPalette(__instance);
        }
        // BuildPlayersは静的readonlyの色配列を直接読む。ロード時点でも拡張し、
        // 古い参照が残っている場合に追加枠が範囲外にならないようにする。
        internal static Color[] BuildColorArray(Color[] original)
        {
            if(!Plugin.Enabled || Capacity()<=4)return original;
            var colors=(Color[])Expand(original,true);
            for(int id=4;id<Math.Min(colors.Length,MatchState.Capacity);id++)colors[id]=TeamColors.Individual(id);
            return colors;
        }
        private static void LogBuildArrays(object instance)
        {
            if(!Plugin.Settings.DebugLog)return;
            var design=Game.Get<Color[]>(instance,"_designColors");
            string LengthOf(string name) =>
                (Game.Field(Game.Type,name).GetValue(null) as Array)?.Length.ToString() ?? "null";
            Plugin.Log.LogInfo($"[BSP DEBUG] build-arrays target={Capacity()} design={design?.Length} keys={LengthOf("KeySets")} fallback={LengthOf("FallbackColors")} cud={LengthOf("CudColors")}");
        }
        internal static Vector2[] ExpandSpawns(Vector2[] original,object game)
        {
            if (!Plugin.Enabled) return original;
            return Enumerable.Range(0,Capacity()).Select(i=>Game.Call<Vector2>(game,"SpawnOf",i,3.06f)).ToArray();
        }
        internal static int[] ExpandSpawnOrder(int[] original)
        {
            if (!Plugin.Enabled) return original;
            return original.Concat(Enumerable.Range(original.Length,Math.Max(0,Capacity()-original.Length))).ToArray();
        }
        internal static int Capacity() => Plugin.Enabled ? Plugin.PlayerCapacity : 4;
        // 生成時のみキー配列を拡張する。実際のキーボード割当には元の4セットを使う。
        internal static Array BuildKeySets(Array original) => Capacity() > 4 ? Expand(original,true) : original;
        internal static int LastSlot() => Capacity()-1;
        private static bool Store(CodeInstruction i,int index) => index==0 ? i.opcode==OpCodes.Stloc_0 : i.opcode==OpCodes.Stloc_1;
        private static void InsertBefore(List<CodeInstruction> code,int index,params CodeInstruction[] added)
        {
            added[0].labels.AddRange(code[index].labels);code[index].labels.Clear();
            code.InsertRange(index,added);
        }
        internal static IEnumerable<CodeInstruction> BuildPlayers(IEnumerable<CodeInstruction> instructions)
        {
            var code=instructions.ToList();
            int store=code.FindIndex(i=>Store(i,1));
            int bound=code.FindLastIndex(i=>i.opcode==OpCodes.Ldc_I4_4);
            if(store<1 || bound<store || bound+1>=code.Count || (code[bound+1].opcode!=OpCodes.Blt && code[bound+1].opcode!=OpCodes.Blt_S)) throw new InvalidOperationException("Unexpected BuildPlayers IL");
            code[bound].opcode=OpCodes.Call; code[bound].operand=AccessTools.Method(typeof(ExtendedSlots),nameof(Capacity));
            InsertBefore(code,store,new CodeInstruction(OpCodes.Ldarg_0),new CodeInstruction(OpCodes.Call,AccessTools.Method(typeof(ExtendedSlots),nameof(ExpandSpawns))));
            // 元DLL IL_007a: ldc.i4.0 / stloc.3 / br。生成ループの開始位置を現在の枠数にする。
            int start=code.FindIndex(i=>i.opcode==OpCodes.Stloc_3);
            if(start<1 || code[start-1].opcode!=OpCodes.Ldc_I4_0 ||
                (code[start+1].opcode!=OpCodes.Br && code[start+1].opcode!=OpCodes.Br_S))
                throw new InvalidOperationException("Unexpected BuildPlayers loop initializer");
            var load=code[start-1];
            load.opcode=OpCodes.Ldarg_0;
            load.operand=null;
            code.Insert(start,new CodeInstruction(OpCodes.Call,AccessTools.Method(typeof(ExtendedSlots),nameof(FirstNewSlot))));
            int keys = code.FindIndex(i => i.opcode == OpCodes.Ldsfld && i.operand is FieldInfo f && f.Name == "KeySets");
            if (keys < 0) throw new InvalidOperationException("Missing BuildPlayers key array");
            var keyType = ((FieldInfo)code[keys].operand).FieldType;
            InsertBefore(code,keys+1,new CodeInstruction(OpCodes.Call,AccessTools.Method(typeof(ExtendedSlots),nameof(BuildKeySets))),new CodeInstruction(OpCodes.Castclass,keyType));
            // 新旧DLLともにFallbackColorsとCudColorsはそれぞれ1箇所で参照する。
            int colors=0;
            for(int i=0;i<code.Count;i++)
            {
                if(code[i].opcode!=OpCodes.Ldsfld || !(code[i].operand is FieldInfo field) ||
                    (field.Name!="FallbackColors" && field.Name!="CudColors"))continue;
                code.Insert(i+1,new CodeInstruction(OpCodes.Call,AccessTools.Method(typeof(ExtendedSlots),nameof(BuildColorArray))));
                colors++;i++;
            }
            if(colors!=2)throw new InvalidOperationException("Unexpected BuildPlayers color arrays: "+colors);
            return IlTools.LongBranches(code);
        }
        internal static IEnumerable<CodeInstruction> ResetRound(IEnumerable<CodeInstruction> instructions)
        {
            var code=instructions.ToList();
            int init=code.FindIndex(i=>i.operand is MethodInfo m && m.DeclaringType==typeof(System.Runtime.CompilerServices.RuntimeHelpers) && m.Name=="InitializeArray");
            if(init<0 || init+1>=code.Count || !Store(code[init+1],0)) throw new InvalidOperationException("Unexpected spawn array IL");
            int shuffle=code.FindIndex(init+2,i=>i.opcode==OpCodes.Ldc_I4_3);
            if(shuffle<0) throw new InvalidOperationException("Unexpected shuffle IL");
            code[shuffle].opcode=OpCodes.Call;code[shuffle].operand=AccessTools.Method(typeof(ExtendedSlots),nameof(LastSlot));
            InsertBefore(code,init+1,new CodeInstruction(OpCodes.Call,AccessTools.Method(typeof(ExtendedSlots),nameof(ExpandSpawnOrder))));
            return IlTools.LongBranches(code);
        }
        // 地形生成で使うスポーン除外領域も設定人数分にする。
        // 実際のILにある spawns フィールドへの代入と、その直後のループを限定して変更する。
        internal static IEnumerable<CodeInstruction> BuildRocks(IEnumerable<CodeInstruction> instructions)
        {
            var code = instructions.ToList();
            int allocation = code.FindIndex(i => i.operand is FieldInfo f && f.Name == "spawns" && i.opcode == OpCodes.Stfld);
            if (allocation < 2 || code[allocation-2].opcode != OpCodes.Ldc_I4_4 ||
                code[allocation-1].opcode != OpCodes.Newarr || !Equals(code[allocation-1].operand, typeof(Vector2)))
                throw new InvalidOperationException("Unexpected rock spawn array IL");
            int loop = code.FindIndex(allocation+1, i => i.opcode == OpCodes.Ldc_I4_4);
            if (loop < 0 || loop+1 >= code.Count ||
                (code[loop+1].opcode != OpCodes.Blt && code[loop+1].opcode != OpCodes.Blt_S))
                throw new InvalidOperationException("Unexpected rock spawn loop IL");
            var capacity = AccessTools.Method(typeof(ExtendedSlots), nameof(Capacity));
            foreach (int i in new[]{allocation-2, loop})
            {
                code[i].opcode = OpCodes.Call;
                code[i].operand = capacity;
            }
            return IlTools.LongBranches(code);
        }

        // 名前保存用配列はゲーム本来の読み込みループがLengthを参照している。
        internal static IEnumerable<CodeInstruction> LocalNames(IEnumerable<CodeInstruction> instructions)
        {
            var code=instructions.ToList();
            int field=code.FindIndex(i=>i.opcode==OpCodes.Stfld && i.operand is FieldInfo f && f.Name=="_localNames");
            if(field<2 || code[field-2].opcode!=OpCodes.Ldc_I4_4 || code[field-1].opcode!=OpCodes.Newarr)
                throw new InvalidOperationException("Unexpected local names array IL");
            code[field-2].opcode=OpCodes.Call;
            code[field-2].operand=AccessTools.Method(typeof(ExtendedSlots),nameof(Capacity));
            return IlTools.LongBranches(code);
        }

        internal static bool SpawnOf(object __instance,int index,float half,ref Vector2 __result)
        {
            int capacity=Capacity();
            if(!Plugin.Enabled || index<4 || index>=capacity) return true;
            // 四隅を維持し、追加枠を辺に分散。10人では上下の辺に2枠ずつ置く。
            var points=capacity==10
                ? new[]{new Vector2(1,0),new Vector2(-1,0),new Vector2(-1f/3f,1),new Vector2(1f/3f,1),new Vector2(-1f/3f,-1),new Vector2(1f/3f,-1)}
                : new[]{new Vector2(1,0),new Vector2(-1,0),new Vector2(0,1),new Vector2(0,-1)};
            Vector2 point=points[index-4];
            bool circle=Game.Call<bool>(__instance,"get_CircleArea");
            __result=circle ? point.normalized*half*0.66f : new Vector2(point.x*0.8745f,point.y*0.45f)*half;
            return false;
        }
    }
}
