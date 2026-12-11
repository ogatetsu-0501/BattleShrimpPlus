using System;

namespace BattleShrimpPlus
{
    // 解析済みのゲームDLLだけを許可する。未知のビルドにはHarmonyを適用しない。
    public static class GameCompatibility
    {
        public const string PreviousHash = "8b8f95f463e531ec0c17bf28d1da5a563bdd84ac13e59593f6ec7fc1d7cd2a8c";
        public const string CurrentHash = "22e885d9dda97cb65a6e44465bea6836f64ef983d260ecd8d50c708e1451dcbd";

        public static bool IsSupported(string hash) =>
            string.Equals(hash,PreviousHash,StringComparison.OrdinalIgnoreCase) ||
            string.Equals(hash,CurrentHash,StringComparison.OrdinalIgnoreCase);
    }
}
