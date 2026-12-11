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
Check(state.Choose(1,state.Options(1)[0]) && !state.Choose(1,Buff.Size),"one buff per round");
var r=new PlayerRecord();
r.Upgrade(Buff.Shield);
Check(r.Activate(0) && !r.Activate(9.9f) && r.Activate(10),"10 sec cooldown");
r.Upgrade(Buff.Shield);Check(Math.Abs(r.ShieldCooldown-8.5f)<0.001f,"cooldown upgrade");
for(int i=0;i<50;i++)r.Upgrade(Buff.Shield);Check(r.ShieldCooldown==2f,"cooldown minimum");
r.Upgrade(Buff.Range);r.Upgrade(Buff.Size);Check(Math.Abs(r.RangeMultiplier-1.15f)<.001f && Math.Abs(r.SizeMultiplier-1.10f)<.001f,"range and size upgrades");
state.NewRound();Check(state.Records[1].Deaths==1 && Enum.GetValues<Buff>().Sum(state.Records[1].Level)==1 && state.Pending.Count==0 && state.DeathsThisRound.Count==0,"round reset keeps match stats and upgrades");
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
Check(eight.ResolveWinner(new[]{10,-1,7,7},false,teams)==7,"ignore invalid and duplicate survivor IDs");
Check(eight.TryEndRound() && !eight.TryEndRound(),"round result is idempotent");
eight.Offer(0,true,teams);
Check(eight.Choose(7,eight.Options(7)[0]),"eighth player receives buff");
eight.Offer(0,true,teams);
Check(!eight.Choose(7,Buff.Size),"repeated result cannot issue a second buff");
eight.NewRound();
Check(eight.TryEndRound(),"next round accepts a new result");
eight.Offer(0,true,teams);
Check(eight.Choose(7,eight.Options(7)[0]),"next round can offer another buff");
float baseHalf = MatchState.AreaHalf(3.06f,2,0);
float largeHalf = MatchState.AreaHalf(3.06f,8,0);
Check(Math.Abs(largeHalf*largeHalf/(baseHalf*baseHalf)-8)<0.0001f,"eight player map uses area not linear multiplier");
Check(Math.Abs(MatchState.AreaHalf(3.06f,8,1)-baseHalf)<0.0001f,"manual map area overrides automatic size");
var tied = new MatchState();
tied.Participants.UnionWith(new[]{2,6});
Check(tied.Leaders().SequenceEqual(new[]{2,6}),"all tied K/D leaders are displayed");

// 通信の識別子、所有枠、破損パケット、タイマー同期の回帰検証。
var host = new MatchState();
host.Participants.UnionWith(new[]{0,7});
host.NewRound();
host.Offer(0,false,teams);
var command = new WireCommand(host.MatchId,host.RoundNumber,7,WireAction.UpgradeShield);
Check(Wire.TryCommand(Wire.Encode(command),out var decoded) && Wire.Authorized(decoded,host,new[]{7}),"valid network command round trip");
Check(!Wire.Authorized(decoded,host,new[]{0}),"reject command for another player's slot");
Check(!Wire.Authorized(new WireCommand(Guid.NewGuid(),host.RoundNumber,7,WireAction.Shield),host,new[]{7}),"reject wrong match identity");
Check(!Wire.TryCommand(new byte[1],out _),"reject truncated network command");
// 通信のタイマー検証用にシールドを含む有効な3択を復元する。
Check(host.RestoreOffer(7,0b00111) && host.Choose(7,Buff.Shield),"host shield offer selected");
host.Records[7].Activate(100);
var packet=Wire.Snapshot(host,100.25f);
Check(Wire.TrySnapshot(packet,10,out var match,out var round,out var client) && match==host.MatchId && round==host.RoundNumber,"snapshot round trip");
Check(client.Records[7].Shield==1 && Math.Abs(client.Records[7].ShieldUntil-10.75f)<0.001f && Math.Abs(client.Records[7].ReadyAt-19.75f)<0.001f,"shield timers synchronize relative to local clock");
Check(!Wire.TrySnapshot(packet.Take(packet.Length-1).ToArray(),10,out _,out _,out _),"reject truncated snapshot");
host.NewRound();
Check(!Wire.Authorized(decoded,host,new[]{7}),"reject previous round command");


