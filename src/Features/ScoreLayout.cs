using System;
using System.Linq;
using System.Collections.Generic;

namespace BattleShrimpPlus
{
    // Unityに依存しない勝数表示の配置。5列・2行を上限に、各行を中央寄せする。
    public readonly struct ScoreCell
    {
        public readonly float X,Y,Width,Height;
        public ScoreCell(float x,float y,float width,float height)
        {
            X=x;Y=y;Width=width;Height=height;
        }
    }

    public static class ScoreLayout
    {
        public const int MaxColumns=5;
        public const float OriginalHeight=92f;

        // 幅・高さは元HUDの表示領域を受け取る。下段も同じセル幅で中央に配置する。
        public static ScoreCell[] Cells(int count,float width,float height)
        {
            if(count<1 || count>MatchState.Capacity || width<=0 || height<=0)
                return Array.Empty<ScoreCell>();
            int columns=Math.Min(MaxColumns,count);
            int rows=(count+columns-1)/columns;
            float cellWidth=width/columns,cellHeight=height/rows;
            var cells=new ScoreCell[count];
            for(int i=0;i<count;i++)
            {
                int row=i/columns,column=i%columns;
                int rowCount=Math.Min(columns,count-row*columns);
                float left=(width-rowCount*cellWidth)/2f;
                cells[i]=new ScoreCell(left+column*cellWidth,row*cellHeight,cellWidth,cellHeight);
            }
            return cells;
        }

        // 丸と丸の間隔を含めて、横方向の描画領域を超えない直径を返す。
        public static float DotDiameter(float width,float height,int target)
        {
            if(width<=0 || height<=0 || target<=0)return 0;
            return Math.Max(0f,Math.Min(height,width/(target+(target-1)*.25f)));
        }

        // チーム内の勝数は全員共通。合計すると人数倍になるため、最大値を1回だけ表示する。
        public static int TeamWins(IEnumerable<int> members,int[] wins)
        {
            return members.Where(id=>id>=0 && id<wins.Length).Select(id=>Math.Max(0,wins[id])).DefaultIfEmpty(0).Max();
        }
    }
}
