using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.InputSystem;

namespace BattleShrimpPlus
{
    // 設定の編集と保存は分離し、同じ項目をマウスとコントローラーから操作する。
    internal static class SettingsMenu
    {
        private static bool open;
        private static ModSettings draft;
        private static string notice="";
        private static int tab;
        private static readonly string[] Tabs={"対戦","敗者強化","シールド"};
        private static readonly PadMenu Menu=new PadMenu();
        internal static bool IsOpen => open;

        private static bool CanShow(object instance)
        {
            if(!Plugin.Enabled)return false;
            if(Game.Call<bool>(instance,"get_TitleActive"))return true;
            return Game.Get<bool>(instance,"_lobby") && !Game.Get<bool>(instance,"_challengeLobby") &&
                !Game.Get<bool>(instance,"_trainingLobby");
        }
        private static bool CanEdit(object instance) =>
            CanShow(instance) && !Game.Call<bool>(instance,"get_NetActive") && !OnlineBridge.Ready(instance);

        internal static bool AllowLobbyUpdate() => !open && !LobbyWindow.IsOpen;

        // trueを返したフレームは元ゲームへ同じ入力を渡さない。
        internal static bool Tick(object instance)
        {
            if(!CanEdit(instance)){open=false;return false;}
            var keyboard=Keyboard.current;
            bool keyboardToggle=keyboard!=null && keyboard[Key.F10].wasPressedThisFrame;
            var chord=PadMenu.SettingsChord();
            if(keyboardToggle || chord!=null)
            {
                if(LobbyWindow.IsOpen)return false;
                Toggle(instance,chord);
                return true;
            }
            if(!open)return false;
            var pad=Menu.Owner();
            if(pad==null)return true;
            if(pad.buttonEast.wasPressedThisFrame){open=false;return true;}
            if(pad.leftShoulder.wasPressedThisFrame && !pad.rightShoulder.isPressed)SetTab(tab-1);
            else if(pad.rightShoulder.wasPressedThisFrame && !pad.leftShoulder.isPressed)SetTab(tab+1);
            Menu.Tick(Rows(instance),pad);
            return true;
        }

        private static void Toggle(object instance,Gamepad pad=null)
        {
            if(open){open=false;return;}
            if(!CanEdit(instance) || LobbyWindow.IsOpen)return;
            try {draft=Plugin.Store.Load();notice="";}
            catch(Exception ex){draft=Plugin.Settings.Copy();notice="設定読み込みエラー: "+ex.Message;}
            Menu.Reset(pad);open=true;
        }
        private static void SetTab(int value)
        {
            tab=(value+Tabs.Length)%Tabs.Length;
            Menu.ResetPosition();
        }

        private static void Save(object instance)
        {
            if(!CanEdit(instance))return;
            try
            {
                draft.Validate();
                bool restart=Plugin.Online || draft.Online || Plugin.PlayerCapacity!=draft.PlayerCapacity;
                Plugin.Store.Save(draft);
                if(!restart)Plugin.ApplyOfflineSettings(instance,draft);
                notice=restart?"保存しました。ゲームを再起動してください。":"保存・反映しました。";
                Plugin.Log.LogInfo(notice);
            }
            catch(Exception ex){notice="保存エラー: "+ex.Message;}
        }

        // 各行の値変更処理は、マウスとパッドで共通。
        private static MenuRow ToggleRow(string label,bool value,Action<bool> set) =>
            new MenuRow(label,value?"ON":"OFF",_=>set(!value),()=>set(!value));
        private static MenuRow ChoiceRow(string label,int value,int[] options,Func<int,string> format,Action<int> set)
        {
            int index=Array.IndexOf(options,value);
            Action<int> move=direction=>set(options[(index+direction+options.Length)%options.Length]);
            return new MenuRow(label,format(value),move,()=>move(1));
        }
        private static MenuRow BuffRow(string label,Buff buff) =>
            ToggleRow(label,MatchState.IsBuffEnabled(draft.BuffMask,buff),enabled=>
            {
                int bit=1 << (int)buff;
                if(enabled)draft.BuffMask|=bit;
                else draft.BuffMask&=~bit;
            });
        private static MenuRow NumberRow(string label,int value,int min,int max,int step,Action<int> set) =>
            new MenuRow(label,value.ToString(),direction=>set(Mathf.Clamp(value+direction*step,min,max)),
                ()=>set(Mathf.Clamp(value+step,min,max)));