// 5種類のうち重複なしで3種類。ラウンドの再通知・候補外操作を検証する。
var draft=new MatchState();
draft.Participants.UnionWith(new[]{0,1,2,3,4,5,6,7});
var combinations=new System.Collections.Generic.HashSet<byte>();
var counts=new int[5];
var rng=new Random(31415);
for (int i=0;i<2000;i++)
{
    draft.NewRound();
    draft.Offer(0,false,teams,rng);
    var options=draft.Options(7);
    if (options.Length!=3 || options.Distinct().Count()!=3 || draft.Options(0).Length!=0)
        throw new Exception("invalid randomized offers");
    combinations.Add(draft.OfferMask(7));
    foreach(var option in options)counts[(int)option]++;
}
Check(combinations.Count==10 && counts.All(n=>n>0),"all ten three-of-five combinations are reachable");
var before=draft.OfferMask(7);
draft.Offer(0,false,teams,rng);
Check(before==draft.OfferMask(7),"repeated result preserves displayed options");
var missing=Enum.GetValues<Buff>().First(b=>!draft.Options(7).Contains(b));
Check(!draft.Choose(7,missing) && draft.OfferMask(7)==before,"unoffered buff rejected without consuming choice");
var selected=draft.Options(7)[1];
Check(draft.Choose(7,selected) && draft.Records[7].Level(selected)==1 && !draft.Choose(7,selected),"exactly one offered buff applied");
Check(draft.OfferMask(7)==0 && draft.Options(7).Length==0,"chosen offers cleared");
Check(!draft.RestoreOffer(7,0b10000011) && !draft.RestoreOffer(7,0b00011) && !draft.RestoreOffer(7,0b01111),"invalid masks rejected");
draft.NewRound();
Check(draft.OfferMask(1)==0 && draft.Pending.Count==0,"round reset clears offer masks");

var speedRecord=new PlayerRecord();
speedRecord.Upgrade(Buff.BulletSpeed);
speedRecord.Upgrade(Buff.FireRate);
speedRecord.Upgrade(Buff.FireRate);
Check(Math.Abs(speedRecord.BulletSpeedMultiplier-1.1f)<0.0001f &&
      Math.Abs(speedRecord.FireRateMultiplier-1.2f)<0.0001f,"bullet speed and fire rate stack additively");
Check(Enum.GetValues<Buff>().All(b=>Wire.TryBuff(Wire.ToAction(b),out var restored) && restored==b) &&
      !Wire.TryBuff(WireAction.Shield,out _),"five buff command mappings distinct from shield activation");

var sync=new MatchState();
sync.Participants.UnionWith(new[]{0,7});
sync.NewRound();
sync.Offer(0,false,teams,new Random(4));
sync.Records[7].Upgrade(Buff.BulletSpeed);
sync.Records[7].Upgrade(Buff.FireRate);
var syncPacket=Wire.Snapshot(sync,20);
Check(Wire.TrySnapshot(syncPacket,30,out _,out _,out var replica) &&
      replica.Options(7).SequenceEqual(sync.Options(7)) &&
      replica.Records[7].BulletSpeed==1 && replica.Records[7].FireRate==1,"host options and new levels round trip");
// 7番スロットの候補マスクの位置：ヘッダ21 + スロット39*7 + bool2 + int7*4。
int maskOffset=21+40*7+3+28;
syncPacket[maskOffset]=0b11111;
Check(!Wire.TrySnapshot(syncPacket,30,out _,out _,out _),"snapshot rejects invalid offer mask");


