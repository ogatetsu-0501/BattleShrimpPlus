using System;
using System.Linq;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using UnityEngine;

namespace BattleShrimpPlus
{
    // 元ゲームのシネマ帯は変更せず、4人固定幅の勝数描画ブロックだけ置き換える。
    internal static class ScoreHud
    {
        private sealed class Entry
        {
            internal readonly string Name;
            internal readonly Color Color;
            internal readonly int Wins,PreviousWins;
            internal Entry(string name,Color color,int wins,int previousWins)
            {
                Name=name;Color=color;Wins=wins;PreviousWins=previousWins;
            }
        }

        private static bool IsCall(CodeInstruction instruction,string name) =>
            instruction.operand is MethodInfo method && method.Name==name &&
            (instruction.opcode==OpCodes.Call || instruction.opcode==OpCodes.Callvirt);

        private static bool IsFloat(CodeInstruction instruction,float value) =>
            instruction.opcode==OpCodes.Ldc_R4 && instruction.operand is float actual && actual==value;

        internal static IEnumerable<CodeInstruction> ReplaceStandings(IEnumerable<CodeInstruction> instructions,ILGenerator generator)
        {
            var code=instructions.ToList();

            // 対象DLL IL_026f: UiW - 112 / 4。列幅の計算から最後の描画ループまでが勝数表示。
            int start=-1,end=-1;
            for(int i=0;i+5<code.Count;i++)
            {
                if(code[i].opcode==OpCodes.Ldarg_0 && IsCall(code[i+1],"get_UiW") &&
                    IsFloat(code[i+2],112f) && code[i+3].opcode==OpCodes.Sub &&
                    IsFloat(code[i+4],4f) && code[i+5].opcode==OpCodes.Div)
                {
                    if(start>=0)throw new InvalidOperationException("Ambiguous score width IL");
                    start=i;
                }
                // IL_0563: 元の色復元と優勝時の次へ進む表示。この処理はそのまま残す。
                if(IsCall(code[i],"get_white") && IsCall(code[i+1],"set_color") &&
                    code[i+2].opcode==OpCodes.Ldarg_0 && IsCall(code[i+3],"get_RoundChampion"))
                {
                    if(end>=0)throw new InvalidOperationException("Ambiguous score end IL");
                    end=i;
                }
            }
            if(start<0 || end<=start || !code.Skip(start).Take(end-start).Any(i=>IsCall(i,"DotTex")))
                throw new InvalidOperationException("Unexpected DrawRoundStandings IL");

            // 元ゲームのフェード・帯の高さ・表示位置を利用する。対象外は元のコードを実行。
            Label resume=generator.DefineLabel();
            code[end].labels.Add(resume);
            var added=new List<CodeInstruction>{
                new CodeInstruction(OpCodes.Ldarg_0),
                new CodeInstruction(OpCodes.Ldarg_1),
                new CodeInstruction(OpCodes.Ldarg_2),
                new CodeInstruction(OpCodes.Call,AccessTools.Method(typeof(ScoreHud),nameof(TryDraw))),
                new CodeInstruction(OpCodes.Brtrue,resume)
            };
            added[0].labels.AddRange(code[start].labels);
            code[start].labels.Clear();
            added[0].blocks.AddRange(code[start].blocks);
            code[start].blocks.Clear();
            code.InsertRange(start,added);
            return IlTools.LongBranches(code);
        }

