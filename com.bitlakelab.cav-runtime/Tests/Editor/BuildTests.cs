using System.IO;
using System.Xml;
using NUnit.Framework;
using UnityEditor;

namespace BitLakeLab.Cav.Unity.Editor.Tests
{
    public class BuildTests
    {
        [Test]
        public void AndroidGetsTheInternetPermissionOnce()
        {
            var manifest = new XmlDocument();
            manifest.LoadXml("<manifest xmlns:android=\"http://schemas.android.com/apk/res/android\"><application /></manifest>");
            Assert.IsTrue(CavBuild.AddInternet(manifest));
            StringAssert.Contains("<uses-permission android:name=\"android.permission.INTERNET\"", manifest.OuterXml);
            Assert.IsFalse(CavBuild.AddInternet(manifest));
        }

        [Test]
        public void BuildsThatCannotWorkAreReported()
        {
            Assert.IsNull(CavBuild.Check(BuildTarget.StandaloneWindows64, AndroidArchitecture.None, ""));
            Assert.IsNull(CavBuild.Check(BuildTarget.Android, AndroidArchitecture.ARM64, ""));
            StringAssert.Contains("ARM64", CavBuild.Check(BuildTarget.Android, AndroidArchitecture.ARM64 | AndroidArchitecture.ARMv7, ""));
            Assert.IsNull(CavBuild.Check(BuildTarget.iOS, AndroidArchitecture.None, "15.0"));
            StringAssert.Contains("15", CavBuild.Check(BuildTarget.iOS, AndroidArchitecture.None, "13.0"));
            StringAssert.Contains("not supported", CavBuild.Check(BuildTarget.WebGL, AndroidArchitecture.None, ""));
        }

        [Test]
        public void TheLinkerFileIsFound()
        {
            var file = new CavBuild().GenerateAdditionalLinkXmlFile(null, null);
            StringAssert.Contains("BitLakeLab.Cav.Runtime", File.ReadAllText(file));
        }
    }
}