// 辞退は強化レベルを変更せず、候補を消費して待機を解除する。
var skipState=new MatchState();
skipState.Participants.UnionWith(new[]{0,7});
skipState.NewRound();
skipState.Offer(0,false,teams,new Random(8));
Check(!skipState.Skip(0) && !skipState.Skip(-1),"skip rejects winner and invalid player");
Check(skipState.Skip(7) && skipState.Pending.Count==0 && skipState.Options(7).Length==0,"skip consumes offer and releases round wait");
Check(Enum.GetValues<Buff>().Sum(skipState.Records[7].Level)==0,"skip grants no upgrade");
Check(!skipState.Skip(7) && !skipState.Choose(7,Buff.Range),"cannot skip or choose twice");
skipState.Offer(0,false,teams);
Check(!skipState.Pending.Contains(7),"duplicate result cannot restore skipped offer");
skipState.NewRound();skipState.Offer(0,false,teams);
Check(skipState.Pending.Contains(7),"next round offers after a skip");
var skipCommand=new WireCommand(skipState.MatchId,skipState.RoundNumber,7,WireAction.SkipBuff);
Check(Wire.TryCommand(Wire.Encode(skipCommand),out var skipDecoded) && Wire.Authorized(skipDecoded,skipState,new[]{7}) &&
    !Wire.Authorized(skipDecoded,skipState,new[]{0}) && !Wire.TryBuff(skipDecoded.Action,out _),"skip wire action is slot-authorized and distinct");

// 設定変更後の倍率、シールド時間、同期値の上限を実際のルールで検証する。
var tuning=new BuffTuning(range:25,size:20,bulletSpeed:30,fireRate:40,duration:25,cooldown:150,reduction:20,minimum:30,radius:60);
var custom=new MatchState(tuning);
var tuned=custom.Records[7];
foreach(var buff in Enum.GetValues<Buff>())tuned.Upgrade(buff);
Check(Math.Abs(tuned.RangeMultiplier-1.25f)<.0001f && Math.Abs(tuned.SizeMultiplier-1.2f)<.0001f &&
    Math.Abs(tuned.BulletSpeedMultiplier-1.3f)<.0001f && Math.Abs(tuned.FireRateMultiplier-1.4f)<.0001f,"custom buff percentages applied");
Check(tuned.Activate(100) && Math.Abs(tuned.ShieldUntil-102.5f)<.0001f &&
    Math.Abs(tuned.ReadyAt-115)<.0001f,"custom shield duration and cooldown applied");
tuned.Upgrade(Buff.Shield);
Check(Math.Abs(tuned.ShieldCooldown-12f)<.0001f,"custom cooldown reduction applied");
for(int i=0;i<50;i++)tuned.Upgrade(Buff.Shield);
Check(tuned.ShieldCooldown==3f && Math.Abs(custom.Tuning.ShieldRadius-.6f)<.0001f,"custom minimum cooldown and radius applied");
custom.Participants.Add(7);
var customPacket=Wire.Snapshot(custom,100);
Check(Wire.TrySnapshot(customPacket,50,out _,out _,out var customReplica,tuning) &&
    Math.Abs(customReplica.Records[7].ReadyAt-65)<.0001f,"custom shield snapshot accepted with same settings");
Check(!Wire.TrySnapshot(customPacket,50,out _,out _,out _),"default timer bounds reject incompatible snapshot");
Check(tuning.CompatibilityKey!=BuffTuning.Default.CompatibilityKey && new BuffTuning(range:25,size:20,bulletSpeed:30,fireRate:40,duration:25,cooldown:150,reduction:20,minimum:30,radius:60).CompatibilityKey==tuning.CompatibilityKey,"configuration compatibility key is deterministic");
bool rejected=false;
try { _=new BuffTuning(cooldown:10,minimum:20); } catch(ArgumentOutOfRangeException) { rejected=true; }
Check(rejected,"invalid minimum cooldown rejected");
var overlapping=new PlayerRecord(new BuffTuning(duration:30,cooldown:10,minimum:10));
overlapping.Upgrade(Buff.Shield);
Check(overlapping.Activate(1) && !overlapping.Activate(2) && overlapping.Activate(4),"shield cannot reactivate while still active");


