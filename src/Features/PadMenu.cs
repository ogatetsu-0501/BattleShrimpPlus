using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;

namespace BattleShrimpPlus
{
    // 共通メニューの1項目。左右の変更と決定操作をマウス・パッドで共有する。
    internal sealed class MenuRow
    {
        internal readonly string Label,Value;
        internal readonly Action<int> Change;
        internal readonly Action Confirm;
        internal MenuRow(string label,string value,Action<int> change,Action confirm)
        {
            Label=label;Value=value;Change=change;Confirm=confirm;
        }
        internal static MenuRow ActionRow(string label,Action action) => new MenuRow(label,"",null,action);
    }

    internal sealed class PadMenu
    {
        private const int PageSize=7;
        private readonly MenuCursor cursor=new MenuCursor();
        private Gamepad owner;
        private int heldDirection;
        private float nextRepeat;
        private static readonly Color Selected=new Color(.30f,.78f,1f);

        // 開いたパッドを優先する。マウスで開いた場合は最初に操作したパッドを取得する。
        internal void Reset(Gamepad pad=null)
        {
            owner=pad;cursor.Reset();heldDirection=0;nextRepeat=0;
        }
        internal void ResetPosition() { cursor.Reset();heldDirection=0; }
        internal static Gamepad SettingsChord()
        {
            foreach(var pad in Gamepad.all)
                if(pad.leftShoulder.isPressed && pad.rightShoulder.isPressed &&
                   (pad.leftShoulder.wasPressedThisFrame || pad.rightShoulder.wasPressedThisFrame))return pad;
            return null;
        }
        internal static Gamepad LobbyChord()
        {
            foreach(var pad in Gamepad.all)
                if(pad.leftShoulder.isPressed && pad.buttonWest.wasPressedThisFrame)return pad;
            return null;
        }
        internal Gamepad Owner()
        {
            if(owner!=null && owner.added)return owner;
            owner=null;
            foreach(var pad in Gamepad.all)
            {
                var direction=pad.dpad.ReadValue();
                if(direction.sqrMagnitude>.1f || pad.leftStick.ReadValue().sqrMagnitude>.36f ||
                    pad.buttonSouth.wasPressedThisFrame || pad.buttonEast.wasPressedThisFrame ||
                    pad.leftShoulder.wasPressedThisFrame || pad.rightShoulder.wasPressedThisFrame)
                { owner=pad;break; }
            }
            return owner;
        }
        internal void Tick(IReadOnlyList<MenuRow> rows,Gamepad pad)
        {
            if(pad==null || rows.Count==0)return;
            cursor.Select(cursor.Index,rows.Count);
            var direction=pad.dpad.ReadValue();
            if(direction.sqrMagnitude<.1f)direction=pad.leftStick.ReadValue();
            int command=0;
            if(Mathf.Abs(direction.y)>=Mathf.Abs(direction.x) && Mathf.Abs(direction.y)>.55f)
                command=direction.y>0?-1:1;
            else if(Mathf.Abs(direction.x)>.55f)command=direction.x>0?2:-2;
            float now=Time.unscaledTime;
            bool move=command!=0 && (heldDirection!=command || now>=nextRepeat);
            if(move)
            {
                nextRepeat=now+(heldDirection==command?.09f:.35f);
                if(Mathf.Abs(command)==1)cursor.Move(command,rows.Count);
                else rows[cursor.Index].Change?.Invoke(command>0?1:-1);
            }
            heldDirection=command;
            if(pad.buttonSouth.wasPressedThisFrame)rows[cursor.Index].Confirm?.Invoke();
        }

        // 全項目をページ内に収める。選択位置は水色で強調し、マウスでの操作も維持する。
        internal void Draw(IReadOnlyList<MenuRow> rows)
        {
            if(rows.Count==0)return;
            cursor.Select(cursor.Index,rows.Count);
            int page=cursor.Page(PageSize),start=page*PageSize;
            int end=Math.Min(start+PageSize,rows.Count);
            for(int i=start;i<end;i++)
            {
                var row=rows[i];
                var previous=GUI.backgroundColor;
                if(i==cursor.Index)GUI.backgroundColor=Selected;
                GUILayout.BeginHorizontal(GUI.skin.box);
                try
                {
                    if(row.Change==null)
                    {
                        if(GUILayout.Button(row.Label,GUILayout.Height(34)))
                        {cursor.Select(i,rows.Count);row.Confirm?.Invoke();}
                    }
                    else
                    {
                        GUILayout.Label((i==cursor.Index?"▶ ":"")+row.Label,GUILayout.MinWidth(100));
                        if(GUILayout.Button("‹",GUILayout.Width(32),GUILayout.Height(34)))
                        {cursor.Select(i,rows.Count);row.Change(-1);}
                        if(GUILayout.Button(row.Value,GUILayout.Width(116),GUILayout.Height(34)))
                        {cursor.Select(i,rows.Count);row.Confirm?.Invoke();}
                        if(GUILayout.Button("›",GUILayout.Width(32),GUILayout.Height(34)))
                        {cursor.Select(i,rows.Count);row.Change(1);}
                    }
                }
                finally {GUILayout.EndHorizontal();GUI.backgroundColor=previous;}
            }
            GUILayout.BeginHorizontal();
            if(GUILayout.Button("前のページ"))cursor.Select(start-PageSize,rows.Count);
            GUILayout.Label($"{cursor.Index+1} / {rows.Count}",GUILayout.Width(85));
            if(GUILayout.Button("次のページ"))cursor.Select(start+PageSize,rows.Count);
            GUILayout.EndHorizontal();
        }
    }
}
