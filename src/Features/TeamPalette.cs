using System;
using System.Linq;

namespace BattleShrimpPlus
{
    // Unityに依存しない色定義。各チームの5人を色相・明度・彩度の差で識別する。
    public static class TeamPalette
    {
        public const int FamilyCount=4;
        public const int MembersPerTeam=5;
        private static readonly int[,] Families={
            {0x1689E8,0x73DBFF,0x414DD8,0x2DBBC6,0xA1B5FF},
            {0xE83A46,0xFF927E,0xB92D70,0xFF6742,0xEFA4C1},
            {0x28B64D,0xA3F17F,0x008F72,0x64C62B,0x5AD6B0},
            {0xFFD326,0xFFF197,0xDA9718,0xFFB95E,0xCDC53D}
        };
        // 元ゲームの4色を維持し、5〜10番には別系統の個人色を使用する。
        private static readonly int[] Extra={0xA66CFF,0x26E0C6,0xFF79BA,0xFF963B,0xB5DC54,0xB9C7E3};

        // 既存の2色の設定を維持し、3・4チーム目は残った色を順に使う。
        public static int[] ColorOrder(int first,int second)
        {
            if(first<0 || first>=FamilyCount || second<0 || second>=FamilyCount || first==second)
                throw new ArgumentException("Invalid team colors.");
            return new[]{first,second}.Concat(Enumerable.Range(0,FamilyCount).Where(i=>i!=first && i!=second)).ToArray();
        }

        public static int Member(int family,int member)
        {
            if(family<0 || family>=FamilyCount)throw new ArgumentOutOfRangeException(nameof(family));
            if(member<0 || member>=MembersPerTeam)throw new ArgumentOutOfRangeException(nameof(member));
            return Families[family,member];
        }

        public static int Individual(int slot)
        {
            if(slot<4 || slot>=4+Extra.Length)throw new ArgumentOutOfRangeException(nameof(slot));
            return Extra[slot-4];
        }

        // IDの剰余ではなく、固定された編成内の順番を使用する。同じチームで色が重複しない。
        public static int MemberIndex(int[] assignment,int slot)
        {
            if(slot<0 || slot>=assignment.Length || assignment[slot]<0)
                throw new ArgumentOutOfRangeException(nameof(slot));
            int index=0;
            for(int i=0;i<slot;i++)
                if(assignment[i]==assignment[slot])index++;
            return index;
        }
    }
}
