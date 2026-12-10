using UnityEngine;

namespace BattleShrimpPlus
{
    // Unity標準の灰色ボタンを使用せず、元ゲームと揃えたフラットな配色・文字組みを提供。
    // 色と背景テクスチャは再利用し、OnGUIごとに新規テクスチャを作らない。
    internal static class ResultSkin
    {
        private static Texture2D normal,hover,pressed,secondary,secondaryHover;
        private static Texture2D Tile(Color color)
        {
            var tex=new Texture2D(1,1,TextureFormat.RGBA32,false);
            tex.SetPixel(0,0,color);tex.Apply();
            tex.hideFlags=HideFlags.HideAndDontSave;
            return tex;
        }
        private static void Ensure()
        {
            if(normal!=null)return;
            normal=Tile(new Color(.08f,.36f,.51f));
            hover=Tile(new Color(.12f,.48f,.64f));
            pressed=Tile(new Color(.055f,.24f,.37f));
            secondary=Tile(new Color(.12f,.20f,.27f));
            secondaryHover=Tile(new Color(.20f,.30f,.37f));
        }
        internal static void Fill(Rect rect,Color color)
        {
            var old=GUI.color;
            GUI.color=color;
            GUI.DrawTexture(rect,Texture2D.whiteTexture);
            GUI.color=old;
        }
        internal static void Text(Rect rect,string text,int size,Color color,bool bold=false,TextAnchor alignment=TextAnchor.MiddleLeft)
        {
            var style=new GUIStyle(GUI.skin.label);
            style.fontSize=size;style.fontStyle=bold?FontStyle.Bold:FontStyle.Normal;
            style.alignment=alignment;style.wordWrap=false;style.clipping=TextClipping.Clip;
            style.padding=new RectOffset(0,0,0,0);
            if(bold)
            {
                style.normal.textColor=new Color(0,0,0,.5f);
                GUI.Label(new Rect(rect.x,rect.y+2,rect.width,rect.height),text,style);
            }
            style.normal.textColor=color;
            GUI.Label(rect,text,style);
        }
        internal static bool Button(Rect rect,string text,int size,bool muted)
        {
            Ensure();
            var style=new GUIStyle(GUI.skin.button);
            style.fontSize=size;style.fontStyle=FontStyle.Bold;style.alignment=TextAnchor.MiddleCenter;
            style.wordWrap=true;style.padding=new RectOffset(8,8,2,2);style.border=new RectOffset();
            style.normal.background=muted?secondary:normal;
            style.hover.background=muted?secondaryHover:hover;
            style.active.background=pressed;
            style.focused.background=style.normal.background;
            style.normal.textColor=style.hover.textColor=style.active.textColor=style.focused.textColor=Color.white;
            Fill(new Rect(rect.x,rect.y+3,rect.width,rect.height),new Color(0,0,0,.38f));
            bool clicked=GUI.Button(rect,text,style);
            if(!muted)Fill(new Rect(rect.x,rect.y,rect.width,3),new Color(.36f,.83f,.98f));
            return clicked;
        }
    }
}
