using System;
using System.Collections.Generic;
using System.Linq;

namespace BattleShrimpPlus
{
    // Unityに依存しない対戦ルール。テストからも同じ実装を呼び出す。
    public enum Buff { Range, Size, Shield, BulletSpeed, FireRate }

    // 対戦開始時に固定する強化設定。整数を使い、設定照合と計算の丸めを安定させる。
    public sealed class BuffTuning
    {
        public static readonly BuffTuning Default = new BuffTuning();
        public int RangePercent { get; }
        public int SizePercent { get; }
        public int BulletSpeedPercent { get; }
        public int FireRatePercent { get; }
        public int ShieldDurationTenths { get; }
        public int ShieldCooldownTenths { get; }
        public int ShieldReductionPercent { get; }
        public int ShieldMinCooldownTenths { get; }
        public int ShieldRadiusHundredths { get; }
        public float ShieldDuration => ShieldDurationTenths / 10f;
        public float ShieldBaseCooldown => ShieldCooldownTenths / 10f;
        public float ShieldMinCooldown => ShieldMinCooldownTenths / 10f;
        public float ShieldRadius => ShieldRadiusHundredths / 100f;

        public BuffTuning(int range=15, int size=10, int bulletSpeed=10, int fireRate=10,
            int duration=10, int cooldown=100, int reduction=15, int minimum=20, int radius=35)
        {
            RangePercent=Bound(range,0,100,nameof(range));
            SizePercent=Bound(size,0,100,nameof(size));
            BulletSpeedPercent=Bound(bulletSpeed,0,100,nameof(bulletSpeed));
            FireRatePercent=Bound(fireRate,0,100,nameof(fireRate));
            ShieldDurationTenths=Bound(duration,1,100,nameof(duration));
            ShieldCooldownTenths=Bound(cooldown,1,600,nameof(cooldown));
            ShieldReductionPercent=Bound(reduction,0,90,nameof(reduction));
            ShieldMinCooldownTenths=Bound(minimum,1,cooldown,nameof(minimum));
            ShieldRadiusHundredths=Bound(radius,10,200,nameof(radius));
        }

        private static int Bound(int value,int min,int max,string name)
        {
            if(value<min || value>max) throw new ArgumentOutOfRangeException(name);
            return value;
        }

        // 全参加者で同じ値になる通信互換性タグ。
        public string CompatibilityKey => FormattableString.Invariant(
            $"{RangePercent}-{SizePercent}-{BulletSpeedPercent}-{FireRatePercent}-{ShieldDurationTenths}-{ShieldCooldownTenths}-{ShieldReductionPercent}-{ShieldMinCooldownTenths}-{ShieldRadiusHundredths}");
    }

    public sealed class PlayerRecord
    {
        private readonly BuffTuning tuning;
        public PlayerRecord(BuffTuning tuning = null) { this.tuning = tuning ?? BuffTuning.Default; }
        public int Kills, Deaths, Range, Size, Shield, BulletSpeed, FireRate;
        public float ShieldUntil, ReadyAt;
        public double Kd => (double)Kills / Math.Max(Deaths, 1);
        public float RangeMultiplier => 1f + Range * (tuning.RangePercent / 100f);
        public float SizeMultiplier => 1f + Size * (tuning.SizePercent / 100f);
        public float BulletSpeedMultiplier => 1f + BulletSpeed * (tuning.BulletSpeedPercent / 100f);
        public float FireRateMultiplier => 1f + FireRate * (tuning.FireRatePercent / 100f);

        // CPUの選択と画面表示で共通の強化レベルを使う。
        public int Level(Buff buff)
        {
            switch (buff)
            {
                case Buff.Range: return Range;
                case Buff.Size: return Size;
                case Buff.Shield: return Shield;
                case Buff.BulletSpeed: return BulletSpeed;
                case Buff.FireRate: return FireRate;
                default: throw new ArgumentOutOfRangeException(nameof(buff));
            }
        }

