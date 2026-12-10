using System.Linq;
using UnityEngine;

namespace BattleShrimpPlus
{
    // ラウンド終了時のみ表示。選択が全て確定するまでホストは進行できない。
    internal static class ResultWindow
    {
        private static Vector2 scroll;
        private static int round=-1;
        private static System.Guid match;

        internal static bool CanShow(object instance,MatchState state)
        {
            if(state.ContinueRequested || Game.Call<bool>(instance,"get_ReplayPlaying"))return false;
            if(Game.Active(instance) && !state.HasEnded)return false;
            return Time.unscaledTime>=Game.Get<float>(instance,"_resultStartTime");
        }

        internal static void Draw(object instance,MatchState state)
        {
            if(match!=state.MatchId || round!=state.RoundNumber)
            {
                match=state.MatchId;round=state.RoundNumber;scroll=Vector2.zero;
            }
            bool champion=Game.Get<bool>(instance,"_champion");
            int winner=Game.Get<int>(instance,"_roundWinner");
            float width=Mathf.Min(620,Screen.width-24),height=Mathf.Min(530,Screen.height-24);
            if(width<=0 || height<=0)return;
            var rect=new Rect((Screen.width-width)/2,(Screen.height-height)/2,width,height);
            var old=GUI.color;
            GUI.color=new Color(0.035f,0.055f,0.085f,0.97f);
            GUI.DrawTexture(rect,Texture2D.whiteTexture);
            GUI.color=old;
            GUILayout.BeginArea(rect,GUI.skin.box);
            try
            {
                GUILayout.Label(champion?"最終結果":"ラウンド結果");
                string winnerName=winner<0?"引き分け":state.TeamOf(winner)>=0?TeamColors.Name(state.TeamOf(winner)):"P"+(winner+1);
                GUILayout.Label(winnerName+(winner<0?"":" の勝利"));
                if(champion && Plugin.ShowKd)
                    GUILayout.Label("K/D 1位: "+string.Join(", ",state.Leaders().Select(id=>"P"+(id+1)+" ("+state.Records[id].Kd.ToString("0.00")+")")));
                scroll=GUILayout.BeginScrollView(scroll);
                try
                {
                    foreach(int id in state.Participants.OrderBy(id=>state.TeamOf(id)).ThenBy(id=>id))
                    {
                        var record=state.Records[id];
                        int team=state.TeamOf(id);
                        string name=team>=0?TeamColors.Name(team)+" P"+(id+1):"P"+(id+1);
                        var previous=GUI.contentColor;
                        if(team>=0)GUI.contentColor=TeamColors.ColorOf(team,id);
                        GUILayout.Label(name+(Plugin.ShowKd?$"  K/D {record.Kills}/{record.Deaths} ({record.Kd:0.00})":""));
                        GUI.contentColor=previous;
                        if(Plugin.Buffs) GUILayout.Label($"射程 Lv.{record.Range} / 弾サイズ Lv.{record.Size} / 弾速 Lv.{record.BulletSpeed} / 連射 Lv.{record.FireRate} / シールド Lv.{record.Shield}");
                        if(champion || !state.Pending.Contains(id) || !OnlineBridge.IsLocal(instance,id))continue;
                        GUILayout.Label("強化を1つ選択してください");
                        var options=state.Options(id);
                        string[] keys={"←","↑","→"};
                        GUILayout.BeginHorizontal();
                        for(int i=0;i<options.Length;i++)
                            if(GUILayout.Button(keys[i]+" "+BattlePatches.BuffLabel(options[i])))
                                OnlineBridge.Submit(instance,id,Wire.ToAction(options[i]));
                        GUILayout.EndHorizontal();
                        if(GUILayout.Button("↓ 何も取得しない"))OnlineBridge.Submit(instance,id,WireAction.SkipBuff);
                    }
                }
                finally { GUILayout.EndScrollView(); }
                bool authority=Game.Active(instance);
                if(!authority) GUILayout.Label("ホストの進行を待っています。");
                else if(state.Pending.Count!=0)GUILayout.Label("強化選択待ち: "+state.Pending.Count+"人");
                else if(GUILayout.Button(champion?"ロビーに戻る":"次に進む",GUILayout.Height(36)))
                {
                    if(state.RequestContinue()) Diagnostics.Continue(state);
                }
            }
            finally { GUILayout.EndArea(); }
        }
    }
}
