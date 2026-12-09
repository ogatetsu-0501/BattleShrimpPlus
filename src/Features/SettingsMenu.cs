using System;
using System.Linq;
using UnityEngine;
using UnityEngine.InputSystem;

namespace BattleShrimpPlus
{
    // タイトル・ロビー専用の設定メニュー。編集中の値は保存するまでゲームへ反映しない。
    internal static class SettingsMenu
    {
        private static bool open;
        private static ModSettings draft;
        private static Vector2 scroll;
        private static string notice="";
        private static int tab;
        private static readonly string[] Tabs={"Battle","Buffs","Shield"};

        private static bool CanShow(object instance)
        {
            if(!Plugin.Enabled) return false;
            if(Game.Call<bool>(instance,"get_TitleActive")) return true;
            return Game.Get<bool>(instance,"_lobby") &&
                !Game.Get<bool>(instance,"_challengeLobby") && !Game.Get<bool>(instance,"_trainingLobby");
        }

        private static bool CanEdit(object instance) =>
            CanShow(instance) && !Game.Call<bool>(instance,"get_NetActive") && !OnlineBridge.Ready(instance);

        internal static void Tick(object instance)
        {
            if(!CanShow(instance)) { open=false; return; }
            var keyboard=Keyboard.current;
            if(keyboard!=null && keyboard[Key.F10].wasPressedThisFrame) Toggle(instance);
        }

        private static void Toggle(object instance)
        {
            if(open) { open=false; return; }
            if(!CanEdit(instance)) return;
            try { draft=Plugin.Store.Load(); notice=""; }
            catch(Exception ex) { draft=Plugin.Settings.Copy(); notice="Config read error: "+ex.Message; }
            scroll=Vector2.zero;
            open=true;
        }

        // 接続中は編集を禁止。人数・オンライン切替およびオンライン用ルールは再起動で反映。
        private static void Save(object instance)
        {
            if(!CanEdit(instance)) return;
            try
            {
                draft.Validate();
                bool restart=Plugin.Online || draft.Online || Plugin.Eight!=draft.Eight;
                Plugin.Store.Save(draft);
                if(!restart) Plugin.ApplyOfflineSettings(instance,draft);
                notice=restart ? "Saved. Restart the game to apply these settings." : "Saved and applied.";
                Plugin.Log.LogInfo(notice);
            }
            catch(Exception ex) { notice="Cannot save: "+ex.Message; }
        }

        internal static bool Draw(object instance)
        {
            if(!CanShow(instance)) { open=false; return false; }
            if(!CanEdit(instance)) { open=false; return false; }
            var matrix=GUI.matrix;
            GUI.matrix=Matrix4x4.identity;
            try
            {
                if(!open)
                {
                    // 既存ロビーのCPU操作パネルとは別の場所に入口を置く。
                    if(GUI.Button(new Rect(Mathf.Max(0,Screen.width-168),8,160,34),"MOD Settings [F10]")) Toggle(instance);
                    return false;
                }

                float width=Mathf.Min(600,Screen.width-16);
                float height=Mathf.Min(670,Screen.height-16);
                if(width<=0 || height<=0) return true;
                GUILayout.BeginArea(new Rect((Screen.width-width)/2,(Screen.height-height)/2,width,height),GUI.skin.box);
                try
                {
                    GUILayout.BeginHorizontal();
                    GUILayout.Label("BATTLE SHRIMP PLUS / MOD SETTINGS");
                    if(GUILayout.Button("Close [F10]",GUILayout.Width(120))) open=false;
                    GUILayout.EndHorizontal();
                    tab=GUILayout.Toolbar(tab,Tabs);
                    scroll=GUILayout.BeginScrollView(scroll);
                    try
                    {
                        switch(tab)
                        {
                            case 0: DrawBattle(); break;
                            case 1: DrawBuffs(); break;
                            case 2: DrawShield(); break;
                        }
                    }
                    finally { GUILayout.EndScrollView(); }
                    GUILayout.Label("Changes are applied only after saving. Match settings are locked during play.");
                    if(Plugin.Online || draft.Online || Plugin.Eight!=draft.Eight)
                        GUILayout.Label("Restart required to apply this configuration.");
                    if(!string.IsNullOrEmpty(notice)) GUILayout.Label(notice);
                    GUILayout.BeginHorizontal();
                    if(GUILayout.Button("Restore defaults")) { draft=new ModSettings(); notice="Defaults loaded; save to apply."; }
                    if(GUILayout.Button("Discard edits")) { draft=Plugin.Store.Load(); notice="Unsaved edits discarded."; }
                    if(GUILayout.Button("Save / Apply")) Save(instance);
                    GUILayout.EndHorizontal();
                }
                finally { GUILayout.EndArea(); }
                return true;
            }
            finally { GUI.matrix=matrix; }
        }

