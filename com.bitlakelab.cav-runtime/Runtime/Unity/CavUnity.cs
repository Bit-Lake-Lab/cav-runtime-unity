using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using BitLakeLab.Cav.Runtime;
using UnityEngine;
using UnityEngine.Networking;

namespace BitLakeLab.Cav.Unity
{
    /// <summary>What ties the runtime to Unity: the player's data folder, one runtime shared by all the
    /// components that use the same folder, and closing them all when the game ends.</summary>
    public static class CavUnity
    {
        private static readonly TimeSpan CloseTimeout = TimeSpan.FromSeconds(10);
        private static readonly Dictionary<string, Shared> Runtimes = new Dictionary<string, Shared>();

        private sealed class Shared
        {
            public Task<CavRuntime> Opening;
            public int Users;
        }

        /// <summary>Where models are kept unless told otherwise: cav-runtime in Application.persistentDataPath.</summary>
        public static string DataDirectory { get; private set; }

#if UNITY_EDITOR
        [UnityEditor.InitializeOnLoadMethod]
        private static void InitializeEditor()
        {
            SetUp();
            // A thread inside the native library while Unity throws the scripts away would hang or crash the editor.
            UnityEditor.AssemblyReloadEvents.beforeAssemblyReload += CloseAll;
            UnityEditor.EditorApplication.quitting += CloseAll;
        }
#endif

        // Also with "Reload Domain" off in the play mode options, when statics outlive a play session.
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void Initialize()
        {
            SetUp();
            Runtimes.Clear();
            Application.quitting -= CloseAll;
            Application.quitting += CloseAll;
        }

        private static void SetUp()
        {
            DataDirectory = Path.Combine(Application.persistentDataPath, "cav-runtime");
            CavRuntime.DefaultDataDirectory = DataDirectory;
        }

        /// <summary>Closes every open runtime, stopping what they are doing. Unity calls it when the game quits or leaves play mode.</summary>
        public static void CloseAll()
        {
            Runtimes.Clear();
            try
            {
                if (!CavRuntime.CloseAll(CloseTimeout))
                    Debug.LogWarning("CAV Runtime: a call was still running after " + CloseTimeout.TotalSeconds + " s; it was left to end by itself.");
            }
            catch (Exception e) { Debug.LogException(e); }
        }

        /// <summary>The runtime of <paramref name="options"/>' data folder, opened if it is not open yet. Give it back with
        /// <see cref="Release"/>: it closes with its last user. The options of the first user count. Call it on the main thread.</summary>
        public static async Task<CavRuntime> AcquireAsync(CavRuntimeOptions options)
        {
            var key = Key(options);
            if (!Runtimes.TryGetValue(key, out var shared))
            {
                shared = new Shared();
                Runtimes[key] = shared;
                shared.Opening = OpenAsync(options, key);
            }
            shared.Users++;
            try { return await shared.Opening; }
            catch
            {
                if (Runtimes.TryGetValue(key, out var now) && now == shared) Runtimes.Remove(key);
                throw;
            }
        }

        private static readonly Dictionary<string, Task> Closing = new Dictionary<string, Task>();

        private static async Task<CavRuntime> OpenAsync(CavRuntimeOptions options, string key)
        {
            // The scene before may have just let go of this folder.
            if (Closing.TryGetValue(key, out var closing)) await closing;
            KeepOutOfBackups(key);
            return await CavRuntime.OpenAsync(options);
        }

        /// <summary>Gives back what <see cref="AcquireAsync"/> gave. It does not wait.</summary>
        public static void Release(CavRuntime runtime)
        {
            if (runtime == null || !Runtimes.TryGetValue(runtime.DataDirectory, out var shared)) return;
            if (shared.Opening.Status != TaskStatus.RanToCompletion || shared.Opening.Result != runtime || --shared.Users > 0) return;
            Runtimes.Remove(runtime.DataDirectory);
            Closing[runtime.DataDirectory] = runtime.CloseAsync();
        }

