// The few declarations of UnityEditor and of the Test Framework this package uses beside BuildStubs.cs, so the compiler checks
// the package's editor code without an editor. No reference assemblies of UnityEditor are published; these
// signatures are those of github.com/Unity-Technologies/UnityCsReference (2022.3, 6000.0 and 6000.7).
using System;
using System.Collections;
using UnityEngine;

namespace UnityEditor
{
    [AttributeUsage(AttributeTargets.Method)] public class InitializeOnLoadMethodAttribute : Attribute { }
    [AttributeUsage(AttributeTargets.Method, AllowMultiple = true)] public sealed class MenuItem : Attribute { public MenuItem(string itemName) { } }
    public static class AssemblyReloadEvents { public delegate void AssemblyReloadCallback(); public static event AssemblyReloadCallback beforeAssemblyReload { add { } remove { } } }
    public static class EditorApplication
    {
        public delegate void CallbackFunction();
        public static CallbackFunction delayCall;
        public static event Action quitting { add { } remove { } }
    }
    public class EditorWindow : ScriptableObject
    {
        public Vector2 minSize { get; set; }
        public static T GetWindow<T>(bool utility, string title) where T : EditorWindow => null;
        public void Repaint() { }
    }
    public enum MessageType { None, Info, Warning, Error }
    public static class EditorStyles { public static GUIStyle wordWrappedLabel => null; }
    public static class EditorGUILayout
    {
        public static void HelpBox(string message, MessageType type) { }
        public static string TextField(GUIContent label, string text, params GUILayoutOption[] options) => text;
        public static string TextField(string label, string text, params GUILayoutOption[] options) => text;
        public static void LabelField(string label, GUIStyle style, params GUILayoutOption[] options) { }
        public class HorizontalScope : GUI.Scope { public HorizontalScope(params GUILayoutOption[] options) { } public override void CloseScope() { } }
        public static Rect GetControlRect(params GUILayoutOption[] options) => default;
    }
    public static class EditorUtility { public static string OpenFolderPanel(string title, string folder, string defaultName) => ""; }
    public static class EditorGUI
    {
        public static void ProgressBar(Rect position, float value, string text) { }
        public class DisabledScope : GUI.Scope { public DisabledScope(bool disabled) { } public override void CloseScope() { } }
    }
}

namespace UnityEngine.TestTools
{
    [AttributeUsage(AttributeTargets.Method)] public class UnityTestAttribute : NUnit.Framework.TestAttribute { }
    [AttributeUsage(AttributeTargets.Method)] public class UnityTearDownAttribute : Attribute { }
}
#if UNITY_IOS
// The modules on NuGet are those of a desktop player.
namespace UnityEngine.iOS { public sealed class Device { public static void SetNoBackupFlag(string path) { } } }
#endif
