using System;
using System.Linq;
using UnityEngine;

namespace BattleShrimpPlus
{
    // 元ゲームの濃紺HUD、太字の日本語、チーム色を使う。画像に頼らず操作可能なUIとして描画。
    internal static class ResultWindow
    {
        private static Vector2 scroll;
        private static int round=-1;
        private static Guid match;
        private static int focusedSlot=-1;
        private const float Width=940f,Height=590f;
        private static readonly Color White=new Color(.95f,.98f,1f);
        private static readonly Color Muted=new Color(.68f,.79f,.86f);
        private static readonly Color Aqua=new Color(.37f,.86f,1f);
        private static readonly Color Gold=new Color(1f,.85f,.42f);

        internal static bool CanShow(object instance,MatchState state)
        {
            if(state.ContinueRequested || Game.Call<bool>(instance,"get_ReplayPlaying"))return false;
            if(Game.Active(instance) && !state.HasEnded)return false;
            return Time.unscaledTime>=Game.Get<float>(instance,"_resultStartTime");
        }

        // 表示解像度に応じてUI全体を拡縮し、元HUDと下部のMCを隠さない。
        internal static void Draw(object instance,MatchState state)
        {
            if(match!=state.MatchId || round!=state.RoundNumber)
            {
                match=state.MatchId;round=state.RoundNumber;scroll=Vector2.zero;focusedSlot=-1;
            }
            bool champion=Game.Get<bool>(instance,"_champion");
            int winner=Game.Get<int>(instance,"_roundWinner");
            int winningTeam=state.TeamOf(winner);
            float scale=Mathf.Min(Screen.width*.83f/Width,Screen.height*.74f/Height);
            if(scale<=0)return;
            var oldMatrix=GUI.matrix;
            var oldColor=GUI.color;
            var oldContent=GUI.contentColor;
            var oldBackground=GUI.backgroundColor;
            GUI.color=Color.white;GUI.contentColor=Color.white;GUI.backgroundColor=Color.white;
            GUI.matrix=Matrix4x4.TRS(new Vector3((Screen.width-Width*scale)/2,(Screen.height-Height*scale)/2,0),
                Quaternion.identity,new Vector3(scale,scale,1));
            try
            {
                DrawPanel(instance,champion,winner,winningTeam,state);
                DrawTable(instance,state);
                DrawChoices(instance,state,champion);
                DrawFooter(instance,state,champion);
            }
            finally
            {
                GUI.matrix=oldMatrix;GUI.color=oldColor;GUI.contentColor=oldContent;GUI.backgroundColor=oldBackground;
            }
        }

        private static void DrawPanel(object instance,bool champion,int winner,int team,MatchState state)
        {
            // 元ゲームの上部バーと同じ暗色を基調に、太い見出しと細いアクセントだけを置く。
            ResultSkin.Fill(new Rect(4,7,Width,Height),new Color(0,0,0,.42f));
            ResultSkin.Fill(new Rect(0,0,Width,Height),new Color(.035f,.09f,.145f,.99f));
            ResultSkin.Fill(new Rect(0,0,Width,5),TeamColors.Accent(team));
            ResultSkin.Fill(new Rect(0,5,Width,66),new Color(.055f,.14f,.205f));
            for(int y=8;y<70;y+=6)
                ResultSkin.Fill(new Rect(0,y,Width,1),new Color(0,0,0,.13f));

            ResultSkin.Text(new Rect(24,12,500,28),champion?"MATCH RESULT":"ROUND "+state.RoundNumber,17,Aqua,true);
            ResultSkin.Text(new Rect(24,35,500,30),champion?"最終結果":"ラウンド結果",25,White,true);
            string winnerName=winner<0?"引き分け":team>=0?TeamColors.Name(team)+"の勝利":Game.PlayerName(instance,winner)+" の勝利";
            ResultSkin.FitText(new Rect(485,8,430,56),winnerName,29,team>=0?TeamColors.Accent(team):Gold,true,TextAnchor.MiddleRight);
        }

        private static void DrawTable(object instance,MatchState state)
        {
            int[] ids=state.Participants.OrderBy(id=>state.TeamOf(id)).ThenBy(id=>id).ToArray();
            int columns=ids.Length>5?2:1;
            float cardWidth=columns==1?888f:438f;
            float rowHeight=columns==1?36f:43f;
            ResultSkin.Text(new Rect(26,78,500,26),"対戦成績",19,White,true);
            var leaders=Plugin.ShowKd?state.Leaders().ToArray():Array.Empty<int>();
            if(Plugin.ShowKd)
            {
                // 同率首位は全員を金色のマークで識別できるようにする。
                string names=string.Join(" / ",leaders.Select(id=>Game.PlayerName(instance,id)));
                string heading=leaders.Length>2?$"K/D首位 {leaders.Length}人（★）":"K/D首位  "+names;
                ResultSkin.FitText(new Rect(300,78,614,26),heading,17,Gold,true,TextAnchor.MiddleRight);
            }

            // 最大10人でも同じ画面に収める。チーム別に並び、強化を選ぶ欄とは分離する。
            GUI.BeginGroup(new Rect(26,108,888,224));
            try
            {
                for(int i=0;i<ids.Length;i++)
                {
                    int id=ids[i],team=state.TeamOf(id);
                    var record=state.Records[id];
                    int column=columns==1?0:i/5;
                    int row=i%5;
                    var rect=new Rect(column*(cardWidth+12),row*(rowHeight+2),cardWidth,rowHeight);
                    DrawPlayer(instance,state,id,team,record,rect,columns==2,leaders.Contains(id));
                }
            }
            finally {GUI.EndGroup();}
        }

