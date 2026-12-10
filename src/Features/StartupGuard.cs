using System.Runtime.CompilerServices;
using System.Linq;
using UnityEngine;

namespace BattleShrimpPlus
{
    // 起動時の開発用自動対戦を抑止し、通常のタイトル画面を維持する。
    internal static class StartupGuard
    {
        private sealed class BootState { internal bool Checked; }
        private static readonly ConditionalWeakTable<object,BootState> Boots=new ConditionalWeakTable<object,BootState>();

        // 元ゲームのdev_startはPlayerPrefsの整数値。保存データは変更せず、
        // MOD有効時だけ通常起動を返す。
        internal static void DisableAutoStart(ref int __result)
        {
            if (Plugin.Enabled) __result=0;
        }

        // MOD読み込みより先にゲームが自動開始していた場合も、初回だけタイトルへ復帰させる。
        // 通信中やユーザーが開始した試合、チャレンジ等の別モードには介入しない。
        internal static void EnsureInitialTitle(object instance)
        {
            var boot=Boots.GetValue(instance,_=>new BootState());
            if (boot.Checked || Game.Get<GameObject>(instance,"_root")==null || !Game.Players(instance).Any()) return;
            boot.Checked=true;
            if (Plugin.HasStarted(instance) || Game.Call<bool>(instance,"get_NetActive") ||
                Game.Call<bool>(instance,"get_OnlineListening")) return;
            if (Game.Call<bool>(instance,"get_TitleActive")) return;
            if (Game.Get<bool>(instance,"_lobby") && Game.Entered(instance).Any(p=>!Game.Get<bool>(p,"cpu"))) return;

            // 元ゲームの正規のロビー・タイトル復帰経路を使う。
            Game.Call(instance,"EnterLobby");
            Game.Call(instance,"ReturnToTitle");
            Plugin.Log.LogInfo("[BSP DEBUG] startup returned to title");
        }
    }
}
