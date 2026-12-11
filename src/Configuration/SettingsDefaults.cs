using System;
using System.Linq;

namespace BattleShrimpPlus
{
    // メニューの編集中データと有効な設定を分離する。
    internal sealed class ModSettings
    {
        internal bool Teams=true;
        // プライベート対戦を初期状態から利用可能にする。保存済み設定は尊重する。
        internal bool Online=true;
        internal int PlayerCapacity=8;
        internal bool Buffs=false, Replay=true, ShowKd=true, DebugLog=true;
        internal int TeamCount=2;
        internal int TeamOneColor=0, TeamTwoColor=1;
        // 一括OFFでも個別設定は保持し、再度ONにした際に復元する。
        internal int BuffMask=MatchState.AllBuffMask;
        internal int EffectiveBuffMask => Buffs ? BuffMask : 0;
        internal int ManualArea;
        // ログで確認した初期設定。敗者強化は既定OFFだが、有効化時の強化率は100%。
        internal BuffTuning Tuning=new BuffTuning(range:100,size:100,bulletSpeed:100,fireRate:100);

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

}