// 4/6/8/10枠で、均等なチーム編成・奇数CPU補充・同期・勝敗を検証。
var teamRng=new Random(505);
foreach(int capacity in new[]{4,6,8,10})
{
    var players=Enumerable.Range(0,capacity).ToArray();
    var odd=players.Take(capacity-1).ToArray();
    Check(TeamDraft.IsCapacity(capacity) && TeamDraft.PickCpuSlots(odd,players,capacity,2).SequenceEqual(new[]{capacity-1}) &&
        TeamDraft.PickCpuSlots(players,players,capacity,2).Length==0,"balanced CPU slot for "+capacity);
    var composition=new System.Collections.Generic.HashSet<string>();
    for(int i=0;i<100;i++)
    {
        var a=TeamDraft.Create(players,teamRng);
        if(!TeamDraft.IsValid(a,players) || a.Count(t=>t==0)!=capacity/2 || a.Count(t=>t==1)!=capacity/2)
            throw new Exception("unbalanced teams");
        composition.Add(string.Join(",",a));
    }
    Check(composition.Count>1,"random balanced teams for "+capacity);
    var matchState=new MatchState();
    matchState.Participants.UnionWith(players);
    var assignment=TeamDraft.Create(players,teamRng);
    Check(matchState.AssignTeams(assignment) && !matchState.AssignTeams(TeamDraft.Create(players,teamRng)),"assignment locked for "+capacity);
    var initial=matchState.TeamAssignment.ToArray();
    var allies=players.Where(id=>initial[id]==0).ToArray();
    var opponents=players.Where(id=>initial[id]==1).ToArray();
    Check(MatchState.Allies(allies[0],allies[1],true,initial) &&
        !MatchState.Allies(allies[0],opponents[0],true,initial) &&
        !matchState.ResolveWinner(players,true,initial).HasValue &&
        matchState.ResolveWinner(allies,true,initial)==allies[0],"team targets and elimination for "+capacity);
    matchState.NewRound();
    Check(initial.SequenceEqual(matchState.TeamAssignment),"team assignment persists between rounds for "+capacity);
    var teamPacket=Wire.Snapshot(matchState,0);
    Check(teamPacket.Length<=Wire.MaxPacketSize && Wire.TrySnapshot(teamPacket,0,out _,out _,out var remote) &&
        remote.TeamAssignment.SequenceEqual(initial),"host assignment sync for "+capacity);
}
Check(TeamDraft.PickCpuSlots(new[]{0,1,2},Array.Empty<int>(),4,2).Length==0 &&
    TeamDraft.PickCpuSlots(new[]{0,2,4},new[]{1,3,5},6,2).SequenceEqual(new[]{1}),"CPU does not use reserved or occupied slots");
Check(!MatchState.Allies(0,1,true,Enumerable.Repeat(-1,10).ToArray()),"unassigned players are not allies");
Check(!TeamDraft.IsValid(new[]{0,0,0,1,-1,-1,-1,-1,-1,-1},new[]{0,1,2,3}),"unbalanced host assignment rejected");
var top=new MatchState();
top.Participants.UnionWith(Enumerable.Range(0,10));
top.AssignTeams(TeamDraft.Create(top.Participants,teamRng));
top.NewRound();
var topCommand=new WireCommand(top.MatchId,top.RoundNumber,9,WireAction.SkipBuff);
Check(Wire.TryCommand(Wire.Encode(topCommand),out var decodedTop) &&
    Wire.Authorized(decodedTop,top,new[]{9}) && !Wire.Authorized(decodedTop,top,new[]{8}),"tenth player network command ownership");

 
