using System;
using System.Linq;
using BepInEx.Configuration;

namespace BattleShrimpPlus
{
    // メニューの編集中データと有効な設定を分離する。
    internal sealed class ModSettings
    {
        internal bool Teams;
        // プライベート対戦を初期状態から利用可能にする。保存済み設定は尊重する。
        internal bool Online=true;
        internal int PlayerCapacity=4;
        internal bool Buffs=true, Replay=true, ShowKd=true, DebugLog=true;
        internal int TeamCount=2;
        internal int TeamOneColor=0, TeamTwoColor=1;
        // 一括OFFでも個別設定は保持し、再度ONにした際に復元する。
        internal int BuffMask=MatchState.AllBuffMask;
        internal int EffectiveBuffMask => Buffs ? BuffMask : 0;
        internal int ManualArea;
        internal BuffTuning Tuning=BuffTuning.Default;

        internal ModSettings Copy()
        {
            return (ModSettings)MemberwiseClone(); // Tuningは不変オブジェクト。
        }

        internal void Validate()
        {
            if (!TeamDraft.IsCapacity(PlayerCapacity))
                throw new InvalidOperationException("Select 4, 6, 8 or 10 player slots.");
            if (!TeamDraft.IsTeamCount(TeamCount)) throw new InvalidOperationException("チーム数は2〜4を指定してください。");
            if ((BuffMask & ~MatchState.AllBuffMask) != 0) throw new InvalidOperationException("敗者強化設定が不正です。");
            if (TeamOneColor<0 || TeamOneColor>3 || TeamTwoColor<0 || TeamTwoColor>3 || TeamOneColor==TeamTwoColor)
                throw new InvalidOperationException("チーム色は異なる2色を指定してください。");
            if (!new[]{0,1,2,4,8}.Contains(ManualArea))
                throw new InvalidOperationException("Invalid map area.");
        }
    }

    // 既存のBepInEx設定キーを維持し、保存と起動時読み込みを同じ定義で行う。
    internal sealed class SettingsStore
    {
        private readonly ConfigFile config;
        internal SettingsStore(ConfigFile config) { this.config=config; }

        internal ModSettings Load()
        {
            var settings=new ModSettings();
            Transfer(settings,false);
            settings.Validate();
            return settings;
        }

        internal void Save(ModSettings settings)
        {
            settings.Validate();
            bool autoSave=config.SaveOnConfigSet;
            config.SaveOnConfigSet=false;
            try { Transfer(settings,true); config.Save(); }
            finally { config.SaveOnConfigSet=autoSave; }
        }

        private T TransferValue<T>(string section,string key,T value,string description,bool save)
        {
            var entry=config.Bind(section,key,value,description);
            if (save) entry.Value=value;
            return entry.Value;
        }

        private void Transfer(ModSettings s,bool save)
        {
            s.Teams=TransferValue("Rules","Teams",s.Teams,"Enable team battle",save);
            // 旧版の8人フラグを初回だけ移行する。以降は新しい人数設定を使う。
            bool oldEight=config.Bind("Experimental","EightPlayers",false,"Legacy setting; use player-capacity").Value;
            int capacity=save ? s.PlayerCapacity : oldEight ? 8 : 4;
            s.PlayerCapacity=TransferValue("Experimental","player-capacity",capacity,"4/6/8/10 slots; restart required",save);
            s.Online=TransferValue("Experimental","PrivateOnline",s.Online,"Private online rooms; enabled by default; restart required",save);
            s.Buffs=TransferValue("Rules","LoserBuffs",s.Buffs,"Enable loser upgrades",save);
            s.TeamCount=TransferValue("Rules","team-count",s.TeamCount,"2/3/4 teams",save);
            s.BuffMask=TransferValue("Buffs","enabled-mask",s.BuffMask,"Enabled upgrades: range=1,size=2,shield=4,speed=8,rate=16",save);
            s.Replay=TransferValue("Rules","KillReplay",s.Replay,"Play final-kill replay",save);
            s.ShowKd=TransferValue("Rules","show-kd",s.ShowKd,"Show K/D in MOD HUD",save);
            s.ManualArea=TransferValue("Rules","AreaMultiplier",s.ManualArea,"0=auto, or 1/2/4/8",save);
            s.DebugLog=TransferValue("General","debug-log",s.DebugLog,"Detailed diagnostic logging",save);
            s.TeamOneColor=TransferValue("Rules","team-one-color",s.TeamOneColor,"0=blue,1=red,2=green,3=yellow",save);
            s.TeamTwoColor=TransferValue("Rules","team-two-color",s.TeamTwoColor,"0=blue,1=red,2=green,3=yellow",save);

            var t=s.Tuning;
            int range=TransferValue("Buffs","range-percent",t.RangePercent,"Range per level (%)",save);
            int size=TransferValue("Buffs","size-percent",t.SizePercent,"Bullet size per level (%)",save);
            int speed=TransferValue("Buffs","bullet-speed-percent",t.BulletSpeedPercent,"Bullet speed per level (%)",save);
            int rate=TransferValue("Buffs","fire-rate-percent",t.FireRatePercent,"Fire rate per level (%)",save);
            int duration=TransferValue("Shield","duration-tenths",t.ShieldDurationTenths,"Active duration in 0.1 seconds",save);
            int cooldown=TransferValue("Shield","cooldown-tenths",t.ShieldCooldownTenths,"Initial cooldown in 0.1 seconds",save);
            int reduction=TransferValue("Shield","reduction-percent",t.ShieldReductionPercent,"Cooldown reduction per upgrade (%)",save);
            int minimum=TransferValue("Shield","minimum-tenths",t.ShieldMinCooldownTenths,"Minimum cooldown in 0.1 seconds",save);
            int radius=TransferValue("Shield","radius-hundredths",t.ShieldRadiusHundredths,"Radius in 0.01 world units",save);
            s.Tuning=new BuffTuning(range,size,speed,rate,duration,cooldown,reduction,minimum,radius);
        }
    }
}
