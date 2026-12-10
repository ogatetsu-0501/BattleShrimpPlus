using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace BattleShrimpPlus
{
    // 非公開のゲーム型に直接参照を張らず、確認済みの名前からアクセスする。
    internal static class Game
    {
        internal static Type Type;
        private static readonly Dictionary<(Type,string),FieldInfo> Fields = new Dictionary<(Type,string),FieldInfo>();
        internal static FieldInfo Field(Type t, string name)
        {
            var key = (t,name);
            if (!Fields.TryGetValue(key, out var field))
            {
                field = AccessTools.Field(t,name) ?? throw new MissingFieldException(t.FullName,name);
                Fields.Add(key,field);
            }
            return field;
        }
        internal static T Get<T>(object obj, string field) => (T)Field(obj.GetType(),field).GetValue(obj);
        internal static void Set(object obj,string field,object value) => Field(obj.GetType(),field).SetValue(obj,value);
        internal static MethodInfo Method(string name) => AccessTools.Method(Type,name) ?? throw new MissingMethodException(Type.FullName,name);
        internal static T Call<T>(object obj,string name,params object[] args) => (T)Method(name).Invoke(obj,args);
        internal static void Call(object obj,string name,params object[] args) => Method(name).Invoke(obj,args);
        internal static IEnumerable<object> Players(object g) => Get<IList>(g,"_players").Cast<object>();
        internal static IEnumerable<object> Entered(object g) => Players(g).Where(p => Get<bool>(p,"entered"));
        internal static int Id(object p) => Get<int>(p,"index");
        internal static bool Active(object g) => DisplayActive(g) && Call<bool>(g,"get_Authority");
        // ロビー外という条件だけでは、起動直後の初期化やデモも含まれてしまう。
        // ホストはBeginBattleで確定した試合、クライアントはホストの有効なラウンドだけ対象にする。
        internal static bool DisplayActive(object g)
        {
            if (!Plugin.Enabled || Get<bool>(g,"_challenge") || Get<bool>(g,"_trainingLobby") ||
                Get<bool>(g,"_diveMode") || Get<bool>(g,"_lobby") || Call<bool>(g,"get_TitleActive")) return false;
            if (!Call<bool>(g,"get_NetActive")) return Plugin.HasStarted(g);
            if (!Plugin.Online || !OnlineBridge.Ready(g)) return false;
            return Call<bool>(g,"get_Authority") ? Plugin.HasStarted(g) : OnlineBridge.HasActiveRound;
        }
        internal static Vector2 Position(object p) => Get<Rigidbody2D>(p,"rb").position;
        internal static string Label(object p) => Get<string>(p,"label");

        // ゲーム本体と同じ命名規則を利用する。ローカル名・Steam名・CPU名を区別する。
        internal static string PlayerName(object game,object player)
        {
            string name=Call<string>(game,"DisplayName",player);
            if(string.IsNullOrWhiteSpace(name))name=Label(player);
            return string.IsNullOrWhiteSpace(name)?"P"+(Id(player)+1):name;
        }
        internal static string PlayerName(object game,int id)
        {
            var player=Players(game).FirstOrDefault(p=>Id(p)==id);
            return player==null?"P"+(id+1):PlayerName(game,player);
        }
    }
}
