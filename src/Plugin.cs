using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Runtime.CompilerServices;
using BepInEx;
using BepInEx.Logging;
using HarmonyLib;
using UnityEngine;

namespace BattleShrimpPlus
{
    [BepInPlugin(Id, "Battle Shrimp Plus (experimental)", "0.3.0")]
    public sealed class Plugin : BaseUnityPlugin
    {
        public const string Id = "local.battleshrimp.plus";
        private const string ExpectedHash = "8b8f95f463e531ec0c17bf28d1da5a563bdd84ac13e59593f6ec7fc1d7cd2a8c";
        internal static bool Enabled, Teams, Eight, Buffs, Online, Replay;
        internal static int ManualArea;
        internal static int[] Assignment;
        internal static ManualLogSource Log;
        private Harmony harmony;
        private static readonly ConditionalWeakTable<object,MatchState> States = new ConditionalWeakTable<object,MatchState>();
        internal static MatchState State(object g) => States.GetValue(g,_ => new MatchState());
        internal static void Clear(object g) => States.Remove(g);

        // ゲームの版を固定し、異なるDLLには一切パッチを当てない。
        private void Awake()
        {
            Log = Logger;
            try
            {
                if (!Config.Bind("General","Enabled",true,"Enable experimental MOD").Value) return;
                string path = Path.Combine(Paths.GameRootPath,"ShrimpBattle_Data","Managed","Assembly-CSharp.dll");
                using (var sha = SHA256.Create())
                using (var file = File.OpenRead(path))
                {
                    string actual = BitConverter.ToString(sha.ComputeHash(file)).Replace("-","").ToLowerInvariant();
                    if (actual != ExpectedHash) throw new InvalidOperationException("Unsupported game DLL: " + actual);
                }
                Teams = Config.Bind("Rules","Teams",false,"Enable team battle").Value;
                Eight = Config.Bind("Experimental","EightPlayers",false,"Unverified 8-slot experiment; offline only").Value;
                Online = Config.Bind("Experimental","PrivateOnline",false,"Experimental room-code / invite play; all participants must enable the same configuration").Value;
                Buffs = Config.Bind("Rules","LoserBuffs",true,"Enable loser upgrades").Value;
                Replay = Config.Bind("Rules","KillReplay",true,"Play the original final-kill replay").Value;
                ManualArea = Config.Bind("Rules","AreaMultiplier",0,"0=auto, or 1/2/4/8").Value;
                Assignment = Config.Bind("Rules","TeamAssignment","0,1,0,1,0,1,0,1","Team ID per slot; 0..7").Value.Split(',').Select(int.Parse).ToArray();
                if (Assignment.Length != MatchState.Capacity || Assignment.Any(x => x < 0 || x >= MatchState.Capacity) || (Teams && Assignment.Take(Eight ? 8 : 4).Distinct().Count() < 2)) throw new InvalidOperationException("Invalid team assignment");
                if (!new[]{0,1,2,4,8}.Contains(ManualArea)) throw new InvalidOperationException("Invalid area multiplier");
                Game.Type = AccessTools.TypeByName("Platformer2D.QuadShrimpBattleGame") ?? throw new TypeLoadException("QuadShrimpBattleGame");
                harmony = new Harmony(Id);
                // 全パッチの適用が成功するまで機能を有効化しない。
                OnlineBridge.Install(this);
                Patch("EnterLobby",typeof(BattlePatches),prefix:"EnterLobby");
                Patch("ResetRound",typeof(BattlePatches),prefix:"ResetRound");
                Patch("PickStagePattern",typeof(BattlePatches),prefix:"ScaleMap");
                Patch("BeginBattle",typeof(BattlePatches),prefix:"BeginBattle");
                Patch("CheckRoundEnd",typeof(BattlePatches),prefix:"CheckRoundEnd");
                Patch("BeginRoundResult",typeof(BattlePatches),prefix:"TeamScore",postfix:"RoundResult");
                Patch("UpdateRoundResult",typeof(BattlePatches),prefix:"WaitForChoices");
                Patch("EmitStatKill",typeof(BattlePatches),prefix:"Death");
                Patch("ChipBulletMul",typeof(BattlePatches),postfix:"Size");
                Patch("ChipDragMul",typeof(BattlePatches),postfix:"Range");
                Patch("SpawnBullet",typeof(BattlePatches),prefix:"BulletSpeed");
                Patch("ChipRateMul",typeof(BattlePatches),postfix:"FireRate");
                if (Replay) ReplayPatches.Install(this);
                Patch("UpdateBullets",typeof(BulletPatches),transpiler:"Transpile");
                Patch("FireBeam",typeof(BulletPatches),transpiler:"FriendlyIndexComparison");
                Patch("UpdateIdleMelee",typeof(BulletPatches),transpiler:"FriendlyIndexComparison");
                Patch("UpdateSwing",typeof(BulletPatches),transpiler:"FriendlyIndexComparison");
                Patch("Explode",typeof(BulletPatches),transpiler:"Explosion");
                Patch("HitPlayer",typeof(BulletPatches),prefix:"FriendlyBullet");
                Patch("CpuInput",typeof(BulletPatches),transpiler:"CpuTarget");
                Patch("HammerHit",typeof(BulletPatches),prefix:"FriendlyMelee");
                Patch("RamHit",typeof(BulletPatches),prefix:"FriendlyMelee");
                Patch("Update",typeof(BattlePatches),prefix:"Tick");
                Patch("OnGUI",typeof(BattlePatches),postfix:"Draw");
                if (Eight) EightSlots.Install(this);
                Enabled = true;
                Log.LogInfo("BattleShrimpPlus ready (experimental). 8 slots: " + Eight + "; room sync: " + Online);
            }
            catch (Exception ex)
            {
                Enabled = false;
                harmony?.UnpatchSelf();
                Logger.LogError("MOD disabled: " + ex);
            }
        }
        internal void Patch(string method,Type type,string prefix=null,string postfix=null,string transpiler=null)
        {
            HarmonyMethod H(string name) => name == null ? null : new HarmonyMethod(AccessTools.Method(type,name) ?? throw new MissingMethodException(type.FullName,name));
            harmony.Patch(Game.Method(method),H(prefix),H(postfix),H(transpiler));
        }
        private void OnDestroy() { OnlineBridge.Detach(); Enabled = false; harmony?.UnpatchSelf(); }
    }
}