// 結果画面の進行は全選択が済んだあと、明示的な1回の操作だけ許可。
var resultState=new MatchState();
resultState.Participants.UnionWith(new[]{0,1});
resultState.NewRound();
Check(!resultState.RequestContinue(),"cannot proceed before result");
resultState.TryEndRound();
resultState.Offer(0,false,teams,new Random(23));
Check(!resultState.RequestContinue(),"cannot proceed while loser choice pending");
resultState.Skip(1);
Check(resultState.RequestContinue() && resultState.ContinueRequested && !resultState.RequestContinue(),"explicit proceed once after skip");
resultState.NewRound();
Check(!resultState.ContinueRequested && !resultState.RequestContinue(),"next round clears proceed");
foreach(int n in new[]{4,6,8,10})
{
    float original=3.06f;
    float scaled=MatchState.AreaHalf(original,n,0);
    Check(Math.Abs(scaled*scaled/(original*original)-MatchState.Area(n))<.0001f &&
        Math.Abs(MatchState.AreaHalf(original,n,1)-original)<.0001f,"map scales actual vanilla area for "+n);
}
var identityPacket=Wire.Snapshot(resultState,0);
Check(Wire.TrySnapshot(identityPacket,0,out _,out _,out var identityReplica) &&
    identityReplica.MatchId==resultState.MatchId && identityReplica.RoundNumber==resultState.RoundNumber,"remote result identity is stable");


// 起動時の未開始状態と、正規の対戦開始を区別する。
var startup=new MatchState();
Check(!startup.HasStarted && !startup.StartMatch(),"startup cannot start with no players");
startup.Participants.Add(0);
Check(!startup.StartMatch(),"single player does not activate match");
startup.Participants.Add(1);
Check(startup.StartMatch() && startup.HasStarted && !startup.StartMatch(),"normal match starts once");
startup.NewRound();
Check(startup.HasStarted,"match stays active across rounds");
Check(!new MatchState().HasStarted,"new lobby starts without active match");


// 各チームの5色が固有であること、拡張枠に黒や透明に相当する値がないことを検証する。
for(int family=0;family<TeamPalette.FamilyCount;family++)
{
    var palette=Enumerable.Range(0,TeamPalette.MembersPerTeam).Select(i=>TeamPalette.Member(family,i)).ToArray();
    Check(palette.Distinct().Count()==5 && palette.All(rgb=>rgb>0 && rgb<=0xffffff),"five distinct member colors for family "+family);
}
var personal=Enumerable.Range(4,6).Select(TeamPalette.Individual).ToArray();
Check(personal.Distinct().Count()==6 && personal.All(rgb=>rgb>0 && rgb<=0xffffff),"six initialized extra-slot colors");
var alternating=new[]{0,1,0,1,0,1,0,1,0,1};
for(int team=0;team<2;team++)
{
    var members=Enumerable.Range(0,10).Where(id=>alternating[id]==team).ToArray();
    Check(members.Select(id=>TeamPalette.MemberIndex(alternating,id)).SequenceEqual(Enumerable.Range(0,5)),"unique ordered shades for team "+team);
}
// 任意のスロット組合せでもIDの剰余による色重複を発生させない。
var spaced=new[]{0,0,1,1,1,0,1,0,1,0};
Check(Enumerable.Range(0,10).Where(id=>spaced[id]==0).Select(id=>TeamPalette.MemberIndex(spaced,id)).Distinct().Count()==5,"noncontiguous team slots use different colors");


// メニューの端・ページ切り替え・項目が減った場合の選択位置を確認する。
var menuCursor=new MenuCursor();
menuCursor.Move(-1,10);
Check(menuCursor.Index==0,"menu cursor clamps at first item");
for(int i=0;i<8;i++)menuCursor.Move(1,12);
Check(menuCursor.Index==8 && menuCursor.Page(7)==1,"menu cursor follows next page");
menuCursor.Move(10,12);
Check(menuCursor.Index==11,"menu cursor clamps at last item");
menuCursor.Select(menuCursor.Index,3);
Check(menuCursor.Index==2,"menu cursor adjusts to removed rows");
menuCursor.Reset();
Check(menuCursor.Index==0 && menuCursor.Page(7)==0,"menu cursor resets for next tab");


