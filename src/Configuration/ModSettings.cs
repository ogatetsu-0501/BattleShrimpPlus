using System;
using System.Linq;
using BepInEx.Configuration;

namespace BattleShrimpPlus
{
    // メニューの編集中データと有効な設定を分離する。
    internal sealed class ModSettings
    {
        internal bool Teams, Eight, Online;
        internal bool Buffs=true, Replay=true, ShowKd=true;
        internal int ManualArea;
        internal int[] Assignment={0,1,0,1,0,1,0,1};
        internal BuffTuning Tuning=BuffTuning.Default;

        internal ModSettings Copy()
        {
            var copy=(ModSettings)MemberwiseClone();
            copy.Assignment=(int[])Assignment.Clone();
            return copy;
        }

        internal void Validate()
        {
            int capacity=Eight ? MatchState.Capacity : 4;
            bool validTeams=Assignment.Length==MatchState.Capacity &&
                Assignment.All(id=>id>=0 && id<MatchState.Capacity);
            if (!validTeams || (Teams && Assignment.Take(capacity).Distinct().Count()<2))
                throw new InvalidOperationException("Select at least two teams.");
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
            s.Eight=TransferValue("Experimental","EightPlayers",s.Eight,"Eight slots; restart required",save);
            s.Online=TransferValue("Experimental","PrivateOnline",s.Online,"Private online rooms; restart required",save);
            s.Buffs=TransferValue("Rules","LoserBuffs",s.Buffs,"Enable loser upgrades",save);
            s.Replay=TransferValue("Rules","KillReplay",s.Replay,"Play final-kill replay",save);
            s.ShowKd=TransferValue("Rules","show-kd",s.ShowKd,"Show K/D in MOD HUD",save);
            s.ManualArea=TransferValue("Rules","AreaMultiplier",s.ManualArea,"0=auto, or 1/2/4/8",save);
            string teams=TransferValue("Rules","TeamAssignment",string.Join(",",s.Assignment),"Team IDs per slot",save);
            s.Assignment=teams.Split(',').Select(int.Parse).ToArray();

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
