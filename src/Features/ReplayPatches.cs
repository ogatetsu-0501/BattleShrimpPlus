using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;

namespace BattleShrimpPlus
{
    // 元ゲームの最終キル録画・再生処理を再利用する。
    // readonlyの設定フィールド自体は書き換えず、実際に参照する2メソッドだけ変更する。
    internal static class ReplayPatches
    {
        internal static void Install(Plugin plugin)
        {
            plugin.Patch("get_ReplayWanted",typeof(ReplayPatches),transpiler:nameof(Enable));
            plugin.Patch("UpdateReplay",typeof(ReplayPatches),transpiler:nameof(Enable));
        }

        internal static bool IsEnabled(object instance) =>
            Plugin.Enabled && Plugin.Replay && (Game.DisplayActive(instance) || Game.Get<bool>(instance,"_lobby"));

        internal static IEnumerable<CodeInstruction> Enable(IEnumerable<CodeInstruction> instructions)
        {
            var code = instructions.ToList();
            var matches = code.Where(i => i.opcode == OpCodes.Ldsfld &&
                i.operand is FieldInfo field && field.DeclaringType == Game.Type &&
                field.Name == "ReplayEnabled" && field.FieldType == typeof(bool)).ToArray();
            // 対象DLLの実際のILでは各メソッドに1箇所。異なる版には適用しない。
            if (matches.Length != 1)
                throw new InvalidOperationException("Unexpected ReplayEnabled reference count: " + matches.Length);

            // 元の静的フラグ参照を、現在のゲーム状態も受け取る判定へ置換する。
            int index=code.IndexOf(matches[0]);
            var load=new CodeInstruction(OpCodes.Ldarg_0);
            load.labels.AddRange(matches[0].labels);matches[0].labels.Clear();
            code.Insert(index,load);
            matches[0].opcode = OpCodes.Call;
            matches[0].operand = AccessTools.Method(typeof(ReplayPatches),nameof(IsEnabled));
            return code;
        }
    }
}
