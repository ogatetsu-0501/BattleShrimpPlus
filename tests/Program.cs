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

// 8枠とチームの勝敗、再通知、倍率を回帰検証する。
var eight = new MatchState();
for (int i=0;i<8;i++) eight.Participants.Add(i);
Check(!eight.ResolveWinner(new[]{0,1,6,7},true,teams).HasValue,"8-player team battle continues with multiple teams");
Check(eight.ResolveWinner(new[]{6,4,2},true,teams)==2,"team wins when all opponents eliminated");
Check(eight.ResolveWinner(Array.Empty<int>(),true,teams)==-1,"all eliminated is draw");
Check(!eight.ResolveWinner(new[]{2,4},false,teams).HasValue,"free for all does not use team membership");
Check(eight.ResolveWinner(new[]{7},false,teams)==7,"last surviving individual wins");
Check(eight.ResolveWinner(new[]{9,-1,7,7},false,teams)==7,"ignore invalid and duplicate survivor IDs");
Check(eight.TryEndRound() && !eight.TryEndRound(),"round result is idempotent");
eight.Offer(0,true,teams);
Check(eight.Choose(7,Buff.Range),"eighth player receives buff");
eight.Offer(0,true,teams);
Check(!eight.Choose(7,Buff.Size),"repeated result cannot issue a second buff");
eight.NewRound();
Check(eight.TryEndRound(),"next round accepts a new result");
eight.Offer(0,true,teams);
Check(eight.Choose(7,Buff.Size),"next round can offer another buff");
float baseHalf = MatchState.AreaHalf(2,0);
float largeHalf = MatchState.AreaHalf(8,0);
Check(Math.Abs(largeHalf*largeHalf/(baseHalf*baseHalf)-8)<0.0001f,"eight player map uses area not linear multiplier");
Check(Math.Abs(MatchState.AreaHalf(8,1)-baseHalf)<0.0001f,"manual map area overrides automatic size");
var tied = new MatchState();
tied.Participants.UnionWith(new[]{2,6});
Check(tied.Leaders().SequenceEqual(new[]{2,6}),"all tied K/D leaders are displayed");