        public float ShieldCooldown => Math.Max(tuning.ShieldMinCooldown, tuning.ShieldBaseCooldown * (float)Math.Pow(1 - tuning.ShieldReductionPercent / 100.0, Math.Max(0, Shield - 1)));
        public void Upgrade(Buff buff)
        {
            switch (buff) { case Buff.Range: Range++; break; case Buff.Size: Size++; break; case Buff.Shield: Shield++; break; case Buff.BulletSpeed: BulletSpeed++; break; case Buff.FireRate: FireRate++; break; }
        }
        public bool Activate(float now)
        {
            if (Shield == 0 || now < ReadyAt || now < ShieldUntil) return false;
            ShieldUntil = now + tuning.ShieldDuration;
            ReadyAt = now + ShieldCooldown;
            return true;
        }
        public void ResetRound() { ShieldUntil = 0f; ReadyAt = 0f; }
    }

    // 参加枠をランダムに並べ、選択された2〜4チームへ人数差1以内で割り振る。
    public static class TeamDraft
    {
        public const int Unassigned = -1;
        public const int TeamCount = 2;
        public const int MaxTeams = 4;
        public static bool IsCapacity(int value) => value == 4 || value == 6 || value == 8 || value == 10;
        public static bool IsTeamCount(int value) => value >= TeamCount && value <= MaxTeams;

        // 全チームに最低1人を確保する。均等化できる場合だけ追加のCPUを使う。
        // 予約枠は呼び出し元で除外し、既存の参加枠はここでも除外する。
        public static int[] PickCpuSlots(IEnumerable<int> entered, IEnumerable<int> available, int capacity, int teamCount)
        {
            if (!IsCapacity(capacity)) throw new ArgumentOutOfRangeException(nameof(capacity));
            if (!IsTeamCount(teamCount)) throw new ArgumentOutOfRangeException(nameof(teamCount));
            var ids = entered.Distinct().ToArray();
            if (ids.Length == 0) return Array.Empty<int>();
            var free = available.Where(id => id >= 0 && id < capacity && !ids.Contains(id)).Distinct().OrderBy(id => id).ToArray();
            int minimum = Math.Max(0, teamCount - ids.Length);
            int total = ids.Length + minimum;
            int equal = minimum + (teamCount - total % teamCount) % teamCount;
            int needed = free.Length >= equal ? equal : minimum;
            return free.Take(needed).ToArray();
        }

        // Fisher–Yatesで参加順の偏りをなくし、余剰メンバーもランダムなチームに割り当てる。
        public static int[] Create(IEnumerable<int> entered, Random rng, int teamCount = TeamCount)
        {
            var slots = entered.ToArray();
            bool valid = IsTeamCount(teamCount) && slots.Length >= teamCount && slots.Length <= MatchState.Capacity &&
                slots.Distinct().Count() == slots.Length && slots.All(id => id >= 0 && id < MatchState.Capacity);
            if (!valid) throw new ArgumentException("Invalid team roster.", nameof(entered));
            for (int i = slots.Length - 1; i > 0; i--)
            {
                int j = rng.Next(i + 1);
                (slots[i], slots[j]) = (slots[j], slots[i]);
            }
            var result = Enumerable.Repeat(Unassigned, MatchState.Capacity).ToArray();
            int offset = slots.Length % teamCount == 0 ? 0 : rng.Next(teamCount);
            // 均等時は従来のチーム番号の割り振りを保ち、不均等時は余剰側をランダム化する。
            for (int i = 0; i < slots.Length; i++)
                result[slots[i]] = (i + offset) % teamCount;
            return result;
        }

        // 個人戦・試合開始前の未割当を許容する。チーム戦では全チームが存在し人数差は最大1人。
        public static bool IsValid(int[] teams, IEnumerable<int> entered)
        {
            if (teams.Length != MatchState.Capacity) return false;
            var ids = new HashSet<int>(entered);
            if (ids.Any(id => id < 0 || id >= MatchState.Capacity)) return false;
            if (teams.All(team => team == Unassigned)) return true;
            int count = teams.Max() + 1;
            if (!IsTeamCount(count) || ids.Count < count) return false;
            for (int id = 0; id < teams.Length; id++)
            {
                if (ids.Contains(id))
                {
                    if (teams[id] < 0 || teams[id] >= count) return false;
                }
                else if (teams[id] != Unassigned) return false;
            }
            var sizes = Enumerable.Range(0,count).Select(team => teams.Count(value => value == team)).ToArray();
            return sizes.Min() > 0 && sizes.Max() - sizes.Min() <= 1;
        }
    }