        // チーム戦は陣営単位。個人戦は4人以上の場合だけ新しい表示を使う。
        internal static bool TryDraw(object instance,float bandHeight,float animation)
        {
            if(!Game.DisplayActive(instance))return false;
            var state=Game.Active(instance)?Plugin.State(instance):OnlineBridge.RemoteState;
            if(state==null)return false;
            var players=Game.Entered(instance).OrderBy(Game.Id).ToArray();
            bool teams=Plugin.Teams && state.HasTeams;
            if(!teams && players.Length<4)return false;

            int[] wins=Game.Get<int[]>(instance,"_roundWins");
            int[] previous=Game.Get<int[]>(instance,"_pointsAtRoundStart");
            var entries=new List<Entry>();
            if(teams)
            {
                foreach(var group in state.Participants.Where(id=>state.TeamOf(id)>=0).GroupBy(state.TeamOf).OrderBy(g=>g.Key))
                    entries.Add(new Entry(TeamColors.Name(group.Key),TeamColors.Accent(group.Key),
                        ScoreLayout.TeamWins(group,wins),ScoreLayout.TeamWins(group,previous)));
            }
            else
            {
                foreach(var player in players)
                {
                    int id=Game.Id(player);
                    if(id<0 || id>=wins.Length)continue;
                    int oldWins=id<previous.Length?previous[id]:wins[id];
                    entries.Add(new Entry(Game.PlayerName(instance,player),Game.Get<Color>(player,"color"),wins[id],oldWins));
                }
            }
            if(entries.Count==0)return false;

            float width=Game.Call<float>(instance,"get_UiW");
            float uiHeight=Game.Call<float>(instance,"get_UiH");
            bool navigator=(bool)Game.Field(Game.Type,"NavigatorEnabled").GetValue(null);
            // 元ゲームは上下の帯をスライドさせる。ナビゲーターなしの場合は下の帯に表示する。
            float bandTop=navigator?bandHeight*(animation-1f):uiHeight-bandHeight*animation;
            float height=Math.Min(ScoreLayout.OriginalHeight,Math.Max(1f,bandHeight-12f));
            float margin=Math.Min(56f,width*.035f);
            var cells=ScoreLayout.Cells(entries.Count,width-margin*2f,height);
            if(cells.Length!=entries.Count)return false;
            float y=bandTop+(bandHeight-height)*.5f;
            int target=Math.Max(1,Game.Call<int>(instance,"get_RoundWinTarget"));
            float elapsed=Time.unscaledTime-Game.Get<float>(instance,"_resultStartTime");
            float opacity=Mathf.Clamp01(elapsed/.35f)*Mathf.Clamp01((elapsed-.168f)/.15f);
            var dot=Game.Call<Texture2D>(instance,"DotTex");
            var original=GUI.color;
            try
            {
                for(int i=0;i<entries.Count;i++)
                {
                    var cell=cells[i];
                    DrawEntry(entries[i],new Rect(margin+cell.X,y+cell.Y,cell.Width,cell.Height),
                        target,dot,opacity,elapsed,cells.Length>ScoreLayout.MaxColumns,teams);
                }
            }
            finally {GUI.color=original;}
            return true;
        }

        private static void DrawEntry(Entry entry,Rect cell,int target,Texture2D dot,float opacity,float elapsed,bool compact,bool teams)
        {
            // 2行時は文字も丸も縮小し、1行時も4人以上の横幅に収まるようにする。
            float nameHeight=cell.height*(compact?.47f:.39f);
            float horizontalPadding=Math.Min(8f,cell.width*.06f);
            var nameRect=new Rect(cell.x+horizontalPadding,cell.y,cell.width-horizontalPadding*2f,nameHeight);
            var color=Color.Lerp(entry.Color,Color.white,.45f);
            int fontSize=Math.Max(12,Math.Min(compact?20:26,Mathf.FloorToInt(nameHeight*.85f)));
            GUI.color=new Color(1f,1f,1f,opacity);
            ResultSkin.FitText(nameRect,entry.Name,fontSize,color,true,TextAnchor.MiddleCenter);

            float availableWidth=Math.Max(0f,cell.width-horizontalPadding*2f);
            float availableHeight=Math.Max(0f,cell.height-nameHeight-3f);
            float maxDot=Math.Min(availableHeight,compact?20f:teams?46f:38f);
            float diameter=ScoreLayout.DotDiameter(availableWidth,maxDot,target);
            float centerY=cell.y+nameHeight+availableHeight*.5f;

            // 極端に狭い画面・勝利目標が大きい場合は数値表記に切り替え、重なりを防ぐ。
            if(diameter<6f || dot==null)
            {
                ResultSkin.FitText(new Rect(nameRect.x,cell.y+nameHeight,nameRect.width,availableHeight),
                    Math.Min(entry.Wins,target)+"/"+target,fontSize,color,true,TextAnchor.MiddleCenter);
                return;
            }
            float gap=diameter*.25f;
            float total=target*diameter+(target-1)*gap;
            float left=cell.x+(cell.width-total)*.5f;
            for(int point=0;point<target;point++)
            {
                float x=left+point*(diameter+gap);
                var rect=new Rect(x,centerY-diameter*.5f,diameter,diameter);
                GUI.color=new Color(.92f,.91f,.86f,.15f*opacity);
                GUI.DrawTexture(rect,dot);
                if(point>=entry.Wins)continue;

                // 新しく加算された点だけ、元のラウンド結果と同様に少し遅れて現れる。
                float reveal=point<entry.PreviousWins?1f:Mathf.Clamp01((elapsed-.35f-(point-entry.PreviousWins)*.22f)/.22f);
                if(reveal<=0)continue;
                float size=diameter*(1f+.5f*(1f-reveal));
                GUI.color=new Color(color.r,color.g,color.b,opacity*reveal);
                // 拡大演出でも隣の列・行に出ないようにクリップする。
                GUI.BeginGroup(rect);
                try { GUI.DrawTexture(new Rect((diameter-size)*.5f,(diameter-size)*.5f,size,size),dot); }
                finally { GUI.EndGroup(); }
            }
        }
    }
}
