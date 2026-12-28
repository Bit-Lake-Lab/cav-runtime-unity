using System;
using System.IO;
using System.Xml;
using UnityEditor;
using UnityEditor.Android;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEditor.UnityLinker;
using UnityEngine;

namespace BitLakeLab.Cav.Unity.Editor
{
    /// <summary>What a build of the game needs of the package: checks before it, the linker's instructions
    /// and Android's network permission.</summary>
    internal sealed class CavBuild : IPreprocessBuildWithReport, IUnityLinkerProcessor, IPostGenerateGradleAndroidProject
    {
        internal const string Package = "com.bitlakelab.cav-runtime";
        private const string LinkXmlGuid = "95f5091ac40f89acb72a60d9ee086cb2";
        private const string Android = "http://schemas.android.com/apk/res/android";
        private const string Internet = "android.permission.INTERNET";

        public int callbackOrder => 0;

        public void OnPreprocessBuild(BuildReport report)
        {
            var problem = Check(report.summary.platform, PlayerSettings.Android.targetArchitectures, PlayerSettings.iOS.targetOSVersionString);
            if (problem != null) Debug.LogWarning("CAV Runtime: " + problem);
        }

        /// <summary>What will not work in a build for this platform, or null.</summary>
        internal static string Check(BuildTarget target, AndroidArchitecture android, string ios)
        {
            switch (target)
            {
                case BuildTarget.StandaloneOSX:
                    return "on macOS the models run on Apple silicon only; on an Intel Mac every call fails with MESH-E-NO-LIBRARY.";
                case BuildTarget.StandaloneWindows64:
                case BuildTarget.StandaloneLinux64:
                    return null;
                case BuildTarget.Android:
                    return android == AndroidArchitecture.ARM64 ? null
                        : "on Android the models run on ARM64 only; on the other architectures of this build every call fails with MESH-E-NO-LIBRARY.";
                case BuildTarget.iOS:
                    return Version.TryParse(ios, out var v) && v.Major >= 15 ? null
                        : "the library is built for iOS 15: set Target minimum iOS Version to 15.0 or later.";
                default:
                    return target + " is not supported: the package is left out of this build.";
            }
        }

        public string GenerateAdditionalLinkXmlFile(BuildReport report, UnityLinkerBuildPipelineData data) =>
            Path.GetFullPath(AssetDatabase.GUIDToAssetPath(LinkXmlGuid));

        public void OnPostGenerateGradleAndroidProject(string path)
        {
            var file = Path.Combine(path, "src", "main", "AndroidManifest.xml");
            if (!File.Exists(file)) return;
            var manifest = new XmlDocument { PreserveWhitespace = true };
            manifest.Load(file);
            if (AddInternet(manifest)) manifest.Save(file);
        }

        /// <summary>Adds the permission models are downloaded with, which Unity does not add for native code. False when it was there.</summary>
        internal static bool AddInternet(XmlDocument manifest)
        {
            var root = manifest.DocumentElement;
            foreach (XmlNode n in root.ChildNodes)
                if (n is XmlElement e && e.Name == "uses-permission" && e.GetAttribute("name", Android) == Internet) return false;
            var permission = manifest.CreateElement("uses-permission");
            permission.SetAttribute("name", Android, Internet);
            root.AppendChild(permission);
            return true;
        }
    }
}
