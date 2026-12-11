using System;
using System.Linq;
using System.Runtime.CompilerServices;
using UnityEngine;

namespace BattleShrimpPlus
{
    // ロビーでは個人色、対戦中は編成に対応したチーム色を使用する。
    internal static class TeamColors
    {
        internal static readonly string[] Names={"青","赤","緑","黄"};
        private sealed class Palette { internal Color[] Design; }
        private sealed class VisualColor
        {
            internal bool Applied;
            internal Color Color;
            internal object Visual;
        }
        private static readonly ConditionalWeakTable<object,Palette> Originals=new ConditionalWeakTable<object,Palette>();
        private static readonly ConditionalWeakTable<object,VisualColor> Visuals=new ConditionalWeakTable<object,VisualColor>();

        internal static int Index(int team)
        {
            int first=Plugin.Settings.TeamOneColor,second=Plugin.Settings.TeamTwoColor;
            if(team==0)return first;
            if(team==1)return second;
            // 追加チームの色は未使用の2色。毎フレームの配列生成は避ける。
            for(int color=0;color<TeamPalette.FamilyCount;color++)
            {
                if(color==first || color==second)continue;
                if(team==2)return color;
                team--;
            }
            throw new ArgumentOutOfRangeException(nameof(team));
        }
        internal static string Name(int team) => team>=0 && team<TeamDraft.MaxTeams ? Names[Index(team)]+"チーム" : "個人";
        private static Color FromRgb(int rgb) => new Color32((byte)(rgb>>16),(byte)(rgb>>8),(byte)rgb,255);
        internal static Color Individual(int id) => FromRgb(TeamPalette.Individual(id));
        internal static Color ColorOf(MatchState state,int id)
        {
            int team=state.TeamOf(id);
            int member=TeamPalette.MemberIndex(state.TeamAssignment,id);
            return FromRgb(TeamPalette.Member(Index(team),member));
        }
        internal static Color Accent(int team) => team<0 ? new Color(.48f,.86f,1f) : FromRgb(TeamPalette.Member(Index(team),1));

        // 拡張済みの色配列にも明示的に値を入れる。初期値の黒や透明色を残さない。
        internal static void InitializeExtraPalette(object instance)
        {
            var design=Game.Get<Color[]>(instance,"_designColors");
            if(design==null)return;
            for(int id=4;id<Math.Min(design.Length,MatchState.Capacity);id++)
                design[id]=Individual(id);
        }

        internal static void ApplyLobby(object instance)
        {
            if(!Plugin.Enabled || Game.Call<bool>(instance,"get_TitleActive") ||
                !Game.Get<bool>(instance,"_lobby") || Game.Get<bool>(instance,"_challengeLobby") ||
                Game.Get<bool>(instance,"_trainingLobby"))return;
            InitializeExtraPalette(instance);
            foreach(var p in Game.Players(instance))
            {
                int id=Game.Id(p);
                if(id>=4 && id<MatchState.Capacity)SetColor(instance,p,Individual(id));
            }
        }

        internal static void Apply(object instance,MatchState state)
        {
            if(!Plugin.Teams || !state.HasTeams)return;
            var colors=Game.Get<Color[]>(instance,"_designColors");
            if(colors==null)return;
            var original=Originals.GetValue(instance,_=>new Palette());
            if(original.Design==null || original.Design.Length!=colors.Length)
                original.Design=(Color[])colors.Clone();

            foreach(var p in Game.Entered(instance))
            {
                int id=Game.Id(p);
                if(state.TeamOf(id)<0)continue;
                Color color=ColorOf(state,id);
                if(id<colors.Length)colors[id]=color;
                SetColor(instance,p,color);
            }
        }

        internal static void AfterVanillaColors(object __instance) => BeforeDraw(__instance);

        // 元HUDが描画される前に色を揃える。ロビーの追加枠にも適用する。
        internal static void BeforeDraw(object __instance)
        {
            if(!Plugin.Enabled)return;
            if(Game.Get<bool>(__instance,"_lobby"))
            {
                ApplyLobby(__instance);
                return;
            }
            if(!Game.DisplayActive(__instance))return;
            var state=Game.Active(__instance)?Plugin.State(__instance):OnlineBridge.RemoteState;
            if(state!=null)Apply(__instance,state);
        }

        internal static void Restore(object instance)
        {
            if(Originals.TryGetValue(instance,out var original) && original.Design!=null)
            {
                var colors=Game.Get<Color[]>(instance,"_designColors");
                Array.Copy(original.Design,colors,Math.Min(original.Design.Length,colors.Length));
                Originals.Remove(instance);
                bool cb=Game.Get<bool>(instance,"_colorBlind");
                if(cb)colors=(Color[])Game.Field(Game.Type,"CudColors").GetValue(null);
                foreach(var p in Game.Players(instance))
                {
                    int id=Game.Id(p);
                    if(id>=0 && id<colors.Length)SetColor(instance,p,colors[id]);
                }
            }
            ApplyLobby(instance);
        }

        private static object VisualOf(object p) => Game.Field(p.GetType(),"visual").GetValue(p);

        private static void SetColor(object instance,object p,Color color)
        {
            var visual=VisualOf(p);
            var before=Game.Get<Color>(p,"color");
            var applied=Visuals.GetValue(p,_=>new VisualColor());
            // ApplyPlayerColorsはcolorフィールドだけ変更する。実描画に適用した色を別に記録する。
            if(applied.Applied && applied.Color==color && before==color && ReferenceEquals(applied.Visual,visual))return;
            Game.Set(p,"color",color);
            var material=Game.Get<Material>(p,"bodyMat");
            if(material!=null && material.HasProperty("_Color"))material.color=color;
            if(visual!=null && Game.Call<bool>(instance,"get_HasSprites"))
                Game.Call(instance,"RebuildPlayerVisual",p);
            applied.Applied=true;
            applied.Color=color;
            applied.Visual=VisualOf(p);
            if(Plugin.Settings.DebugLog)
                Plugin.Log.LogInfo($"[BSP DEBUG] player-color P{Game.Id(p)+1} {before} -> {color}");
        }
    }
}
