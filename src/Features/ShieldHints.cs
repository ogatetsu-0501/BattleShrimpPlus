using System.Linq;
using UnityEngine;

namespace BattleShrimpPlus
{
    // 常時統計は廃止し、シールドを取得したローカルプレイヤーの操作・残りCDのみ下部に表示。
    internal static class ShieldHints
    {
        internal static void Draw(object instance,MatchState state)
        {
            if(!Plugin.Buffs)return;
            var local=Game.Entered(instance).Where(p=>OnlineBridge.IsLocal(instance,Game.Id(p)))
                .Where(p=>Game.Get<bool>(p,"alive") && state.Records[Game.Id(p)].Shield>0).ToArray();
            if(local.Length==0)return;
            float width=Mathf.Min(850,Screen.width-16);
            GUILayout.BeginArea(new Rect((Screen.width-width)/2,Screen.height-64,width,60));
            try
            {
                GUILayout.BeginHorizontal();
                foreach(var p in local)
                {
                    int id=Game.Id(p);
                    var r=state.Records[id];
                    bool active=Time.time<r.ShieldUntil;
                    float left=Mathf.Max(0,r.ReadyAt-Time.time);
                    string status=active?"発動中":left>0?left.ToString("0.0")+"秒":"使用可能";
                    GUILayout.Label($"{Game.PlayerName(instance,p)} シールド: {BattlePatches.ShieldKeys[id]} / R3（右スティック押込） [{status}]",GUI.skin.box);
                }
                GUILayout.EndHorizontal();
            }
            finally { GUILayout.EndArea(); }
        }
    }
}
