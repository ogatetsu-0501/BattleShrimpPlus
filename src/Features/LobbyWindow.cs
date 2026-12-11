using System;
using System.Linq;
using System.Collections.Generic;
using UnityEngine;

namespace BattleShrimpPlus
{
    // 通常ロビーにモーダルを用意し、パッドでCPUの増減を操作できる。
    internal static class LobbyWindow
    {
        private static bool open;
        private static readonly PadMenu Menu=new PadMenu();
        internal static bool IsOpen => open;
        private static bool CanShow(object instance) =>
            Plugin.Enabled && Game.Get<bool>(instance,"_lobby") &&
            !Game.Call<bool>(instance,"get_TitleActive") && !Game.Get<bool>(instance,"_challengeLobby") &&
            !Game.Get<bool>(instance,"_trainingLobby") && !Game.Call<bool>(instance,"get_NetActive");

        internal static bool Tick(object instance)
        {
            if(!CanShow(instance)){open=false;return false;}
            if(SettingsMenu.IsOpen)return false;
            var chord=PadMenu.LobbyChord();
            if(chord!=null)
            {
                open=!open;
                if(open)Menu.Reset(chord);
                return true;
            }
            if(!open)return false;
            var pad=Menu.Owner();
            if(pad!=null && pad.buttonEast.wasPressedThisFrame){open=false;return true;}
            Menu.Tick(Rows(instance),pad);
            return true;
        }
        private static List<MenuRow> Rows(object instance)
        {
            var players=Game.Players(instance).ToArray();
            var rows=new List<MenuRow>();
            rows.Add(MenuRow.ActionRow("空き枠をCPUで埋める",()=>
            {
                foreach(var p in players.Where(p=>!Game.Get<bool>(p,"entered") && !Game.Get<bool>(p,"cpu")))
                    SetCpu(instance,p);
                Diagnostics.Roster(instance,"fill-cpus");
            }));
            rows.Add(MenuRow.ActionRow("CPU全解除",()=>
            {
                foreach(var p in players.Where(p=>Game.Get<bool>(p,"cpu")))
                    Game.Call(instance,"ToggleCpu",Game.Id(p));
                Diagnostics.Roster(instance,"clear-cpus");
            }));
            foreach(var p in players)
            {
                bool cpu=Game.Get<bool>(p,"cpu"),entered=Game.Get<bool>(p,"entered");
                if(!cpu && entered)continue;
                int id=Game.Id(p);
                rows.Add(MenuRow.ActionRow($"P{id+1} "+(cpu?"CPU解除":"CPU追加"),()=>
                {
                    if(Game.Get<bool>(p,"cpu"))Game.Call(instance,"ToggleCpu",id);
                    else if(!Game.Get<bool>(p,"entered"))SetCpu(instance,p);
                    Diagnostics.Roster(instance,"toggle-cpu");
                }));
            }
            rows.Add(MenuRow.ActionRow("閉じる",()=>open=false));
            return rows;
        }

        internal static void Draw(object instance)
        {
            if(!CanShow(instance)){open=false;return;}
            if(!open)
            {
                if(GUI.Button(new Rect(8,8,310,38),
                    $"MODロビー操作 [LB+X]  {Game.Entered(instance).Count()}/{Game.Players(instance).Count()}"))
                {Menu.Reset();open=true;}
                return;
            }
            float width=Mathf.Min(420,Screen.width-16),height=Mathf.Min(540,Screen.height-16);
            if(width<=0 || height<=0)return;
            var rect=new Rect(8,8,width,height);
            ResultSkin.Fill(rect,new Color(.035f,.09f,.145f,.98f));
            GUILayout.BeginArea(rect,GUI.skin.box);
            try
            {
                GUILayout.Label($"参加 {Game.Entered(instance).Count()} / 生成 {Game.Players(instance).Count()} / 設定 {Plugin.PlayerCapacity}");
                GUILayout.Label("十字キー/左スティック: 移動  A: 決定  B: 閉じる");
                Menu.Draw(Rows(instance));
                if(Plugin.Teams)GUILayout.Label($"{Plugin.Settings.TeamCount}チームに編成。均等化できる場合はCPU補充。");
            }
            finally {GUILayout.EndArea();}
        }
        private static void SetCpu(object instance,object p)
        {
            Game.Set(p,"cpuLevel",2);
            Game.Call(instance,"ToggleCpu",Game.Id(p));
        }
    }
}
