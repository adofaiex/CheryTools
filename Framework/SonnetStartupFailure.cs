using System;
using UnityModManagerNet;
using UnityEngine;
using static CheryTools.Sonnet.Shared.SonnetText;

namespace CheryTools.Sonnet.Framework
{
    // Shown when the framework fails before it can draw its own ImGui panel (typically inside
    // Initialize). UMM still sees a successful load, so the mod is not marked as an error there, and
    // the player gets an explicit window explaining what broke instead of a silent failure.
    internal static class SonnetStartupFailure
    {
        internal static string Message { get; private set; } = string.Empty;
        // Player-facing one-liner: a known cause when we recognise it, otherwise the generic
        // "ran into a problem and could not load" wording.
        internal static string Headline { get; private set; } = string.Empty;
        internal static bool HasFailure => !string.IsNullOrEmpty(Message);

        private static GameObject _host;

        internal static void Report(UnityModManager.ModEntry entry, Exception error)
        {
            string text = (error ?? new Exception("unknown error")).ToString();
            Message = string.IsNullOrEmpty(Message) ? text : Message + Environment.NewLine + text;
            Headline = Describe(error);
            try { entry?.Logger?.Error(text); } catch { }
            try
            {
                System.IO.File.AppendAllText(
                    System.IO.Path.Combine(entry?.Path ?? Environment.CurrentDirectory, "startup-error.log"),
                    DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + Environment.NewLine + text
                        + Environment.NewLine + Environment.NewLine);
            }
            catch { }
            try
            {
                if (_host != null) return;
                _host = new GameObject("CheryTools_Sonnet_StartupFailure");
                UnityEngine.Object.DontDestroyOnLoad(_host);
                _host.AddComponent<StartupFailureWindow>();
            }
            catch { }
        }

        // Same wording rules as the log inspector, but working on the exception itself.
        private static string Describe(Exception error)
        {
            string text = error == null ? string.Empty : error.ToString();
            bool contains = text.IndexOf("Could not load file or assembly", StringComparison.OrdinalIgnoreCase) >= 0
                || text.IndexOf("FileNotFoundException", StringComparison.OrdinalIgnoreCase) >= 0;
            if (contains)
                return L("缺少 CheryTools 需要的运行库文件。请把发布包整包解压到 Mods\\CheryTools，不要只覆盖部分文件。",
                    "A runtime file CheryTools needs is missing. Extract the whole release package into Mods\\CheryTools.");
            if (text.IndexOf("DllNotFoundException", StringComparison.OrdinalIgnoreCase) >= 0
                || text.IndexOf("cimgui", StringComparison.OrdinalIgnoreCase) >= 0)
                return L("缺少原生库 cimgui.dll。请确认它和框架 DLL 在同一个目录。",
                    "The native library cimgui.dll is missing. Check that it sits next to the framework DLL.");
            if (text.IndexOf("UnauthorizedAccessException", StringComparison.OrdinalIgnoreCase) >= 0)
                return L("没有权限读写模组或存档文件。检查游戏目录是否只读、是否被杀毒软件锁定。",
                    "CheryTools is not allowed to read or write its files. Check read-only flags and antivirus locking.");
            if (text.IndexOf("MissingMethodException", StringComparison.OrdinalIgnoreCase) >= 0
                || text.IndexOf("TypeLoadException", StringComparison.OrdinalIgnoreCase) >= 0)
                return L("游戏版本与 CheryTools 不兼容。当前支持 3.3.1（r148）和 3.4.0（r150）。",
                    "The game version is not compatible. CheryTools supports 3.3.1 (r148) and 3.4.0 (r150).");
            return L("遇到了问题，无法加载。", "CheryTools ran into a problem and could not be loaded.");
        }

        internal static void Dismiss()
        {
            if (_host != null) UnityEngine.Object.Destroy(_host);
            _host = null;
        }
    }

    // Plain OnGUI window: it must work even when ImGui, the canvas or the module loader never came up.
    internal sealed class StartupFailureWindow : MonoBehaviour
    {
        private const int WindowId = 0x43525453; // 'CRTS'
        private bool _visible = true;
        private Vector2 _scroll;

        private void OnGUI()
        {
            if (!_visible) return;
            float width = Mathf.Clamp(Screen.width - 120f, 480f, 960f);
            float height = Mathf.Clamp(Screen.height - 120f, 320f, 620f);
            var rect = new Rect((Screen.width - width) * 0.5f, (Screen.height - height) * 0.5f, width, height);
            GUI.Window(WindowId, rect, DrawWindow, "CheryTools 启动失败 / failed to start");
        }

        private void DrawWindow(int id)
        {
            GUILayout.Space(8f);
            GUILayout.Label(SonnetStartupFailure.Headline);
            GUILayout.Space(4f);
            GUILayout.Label(L("本次运行的功能不可用；模组不会在 UnityModManager 里显示为错误。",
                "None of the features run this session; the mod is not marked as an error in UnityModManager."));
            GUILayout.Label(L("详细信息（反馈时请附上）：", "Details (please include them when reporting):"));
            GUILayout.Space(4f);
            _scroll = GUILayout.BeginScrollView(_scroll, GUILayout.ExpandHeight(true));
            GUILayout.TextArea(SonnetStartupFailure.Message, GUILayout.ExpandHeight(true));
            GUILayout.EndScrollView();
            GUILayout.Space(6f);
            GUILayout.BeginHorizontal();
            if (GUILayout.Button(L("复制错误信息", "Copy error"), GUILayout.Width(160f)))
                GUIUtility.systemCopyBuffer = SonnetStartupFailure.Message;
            if (GUILayout.Button(L("打开日志目录", "Open log folder"), GUILayout.Width(160f)))
            {
                try { Application.OpenURL("file://" + Application.persistentDataPath); } catch { }
            }
            GUILayout.FlexibleSpace();
            if (GUILayout.Button(L("关闭", "Close"), GUILayout.Width(120f)))
            {
                _visible = false;
                SonnetStartupFailure.Dismiss();
            }
            GUILayout.EndHorizontal();
            GUILayout.Space(6f);
        }
    }
}
