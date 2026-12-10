using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using UnityEngine;

namespace BattleShrimpPlus
{
    internal static class BulletPatches
    {
        // 既存の自弾除外を味方まで広げ、UrchinAtの判定に追従型シールドを合流させる。
        // ILの形状が想定と違う場合は全パッチの適用を中止する。
        internal static IEnumerable<CodeInstruction> Transpile(IEnumerable<CodeInstruction> instructions)
        {
            var code=instructions.ToList();
            int friendCount=0,shieldCount=0;
            for(int i=0;i<code.Count;i++)
            {
                var inst=code[i];
                if ((inst.opcode==OpCodes.Beq || inst.opcode==OpCodes.Beq_S) && i>=3 && code[i-1].operand is FieldInfo owner && owner.Name=="owner" && owner.DeclaringType.Name=="Bullet" && code[i-3].operand is FieldInfo index && index.Name=="index" && index.DeclaringType.Name=="PlayerState")
                {
                    var context=new CodeInstruction(OpCodes.Ldarg_0);
                    context.labels.AddRange(inst.labels); inst.labels.Clear();
                    code.Insert(i,context);
                    code.Insert(i+1,new CodeInstruction(OpCodes.Call,AccessTools.Method(typeof(BulletPatches),nameof(SkipPlayer))));
                    inst.opcode=OpCodes.Brtrue;
                    i+=2; friendCount++;
                }
                else if (inst.opcode==OpCodes.Call && inst.operand is MethodInfo method && method.Name=="UrchinAt" && method.DeclaringType==Game.Type)
                {
                    var load=new CodeInstruction(OpCodes.Ldloc_2); // IL確認済み: local 2 = Bullet
                    load.labels.AddRange(inst.labels); inst.labels.Clear();
                    code.Insert(i,load);
                    inst.operand=AccessTools.Method(typeof(BulletPatches),nameof(UrchinOrShield));
                    i++; shieldCount++;
                }
            }
            if(friendCount!=1 || shieldCount!=1) throw new InvalidOperationException($"Unexpected UpdateBullets IL: {friendCount}/{shieldCount}");
            // 短い分岐を長い分岐に変換し、命令追加による距離超過を避ける。
            return IlTools.LongBranches(code);
        }
        // ビーム・近接攻撃の自分除外条件も同チーム除外に置き換える。
        internal static IEnumerable<CodeInstruction> FriendlyIndexComparison(IEnumerable<CodeInstruction> instructions)
        {
            var code=instructions.ToList();int count=0;
            for(int i=3;i<code.Count;i++)
            {
                var inst=code[i];
                if ((inst.opcode!=OpCodes.Beq && inst.opcode!=OpCodes.Beq_S) || !(code[i-1].operand is FieldInfo attacker) || !(code[i-3].operand is FieldInfo victim) || attacker.Name!="index" || victim.Name!="index" || attacker.DeclaringType.Name!="PlayerState" || victim.DeclaringType.Name!="PlayerState") continue;
                var load=new CodeInstruction(OpCodes.Ldarg_0);load.labels.AddRange(inst.labels);inst.labels.Clear();
                code.Insert(i,load);code.Insert(i+1,new CodeInstruction(OpCodes.Call,AccessTools.Method(typeof(BulletPatches),nameof(SkipPlayer))));
                inst.opcode=OpCodes.Brtrue;i+=2;count++;
            }
            if(count!=1) throw new InvalidOperationException("Unexpected friendly fire IL: "+count);
            return IlTools.LongBranches(code);
        }
        // 爆発は自爆の既存仕様を維持しつつ、味方だけ対象外にする。
        internal static IEnumerable<CodeInstruction> Explosion(IEnumerable<CodeInstruction> instructions)
        {
            var code=instructions.ToList();int index=code.FindIndex(x=>x.operand is FieldInfo f && f.Name=="alive" && f.DeclaringType.Name=="PlayerState");
            if(index<1 || index+2>=code.Count || (code[index+1].opcode!=OpCodes.Brfalse && code[index+1].opcode!=OpCodes.Brfalse_S)) throw new InvalidOperationException("Unexpected Explode IL");
            var load=new CodeInstruction(code[index-1].opcode,code[index-1].operand);
            load.labels.AddRange(code[index+2].labels);code[index+2].labels.Clear();
            code.InsertRange(index+2,new[]{load,new CodeInstruction(OpCodes.Ldfld,Game.Field(Game.Type.GetNestedType("PlayerState",BindingFlags.Public|BindingFlags.NonPublic),"index")),new CodeInstruction(OpCodes.Ldarg_3),new CodeInstruction(OpCodes.Ldarg_0),new CodeInstruction(OpCodes.Call,AccessTools.Method(typeof(BulletPatches),nameof(AllyNotSelf))),new CodeInstruction(OpCodes.Brtrue,code[index+1].operand)});
            return IlTools.LongBranches(code);
        }
        internal static bool AllyNotSelf(int victim,int owner,object game) => victim!=owner && Game.Active(game) && MatchState.Allies(victim,owner,Plugin.Teams,Plugin.State(game).TeamAssignment);
        // 味方への通常弾ダメージが別経路から呼ばれても二重に防御する。
        internal static bool FriendlyBullet(object __instance,object p,object b) =>
            !AllyNotSelf(Game.Id(p),Game.Get<int>(b,"owner"),__instance);