    public sealed class MatchState
    {
        public const int Capacity = 10;
        public BuffTuning Tuning { get; }
        public readonly PlayerRecord[] Records;
        public int[] TeamAssignment { get; private set; } =
            Enumerable.Repeat(TeamDraft.Unassigned, Capacity).ToArray();
        public readonly HashSet<int> AutoCpuSlots = new HashSet<int>();
        public int TeamOf(int id) => Valid(id) ? TeamAssignment[id] : TeamDraft.Unassigned;
        public bool HasTeams => TeamAssignment.Any(team => team >= 0);

        // 編成は試合開始時に一度だけ決め、ラウンド間では保持する。
        public bool AssignTeams(int[] assignment)
        {
            if (HasTeams || !TeamDraft.IsValid(assignment, Participants)) return false;
            TeamAssignment = (int[])assignment.Clone();
            return true;
        }
        public MatchState(BuffTuning tuning = null, int enabledBuffMask = AllBuffMask)
        {
            if ((enabledBuffMask & ~AllBuffMask) != 0) throw new ArgumentOutOfRangeException(nameof(enabledBuffMask));
            EnabledBuffMask = enabledBuffMask;
            Tuning = tuning ?? BuffTuning.Default;
            Records = Enumerable.Range(0, Capacity).Select(_ => new PlayerRecord(Tuning)).ToArray();
        }
        public readonly HashSet<int> Pending = new HashSet<int>();
        public readonly HashSet<int> DeathsThisRound = new HashSet<int>();
        public readonly HashSet<int> Participants = new HashSet<int>();
        public Guid MatchId { get; private set; } = Guid.NewGuid();
        public int RoundNumber { get; private set; }
        public void RestoreIdentity(Guid match,int round) { MatchId=match; RoundNumber=round; }
        public const int OfferCount = 3;
        public const int AllBuffMask = 0b11111;
        public int EnabledBuffMask { get; }
        private static readonly Buff[] AllBuffs = (Buff[])Enum.GetValues(typeof(Buff));
        public static bool IsBuffEnabled(int mask, Buff buff) => (mask & (1 << (int)buff)) != 0;
        private readonly byte[] offers = new byte[Capacity];
        private readonly Random random = new Random();
        private bool hasOffered;

        // 有効な候補から最大3種類。1〜2種類のみならその全て、0種類なら選択なし。
        private byte DrawOffer(Random rng)
        {
            var pool = AllBuffs.Where(buff => IsBuffEnabled(EnabledBuffMask,buff)).ToArray();
            byte mask = 0;
            for (int i = 0; i < Math.Min(OfferCount,pool.Length); i++)
            {
                int j = rng.Next(i, pool.Length);
                (pool[i], pool[j]) = (pool[j], pool[i]);
                mask |= (byte)(1 << (int)pool[i]);
            }
            return mask;
        }

        public byte OfferMask(int id) => Valid(id) && Pending.Contains(id) ? offers[id] : (byte)0;

        // 同じ順番で表示・操作するため、候補は定義順に並べる。
        public Buff[] Options(int id)
        {
            byte mask = OfferMask(id);
            return AllBuffs.Where(buff => (mask & (1 << (int)buff)) != 0).ToArray();
        }

        // ホストから受け取った候補だけを復元し、不正なマスクを拒否する。
        public bool RestoreOffer(int id, byte mask)
        {
            if (!Valid(id) || !Participants.Contains(id)) return false;
            int expected = Math.Min(OfferCount,AllBuffs.Count(buff => IsBuffEnabled(EnabledBuffMask,buff)));
            bool isValid = expected > 0 && (mask & ~EnabledBuffMask) == 0 &&
                AllBuffs.Count(buff => IsBuffEnabled(mask,buff)) == expected;
            if (!isValid) return false;
            offers[id] = mask;
            Pending.Add(id);
            return true;
        }
        // 明示的に試合を開始するまで、起動直後やタイトルの疑似対戦は対象外。
        public bool HasStarted { get; private set; }
        public bool StartMatch()
        {
            if (HasStarted || Participants.Count < 2) return false;
            HasStarted = true;
            return true;
        }
        public bool HasEnded { get; private set; }
        public bool ContinueRequested { get; private set; }

