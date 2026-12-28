using System;
using System.Threading;
using System.Threading.Tasks;
using BitLakeLab.Cav.Runtime;
using UnityEngine;
using UnityEngine.Events;

namespace BitLakeLab.Cav.Unity
{
    /// <summary>Where a model computes.</summary>
    public enum CavDevice
    {
        /// <summary>The runtime chooses.</summary>
        Auto,
        /// <summary>The processor: leaves the GPU to the game.</summary>
        Cpu,
        /// <summary>The graphics card, shared with the game.</summary>
        Gpu,
    }

    /// <summary>A model of the scene, made ready and kept in memory: <see cref="CavChat"/> and
    /// <see cref="CavDecision"/> talk to it. Several may share a data folder, and so a runtime.</summary>
    [AddComponentMenu("CAV Runtime/CAV Runtime")]
    [DisallowMultipleComponent]
    public class CavRuntimeBehaviour : MonoBehaviour
    {
        [Tooltip("The model, by its id in the catalog.")]
        [SerializeField] private string model = "smollm-135m";
        [Tooltip("A model pack in Assets/StreamingAssets that holds the model (Tools > CAV Runtime > Build Model Pack). Empty: the model is downloaded the first time.")]
        [SerializeField] private string modelPack = "";
        [Tooltip("Load the model when the scene starts. Otherwise, when it is first used.")]
        [SerializeField] private bool loadOnStart = true;
        [Tooltip("Keep this object, and the model in memory, when the scene changes.")]
        [SerializeField] private bool surviveSceneChanges;
        [Header("Computing")]
        [SerializeField] private CavDevice device = CavDevice.Auto;
        [Tooltip("CPU threads; 0 leaves it to the runtime.")]
        [Min(0)] [SerializeField] private int threads;
        [Tooltip("Context length in tokens; 0 for the model's own.")]
        [Min(0)] [SerializeField] private int context;
        [Header("Events")]
        [SerializeField] private UnityEvent<float> onProgress = new UnityEvent<float>();
        [SerializeField] private UnityEvent onReady = new UnityEvent();
        [SerializeField] private UnityEvent<string> onError = new UnityEvent<string>();

        /// <summary>The model, by its id in the catalog. Set it before it loads.</summary>
        public string Model { get => model; set => model = value; }
        /// <summary>The model pack in StreamingAssets, or empty. Set it before it loads.</summary>
        public string ModelPack { get => modelPack; set => modelPack = value; }
        /// <summary>Where the model computes. Set it before it loads.</summary>
        public CavDevice Device { get => device; set => device = value; }
        /// <summary>Whether the model loads when the scene starts.</summary>
        public bool LoadOnStart { get => loadOnStart; set => loadOnStart = value; }

        /// <summary>For what the inspector does not show: a catalog or a source of your own, another folder. Set it before it loads.</summary>
        public CavRuntimeOptions Options { get; set; } = new CavRuntimeOptions();

        /// <summary>The runtime, once <see cref="IsReady"/>.</summary>
        public CavRuntime Runtime { get; private set; }
        /// <summary>True when the model is in memory.</summary>
        public bool IsReady { get; private set; }
        /// <summary>The share of the current step done while it loads, 0 to 1.</summary>
        public UnityEvent<float> OnProgress => onProgress;
        /// <summary>The model is in memory.</summary>
        public UnityEvent OnReady => onReady;
        /// <summary>It could not be made ready, and why.</summary>
        public UnityEvent<string> OnError => onError;
        /// <summary>Each step while it loads, with its name and bytes.</summary>
        public event Action<CavProgress> Progressed;

        private readonly CancellationTokenSource _destroyed = new CancellationTokenSource();
        private Task<CavRuntime> _loading;

        /// <summary>Stops when the object is destroyed.</summary>
        internal CancellationToken Destroyed => _destroyed.Token;

        private void Awake()
        {
            if (surviveSceneChanges) DontDestroyOnLoad(gameObject);
        }

        private void Start()
        {
            // LoadAsync reports the error through OnError.
            if (loadOnStart) _ = LoadAsync().ContinueWith(t => t.Exception, TaskContinuationOptions.OnlyOnFaulted);
        }

        private void OnDestroy()
        {
            IsReady = false;
            _destroyed.Cancel();
            CavUnity.Release(Runtime);
            Runtime = null;
        }

        /// <summary>Makes the model ready, once: every caller gets the same task. After an error, a new call tries again.
        /// Destroying the object cancels it.</summary>
        public Task<CavRuntime> LoadAsync()
        {
            if (_loading == null || _loading.IsFaulted || _loading.IsCanceled) _loading = Load();
            return _loading;
        }

        private async Task<CavRuntime> Load()
        {
            CavRuntime runtime = null;
            var ct = _destroyed.Token;
            try
            {
                ct.ThrowIfCancellationRequested();
                var options = Options;
                if (!string.IsNullOrEmpty(modelPack))
                    options = new CavRuntimeOptions
                    {
                        DataDirectory = await CavUnity.InstallPackAsync(modelPack, p => Report(new CavProgress(model, "unpack", (long)(p * 1000), 1000)), ct),
                        Catalog = options.Catalog,
                        Extra = options.Extra,
                    };
                runtime = await CavUnity.AcquireAsync(options);
                ct.ThrowIfCancellationRequested();
                await runtime.EnsureAsync(model, Report, new EnsureOptions
                {
                    Device = device == CavDevice.Auto ? null : device == CavDevice.Gpu ? "gpu" : "cpu",
                    Threads = threads > 0 ? threads : (int?)null,
                    Context = context > 0 ? context : (int?)null,
                }, ct);
                ct.ThrowIfCancellationRequested();
                Runtime = runtime;
                IsReady = true;
            }
            catch (Exception e)
            {
                CavUnity.Release(runtime);
                // Whoever destroyed the object is not told that it stopped.
                if (ct.IsCancellationRequested) throw new OperationCanceledException(ct);
                Debug.LogError("CAV Runtime: " + model + ": " + e.Message, this);
                onError.Invoke(e.Message);
                throw;
            }
            onReady.Invoke();
            return runtime;
        }

        private void Report(CavProgress p)
        {
            if (_destroyed.IsCancellationRequested) return;
            Progressed?.Invoke(p);
            onProgress.Invoke(p.Fraction);
        }
    }
}