        private static List<MenuRow> Rows(object instance)
        {
            var rows=new List<MenuRow>();
            if(tab==0)
            {
                rows.Add(ChoiceRow("最大人数",draft.PlayerCapacity,new[]{4,6,8,10},v=>v+"人",v=>draft.PlayerCapacity=v));
                rows.Add(ToggleRow("プライベートオンライン",draft.Online,v=>draft.Online=v));
                rows.Add(ToggleRow("チーム戦",draft.Teams,v=>draft.Teams=v));
                if(draft.Teams)rows.Add(ChoiceRow("チーム数",draft.TeamCount,new[]{2,3,4},v=>v+"チーム",v=>draft.TeamCount=v));
                rows.Add(ToggleRow("敗者強化（一括）",draft.Buffs,v=>draft.Buffs=v));
                rows.Add(ToggleRow("K/D・首位表示",draft.ShowKd,v=>draft.ShowKd=v));
                rows.Add(ToggleRow("キルリプレイ",draft.Replay,v=>draft.Replay=v));
                rows.Add(ToggleRow("デバッグログ",draft.DebugLog,v=>draft.DebugLog=v));
                rows.Add(ChoiceRow("マップ面積",draft.ManualArea,new[]{0,1,2,4,8},v=>v==0?"自動":v+"倍",v=>draft.ManualArea=v));
                if(draft.Teams)
                {
                    rows.Add(ChoiceRow("チーム1の色",draft.TeamOneColor,new[]{0,1,2,3},v=>TeamColors.Names[v],v=>draft.TeamOneColor=v));
                    rows.Add(ChoiceRow("チーム2の色",draft.TeamTwoColor,new[]{0,1,2,3},v=>TeamColors.Names[v],v=>draft.TeamTwoColor=v));

                }
            }
            else if(tab==1)
            {
                rows.Add(ToggleRow("敗者強化（一括）",draft.Buffs,v=>draft.Buffs=v));
                rows.Add(BuffRow("射程強化",Buff.Range));
                rows.Add(BuffRow("弾サイズ強化",Buff.Size));
                rows.Add(BuffRow("弾速強化",Buff.BulletSpeed));
                rows.Add(BuffRow("連射速度強化",Buff.FireRate));
                rows.Add(BuffRow("シールド強化",Buff.Shield));
                var t=draft.Tuning;
                rows.Add(NumberRow("射程（%）",t.RangePercent,0,100,1,v=>SetTuning(range:v)));
                rows.Add(NumberRow("弾サイズ（%）",t.SizePercent,0,100,1,v=>SetTuning(size:v)));
                rows.Add(NumberRow("弾速（%）",t.BulletSpeedPercent,0,100,1,v=>SetTuning(speed:v)));
                rows.Add(NumberRow("連射速度（%）",t.FireRatePercent,0,100,1,v=>SetTuning(rate:v)));
            }
            else
            {
                var t=draft.Tuning;
                rows.Add(NumberRow("持続（0.1秒）",t.ShieldDurationTenths,1,100,1,v=>SetTuning(duration:v)));
                rows.Add(NumberRow("初期CD（0.1秒）",t.ShieldCooldownTenths,1,600,1,v=>SetTuning(cooldown:v)));
                rows.Add(NumberRow("最短CD（0.1秒）",t.ShieldMinCooldownTenths,1,t.ShieldCooldownTenths,1,v=>SetTuning(minimum:v)));
                rows.Add(NumberRow("CD短縮率（%）",t.ShieldReductionPercent,0,90,1,v=>SetTuning(reduction:v)));
                rows.Add(NumberRow("半径（0.01単位）",t.ShieldRadiusHundredths,10,200,1,v=>SetTuning(radius:v)));
            }
            rows.Add(MenuRow.ActionRow("保存・反映",()=>Save(instance)));
            rows.Add(MenuRow.ActionRow("変更取消",()=>{draft=Plugin.Store.Load();notice="未保存の変更を取り消しました。";Menu.ResetPosition();}));
            rows.Add(MenuRow.ActionRow("初期設定",()=>{draft=new ModSettings();notice="初期値を読み込みました。保存すると反映されます。";Menu.ResetPosition();}));
            rows.Add(MenuRow.ActionRow("閉じる",()=>open=false));
            return rows;
        }

        private static void SetTuning(int? range=null,int? size=null,int? speed=null,int? rate=null,
            int? duration=null,int? cooldown=null,int? minimum=null,int? reduction=null,int? radius=null)
        {
            var t=draft.Tuning;
            int cd=cooldown??t.ShieldCooldownTenths;
            draft.Tuning=new BuffTuning(range??t.RangePercent,size??t.SizePercent,speed??t.BulletSpeedPercent,
                rate??t.FireRatePercent,duration??t.ShieldDurationTenths,cd,reduction??t.ShieldReductionPercent,
                Math.Min(minimum??t.ShieldMinCooldownTenths,cd),radius??t.ShieldRadiusHundredths);
        }

        internal static bool Draw(object instance)
        {
            if(!CanEdit(instance)){open=false;return false;}
            if(!open)
            {
                if(!LobbyWindow.IsOpen && GUI.Button(new Rect(Mathf.Max(0,Screen.width-245),8,237,34),
                    "MOD設定 [F10 / LB+RB]"))Toggle(instance);
                return open;
            }
            float width=Mathf.Min(640,Screen.width-16),height=Mathf.Min(570,Screen.height-16);
            if(width<=0 || height<=0)return true;
            var rect=new Rect((Screen.width-width)/2,(Screen.height-height)/2,width,height);
            ResultSkin.Fill(rect,new Color(.035f,.09f,.145f,.98f));
            GUILayout.BeginArea(rect,GUI.skin.box);
            try
            {
                GUILayout.Label("BATTLE SHRIMP PLUS / MOD設定");
                int selected=GUILayout.Toolbar(tab,Tabs);
                if(selected!=tab)SetTab(selected);
                GUILayout.Label("LB/RB: タブ  十字キー/左スティック: 移動・変更  A: 決定  B: 戻る");
                Menu.Draw(Rows(instance));
                if(tab==0 && draft.Teams && draft.TeamOneColor!=draft.TeamTwoColor)
                    GUILayout.Label("チーム色: "+string.Join(" / ",TeamPalette.ColorOrder(draft.TeamOneColor,draft.TeamTwoColor)
                        .Take(draft.TeamCount).Select(color=>TeamColors.Names[color])));
                if(tab==1)GUILayout.Label(draft.EffectiveBuffMask==0?"敗者強化なし":"有効な強化から最大3種類を抽選");
                GUILayout.Label("現在のオンライン: "+(Plugin.Online?"有効":"無効")+"（フレンドルーム専用）");
                if(Plugin.Online || draft.Online || Plugin.PlayerCapacity!=draft.PlayerCapacity)
                    GUILayout.Label("保存後、ゲームの再起動が必要です。");
                if(!string.IsNullOrEmpty(notice))GUILayout.Label(notice);
            }
            finally {GUILayout.EndArea();}
            return true;
        }
    }
}
