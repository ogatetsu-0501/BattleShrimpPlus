using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;

namespace BattleShrimpPlus
{
    public enum WireAction : byte { Range=1, Size=2, UpgradeShield=3, Shield=4, BulletSpeed=5, FireRate=6, SkipBuff=7 }

    // ホストのラウンド識別子と操作。クライアントは自分の担当枠だけを操作できる。
    public readonly struct WireCommand
    {
        public readonly Guid Match;
        public readonly int Round, Slot;
        public readonly WireAction Action;
        public WireCommand(Guid match,int round,int slot,WireAction action)
        { Match=match; Round=round; Slot=slot; Action=action; }
    }

    public static class Wire
    {
        public const string Version = "bsp-08";
        public const int CommandSize = 23;
        public const int MaxPacketSize = 512;
        private const byte CommandTag=1, SnapshotTag=2;

        // 候補の種類を通信する。ボタンの位置やクライアント側の抽選には依存しない。
        public static WireAction ToAction(Buff buff)
        {
            switch (buff)
            {
                case Buff.Range: return WireAction.Range;
                case Buff.Size: return WireAction.Size;
                case Buff.Shield: return WireAction.UpgradeShield;
                case Buff.BulletSpeed: return WireAction.BulletSpeed;
                case Buff.FireRate: return WireAction.FireRate;
                default: throw new ArgumentOutOfRangeException(nameof(buff));
            }
        }

        public static bool TryBuff(WireAction action, out Buff buff)
        {
            switch (action)
            {
                case WireAction.Range: buff = Buff.Range; return true;
                case WireAction.Size: buff = Buff.Size; return true;
                case WireAction.UpgradeShield: buff = Buff.Shield; return true;
                case WireAction.BulletSpeed: buff = Buff.BulletSpeed; return true;
                case WireAction.FireRate: buff = Buff.FireRate; return true;
                default: buff = default; return false;
            }
        }

        public static byte[] Encode(WireCommand cmd)
        {
            using var stream=new MemoryStream();
            using var writer=new BinaryWriter(stream);
            writer.Write(CommandTag); writer.Write(cmd.Match.ToByteArray());
            writer.Write(cmd.Round); writer.Write((byte)cmd.Slot); writer.Write((byte)cmd.Action);
            return stream.ToArray();
        }

        public static bool TryCommand(byte[] bytes,out WireCommand cmd)
        {
            cmd=default;
            if (bytes==null || bytes.Length!=CommandSize || bytes[0]!=CommandTag) return false;
            using var reader=new BinaryReader(new MemoryStream(bytes));
            reader.ReadByte();
            var match=new Guid(reader.ReadBytes(16));
            int round=reader.ReadInt32(), slot=reader.ReadByte();
            var action=(WireAction)reader.ReadByte();
            if (round<0 || slot>=MatchState.Capacity || !Enum.IsDefined(typeof(WireAction),action)) return false;
            cmd=new WireCommand(match,round,slot,action);
            return true;
        }

        public static bool Authorized(WireCommand cmd,MatchState state,IEnumerable<int> owned)
            => cmd.Match==state.MatchId && cmd.Round==state.RoundNumber && state.Valid(cmd.Slot)
                && state.Participants.Contains(cmd.Slot) && owned.Contains(cmd.Slot);

        // タイマーはホストの絶対時刻ではなく残り秒数を配信する。
        public static byte[] Snapshot(MatchState state,float now)
        {
            using var stream=new MemoryStream();
            using var writer=new BinaryWriter(stream);
            writer.Write(SnapshotTag);writer.Write(state.MatchId.ToByteArray());writer.Write(state.RoundNumber);
            foreach(int id in Enumerable.Range(0,MatchState.Capacity))
            {
                var r=state.Records[id];
                writer.Write(state.Participants.Contains(id));writer.Write(state.Pending.Contains(id));
                writer.Write((sbyte)state.TeamOf(id));
                writer.Write(r.Kills);writer.Write(r.Deaths);writer.Write(r.Range);writer.Write(r.Size);writer.Write(r.Shield);
                writer.Write(r.BulletSpeed);writer.Write(r.FireRate);writer.Write(state.OfferMask(id));
                writer.Write(Math.Max(0,r.ShieldUntil-now));writer.Write(Math.Max(0,r.ReadyAt-now));
            }
            return stream.ToArray();
        }

        public static bool TrySnapshot(byte[] bytes,float now,out Guid match,out int round,out MatchState state,BuffTuning tuning=null,int enabledBuffMask=MatchState.AllBuffMask,int? expectedTeamCount=null)
        {
            match=default;round=0;state=null;
            const int snapshotSize=21+MatchState.Capacity*40;
            if(bytes==null || bytes.Length!=snapshotSize || bytes[0]!=SnapshotTag) return false;
            using var reader=new BinaryReader(new MemoryStream(bytes));
            reader.ReadByte();match=new Guid(reader.ReadBytes(16));round=reader.ReadInt32();
            if(round<0) return false;
            if((enabledBuffMask & ~MatchState.AllBuffMask)!=0)return false;
            var parsed=new MatchState(tuning,enabledBuffMask);
            parsed.RestoreIdentity(match,round);
            var teams=new int[MatchState.Capacity];
            for(int id=0;id<MatchState.Capacity;id++)
            {
                bool entered=reader.ReadBoolean(), pending=reader.ReadBoolean();
                teams[id]=reader.ReadSByte();
                if(entered)parsed.Participants.Add(id);
                if (pending && !entered) return false;
                var r=parsed.Records[id];
                r.Kills=reader.ReadInt32();r.Deaths=reader.ReadInt32();r.Range=reader.ReadInt32();r.Size=reader.ReadInt32();r.Shield=reader.ReadInt32();
                r.BulletSpeed=reader.ReadInt32();r.FireRate=reader.ReadInt32();
                byte offerMask=reader.ReadByte();
                if (pending ? !parsed.RestoreOffer(id,offerMask) : offerMask!=0) return false;
                float active=reader.ReadSingle(), cooldown=reader.ReadSingle();
                if(r.Kills<0 || r.Deaths<0 || r.Range<0 || r.Size<0 || r.Shield<0 || r.BulletSpeed<0 || r.FireRate<0 ||
                    float.IsNaN(active) || float.IsNaN(cooldown) || active<0 || active>parsed.Tuning.ShieldDuration+0.001f || cooldown<0 || cooldown>parsed.Tuning.ShieldBaseCooldown+0.001f) return false;
                r.ShieldUntil=now+active;r.ReadyAt=now+cooldown;
            }
            if (!parsed.AssignTeams(teams)) return false;
            if(expectedTeamCount.HasValue && round>0)
            {
                int actual=parsed.HasTeams?teams.Max()+1:0;
                if(actual!=expectedTeamCount.Value)return false;
            }
            state=parsed;return true;
        }
    }
}