// 2〜4チームの全人数を確認。空き枠がない場合も人数差は最大1人。
for(int teamCount=2;teamCount<=4;teamCount++)
{
    for(int playerCount=teamCount;playerCount<=10;playerCount++)
    {
        var multi=new MatchState();
        multi.Participants.UnionWith(Enumerable.Range(0,playerCount));
        var arrangement=TeamDraft.Create(multi.Participants,new Random(100+playerCount),teamCount);
        Check(multi.AssignTeams(arrangement) && arrangement.Where(x=>x>=0).Distinct().Count()==teamCount,
            $"valid {teamCount} teams for {playerCount} players");
        var survivors=multi.Participants.Where(id=>arrangement[id]==teamCount-1).ToArray();
        Check(multi.ResolveWinner(survivors,true,arrangement).HasValue &&
            !multi.ResolveWinner(multi.Participants,true,arrangement).HasValue,$"multi-team elimination {teamCount}/{playerCount}");
        multi.NewRound();
        multi.Offer(survivors[0],true,arrangement);
        Check(multi.Pending.SetEquals(multi.Participants.Except(survivors)),$"all losing teams receive offers {teamCount}/{playerCount}");
        var multiPacket=Wire.Snapshot(multi,0);
        Check(Wire.TrySnapshot(multiPacket,0,out _,out _,out var multiRemote,expectedTeamCount:teamCount) &&
            multiRemote.TeamAssignment.SequenceEqual(arrangement) &&
            !Wire.TrySnapshot(multiPacket,0,out _,out _,out _,expectedTeamCount:0),$"multi-team snapshot {teamCount}/{playerCount}");
    }
}
Check(TeamDraft.PickCpuSlots(new[]{0,1,2,3},Enumerable.Range(0,10),10,3).SequenceEqual(new[]{4,5}),"three teams add two CPUs for balance");
Check(TeamDraft.PickCpuSlots(new[]{0,1,2,3,4,5,6},Enumerable.Range(0,10),10,4).SequenceEqual(new[]{7}),"four teams fill to eight");
Check(TeamDraft.PickCpuSlots(Enumerable.Range(0,9),Enumerable.Range(0,10),10,4).Length==0,"avoid unnecessary CPUs when exact balance impossible");
Check(TeamDraft.PickCpuSlots(new[]{0,1},new[]{3,5},6,4).SequenceEqual(new[]{3,5}),"minimum four team members");
Check(TeamPalette.ColorOrder(2,0).SequenceEqual(new[]{2,0,1,3}),"additional teams use unused color families");

// 全32通りの強化有効マスクを検証。一括OFFでもラウンド進行を止めない。
for(int mask=0;mask<=MatchState.AllBuffMask;mask++)
{
    var filtered=new MatchState(enabledBuffMask:mask);
    filtered.Participants.UnionWith(new[]{0,1});
    filtered.NewRound();filtered.TryEndRound();filtered.Offer(0,false,filtered.TeamAssignment,new Random(17));
    var choices=filtered.Options(1);
    int expected=Math.Min(MatchState.OfferCount,Enumerable.Range(0,5).Count(i=>(mask & (1<<i))!=0));
    Check(choices.Length==expected && choices.All(buff=>MatchState.IsBuffEnabled(mask,buff)) &&
        filtered.Pending.Contains(1)==(expected>0),$"enabled buff mask {mask}");
    var filteredPacket=Wire.Snapshot(filtered,0);
    Check(Wire.TrySnapshot(filteredPacket,0,out _,out _,out var filteredRemote,enabledBuffMask:mask) &&
        filteredRemote.Options(1).SequenceEqual(choices),$"filtered offer snapshot {mask}");
    if(expected>0)filtered.Skip(1);
    Check(filtered.RequestContinue(),$"result proceeds after disabled or skipped buffs {mask}");
}
var onlyRange=new MatchState(enabledBuffMask:1);
onlyRange.Participants.Add(0);
Check(!onlyRange.RestoreOffer(0,4) && onlyRange.RestoreOffer(0,1) && !onlyRange.Choose(0,Buff.Shield),
    "disabled shield cannot be restored or selected");


