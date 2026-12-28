// The few declarations of UnityEditor and of the Test Framework this package uses, so the compiler checks
// the package's editor code without an editor. No reference assemblies of UnityEditor are published; these
// signatures are those of github.com/Unity-Technologies/UnityCsReference (2022.3, 6000.0 and 6000.7).
using System;
using System.Linq;

namespace UnityEditor
{
    public enum BuildTarget { StandaloneOSX = 2, StandaloneWindows = 5, iOS = 9, Android = 13, StandaloneWindows64 = 19, WebGL = 20, StandaloneLinux64 = 24 }
    [Flags] public enum AndroidArchitecture : uint { None = 0, ARMv7 = 1, ARM64 = 2 }
    public static class PlayerSettings
    {
        public static class Android { public static AndroidArchitecture targetArchitectures { get; set; } }
        public static class iOS { public static string targetOSVersionString { get; set; } }
    }
    public static class AssetDatabase
    {
        public static void Refresh() { }
        // What Unity does for the one asset the package looks up: the GUID in its .meta names it.
        public static string GUIDToAssetPath(string guid)
        {
            var root = typeof(AssetDatabase).Assembly.GetCustomAttributes(typeof(System.Reflection.AssemblyMetadataAttribute), false)
                .Cast<System.Reflection.AssemblyMetadataAttribute>().First(a => a.Key == "Package").Value;
            foreach (var meta in System.IO.Directory.GetFiles(root, "*.meta", System.IO.SearchOption.AllDirectories))
                if (System.IO.File.ReadAllText(meta).Contains("guid: " + guid)) return meta.Substring(0, meta.Length - ".meta".Length);
            return "";
        }
    }
}

namespace UnityEditor.Build
{
    public interface IOrderedCallback { int callbackOrder { get; } }
    public interface IPreprocessBuildWithReport : IOrderedCallback { void OnPreprocessBuild(Reporting.BuildReport report); }
    public interface IUnityLinkerProcessor : IOrderedCallback { string GenerateAdditionalLinkXmlFile(Reporting.BuildReport report, UnityLinker.UnityLinkerBuildPipelineData data); }
}

namespace UnityEditor.Build.Reporting
{
    public struct BuildSummary { public BuildTarget platform => default; }
    public sealed class BuildReport { public BuildSummary summary => default; }
}

namespace UnityEditor.UnityLinker { public sealed class UnityLinkerBuildPipelineData { } }
namespace UnityEditor.Android { public interface IPostGenerateGradleAndroidProject : Build.IOrderedCallback { void OnPostGenerateGradleAndroidProject(string path); } }

#if NO_UNITY_ENGINE
namespace UnityEngine { public static class Debug { public static void LogWarning(object message) { } } }
#endif
