using System;
using System.Linq;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;

namespace BattleShrimpPlus
{
    internal static class BattlePatches
    {
        // ゲームのロビー復帰後、今回だけ追加したCPUを解除する。
        // オンラインでは元ゲームが先にCPUを解除する場合があるので状態を確認する。
        internal static void EnterLobby(object __instance)
        {
            var state = Plugin.State(__instance);
            bool authority = Game.Call<bool>(__instance,"get_Authority");
            if (Plugin.Enabled && authority && state.AutoCpuSlot.HasValue)
            {
                int id = state.AutoCpuSlot.Value;
                var cpu = Game.Players(__instance).FirstOrDefault(p => Game.Id(p)==id && Game.Get<bool>(p,"cpu"));
                if (cpu != null)
                {
                    Game.Call(__instance,"ToggleCpu",id);
                    Game.Set(cpu,"netName","");
                }
            }
            Plugin.Clear(__instance);
            OnlineBridge.ClearRound();
            TeamColors.Restore(__instance);
            Diagnostics.Roster(__instance,"lobby");
        }

        // チーム戦では元ゲームの全枠CPU補充を抑え、必要な1体だけを追加する。
        internal static bool AllowQuickFill(object __instance) =>
            !Plugin.Enabled || !Plugin.Teams || Game.Get<bool>(__instance,"_challengeLobby") ||
            Game.Get<bool>(__instance,"_trainingLobby");

        private static readonly System.Random TeamRandom = new System.Random();

