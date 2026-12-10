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
        private static readonly string[] Tabs={"対戦","敗者強化","シールド"};

        private static bool CanShow(object instance)
        {
            if(!Plugin.Enabled) return false;
            if(Game.Call<bool>(instance,"get_TitleActive")) return true;
            return Game.Get<bool>(instance,"_lobby") &&
                !Game.Get<bool>(instance,"_challengeLobby") && !Game.Get<bool>(instance,"_trainingLobby");
        }

        private static bool CanEdit(object instance) =>
            CanShow(instance) && !Game.Call<bool>(instance,"get_NetActive") && !OnlineBridge.Ready(instance);

        internal static bool AllowLobbyUpdate() => !open;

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
            catch(Exception ex) { draft=Plugin.Settings.Copy(); notice="設定読み込みエラー: "+ex.Message; }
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
                bool restart=Plugin.Online || draft.Online || Plugin.PlayerCapacity!=draft.PlayerCapacity;
                Plugin.Store.Save(draft);
                if(!restart) Plugin.ApplyOfflineSettings(instance,draft);
                notice=restart ? "保存しました。ゲームを再起動してください。" : "保存・反映しました。";
                Plugin.Log.LogInfo(notice);
            }
            catch(Exception ex) { notice="保存エラー: "+ex.Message; }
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
                    if(GUI.Button(new Rect(Mathf.Max(0,Screen.width-168),8,160,34),"MOD設定 [F10]")) Toggle(instance);
                    return false;
                }

                float width=Mathf.Min(600,Screen.width-16);
                float height=Mathf.Min(670,Screen.height-16);
                if(width<=0 || height<=0) return true;
                GUILayout.BeginArea(new Rect((Screen.width-width)/2,(Screen.height-height)/2,width,height),GUI.skin.box);
                try
                {
                    GUILayout.BeginHorizontal();
                    GUILayout.Label("BATTLE SHRIMP PLUS / MOD設定");
                    if(GUILayout.Button("閉じる [F10]",GUILayout.Width(120))) open=false;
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
                    GUILayout.Label("保存すると反映されます。対戦中は設定変更できません。");
                    if(Plugin.Online || draft.Online || Plugin.PlayerCapacity!=draft.PlayerCapacity)
                        GUILayout.Label("この設定の反映には再起動が必要です。");
                    if(!string.IsNullOrEmpty(notice)) GUILayout.Label(notice);
                    GUILayout.BeginHorizontal();
                    if(GUILayout.Button("初期設定")) { draft=new ModSettings(); notice="初期値を読み込みました。保存すると反映されます。"; }
                    if(GUILayout.Button("変更取消")) { draft=Plugin.Store.Load(); notice="未保存の変更を取り消しました。"; }
                    if(GUILayout.Button("保存・反映")) Save(instance);
                    GUILayout.EndHorizontal();
                }
                finally { GUILayout.EndArea(); }
                return true;
            }
            finally { GUI.matrix=matrix; }
        }

        private static void DrawBattle()
        {
            GUILayout.Label("最大人数");
            GUILayout.BeginHorizontal();
            foreach(int capacity in new[]{4,6,8,10})
                if(GUILayout.Toggle(draft.PlayerCapacity==capacity,capacity+"人","Button")) draft.PlayerCapacity=capacity;
            GUILayout.EndHorizontal();
            draft.Online=GUILayout.Toggle(draft.Online,"プライベートオンライン（再起動・同一設定必須）");
            GUILayout.Label("現在のオンライン: "+(Plugin.Online?"有効":"無効"));
            GUILayout.Label("オンライン対戦はフレンドルーム作成またはルームコード参加を使用します。");
            draft.Teams=GUILayout.Toggle(draft.Teams,"チーム戦");
            draft.ShowKd=GUILayout.Toggle(draft.ShowKd,"結果画面にK/D・首位表示");
            draft.Replay=GUILayout.Toggle(draft.Replay,"キルリプレイ");
            draft.DebugLog=GUILayout.Toggle(draft.DebugLog,"デバッグログを出力する");
            GUILayout.Label("マップ面積");
            GUILayout.BeginHorizontal();
            foreach(int area in new[]{0,1,2,4,8})
                if(GUILayout.Toggle(draft.ManualArea==area,area==0?"自動":area+"x","Button")) draft.ManualArea=area;
            GUILayout.EndHorizontal();
            if(!draft.Teams) return;
            GUILayout.Label("試合開始時にランダムで均等な2チームに編成します。");
            GUILayout.Label("チーム1の色");
            draft.TeamOneColor=GUILayout.Toolbar(draft.TeamOneColor,TeamColors.Names);
            GUILayout.Label("チーム2の色（異なる色を選択）");
            draft.TeamTwoColor=GUILayout.Toolbar(draft.TeamTwoColor,TeamColors.Names);
            GUILayout.Label("奇数参加時は空き枠にCPUを1体追加します。");
        }

        private static void DrawBuffs()
        {
            draft.Buffs=GUILayout.Toggle(draft.Buffs,"敗者強化を有効にする");
            GUILayout.Label("5種類から3種類を抽選。辞退も可能です。");
            var t=draft.Tuning;
            int range=Slider("射程（1回あたり%）",t.RangePercent,0,100);
            int size=Slider("弾サイズ（1回あたり%）",t.SizePercent,0,100);
            int speed=Slider("弾速（1回あたり%）",t.BulletSpeedPercent,0,100);
            int rate=Slider("連射速度（1回あたり%）",t.FireRatePercent,0,100);
            draft.Tuning=new BuffTuning(range,size,speed,rate,t.ShieldDurationTenths,t.ShieldCooldownTenths,
                t.ShieldReductionPercent,t.ShieldMinCooldownTenths,t.ShieldRadiusHundredths);
        }

        private static void DrawShield()
        {
            var t=draft.Tuning;
            int duration=Slider("持続時間（0.1秒単位）",t.ShieldDurationTenths,1,100);
            int cooldown=Slider("初期CD（0.1秒単位）",t.ShieldCooldownTenths,1,600);
            int minimum=Slider("最短CD（0.1秒単位）",Math.Min(t.ShieldMinCooldownTenths,cooldown),1,cooldown);
            int reduction=Slider("強化ごとのCD短縮率（%）",t.ShieldReductionPercent,0,90);
            int radius=Slider("シールド半径（0.01単位）",t.ShieldRadiusHundredths,10,200);
            GUILayout.Label($"持続 {duration/10f:0.0}秒 / 初期CD {cooldown/10f:0.0}秒 / 最短CD {minimum/10f:0.0}秒");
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