        // CPUのターゲット選択で、元の「自分を除外」にチーム判定を追加する。
        internal static IEnumerable<CodeInstruction> CpuTarget(IEnumerable<CodeInstruction> instructions)
        {
            var code=instructions.ToList();
            int call=code.FindIndex(i=>i.operand is MethodInfo m && m.Name=="get_ChallengeGangUp");
            int branch=call-2;
            if(branch<4 || (code[branch].opcode!=OpCodes.Brfalse && code[branch].opcode!=OpCodes.Brfalse_S) ||
               !(code[branch-1].operand is FieldInfo alive) || alive.Name!="alive")
                throw new InvalidOperationException("Unexpected CPU target IL");
            var load=new CodeInstruction(code[branch-2].opcode,code[branch-2].operand);
            load.labels.AddRange(code[branch+1].labels);code[branch+1].labels.Clear();
            code.InsertRange(branch+1,new[]{load,new CodeInstruction(OpCodes.Ldarg_1),new CodeInstruction(OpCodes.Ldarg_0),
                new CodeInstruction(OpCodes.Call,AccessTools.Method(typeof(BulletPatches),nameof(SameTeamPlayers))),
                new CodeInstruction(OpCodes.Brtrue,code[branch].operand)});
            return IlTools.LongBranches(code);
        }
        // ビーム・弾の回避AIも元の自分除外条件を味方除外に拡張する。
        internal static IEnumerable<CodeInstruction> CpuThreat(IEnumerable<CodeInstruction> instructions,MethodBase __originalMethod)
        {
            var code=instructions.ToList();
            bool beam=__originalMethod.Name=="CpuIncomingBeam";
            int count=0;
            for(int i=3;i<code.Count;i++)
            {
                var inst=code[i];
                bool equality=inst.opcode==OpCodes.Beq || inst.opcode==OpCodes.Beq_S;
                if(!equality) continue;
                bool matches=beam
                    ? code[i-2].opcode==OpCodes.Ldloc_2 && code[i-1].opcode==OpCodes.Ldarg_1
                    : code[i-3].operand is FieldInfo owner && owner.Name=="owner" &&
                      code[i-1].operand is FieldInfo index && index.Name=="index";
                if(!matches) continue;
                var load=new CodeInstruction(OpCodes.Ldarg_0);
                load.labels.AddRange(inst.labels);inst.labels.Clear();
                code.Insert(i,load);
                var helper=beam ? nameof(SkipPlayerObject) : nameof(SkipPlayer);
                code.Insert(i+1,new CodeInstruction(OpCodes.Call,AccessTools.Method(typeof(BulletPatches),helper)));
                inst.opcode=OpCodes.Brtrue;
                i+=2;count++;
            }
            if(count!=1) throw new InvalidOperationException("Unexpected CPU threat IL: "+__originalMethod.Name);
            return IlTools.LongBranches(code);
        }