        private static bool RejectStart(object instance,string reason)
        {
            foreach(var p in Game.Entered(instance)) Game.Set(p,"ready",false);
            Game.Set(instance,"_battleStartPending",-1f);
            Plugin.Log.LogWarning(reason);
            return false;
        }
        internal static void ResetRound(object __instance)
        {
            if (!Game.Active(__instance)) return;
            var state = Plugin.State(__instance);
            state.NewRound();
            foreach (var p in Game.Entered(__instance)) state.Participants.Add(Game.Id(p));
        }
        internal static void ScaleMap(object __instance)
        {
            if (!Game.Active(__instance)) return;
            int count = Game.Entered(__instance).Count();
            if (count < 2) return;
            // 元の人数別・ステージ別の半径を基準にする。1倍は完全に元のサイズ。
            float original = Game.Get<float>(__instance,"_areaHalf");
            float scaled = MatchState.AreaHalf(original,count,Plugin.ManualArea);
            Game.Set(__instance,"_areaHalf",scaled);
            Diagnostics.Map(__instance,original,scaled,count);
        }
        internal static void AfterResetRound(object __instance)
        {
            if (!Game.Active(__instance)) return;
            var state=Plugin.State(__instance);
            TeamColors.Apply(__instance,state);
            Diagnostics.Round(__instance,state);
        }
        internal static bool CheckRoundEnd(object __instance)
        {
            if (!Game.Active(__instance) || !Plugin.Teams) return true;
            if (Game.Call<bool>(__instance,"get_ResultActive")) return false;
            var entered = Game.Entered(__instance).ToArray();
            var state = Plugin.State(__instance);
            if (state.HasEnded) return false;
            foreach (var p in entered) state.Participants.Add(Game.Id(p));
            if (!state.HasTeams) return true;
            var alive = entered.Where(p => Game.Get<bool>(p,"alive")).Select(Game.Id);
            int? winner = state.ResolveWinner(alive, true, state.TeamAssignment);
            if (winner.HasValue) Game.Call(__instance,"BeginRoundResult",winner.Value);
            return false;
        }
        // ホスト（ローカルではゲーム自身）が開始直前に編成し、全ラウンドで固定する。
        internal static bool BeginBattle(object __instance)
        {
            if (!Plugin.Enabled || Game.Get<bool>(__instance,"_challenge") ||
                Game.Get<bool>(__instance,"_challengeLobby") || Game.Get<bool>(__instance,"_trainingLobby") ||
                Game.Get<bool>(__instance,"_diveMode")) return true;
            if (!Game.Call<bool>(__instance,"get_Authority")) return true;
            var state=Plugin.State(__instance);
            if (state.HasStarted) return true;

            if (!Game.Get<bool>(__instance,"_lobby") || Game.Call<bool>(__instance,"get_TitleActive"))
                return RejectStart(__instance,"Ignored start outside the normal lobby.");
            var entered=Game.Entered(__instance).Select(Game.Id).ToArray();
            if (!entered.Any()) return RejectStart(__instance,"No players entered.");

            // 個人戦も同じ試合開始条件を使う。
            if (!Plugin.Teams)
            {
                state.Participants.UnionWith(entered);
                if (!state.StartMatch()) return RejectStart(__instance,"At least two players are required.");
                Diagnostics.Roster(__instance,"match-start");
                return true;
            }
            var reserved=new HashSet<int>();
            if (Game.Call<bool>(__instance,"get_NetActive"))
            {
                // 元ゲームのQuickFillCpusと同じ予約枠を除外する。
                var slots=Game.Get<IDictionary>(__instance,"_clientSlots");
                foreach(DictionaryEntry pair in slots)
                    if (pair.Value is IEnumerable owned)
                        reserved.UnionWith(owned.Cast<int>());
            }
            if (entered.Length % TeamDraft.TeamCount != 0)
            {
                var free=Game.Players(__instance)
                    .Where(p=>!Game.Get<bool>(p,"entered") && !Game.Get<bool>(p,"cpu"))
                    .Select(Game.Id).Where(id=>!reserved.Contains(id));
                int? cpuSlot=TeamDraft.PickCpuSlot(entered,free,Plugin.PlayerCapacity);
                if (!cpuSlot.HasValue) return RejectStart(__instance,"No free slot for the balancing CPU.");
                var cpu=Game.Players(__instance).First(p=>Game.Id(p)==cpuSlot.Value);
                Game.Set(cpu,"cpuLevel",2);
                Game.Call(__instance,"ToggleCpu",cpuSlot.Value);
                if (!Game.Get<bool>(cpu,"cpu") || !Game.Get<bool>(cpu,"entered"))
                    return RejectStart(__instance,"Failed to add balancing CPU.");
                Game.Set(cpu,"netName","CPU"+(cpuSlot.Value+1));
                state.AutoCpuSlot=cpuSlot;
                entered=Game.Entered(__instance).Select(Game.Id).ToArray();
            }
            state.Participants.Clear();
            state.Participants.UnionWith(entered);
            var assignment=TeamDraft.Create(entered,TeamRandom);
            if (!state.AssignTeams(assignment) || !state.StartMatch())
                return RejectStart(__instance,"Unable to start balanced teams.");
            TeamColors.Apply(__instance,state);
            Diagnostics.Roster(__instance,"match-start");
            Plugin.Log.LogInfo("Random teams: "+string.Join(",",entered.Select(id=>"P"+(id+1)+"=T"+(state.TeamOf(id)+1))));
            return true;
        }
        internal static bool TeamScore(object __instance,int winnerIdx)
        {
            if (!Game.Active(__instance)) return true;
            var state = Plugin.State(__instance);
            if (!state.TryEndRound()) return false;
            if (!Plugin.Teams || winnerIdx < 0) return true;
            int[] wins = Game.Get<int[]>(__instance,"_roundWins");
            // オリジナルの処理が代表者の1勝を加算する前に、ほかの味方の勝数も同じにする。
            foreach (var p in Game.Entered(__instance))
            {
                int id = Game.Id(p);
                if (id != winnerIdx && MatchState.Allies(id,winnerIdx,true,state.TeamAssignment)) wins[id]++;
            }
            return true;
        }
        internal static void RoundResult(object __instance,int winnerIdx)
        {
            if (!Game.Active(__instance)) return;
            var state = Plugin.State(__instance);
            Diagnostics.Result(__instance,state,winnerIdx);
            if (!Plugin.Buffs || Game.Get<bool>(__instance,"_champion")) return;
            state.Offer(winnerIdx,Plugin.Teams,state.TeamAssignment);
            // CPUは現在の強化数が最も少ない項目を自動で選ぶ。
            foreach (var p in Game.Entered(__instance).Where(p => Game.Get<bool>(p,"cpu")))
            {
                int id = Game.Id(p);
                var r = state.Records[id];
                var options = state.Options(id);
                if (!options.Any()) continue;
                var buff = options.OrderBy(r.Level).First();
                if (state.Choose(id,buff)) Diagnostics.Choice(state,id,buff.ToString());
            }
        }
        internal static bool WaitForChoices(object __instance,ref bool __result)
        {
            if (!Game.Active(__instance) || !Game.Call<bool>(__instance,"get_ResultActive")) return true;
            var state=Plugin.State(__instance);
            if (!state.HasEnded || state.ContinueRequested) return true;
            // 元の2秒間の演出・ぼかし処理はそのまま動かす。次ラウンドへの移行だけ止める。
            if (Game.Get<bool>(__instance,"_champion")) return true;
            if (Time.unscaledTime-Game.Get<float>(__instance,"_resultStartTime")<2f) return true;
            __result = true;
            return false;
        }
        // 優勝時は元ゲームの結果演出・リプレイを残し、決定入力だけを制御する。
        internal static bool ProceedResult(object __instance,ref bool __result)
        {
            if (!Game.Active(__instance) || !Game.Call<bool>(__instance,"get_ResultActive") ||
                !Game.Get<bool>(__instance,"_champion")) return true;
            var state=Plugin.State(__instance);
            if (!state.HasEnded) return true;
            __result=state.ContinueRequested;
            return false;
        }

