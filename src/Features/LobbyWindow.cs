using System;
using System.Linq;
using UnityEngine;

namespace BattleShrimpPlus
{
    // 元ゲームの加入操作とは別に、全枠を見える化しCPUで埋める操作を提供。
    internal static class LobbyWindow
    {
        private static Vector2 scroll;
        private static bool expanded=true;
        internal static void Draw(object instance)
        {
            if(Game.Call<bool>(instance,"get_NetActive"))return;
            var players=Game.Players(instance).ToArray();
            float width=Mathf.Min(310,Screen.width-16),height=Mathf.Min(520,Screen.height-16);
            if(width<=0 || height<=0)return;
            GUILayout.BeginArea(new Rect(8,8,width,expanded?height:55),GUI.skin.box);
            try
            {
                if(GUILayout.Button(expanded?"▼ MODロビー操作":"▶ MODロビー操作"))expanded=!expanded;
                if(!expanded)return;
                GUILayout.Label($"参加 {Game.Entered(instance).Count()} / 生成 {players.Length} / 設定 {Plugin.PlayerCapacity}");
                if(players.Length!=Plugin.PlayerCapacity)GUILayout.Label("生成枠数が設定と異なります。ログを確認してください。");
                if(Plugin.Teams)GUILayout.Label("開始時にランダム2チーム・奇数時CPU補充");
                GUILayout.BeginHorizontal();
                if(GUILayout.Button("空き枠をCPUで埋める"))
                {
                    foreach(var p in players.Where(p=>!Game.Get<bool>(p,"entered") && !Game.Get<bool>(p,"cpu")))
                        SetCpu(instance,p);
                    Diagnostics.Roster(instance,"fill-cpus");
                }
                if(GUILayout.Button("CPU全解除"))
                {
                    foreach(var p in players.Where(p=>Game.Get<bool>(p,"cpu")))
                        Game.Call(instance,"ToggleCpu",Game.Id(p));
                    Diagnostics.Roster(instance,"clear-cpus");
                }
                GUILayout.EndHorizontal();
                scroll=GUILayout.BeginScrollView(scroll);
                try
                {
                    foreach(var p in players)
                    {
                        int id=Game.Id(p);
                        bool cpu=Game.Get<bool>(p,"cpu"),entered=Game.Get<bool>(p,"entered");
                        GUILayout.BeginHorizontal();
                        GUILayout.Label($"P{id+1} "+(cpu?"CPU":entered?"参加中":"空き"));
                        if(cpu || !entered)
                        {
                            if(GUILayout.Button(cpu?"CPU解除":"CPU追加"))
                            {
                                if(cpu)Game.Call(instance,"ToggleCpu",id);
                                else SetCpu(instance,p);
                                Diagnostics.Roster(instance,"toggle-cpu");
                            }
                        }
                        GUILayout.EndHorizontal();
                    }
                }
                finally { GUILayout.EndScrollView(); }
                GUILayout.Label("人間の追加参加はゲームパッドから。");
            }
            finally { GUILayout.EndArea(); }
        }
        private static void SetCpu(object instance,object p)
        {
            Game.Set(p,"cpuLevel",2);
            Game.Call(instance,"ToggleCpu",Game.Id(p));
        }
    }
}