        private static void DrawBattle()
        {
            GUILayout.Label("Player slots");
            GUILayout.BeginHorizontal();
            if(GUILayout.Toggle(!draft.Eight,"4 slots","Button")) draft.Eight=false;
            if(GUILayout.Toggle(draft.Eight,"8 slots (restart)","Button")) draft.Eight=true;
            GUILayout.EndHorizontal();
            draft.Online=GUILayout.Toggle(draft.Online,"Private online (restart; matching settings required)");
            draft.Teams=GUILayout.Toggle(draft.Teams,"Team battle");
            draft.ShowKd=GUILayout.Toggle(draft.ShowKd,"Display K/D and best K/D");
            draft.Replay=GUILayout.Toggle(draft.Replay,"Final-kill replay");
            GUILayout.Label("Map area");
            GUILayout.BeginHorizontal();
            foreach(int area in new[]{0,1,2,4,8})
                if(GUILayout.Toggle(draft.ManualArea==area,area==0?"Auto":area+"x","Button")) draft.ManualArea=area;
            GUILayout.EndHorizontal();
            if(!draft.Teams) return;
            GUILayout.Label("Team assignment (click to cycle)");
            int capacity=draft.Eight ? MatchState.Capacity : 4;
            for(int id=0;id<capacity;id++)
                if(GUILayout.Button("P"+(id+1)+"  /  Team "+(draft.Assignment[id]+1)))
                    draft.Assignment[id]=(draft.Assignment[id]+1)%capacity;
        }

        private static void DrawBuffs()
        {
            draft.Buffs=GUILayout.Toggle(draft.Buffs,"Enable loser upgrades");
            GUILayout.Label("Three random offers from five types; skip is always available.");
            var t=draft.Tuning;
            int range=Slider("Range per level (%)",t.RangePercent,0,100);
            int size=Slider("Bullet size per level (%)",t.SizePercent,0,100);
            int speed=Slider("Bullet speed per level (%)",t.BulletSpeedPercent,0,100);
            int rate=Slider("Fire rate per level (%)",t.FireRatePercent,0,100);
            draft.Tuning=new BuffTuning(range,size,speed,rate,t.ShieldDurationTenths,t.ShieldCooldownTenths,
                t.ShieldReductionPercent,t.ShieldMinCooldownTenths,t.ShieldRadiusHundredths);
        }

        private static void DrawShield()
        {
            var t=draft.Tuning;
            int duration=Slider("Duration (0.1 s)",t.ShieldDurationTenths,1,100);
            int cooldown=Slider("Initial cooldown (0.1 s)",t.ShieldCooldownTenths,1,600);
            int minimum=Slider("Minimum cooldown (0.1 s)",Math.Min(t.ShieldMinCooldownTenths,cooldown),1,cooldown);
            int reduction=Slider("Cooldown reduction per level (%)",t.ShieldReductionPercent,0,90);
            int radius=Slider("Shield radius (0.01 units)",t.ShieldRadiusHundredths,10,200);
            GUILayout.Label($"Duration {duration/10f:0.0}s / Initial CD {cooldown/10f:0.0}s / Min CD {minimum/10f:0.0}s");
            draft.Tuning=new BuffTuning(t.RangePercent,t.SizePercent,t.BulletSpeedPercent,t.FireRatePercent,
                duration,cooldown,reduction,minimum,radius);
        }

        private static int Slider(string label,int value,int min,int max)
        {
            GUILayout.Label(label+": "+value);
            return Mathf.Clamp(Mathf.RoundToInt(GUILayout.HorizontalSlider(value,min,max)),min,max);
        }
    }
}