        internal static void Death(object __instance,object victim,int killer)
        {
            if (!Game.Active(__instance)) return;
            var state = Plugin.State(__instance);
            state.RecordDeath(Game.Id(victim),killer,Plugin.Teams,state.TeamAssignment);
        }
        internal static void Size(object __instance,object p,ref float __result)
        {
            if (!Game.Active(__instance) || !Plugin.Buffs) return;
            float before=__result;
            __result *= Plugin.State(__instance).Records[Game.Id(p)].SizeMultiplier;
            Diagnostics.Sample(__instance,p,"bullet-size-multiplier",before,__result);
        }
        internal static void Range(object __instance,object p,ref float __result)
        {
            // 元の弾の速度減衰式 exp(-drag*dt) を利用する。発射速度自体は変更しない。
            if (!Game.Active(__instance) || !Plugin.Buffs) return;
            float before=__result;
            __result /= Plugin.State(__instance).Records[Game.Id(p)].RangeMultiplier;
            Diagnostics.Sample(__instance,p,"bullet-drag-multiplier",before,__result);
        }
        // 弾速は弾生成時の速度ベクトルだけを変更する。移動・タックル共通の倍率は触らない。
        internal static void BulletSpeed(object __instance, object p, ref Vector2 vel)
        {
            if (!Game.Active(__instance) || !Plugin.Buffs) return;
            float before=vel.magnitude;
            vel *= Plugin.State(__instance).Records[Game.Id(p)].BulletSpeedMultiplier;
            Diagnostics.Sample(__instance,p,"bullet-speed",before,vel.magnitude);
        }

        // 既存のクールダウン減算速度を上げる。リロードやビーム充電の時間は直接変更しない。
        internal static void FireRate(object __instance, object p, ref float __result)
        {
            if (!Game.Active(__instance) || !Plugin.Buffs) return;
            float before=__result;
            __result *= Plugin.State(__instance).Records[Game.Id(p)].FireRateMultiplier;
            Diagnostics.Sample(__instance,p,"fire-rate-multiplier",before,__result);
        }

        internal static string BuffLabel(Buff buff)
        {
            switch (buff)
            {
                case Buff.Range: return $"射程 +{Plugin.Tuning.RangePercent}%";
                case Buff.Size: return $"弾サイズ +{Plugin.Tuning.SizePercent}%";
                case Buff.Shield: return "シールド解放 / CD短縮";
                case Buff.BulletSpeed: return $"弾速 +{Plugin.Tuning.BulletSpeedPercent}%";
                case Buff.FireRate: return $"連射速度 +{Plugin.Tuning.FireRatePercent}%";
                default: throw new ArgumentOutOfRangeException(nameof(buff));
            }
        }

