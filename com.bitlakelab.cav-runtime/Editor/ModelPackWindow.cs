using System;
using System.IO;
using System.Linq;
using System.Threading;
using BitLakeLab.Cav.Runtime;
using UnityEditor;
using UnityEngine;

namespace BitLakeLab.Cav.Unity.Editor
{
    /// <summary>Tools &gt; CAV Runtime &gt; Build Model Pack: models downloaded and converted here, and
    /// written to one file in StreamingAssets that ships with the game.</summary>
    internal sealed class ModelPackWindow : EditorWindow
    {
        [SerializeField] private string models = "smollm-135m";
        [SerializeField] private string converted = "";
        [SerializeField] private string file = "npc" + CavModelPack.Extension;
        private CancellationTokenSource _building;
        private CavProgress _progress;
        private string _message = "";

        [MenuItem("Tools/CAV Runtime/Build Model Pack...")]
        private static void Open() => GetWindow<ModelPackWindow>(true, "Model Pack").minSize = new Vector2(420, 260);

        [MenuItem("Tools/CAV Runtime/Check Installation")]
        private static async void Check()
        {
            var directory = Path.Combine(Path.GetTempPath(), "cav-runtime-check-" + Guid.NewGuid().ToString("N"));
            try
            {
                using (var rt = await CavRuntime.OpenAsync(new CavRuntimeOptions { DataDirectory = directory }))
                    Debug.Log("CAV Runtime for Unity " + CavRuntime.Version + ", runtime " + CavRuntime.RuntimeVersion + "\n" + await rt.DeviceInfoAsync());
            }
            catch (CavRuntimeException e) { Debug.LogError("CAV Runtime: " + e.Message); }
            finally
            {
                if (Directory.Exists(directory)) Directory.Delete(directory, true);
            }
        }

        private void OnGUI()
        {
            EditorGUILayout.HelpBox("Downloads and converts the models on this computer and writes them to one file in Assets/StreamingAssets. " +
                "Name it in the Model Pack field of the CAV Runtime component: players then need no download.\n" +
                "All the models in the folder of converted ones go in the pack, not only those you name.\n" +
                "You distribute the models: read their licences first.", MessageType.Info);
            using (new EditorGUI.DisabledScope(_building != null))
            {
                models = EditorGUILayout.TextField(new GUIContent("Models", "Catalog ids, or the names you converted models with, separated by commas."), models);
                using (new EditorGUILayout.HorizontalScope())
                {
                    converted = EditorGUILayout.TextField(new GUIContent("Converted Models", "The folder CavChat's Model converter wrote, the one with superblock.json. Empty: catalog models only."), converted);
                    // Once this drawing is over: the panel stops it half way.
                    if (GUILayout.Button("Choose...", GUILayout.Width(80))) EditorApplication.delayCall += ChooseConverted;
                }
                file = EditorGUILayout.TextField("File", file);
            }
            if (_building == null)
            {
                if (GUILayout.Button("Build")) Build();
            }
            else
            {
                EditorGUI.ProgressBar(EditorGUILayout.GetControlRect(), _progress.Fraction, _progress.ToString());
                if (GUILayout.Button("Cancel")) _building.Cancel();
            }
            EditorGUILayout.LabelField(_message, EditorStyles.wordWrappedLabel);
        }

        private void ChooseConverted()
        {
            var chosen = EditorUtility.OpenFolderPanel("Converted models", converted, "");
            if (string.IsNullOrEmpty(chosen)) return;
            converted = chosen;
            GUI.FocusControl(null);
            Repaint();
        }

        private void OnDisable() => _building?.Cancel();

        private async void Build()
        {
            var ids = models.Split(',').Select(m => m.Trim()).Where(m => m.Length > 0).ToArray();
            var target = Path.Combine(Application.streamingAssetsPath, file);
            _message = "";
            using (_building = new CancellationTokenSource())
            {
                try
                {
                    // Under Library: kept between builds, and never in version control.
                    await CavModelPack.BuildAsync(ids, target, Path.GetFullPath("Library/CavRuntime/pack"),
                        new CavRuntimeOptions { Source = converted.Trim() }, p =>
                    {
                        _progress = p;
                        Repaint();
                    }, _building.Token);
                    AssetDatabase.Refresh();
                    _message = "Built " + file + ": " + new FileInfo(target).Length / 1000000 + " MB.";
                }
                catch (Exception e) when (e is OperationCanceledException || e is CavRuntimeException c && c.IsCancelled) { _message = "Cancelled."; }
                catch (Exception e)
                {
                    _message = e.Message;
                    Debug.LogException(e);
                }
                finally { _building = null; }
            }
            Repaint();
        }
    }
}
