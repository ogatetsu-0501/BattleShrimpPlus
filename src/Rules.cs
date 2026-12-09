using System;
using System.Collections.Generic;
using System.Linq;

namespace BattleShrimpPlus
{
    // Unityに依存しない対戦ルール。テストからも同じ実装を呼び出す。
    public enum Buff { Range, Size, Shield }

    public sealed class PlayerRecord
    {
        public int Kills, Deaths, Range, Size, Shield;
        public float ShieldUntil, ReadyAt;
        public double Kd => (double)Kills / Math.Max(Deaths, 1);
        public float RangeMultiplier => 1f + Range * 0.15f;
        public float SizeMultiplier => 1f + Size * 0.10f;
        public float ShieldCooldown => Math.Max(2f, 10f * (float)Math.Pow(0.85, Math.Max(0, Shield - 1)));
        public void Upgrade(Buff buff)
        {
            switch (buff) { case Buff.Range: Range++; break; case Buff.Size: Size++; break; case Buff.Shield: Shield++; break; }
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
        private bool hasOffered;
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
        public void Offer(int winner, bool teams, int[] assignment)
        {
            if (hasOffered) return;
            hasOffered = true;
            Pending.Clear();
            foreach (int id in Participants)
                if (winner < 0 || (id != winner && !Allies(id, winner, teams, assignment))) Pending.Add(id);
        }
        public bool Choose(int id, Buff buff)
        {
            if (!Valid(id) || !Enum.IsDefined(typeof(Buff), buff) || !Pending.Remove(id)) return false;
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
            DeathsThisRound.Clear();
            RoundNumber++;
            hasOffered = false;
            HasEnded = false;
            foreach (var p in Records) p.ResetRound();
        }
    }
}