        internal static readonly Key[] ShieldKeys = {Key.F1,Key.F2,Key.F3,Key.F4,Key.F5,Key.F6,Key.F7,Key.F8,Key.F9,Key.F10};
        internal static bool Tick(object __instance)
        {
            if(!Plugin.Enabled)return true;
            StartupGuard.EnsureInitialTitle(__instance);
            if(Game.Get<bool>(__instance,"_lobby") && !Game.Call<bool>(__instance,"get_TitleActive"))
                ExtendedSlots.EnsureRoster(__instance);
            if(SettingsMenu.Tick(__instance))return false;
            if(LobbyWindow.Tick(__instance))return false;
            OnlineBridge.Tick(__instance);
            if (!Game.DisplayActive(__instance)) return true;
            bool authority = Game.Active(__instance);
            var state = authority ? Plugin.State(__instance) : OnlineBridge.RemoteState;
            if (state == null) return true;
            if (authority)
            {
                var entered = Game.Entered(__instance).Select(Game.Id).ToArray();
                state.Pending.IntersectWith(entered);
                Diagnostics.CameraOnce(__instance,state);
            }
            if (Game.Call<bool>(__instance,"get_ResultActive"))
            {
                if (!ResultWindow.CanShow(__instance,state)) return true;
                // そのフレームの開始時点で選択が終了していた場合だけ、Aで進行する。
                bool canContinue=authority && state.Pending.Count==0;
                if(canContinue && Game.Entered(__instance).Where(p=>OnlineBridge.IsLocal(__instance,Game.Id(p)))
                    .Select(p=>Game.Call<object>(__instance,"PadOf",p) as Gamepad)
                    .Any(pad=>pad!=null && pad.buttonSouth.wasPressedThisFrame))
                {
                    if(state.RequestContinue())Diagnostics.Continue(state);
                    return true;
                }
                if(!Plugin.Buffs)return true;
                // パッドの十字キーで敗者強化を選択する。マウス操作も併用可能。
                foreach(var p in Game.Entered(__instance).Where(p=>OnlineBridge.IsLocal(__instance,Game.Id(p))))
                {
                    int id=Game.Id(p);
                    if(!state.Pending.Contains(id))continue;
                    var pad=Game.Call<object>(__instance,"PadOf",p) as Gamepad;
                    if(pad==null)continue;
                    var options = state.Options(id);
                    if (options.Length != MatchState.OfferCount) continue;
                    if (pad.dpad.left.wasPressedThisFrame) OnlineBridge.Submit(__instance,id,Wire.ToAction(options[0]));
                    else if (pad.dpad.up.wasPressedThisFrame) OnlineBridge.Submit(__instance,id,Wire.ToAction(options[1]));
                    else if (pad.dpad.right.wasPressedThisFrame) OnlineBridge.Submit(__instance,id,Wire.ToAction(options[2]));
                    else if (pad.dpad.down.wasPressedThisFrame) OnlineBridge.Submit(__instance,id,WireAction.SkipBuff);
                }
                return true;
            }
            if (!Plugin.Buffs || !Game.Call<bool>(__instance,"get_NavInBattle")) return true;
            foreach (var p in Game.Entered(__instance).Where(p => Game.Get<bool>(p,"alive")))
            {
                int id = Game.Id(p);
                if (!state.Participants.Contains(id) || state.Records[id].Shield == 0) continue;
                bool cpu = Game.Get<bool>(p,"cpu");
                bool local = Game.Get<int>(p,"localIndex") >= 0;
                if (!local && !cpu) continue;
                var pad = local ? Game.Call<object>(__instance,"PadOf",p) as Gamepad : null;
                bool pressed = local && ((Keyboard.current != null && Keyboard.current[ShieldKeys[id]].wasPressedThisFrame) ||
                    (pad != null && pad.rightStickButton.wasPressedThisFrame));
                if (cpu) pressed = authority && BulletPatches.ThreatNearby(__instance,p);
                if (pressed) OnlineBridge.Submit(__instance,id,WireAction.Shield);
            }
            return true;
        }
        // 通常対戦中はK/D・強化の常時オーバーレイを出さない。
        internal static void Draw(object __instance)
        {
            if (!Plugin.Enabled) return;
            var matrix=GUI.matrix;
            var oldFont=GUI.skin.font;
            GUI.matrix=Matrix4x4.identity;
            try
            {
                var font=Game.Get<Font>(__instance,"uiFont");
                if(font!=null) GUI.skin.font=font;
                if (SettingsMenu.Draw(__instance)) return;
                if (Game.Get<bool>(__instance,"_lobby") && !Game.Get<bool>(__instance,"_challengeLobby") &&
                    !Game.Get<bool>(__instance,"_trainingLobby") && !Game.Call<bool>(__instance,"get_TitleActive"))
                {
                    LobbyWindow.Draw(__instance);
                    return;
                }
                if (!Game.DisplayActive(__instance) || Game.Call<bool>(__instance,"get_ReplayPlaying")) return;
                var state=Game.Active(__instance) ? Plugin.State(__instance) : OnlineBridge.RemoteState;
                if (state==null || state.Participants.Count==0) return;
                if (Game.Call<bool>(__instance,"get_ResultActive"))
                {
                    if(ResultWindow.CanShow(__instance,state)) ResultWindow.Draw(__instance,state);
                    return;
                }
                // CPU・ローカル・リモートを区別せず、発動中の防御範囲を表示する。
                ShieldEffects.Draw(__instance,state);
                ShieldHints.Draw(__instance,state);
            }
            finally
            {
                GUI.skin.font=oldFont;
                GUI.matrix=matrix;
            }
        }
    }
}
