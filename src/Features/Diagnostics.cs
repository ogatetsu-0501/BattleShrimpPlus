using System;
using System.Linq;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using UnityEngine;

namespace BattleShrimpPlus
{
    // 実機で「設定値」だけでなく、実際にゲームに渡した値を追えるようにする。
    // 弾や連射など毎フレーム呼ばれる処理は、ラウンド・プレイヤー・武器・項目につき初回だけ記録する。
    internal static class Diagnostics
    {
        private sealed class Samples
        {
            internal int Round=-1;
            internal readonly HashSet<string> Keys=new HashSet<string>();
        }
        private static readonly ConditionalWeakTable<MatchState,Samples> History=new ConditionalWeakTable<MatchState,Samples>();
        private static bool Enabled => Plugin.Settings!=null && Plugin.Settings.DebugLog;
        private static void Log(string text) { if(Enabled)Plugin.Log.LogInfo("[BSP DEBUG] "+text); }
        internal static void Settings() => Log($"settings slots={Plugin.PlayerCapacity} teams={Plugin.Teams} team-count={Plugin.Settings.TeamCount} buff-mask={Plugin.Settings.EffectiveBuffMask} area={Plugin.ManualArea} buffs={Plugin.Buffs} replay={Plugin.Replay} tuning={Plugin.Tuning.CompatibilityKey}");
        internal static void AfterBuildPlayers(object __instance) => Roster(__instance,"build-players");
        internal static void Roster(object instance,string phase)
        {
            if(!Enabled)return;
            var players=Game.Players(instance).ToArray();
            Log($"{phase} configured={Plugin.PlayerCapacity} generated={players.Length} entered={players.Count(p=>Game.Get<bool>(p,"entered"))} pads={UnityEngine.InputSystem.Gamepad.all.Count}");
            foreach(var p in players)
                Log($"slot P{Game.Id(p)+1}: entered={Game.Get<bool>(p,"entered")} cpu={Game.Get<bool>(p,"cpu")} localIndex={Game.Get<int>(p,"localIndex")} padId={Game.Get<int>(p,"padId")} kbSet={Game.Get<int>(p,"kbSet")}");
        }
        internal static void Map(object instance,float before,float after,int count)
        {
            Log($"map players={count} baseHalf={before:0.000} appliedHalf={after:0.000} areaMultiplier={(after/before)*(after/before):0.00}");
        }
        internal static void Round(object instance,MatchState state)
        {
            Log($"round-start round={state.RoundNumber} areaHalf={Game.Get<float>(instance,"_areaHalf"):0.000}");
            foreach(int id in state.Participants.OrderBy(id=>id)) LogRecord(state,id);
        }
        private static void LogRecord(MatchState state,int id)
        {
            var r=state.Records[id];
            Log($"P{id+1} team={state.TeamOf(id)} K/D={r.Kills}/{r.Deaths} range={r.RangeMultiplier:0.00} size={r.SizeMultiplier:0.00} speed={r.BulletSpeedMultiplier:0.00} fireRate={r.FireRateMultiplier:0.00} shieldLevel={r.Shield} shieldCD={r.ShieldCooldown:0.00} duration={state.Tuning.ShieldDuration:0.00} radius={state.Tuning.ShieldRadius:0.00}");
        }
        internal static void Result(object instance,MatchState state,int winner)
        {
            Log($"round-result round={state.RoundNumber} winner={winner} champion={Game.Get<bool>(instance,"_champion")}");
        }
        internal static void Choice(MatchState state,int id,string action)
        {
            Log($"buff-choice P{id+1} {action} pending={state.Pending.Count}");
            LogRecord(state,id);
        }
        internal static void Continue(MatchState state)=>Log($"continue round={state.RoundNumber}");
        internal static void Shield(MatchState state,int id)=>Log($"shield-activated P{id+1} duration={state.Tuning.ShieldDuration:0.00} cd={state.Records[id].ShieldCooldown:0.00}");
        internal static void ShieldBlocked(MatchState state,int id,int owner)=>Log($"shield-block P{id+1} projectile-owner=P{owner+1}");
        private static bool First(MatchState state,string key)
        {
            var samples=History.GetValue(state,_=>new Samples());
            if(samples.Round!=state.RoundNumber){samples.Round=state.RoundNumber;samples.Keys.Clear();}
            return samples.Keys.Add(key);
        }
        internal static void Sample(object instance,object p,string metric,float before,float after)
        {
            if(!Enabled)return;
            var state=Plugin.State(instance);
            if(state.RoundNumber<=0)return;
            int id=Game.Id(p),weapon=Game.Get<int>(p,"weapon");
            if(First(state,$"{id}/{weapon}/{metric}"))
                Log($"effect round={state.RoundNumber} P{id+1} weapon={weapon} {metric}: {before:0.000} -> {after:0.000}");
        }
        internal static void CameraOnce(object instance,MatchState state)
        {
            if(!Enabled || state.RoundNumber<=0 || !Game.Call<bool>(instance,"get_NavInBattle"))return;
            var camera=Camera.main;
            if(camera!=null && First(state,"camera"))
                Log($"camera round={state.RoundNumber} orthographicSize={camera.orthographicSize:0.000} aspect={camera.aspect:0.000} areaHalf={Game.Get<float>(instance,"_areaHalf"):0.000}");
        }
    }
}
