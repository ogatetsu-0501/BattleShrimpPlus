using System;
using System.Linq;
using BattleShrimpPlus;

// 外部テストライブラリを必要としないルール回帰テスト。
static void Check(bool ok,string name) { if (!ok) throw new Exception(name); Console.WriteLine("PASS: " + name); }
var teams=new[]{0,1,0,1,0,1,0,1};
var state=new MatchState();
for(int i=0;i<8;i++) state.Participants.Add(i);
Check(Enumerable.Range(2,7).Select(MatchState.Area).SequenceEqual(new float[]{1,2,2,4,4,8,8}),"map area by player count");
Check(MatchState.Allies(0,2,true,teams) && !MatchState.Allies(0,1,true,teams) && !MatchState.Allies(0,2,false,teams),"team membership");
state.RecordDeath(1,0,true,teams);state.RecordDeath(1,0,true,teams);
Check(state.Records[0].Kills==1 && state.Records[1].Deaths==1,"duplicate kill ignored");
state.RecordDeath(2,2,true,teams);state.RecordDeath(3,-1,true,teams);state.RecordDeath(4,0,true,teams);
Check(state.Records[0].Kills==1 && state.Records[2].Deaths==1 && state.Records[3].Deaths==1 && state.Records[4].Deaths==1,"self/environment/ally death does not award kill");
state.Offer(0,true,teams);Check(state.Pending.SetEquals(new[]{1,3,5,7}),"losing team receives one choice per player");
Check(state.Choose(1,Buff.Shield) && !state.Choose(1,Buff.Size),"one buff per round");
var r=state.Records[1];Check(r.Activate(0) && !r.Activate(9.9f) && r.Activate(10),"10 sec cooldown");
r.Upgrade(Buff.Shield);Check(Math.Abs(r.ShieldCooldown-8.5f)<0.001f,"cooldown upgrade");
for(int i=0;i<50;i++)r.Upgrade(Buff.Shield);Check(r.ShieldCooldown==2f,"cooldown minimum");
r.Upgrade(Buff.Range);r.Upgrade(Buff.Size);Check(Math.Abs(r.RangeMultiplier-1.15f)<.001f && Math.Abs(r.SizeMultiplier-1.10f)<.001f,"range and size upgrades");
state.NewRound();Check(state.Records[1].Shield>0 && state.Records[1].Deaths==1 && state.Pending.Count==0 && state.DeathsThisRound.Count==0,"round reset keeps match stats and upgrades");
state.RecordDeath(1,0,true,teams);Check(state.Records[0].Kills==2 && state.Leaders().SequenceEqual(new[]{0}),"match K/D leader");
state.Offer(-1,false,teams);Check(state.Pending.Count==8,"draw offers all players a buff");
