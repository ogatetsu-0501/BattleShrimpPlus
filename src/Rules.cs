using System;
using System.Collections.Generic;
using System.Linq;

namespace BattleShrimpPlus
{
    // Unityに依存しない対戦ルール。テストからも同じ実装を呼び出す。
    public enum Buff { Range, Size, Shield, BulletSpeed, FireRate }

    public sealed class PlayerRecord
    {
        public int Kills, Deaths, Range, Size, Shield, BulletSpeed, FireRate;
        public float ShieldUntil, ReadyAt;
        public double Kd => (double)Kills / Math.Max(Deaths, 1);
        public float RangeMultiplier => 1f + Range * 0.15f;
        public float SizeMultiplier => 1f + Size * 0.10f;
        public float BulletSpeedMultiplier => 1f + BulletSpeed * 0.10f;
        public float FireRateMultiplier => 1f + FireRate * 0.10f;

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

        public float ShieldCooldown => Math.Max(2f, 10f * (float)Math.Pow(0.85, Math.Max(0, Shield - 1)));
        public void Upgrade(Buff buff)
        {
            switch (buff) { case Buff.Range: Range++; break; case Buff.Size: Size++; break; case Buff.Shield: Shield++; break; case Buff.BulletSpeed: BulletSpeed++; break; case Buff.FireRate: FireRate++; break; }
        }
        public bool Activate(float now)
        {
            if (Shield == 0 || now < ReadyAt) return false;
            ShieldUntil = now + 1f;
            ReadyAt = now + ShieldCooldown;
            return true;
        }
        public void ResetRound() { ShieldUntil = 0f; ReadyAt = 0f; }
    }

    public sealed class MatchState
    {
        public const int Capacity = 8;
        public readonly PlayerRecord[] Records = Enumerable.Range(0, Capacity).Select(_ => new PlayerRecord()).ToArray();
        public readonly HashSet<int> Pending = new HashSet<int>();
        public readonly HashSet<int> DeathsThisRound = new HashSet<int>();
        public readonly HashSet<int> Participants = new HashSet<int>();
        public Guid MatchId { get; } = Guid.NewGuid();
        public int RoundNumber { get; private set; }
        public const int OfferCount = 3;
        private static readonly Buff[] AllBuffs = (Buff[])Enum.GetValues(typeof(Buff));
        private readonly byte[] offers = new byte[Capacity];
        private readonly Random random = new Random();
        private bool hasOffered;

        // 5種類から一様に3種類を選ぶ。マスクを保持し、選択画面の再描画で再抽選しない。
        private static byte DrawOffer(Random rng)
        {
            var pool = (Buff[])AllBuffs.Clone();
            byte mask = 0;
            for (int i = 0; i < OfferCount; i++)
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
            int validMask = (1 << AllBuffs.Length) - 1;
            bool isValid = (mask & ~validMask) == 0 &&
                AllBuffs.Count(buff => (mask & (1 << (int)buff)) != 0) == OfferCount;
            if (!isValid) return false;
            offers[id] = mask;
            Pending.Add(id);
            return true;
        }
        public bool HasEnded { get; private set; }
        public bool Valid(int id) => id >= 0 && id < Capacity;
        // 同チーム判定は味方への弾の透過にも勝敗にも共通で使う。
        public static bool Allies(int a, int b, bool teams, int[] assignment) => teams && a >= 0 && b >= 0 && a < assignment.Length && b < assignment.Length && assignment[a] == assignment[b];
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
            if (hasOffered) return;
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
            Pending.Remove(id);
            offers[id] = 0;
            Records[id].Upgrade(buff);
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

        public static float AreaHalf(int players, int manualArea)
        {
            const float baseHalf = 3.06f * 0.7f;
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
            foreach (var p in Records) p.ResetRound();
        }
    }
}