        private static string Key(CavRuntimeOptions options) =>
            Path.GetFullPath(string.IsNullOrEmpty(options.DataDirectory) ? CavRuntime.DefaultDataDirectory : options.DataDirectory);

        /// <summary>Apple refuses apps that put what can be downloaded again in the user's iCloud backup.</summary>
        private static void KeepOutOfBackups(string directory)
        {
#if UNITY_IOS && !UNITY_EDITOR
            Directory.CreateDirectory(directory);
            UnityEngine.iOS.Device.SetNoBackupFlag(directory);
#endif
        }

        /// <summary>Unpacks a model pack of the game (<paramref name="file"/>, in Assets/StreamingAssets) the first time, and
        /// gives the folder to open a runtime on. Later calls find it done. Call it on the main thread.</summary>
        public static async Task<string> InstallPackAsync(string file, Action<float> onProgress = null, CancellationToken ct = default)
        {
            var source = Application.streamingAssetsPath + "/" + file;
            var parent = Path.Combine(DataDirectory, "packs", Path.GetFileNameWithoutExtension(file));
            Directory.CreateDirectory(parent);
            KeepOutOfBackups(parent);
            var progress = onProgress == null ? null : new Progress<float>(onProgress);
            // On Android the file is inside the app's package, where only Unity reads it.
            if (!source.Contains("://")) return await CavModelPack.InstallAsync(source, parent, progress, ct);

            var stamp = Path.Combine(parent, "installed.txt");
            var build = Application.buildGUID;
            if (File.Exists(stamp))
            {
                var lines = File.ReadAllLines(stamp);
                if (lines.Length == 2 && lines[0] == build && Directory.Exists(Path.Combine(parent, lines[1]))) return Path.Combine(parent, lines[1]);
            }
            var copy = Path.Combine(parent, "pack.part");
            try
            {
                using (var get = new UnityWebRequest(source, UnityWebRequest.kHttpVerbGET, new DownloadHandlerFile(copy), null))
                {
                    get.SendWebRequest();
                    while (!get.isDone)
                    {
                        if (ct.IsCancellationRequested) get.Abort();
                        onProgress?.Invoke(get.downloadProgress * 0.5f);
                        await Task.Yield();
                    }
                    ct.ThrowIfCancellationRequested();
                    if (get.result != UnityWebRequest.Result.Success) throw new FileNotFoundException("StreamingAssets/" + file + ": " + get.error);
                }
                var half = onProgress == null ? null : new Progress<float>(p => onProgress(0.5f + p * 0.5f));
                var directory = await CavModelPack.InstallAsync(copy, parent, half, ct);
                File.WriteAllLines(stamp, new[] { build, Path.GetFileName(directory) });
                return directory;
            }
            finally { File.Delete(copy); }
        }
    }

    /// <summary>Audio clips to what the runtime hears, and what it says to audio clips.</summary>
    public static class CavAudio
    {
        /// <summary>A clip that plays this speech.</summary>
        public static AudioClip ToAudioClip(this Speech speech, string name = "speech")
        {
            var samples = CavWav.Decode(speech.Wav, out var channels, out var rate);
            var clip = AudioClip.Create(name, samples.Length / channels, channels, rate, false);
            clip.SetData(samples, 0);
            return clip;
        }

        /// <summary>The clip as a WAV file, for <see cref="CavRuntime.TranscribeAsync"/>. A recording from Microphone.Start is as long
        /// as was asked for: give <paramref name="frames"/> (Microphone.GetPosition) to keep what was recorded.</summary>
        public static byte[] ToWav(this AudioClip clip, int frames = 0)
        {
            var samples = new float[(frames > 0 ? Math.Min(frames, clip.samples) : clip.samples) * clip.channels];
            if (!clip.GetData(samples, 0)) throw new InvalidOperationException("the clip's samples cannot be read: set its Load Type to Decompress On Load");
            return CavWav.Encode(samples, clip.channels, clip.frequency);
        }
    }
}
