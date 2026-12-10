using UnityEngine;

namespace BattleShrimpPlus
{
    // 画像素材・外部シェーダー不要のシールド描画。
    // 当たり判定と同じワールド座標・半径をカメラで画面に投影する。
    internal static class ShieldEffects
    {
        private const int TextureSize=192;
        // テクスチャの余白を含め、リング中心線が実際の防御半径に一致する。
        private const float RingCenter=0.84f;
        private static Texture2D ring;

        private static Texture2D CreateRing()
        {
            var texture=new Texture2D(TextureSize,TextureSize,TextureFormat.RGBA32,false);
            texture.name="BattleShrimpPlus Shield";
            texture.hideFlags=HideFlags.HideAndDontSave;
            texture.wrapMode=TextureWrapMode.Clamp;
            texture.filterMode=FilterMode.Bilinear;
            var pixels=new Color32[TextureSize*TextureSize];

            // 暗い縁取り、シアンの輪郭、白い芯を重ねて明暗どちらのステージでも見えるようにする。
            // 内側の薄い色はキャラクターや弾を隠さない。
            for(int y=0;y<TextureSize;y++)
            for(int x=0;x<TextureSize;x++)
            {
                float dx=(x+0.5f)*2f/TextureSize-1f;
                float dy=(y+0.5f)*2f/TextureSize-1f;
                float radius=Mathf.Sqrt(dx*dx+dy*dy);
                float edge=Mathf.Abs(radius-RingCenter);
                Color color=new Color(.15f,.78f,1f,.09f*(1f-Mathf.SmoothStep(0f,1f,Mathf.InverseLerp(.72f,.82f,radius))));
                if(radius>RingCenter-.13f)
                {
                    float outline=1f-Mathf.SmoothStep(0f,1f,Mathf.InverseLerp(.06f,.10f,edge));
                    color=new Color(.025f,.11f,.19f,.88f*outline);
                    float cyan=1f-Mathf.SmoothStep(0f,1f,Mathf.InverseLerp(.030f,.056f,edge));
                    color=Color.Lerp(color,new Color(.12f,.85f,1f,.98f),cyan);
                    float white=1f-Mathf.SmoothStep(0f,1f,Mathf.InverseLerp(.006f,.023f,edge));
                    color=Color.Lerp(color,new Color(.88f,.98f,1f,1f),white);
                }
                pixels[y*TextureSize+x]=color;
            }
            texture.SetPixels32(pixels);
            texture.Apply(false,true);
            return texture;
        }

        internal static void Draw(object instance,MatchState state)
        {
            if(!Plugin.Buffs || Event.current.type!=EventType.Repaint)return;
            var camera=Camera.main;
            if(camera==null)return;
            float now=Time.time;
            float radius=state.Tuning.ShieldRadius/RingCenter;
            var previousColor=GUI.color;
            try
            {
                GUI.color=Color.white;
                foreach(var player in Game.Entered(instance))
                {
                    int id=Game.Id(player);
                    if(!state.Valid(id) || !state.Participants.Contains(id) || !Game.Get<bool>(player,"alive"))continue;
                    var record=state.Records[id];
                    if(record.Shield<=0 || record.ShieldUntil<=now)continue;
                    Vector2 center=Game.Position(player);
                    // ゲームはXY平面の物理座標で弾の防御を判定している。
                    var screen=camera.WorldToScreenPoint(new Vector3(center.x,center.y,0));
                    if(screen.z<=0)continue;
                    var right=camera.WorldToScreenPoint(new Vector3(center.x+radius,center.y,0));
                    var top=camera.WorldToScreenPoint(new Vector3(center.x,center.y+radius,0));
                    float halfWidth=Mathf.Abs(right.x-screen.x);
                    float halfHeight=Mathf.Abs(top.y-screen.y);
                    if(halfWidth<=0 || halfHeight<=0)continue;

                    if(ring==null)ring=CreateRing();
                    var rect=new Rect(screen.x-halfWidth,Screen.height-screen.y-halfHeight,
                        2f*halfWidth,2f*halfHeight);
                    GUI.DrawTexture(rect,ring,ScaleMode.StretchToFill,true);
                }
            }
            finally { GUI.color=previousColor; }
        }

        // MOD解除時に生成したテクスチャを解放する。
        internal static void Dispose()
        {
            if(ring!=null)Object.Destroy(ring);
            ring=null;
        }
    }
}