        internal static bool SkipPlayerObject(object a,object b,object game) =>
            ReferenceEquals(a,b) || SameTeamPlayers(a,b,game);

        internal static bool SameTeamPlayers(object victim,object attacker,object game) =>
            AllyNotSelf(Game.Id(victim),Game.Id(attacker),game);

        internal static bool FriendlyMelee(object __instance,object p,object q) => !AllyNotSelf(Game.Id(q),Game.Id(p),__instance);
        internal static bool SkipPlayer(int victim,int owner,object game) => victim==owner || (Game.Active(game) && MatchState.Allies(victim,owner,Plugin.Teams,Plugin.State(game).TeamAssignment));
        internal static bool UrchinOrShield(object game,Vector2 pos,float radius,object bullet)
        {
            if (Game.Active(game) && Plugin.Buffs)
            {
                int owner=Game.Get<int>(bullet,"owner");
                Vector2 prev=Game.Get<Vector2>(bullet,"prevPos");
                var state=Plugin.State(game);
                foreach(var p in Game.Entered(game))
                {
                    int id=Game.Id(p);
                    if (!Game.Get<bool>(p,"alive") || SkipPlayer(id,owner,game) || Time.time>=state.Records[id].ShieldUntil) continue;
                    // ウニと同じ弾消滅フローを利用するが、実体を生成しないため接触ダメージも発生しない。
                    if (DistanceToSegment(Game.Position(p),prev,pos)<=state.Tuning.ShieldRadius+radius)
                    {
                        // 防御した弾の爆発・閃光も無効化する。通常のウニは元の処理を維持する。
                        Game.Set(bullet,"blast",0f);Game.Set(bullet,"flash",0f);
                        Diagnostics.ShieldBlocked(state,id,owner);
                        return true;
                    }
                }
            }
            return Game.Call<bool>(game,"UrchinAt",pos,radius);
        }
        internal static bool ThreatNearby(object game,object player)
        {
            int id=Game.Id(player);
            Vector2 pos=Game.Position(player);
            foreach(var b in Game.Get<System.Collections.IList>(game,"_bullets"))
            {
                if (SkipPlayer(id,Game.Get<int>(b,"owner"),game)) continue;
                Vector2 from=Game.Get<Vector2>(b,"pos");
                Vector2 to=from+Game.Get<Vector2>(b,"vel")*0.25f;
                if (DistanceToSegment(pos,from,to)<0.6f) return true;
            }
            return false;
        }
        internal static float DistanceToSegment(Vector2 p,Vector2 a,Vector2 b)
        {
            Vector2 delta=b-a;
            float len=delta.sqrMagnitude;
            float t=len>0.000001f ? Mathf.Clamp01(Vector2.Dot(p-a,delta)/len) : 0f;
            return Vector2.Distance(p,a+delta*t);
        }
    }
    internal static class IlTools
    {
        private static readonly Dictionary<OpCode,OpCode> Branches=new Dictionary<OpCode,OpCode>{
            {OpCodes.Br_S,OpCodes.Br},{OpCodes.Brtrue_S,OpCodes.Brtrue},{OpCodes.Brfalse_S,OpCodes.Brfalse},
            {OpCodes.Beq_S,OpCodes.Beq},{OpCodes.Bne_Un_S,OpCodes.Bne_Un},{OpCodes.Bge_S,OpCodes.Bge},
            {OpCodes.Bge_Un_S,OpCodes.Bge_Un},{OpCodes.Bgt_S,OpCodes.Bgt},{OpCodes.Bgt_Un_S,OpCodes.Bgt_Un},
            {OpCodes.Ble_S,OpCodes.Ble},{OpCodes.Ble_Un_S,OpCodes.Ble_Un},{OpCodes.Blt_S,OpCodes.Blt},{OpCodes.Blt_Un_S,OpCodes.Blt_Un},{OpCodes.Leave_S,OpCodes.Leave}};
        internal static IEnumerable<CodeInstruction> LongBranches(IEnumerable<CodeInstruction> code)
        { foreach(var i in code){if(Branches.TryGetValue(i.opcode,out var op)) i.opcode=op;yield return i;} }
    }
}