// 上部HUDの高さ・最大列数・中央寄せ・点の横幅を全参加人数と複数画面幅で検証する。
for(int count=2;count<=10;count++)
{
    foreach(float screenWidth in new[]{320f,640f,1280f,1920f,3440f})
    {
        float height=ScoreLayout.OriginalHeight;
        var cells=ScoreLayout.Cells(count,screenWidth,height);
        int rows=count<=5?1:2;
        Check(cells.Length==count && cells.All(c=>c.X>=-.001f && c.Y>=0 &&
            c.X+c.Width<=screenWidth+.001f && c.Y+c.Height<=height+.001f) &&
            cells.Select(c=>c.Y).Distinct().Count()==rows &&
            cells.GroupBy(c=>c.Y).All(row=>row.Count()<=5 &&
                Math.Abs(row.Min(c=>c.X)+row.Max(c=>c.X+c.Width)-screenWidth)<.001f),
            $"score HUD bounds {count}/{screenWidth}");
        foreach(int target in new[]{1,3,5,10,20})
        {
            var cell=cells[0];
            float width=cell.Width*.88f;
            float diameter=ScoreLayout.DotDiameter(width,cell.Height*.5f,target);
            Check(diameter>=0 && diameter<=cell.Height*.5f &&
                diameter*(target+(target-1)*.25f)<=width+.001f,
                $"score dot bounds {count}/{screenWidth}/{target}");
        }
    }
}
Check(ScoreLayout.Cells(10,1000,92).Length==10 &&
    ScoreLayout.Cells(10,1000,92)[5].Y==46,"ten slots are five columns by two rows");
Check(ScoreLayout.TeamWins(new[]{0,2,4},new[]{3,1,3,0,3})==3,"team wins are not multiplied by membership");
Check(ScoreLayout.TeamWins(new[]{1,3},new[]{0,4,0,3})==4,"team score uses shared maximum");
Check(ScoreLayout.TeamWins(Array.Empty<int>(),new[]{1,2})==0,"empty team score fallback");


// 解析した2種類のDLLのみを許可し、未知・欠損・短縮ハッシュでは動作させない。
Check(GameCompatibility.IsSupported(GameCompatibility.PreviousHash),"previous game DLL remains supported");
Check(GameCompatibility.IsSupported(GameCompatibility.CurrentHash),"new game DLL is supported");
Check(GameCompatibility.IsSupported(GameCompatibility.CurrentHash.ToUpperInvariant()),"game DLL hash comparison ignores case");
Check(!GameCompatibility.IsSupported(new string('0',64)) &&
    !GameCompatibility.IsSupported(null) && !GameCompatibility.IsSupported(GameCompatibility.CurrentHash.Substring(0,8)),
    "unknown and incomplete game DLL hashes rejected");


// 新規設定と初期設定ボタンが使用する同じ設定クラスを検証する。
var defaults084=new ModSettings();
defaults084.Validate();
Check(defaults084.PlayerCapacity==8 && defaults084.Teams && defaults084.TeamCount==2 &&
    defaults084.Online && !defaults084.Buffs && defaults084.EffectiveBuffMask==0 &&
    defaults084.Replay && defaults084.ManualArea==0,"default match settings match user log");
Check(defaults084.Tuning.CompatibilityKey=="100-100-100-100-10-100-15-20-35","default tuning matches user log");
Check(defaults084.ShowKd && defaults084.DebugLog && defaults084.TeamOneColor==0 &&
    defaults084.TeamTwoColor==1 && defaults084.BuffMask==MatchState.AllBuffMask,"unreported settings preserve previous defaults");
var changedDefaults=defaults084.Copy();
changedDefaults.Buffs=true;
Check(changedDefaults.EffectiveBuffMask==MatchState.AllBuffMask && defaults084.EffectiveBuffMask==0,
    "enabling buffs retains all upgrade choices without modifying defaults");
