using System.Linq;
using UnityEngine;

namespace BattleShrimpPlus
{
    // チームの色相を統一し、明暗で同じチームのプレイヤーも区別する。
    internal static class TeamColors
    {
        internal static readonly string[] Names={"青","赤","緑","黄"};
        private static readonly float[] Hues={0.59f,0.01f,0.33f,0.14f};

        internal static int Index(int team) => team==0 ? Plugin.Settings.TeamOneColor : Plugin.Settings.TeamTwoColor;
        internal static string Name(int team) => team>=0 && team<2 ? Names[Index(team)]+"チーム" : "個人";
        internal static Color ColorOf(int team,int id)
        {
            int color=Index(team);
            float value=0.72f+0.07f*(id%5);
            return Color.HSVToRGB(Hues[color],0.78f,value);
        }

        internal static void Apply(object instance,MatchState state)
        {
            if(!Plugin.Teams || !state.HasTeams) return;
            foreach(var p in Game.Entered(instance))
            {
                int id=Game.Id(p),team=state.TeamOf(id);
                if(team<0)continue;
                SetColor(instance,p,ColorOf(team,id));
            }
        }

        // 元ゲームの色更新で上書きされた場合もチームの色に戻す。
        internal static void AfterVanillaColors(object __instance)
        {
            if(!Game.DisplayActive(__instance))return;
            var state=Game.Active(__instance)?Plugin.State(__instance):OnlineBridge.RemoteState;
            if(state!=null)Apply(__instance,state);
        }

        internal static void Restore(object instance)
        {
            // 元のデザイン色配列は変更していないので、その色を復元できる。
            var colors=Game.Get<Color[]>(instance,"_designColors");
            bool cb=Game.Get<bool>(instance,"_colorBlind");
            if(cb)colors=(Color[])Game.Field(Game.Type,"CudColors").GetValue(null);
            foreach(var p in Game.Players(instance))
            {
                int id=Game.Id(p);
                if(id>=0 && id<colors.Length) SetColor(instance,p,colors[id]);
            }
        }

        private static void SetColor(object instance,object p,Color color)
        {
            if(Game.Get<Color>(p,"color")==color)return;
            Game.Set(p,"color",color);
            // スプライト版はゲーム自身の再生成処理を使う。
            if(Game.Call<bool>(instance,"get_HasSprites"))
                Game.Call(instance,"RebuildPlayerVisual",p);
            else
            {
                var material=Game.Get<Material>(p,"bodyMat");
                if(material!=null && material.HasProperty("_Color"))material.color=color;
            }
        }
    }
}
