using System;
using System.Linq;
using System.Runtime.CompilerServices;
using UnityEngine;

namespace BattleShrimpPlus
{
    // 元ゲームのパレット・本体色・HUD色を同じ値に統一する。
    internal static class TeamColors
    {
        internal static readonly string[] Names={"青","赤","緑","黄"};
        private static readonly float[] Hues={0.57f,0.99f,0.33f,0.13f};
        private sealed class Palette { internal Color[] Design; }
        private static readonly ConditionalWeakTable<object,Palette> Originals=new ConditionalWeakTable<object,Palette>();
        internal static int Index(int team) => team==0 ? Plugin.Settings.TeamOneColor : Plugin.Settings.TeamTwoColor;
        internal static string Name(int team) => team>=0 && team<2 ? Names[Index(team)]+"チーム" : "個人";

        // 明度は落としすぎず、黒背景でも読み取れる彩度・明度を維持する。
        internal static Color ColorOf(int team,int id)
        {
            return Color.HSVToRGB(Hues[Index(team)],0.70f+0.04f*(id%4),0.86f+0.03f*(id%5));
        }
        internal static Color Accent(int team) => team<0 ? new Color(.48f,.86f,1f) :
            Color.HSVToRGB(Hues[Index(team)],.65f,1f);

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
                int id=Game.Id(p),team=state.TeamOf(id);
                if(team<0)continue;
                Color color=ColorOf(team,id);
                // 元ゲームのApplyPlayerColorsもこの配列を読むため、元の個人色で上書きされなくする。
                if(id<colors.Length)colors[id]=color;
                SetColor(instance,p,color);
            }
        }

        internal static void AfterVanillaColors(object __instance) => BeforeDraw(__instance);

        // 元HUDが描画される前に色を同期。変更がない場合は再生成を行わない。
        internal static void BeforeDraw(object __instance)
        {
            if(!Game.DisplayActive(__instance))return;
            var state=Game.Active(__instance)?Plugin.State(__instance):OnlineBridge.RemoteState;
            if(state!=null)Apply(__instance,state);
        }

        internal static void Restore(object instance)
        {
            if(!Originals.TryGetValue(instance,out var original) || original.Design==null)return;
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

        private static void SetColor(object instance,object p,Color color)
        {
            var before=Game.Get<Color>(p,"color");
            if(before==color)return;
            Game.Set(p,"color",color);
            var material=Game.Get<Material>(p,"bodyMat");
            if(material!=null && material.HasProperty("_Color"))material.color=color;
            if(Game.Call<bool>(instance,"get_HasSprites"))
                Game.Call(instance,"RebuildPlayerVisual",p);
            if(Plugin.Settings.DebugLog)
                Plugin.Log.LogInfo($"[BSP DEBUG] team-color P{Game.Id(p)+1} {before} -> {color}");
        }
    }
}