        private static void DrawPlayer(object instance,MatchState state,int id,int team,PlayerRecord record,Rect rect,bool compact,bool leader)
        {
            Color accent=team>=0?TeamColors.ColorOf(state,id):TeamColors.Accent(team);
            ResultSkin.Fill(rect,new Color(.07f,.165f,.235f));
            ResultSkin.Fill(new Rect(rect.x,rect.y,4,rect.height),accent);
            string label=Game.PlayerName(instance,id);
            string name=(leader?"★ ":"")+(team>=0?TeamColors.Names[TeamColors.Index(team)]+"  ":"")+label;
            if(compact)
            {
                // 6〜10人表示では名前・K/Dを上段、強化を下段にして名前の領域を広く確保。
                float nameWidth=Plugin.ShowKd?rect.width-145:rect.width-22;
                ResultSkin.FitText(new Rect(rect.x+12,rect.y+1,nameWidth,21),name,17,leader?Gold:accent,true);
                if(Plugin.ShowKd)
                    ResultSkin.Text(new Rect(rect.x+rect.width-124,rect.y+1,116,21),
                        $"{record.Kills}/{record.Deaths} ({record.Kd:0.00})",15,White,true,TextAnchor.MiddleRight);
                if(Plugin.Buffs)
                    ResultSkin.Text(new Rect(rect.x+12,rect.y+21,rect.width-24,20),
                        $"射程 {record.Range}   サイズ {record.Size}   弾速 {record.BulletSpeed}   連射 {record.FireRate}   盾 {record.Shield}",14,Muted);
                return;
            }

            // 4人以下では横一列で名前を表示する。
            ResultSkin.FitText(new Rect(rect.x+12,rect.y,260,rect.height),name,19,leader?Gold:accent,true);
            if(Plugin.ShowKd)
                ResultSkin.Text(new Rect(rect.x+280,rect.y,125,rect.height),
                    $"{record.Kills}/{record.Deaths} ({record.Kd:0.00})",17,White,true);
            if(Plugin.Buffs)
                ResultSkin.Text(new Rect(rect.x+414,rect.y,rect.width-426,rect.height),
                    $"射程 {record.Range}   サイズ {record.Size}   弾速 {record.BulletSpeed}   連射 {record.FireRate}   盾 {record.Shield}",16,Muted);
        }

        private static void DrawChoices(object instance,MatchState state,bool champion)
        {
            if(champion || !Plugin.Buffs)return;
            var waiting=state.Pending.Where(id=>OnlineBridge.IsLocal(instance,id)).OrderBy(id=>id).ToArray();
            if(!waiting.Contains(focusedSlot))focusedSlot=waiting.Length==0?-1:waiting[0];
            if(focusedSlot<0)
            {
                ResultSkin.Text(new Rect(26,355,888,52),state.Pending.Count==0?"強化選択完了":"ほかのプレイヤーの選択を待っています。",22,Muted,true,TextAnchor.MiddleCenter);
                return;
            }
            int id=focusedSlot;
            ResultSkin.FitText(new Rect(26,335,888,34),Game.PlayerName(instance,id)+"  強化を1つ選択",24,White,true);
            var options=state.Options(id);
            string[] keys={"←","↑","→"};
            for(int i=0;i<options.Length;i++)
            {
                float x=(Width-options.Length*288-(options.Length-1)*12)/2+i*300;
                if(ResultSkin.Button(new Rect(x,376,288,82),keys[i]+"  "+BattlePatches.BuffLabel(options[i]),19,false))
                    OnlineBridge.Submit(instance,id,Wire.ToAction(options[i]));
            }
            if(ResultSkin.Button(new Rect(280,470,380,39),"↓  何も取得しない",17,true))
                OnlineBridge.Submit(instance,id,WireAction.SkipBuff);
        }

        private static void DrawFooter(object instance,MatchState state,bool champion)
        {
            ResultSkin.Fill(new Rect(26,522,888,1),new Color(.24f,.41f,.50f));
            if(!Game.Active(instance))
                ResultSkin.Text(new Rect(26,534,888,40),"ホストの進行を待っています。",19,Muted,true,TextAnchor.MiddleCenter);
            else if(state.Pending.Count!=0)
                ResultSkin.Text(new Rect(26,534,888,40),"強化選択待ち: "+state.Pending.Count+"人",19,Gold,true,TextAnchor.MiddleCenter);
            else if(ResultSkin.Button(new Rect(640,535,274,40),champion?"ロビーに戻る [A]":"次に進む [A]",20,false))
            {
                if(state.RequestContinue())Diagnostics.Continue(state);
            }
        }
    }
}