        // 全員の強化選択・辞退が確定してから、ホストの明示的な操作で次に進む。
        public bool RequestContinue()
        {
            if (!HasEnded || Pending.Count != 0 || ContinueRequested) return false;
            ContinueRequested = true;
            return true;
        }
        public bool Valid(int id) => id >= 0 && id < Capacity;
        // 同チーム判定は味方への弾の透過にも勝敗にも共通で使う。
        public static bool Allies(int a, int b, bool teams, int[] assignment) => teams && a >= 0 && b >= 0 && a < assignment.Length && b < assignment.Length && assignment[a] >= 0 && assignment[a] == assignment[b];
        public static float Area(int players) => players <= 2 ? 1f : players <= 4 ? 2f : players <= 6 ? 4f : 8f;
        public void RecordDeath(int victim, int killer, bool teams, int[] assignment)
        {
            if (!Valid(victim) || !Participants.Contains(victim) || !DeathsThisRound.Add(victim)) return;
            Records[victim].Deaths++;
            if (Valid(killer) && killer != victim && Participants.Contains(killer) && !Allies(victim, killer, teams, assignment)) Records[killer].Kills++;
        }
        // 同じラウンドの結果が再通知されても強化枠を再発行しない。
        public void Offer(int winner, bool teams, int[] assignment, Random rng = null)
        {
            if (hasOffered || EnabledBuffMask == 0) return;
            hasOffered = true;
            Pending.Clear();
            foreach (int id in Participants.OrderBy(id => id))
            {
                bool isLoser = winner < 0 || (id != winner && !Allies(id, winner, teams, assignment));
                if (Valid(id) && isLoser) RestoreOffer(id, DrawOffer(rng ?? random));
            }
        }
        public bool Choose(int id, Buff buff)
        {
            // 候補外を直接送信しても、ホスト側で拒否する。失敗しても選択権は消費しない。
            if (!Options(id).Contains(buff)) return false;
            Skip(id);
            Records[id].Upgrade(buff);
            return true;
        }

        // 辞退は提示された選択権だけを消費する。勝者や確定済みの枠は操作できない。
        public bool Skip(int id)
        {
            if (!Valid(id) || !Pending.Remove(id)) return false;
            offers[id] = 0;
            return true;
        }
        public int[] Leaders()
        {
            if (Participants.Count == 0) return Array.Empty<int>();
            double best = Participants.Max(id => Records[id].Kd);
            return Participants.Where(id => Math.Abs(Records[id].Kd - best) < 1e-9).OrderBy(id => id).ToArray();
        }
        // 生存する陣営が1つ以下になったら決着。-1は引き分け。
        // 代表スロットは常に最小IDを選び、入力順に依存させない。
        public int? ResolveWinner(IEnumerable<int> alive, bool teams, int[] assignment)
        {
            var live = alive.Where(id => Valid(id) && Participants.Contains(id)).Distinct().OrderBy(id => id).ToArray();
            if (live.Length == 0) return -1;
            if (teams && live.Select(id => assignment[id]).Distinct().Count() == 1) return live[0];
            return live.Length == 1 ? live[0] : (int?)null;
        }

        // ラウンド勝敗の通知が重複しても勝利点を二重に加算しない。
        public bool TryEndRound()
        {
            if (HasEnded) return false;
            HasEnded = true;
            return true;
        }

        // 元ゲームが今回計算した半径を基準にする。面積倍率は縦横の平方根。
        public static float AreaHalf(float baseHalf, int players, int manualArea)
        {
            float area = manualArea == 0 ? Area(players) : manualArea;
            return baseHalf * (float)Math.Sqrt(area);
        }

        public void NewRound()
        {
            Pending.Clear();
            Array.Clear(offers, 0, offers.Length);
            DeathsThisRound.Clear();
            RoundNumber++;
            hasOffered = false;
            HasEnded = false;
            ContinueRequested = false;
            foreach (var p in Records) p.ResetRound();
        }
    }
}
