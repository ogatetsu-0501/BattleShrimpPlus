using System;

namespace BattleShrimpPlus
{
    // コントローラー・マウスで共有する選択位置。表示ページは選択位置から算出する。
    public sealed class MenuCursor
    {
        public int Index { get; private set; }
        public void Reset() => Index=0;
        public void Select(int index,int count) => Index=Math.Max(0,Math.Min(index,count-1));
        public void Move(int direction,int count) => Select(Index+direction,count);
        public int Page(int pageSize) => Index/Math.Max(1,pageSize);
    }
}
