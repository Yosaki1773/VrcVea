using System;
using System.Reflection;
using System.Runtime.InteropServices;
using UnityEngine;

namespace ArcPractice.Library
{
    /// <summary>
    /// Cross-platform bridge for strictly separated ZIP picker, Folder picker, Image picker,
    /// and clipboard copy:
    /// - On iOS: invokes native UIDocumentPickerViewController via iOSDocumentPicker.mm (separate ZIP vs Folder).
    /// - In Unity Editor: invokes EditorUtility.OpenFilePanel / OpenFolderPanel via reflection.
    /// </summary>
    public sealed class NativeDocumentPickerBridge : MonoBehaviour
    {
        private static NativeDocumentPickerBridge _instance;
        private Action<string> _pendingCallback;

#if UNITY_IOS && !UNITY_EDITOR
        [DllImport("__Internal")] private static extern void arc_ios_pick_zip_file(string obj, string method);
        [DllImport("__Internal")] private static extern void arc_ios_pick_folder(string obj, string method);
        [DllImport("__Internal")] private static extern void arc_ios_pick_image_file(string obj, string method);
        [DllImport("__Internal")] private static extern void arc_ios_copy_to_clipboard(string text);
#endif

        public static NativeDocumentPickerBridge EnsureInstance()
        {
            if (_instance != null) return _instance;
            var go = new GameObject("NativeDocumentPickerBridge");
            DontDestroyOnLoad(go);
            _instance = go.AddComponent<NativeDocumentPickerBridge>();
            return _instance;
        }

        public static void CopyToClipboard(string text)
        {
            if (string.IsNullOrEmpty(text)) return;
            GUIUtility.systemCopyBuffer = text;
#if UNITY_IOS && !UNITY_EDITOR
            arc_ios_copy_to_clipboard(text);
#endif
        }

        public static void PickZipFile(Action<string> onPicked)
        {
            var bridge = EnsureInstance();
#if UNITY_IOS && !UNITY_EDITOR
            bridge._pendingCallback = onPicked;
            arc_ios_pick_zip_file(bridge.gameObject.name, nameof(OnNativePickerResult));
#else
            string path = TryEditorOpenFilePanel("选择谱面或曲包 ZIP", "", "zip");
            onPicked?.Invoke(path);
#endif
        }

        public static void PickFolder(Action<string> onPicked)
        {
            var bridge = EnsureInstance();
#if UNITY_IOS && !UNITY_EDITOR
            bridge._pendingCallback = onPicked;
            arc_ios_pick_folder(bridge.gameObject.name, nameof(OnNativePickerResult));
#else
            string path = TryEditorOpenFolderPanel("选择整包或单曲文件夹", "");
            onPicked?.Invoke(path);
#endif
        }

        public static void PickImageFile(Action<string> onPicked)
        {
            var bridge = EnsureInstance();
#if UNITY_IOS && !UNITY_EDITOR
            bridge._pendingCallback = onPicked;
            arc_ios_pick_image_file(bridge.gameObject.name, nameof(OnNativePickerResult));
#else
            string path = TryEditorOpenFilePanel("选择曲包封面图片 (PNG/JPG)", "", "png,jpg,jpeg");
            onPicked?.Invoke(path);
#endif
        }

        // Invoked by iOS UnitySendMessage
        public void OnNativePickerResult(string path)
        {
            var cb = _pendingCallback;
            _pendingCallback = null;
            cb?.Invoke(string.IsNullOrEmpty(path) ? null : path);
        }

        private static string TryEditorOpenFilePanel(string title, string directory, string extension)
        {
#if UNITY_EDITOR
            try
            {
                var t = Type.GetType("UnityEditor.EditorUtility, UnityEditor");
                var m = t?.GetMethod("OpenFilePanel", BindingFlags.Public | BindingFlags.Static, null,
                    new[] { typeof(string), typeof(string), typeof(string) }, null);
                return m?.Invoke(null, new object[] { title, directory, extension }) as string;
            }
            catch { return null; }
#else
            return null;
#endif
        }

        private static string TryEditorOpenFolderPanel(string title, string folder)
        {
#if UNITY_EDITOR
            try
            {
                var t = Type.GetType("UnityEditor.EditorUtility, UnityEditor");
                var m = t?.GetMethod("OpenFolderPanel", BindingFlags.Public | BindingFlags.Static, null,
                    new[] { typeof(string), typeof(string), typeof(string) }, null);
                return m?.Invoke(null, new object[] { title, folder, "" }) as string;
            }
            catch { return null; }
#else
            return null;
#endif
        }
    }
}
