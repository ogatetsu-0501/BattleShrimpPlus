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
    [BepInPlugin(Id, "Battle Shrimp Plus (experimental)", "0.8.2")]
    public sealed class Plugin : BaseUnityPlugin
    {
        public const string Id = "local.battleshrimp.plus";
        private const string ExpectedHash = "8b8f95f463e531ec0c17bf28d1da5a563bdd84ac13e59593f6ec7fc1d7cd2a8c";
        internal static bool Enabled;
        internal static ModSettings Settings { get; private set; }
        internal static SettingsStore Store { get; private set; }
        internal static bool Teams => Settings.Teams;
        internal static int PlayerCapacity => Settings.PlayerCapacity;
        internal static bool Buffs => Settings.EffectiveBuffMask != 0;
        internal static bool Online => Settings.Online;
        internal static bool Replay => Settings.Replay;
        internal static bool ShowKd => Settings.ShowKd;
        internal static int ManualArea => Settings.ManualArea;
        internal static BuffTuning Tuning => Settings.Tuning;

        // 接続方式・人数は起動時にパッチが確定する。対戦中やオンライン接続中は適用しない。
        internal static void ApplyOfflineSettings(object instance, ModSettings settings)
        {
            Settings = settings.Copy();
            Clear(instance);
        }
        internal static ManualLogSource Log;
        private Harmony harmony;
        private static readonly ConditionalWeakTable<object,MatchState> States = new ConditionalWeakTable<object,MatchState>();
        internal static MatchState State(object g) => States.GetValue(g,_ => new MatchState(Tuning,Settings.EffectiveBuffMask));
        internal static bool HasStarted(object g) => States.TryGetValue(g,out var state) && state.HasStarted;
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
                Store = new SettingsStore(Config);
                Settings = Store.Load();
                Game.Type = AccessTools.TypeByName("Platformer2D.QuadShrimpBattleGame") ?? throw new TypeLoadException("QuadShrimpBattleGame");
                harmony = new Harmony(Id);
                // 全パッチの適用が成功するまで機能を有効化しない。
                OnlineBridge.Install(this);
                Patch("get_DevStart",typeof(StartupGuard),postfix:"DisableAutoStart");
                Patch("EnterLobby",typeof(BattlePatches),postfix:"EnterLobby");
                Patch("QuickFillCpus",typeof(BattlePatches),prefix:"AllowQuickFill");
                Patch("ResetRound",typeof(BattlePatches),prefix:"ResetRound",postfix:"AfterResetRound");
                Patch("PickStagePattern",typeof(BattlePatches),prefix:"ScaleMap");
                Patch("BeginBattle",typeof(BattlePatches),prefix:"BeginBattle");
                Patch("CheckRoundEnd",typeof(BattlePatches),prefix:"CheckRoundEnd");
                Patch("BeginRoundResult",typeof(BattlePatches),prefix:"TeamScore",postfix:"RoundResult");
                Patch("UpdateRoundResult",typeof(BattlePatches),prefix:"WaitForChoices");
                Patch("ProceedPressed",typeof(BattlePatches),prefix:"ProceedResult");
                Patch("ApplyPlayerColors",typeof(TeamColors),postfix:"AfterVanillaColors");
                Patch("BuildPlayers",typeof(Diagnostics),postfix:"AfterBuildPlayers");
                Patch("EmitStatKill",typeof(BattlePatches),prefix:"Death");
                Patch("ChipBulletMul",typeof(BattlePatches),postfix:"Size");
                Patch("ChipDragMul",typeof(BattlePatches),postfix:"Range");
                Patch("SpawnBullet",typeof(BattlePatches),prefix:"BulletSpeed");
                Patch("ChipRateMul",typeof(BattlePatches),postfix:"FireRate");
                ReplayPatches.Install(this); // ON/OFFをロビーで切り替えられるよう常時パッチを登録する。
                Patch("UpdateBullets",typeof(BulletPatches),transpiler:"Transpile");
                Patch("FireBeam",typeof(BulletPatches),transpiler:"FriendlyIndexComparison");
                Patch("UpdateIdleMelee",typeof(BulletPatches),transpiler:"FriendlyIndexComparison");
                Patch("UpdateSwing",typeof(BulletPatches),transpiler:"FriendlyIndexComparison");
                Patch("Explode",typeof(BulletPatches),transpiler:"Explosion");
                Patch("HitPlayer",typeof(BulletPatches),prefix:"FriendlyBullet");
                Patch("CpuInput",typeof(BulletPatches),transpiler:"CpuTarget");
                Patch("CpuIncomingBeam",typeof(BulletPatches),transpiler:"CpuThreat");
                Patch("CpuIncomingBullet",typeof(BulletPatches),transpiler:"CpuThreat");
                Patch("HammerHit",typeof(BulletPatches),prefix:"FriendlyMelee");
                Patch("RamHit",typeof(BulletPatches),prefix:"FriendlyMelee");
                Patch("Update",typeof(BattlePatches),prefix:"Tick");
                Patch("DrawRoundStandings",typeof(ScoreHud),transpiler:"ReplaceStandings");
                Patch("OnGUI",typeof(TeamColors),prefix:"BeforeDraw");
                Patch("OnGUI",typeof(BattlePatches),postfix:"Draw");
                Patch("UpdateLobby",typeof(SettingsMenu),prefix:"AllowLobbyUpdate");
                if (PlayerCapacity > 4) ExtendedSlots.Install(this);
                Enabled = true;
                Diagnostics.Settings();
                Log.LogInfo("BattleShrimpPlus ready (experimental). Slots: " + PlayerCapacity + "; room sync: " + Online);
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
        private void OnDestroy() { ShieldEffects.Dispose(); OnlineBridge.Detach(); Enabled = false; harmony?.UnpatchSelf(); }
    }
}
