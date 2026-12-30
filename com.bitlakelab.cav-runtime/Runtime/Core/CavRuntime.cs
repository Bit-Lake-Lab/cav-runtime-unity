using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Runtime.ExceptionServices;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json.Linq;

namespace BitLakeLab.Cav.Runtime
{
    /// <summary>
    /// An open runtime: models made ready on this machine and run on its CPU or GPU.
    /// <code>
    /// using (var rt = await CavRuntime.OpenAsync())
    /// {
    ///     await rt.EnsureAsync("smollm-135m");
    ///     var reply = await rt.ChatAsync("smollm-135m", new ChatRequest("Hello!"), piece => Debug.Log(piece));
    /// }
    /// </code>
    /// No call blocks: each runs on a thread of its own, and several may run at once. What a call
    /// reports while it runs comes back through the caller's SynchronizationContext, so on Unity's
    /// main thread when the call was made there.
    /// </summary>
    public sealed class CavRuntime : IDisposable
    {
        /// <summary>The model catalog Bit Lake Lab's apps use. With it, a model is named by its catalog
        /// id ("smollm-135m", "gemma3-270m-it-qat"...): the runtime downloads it from its publisher
        /// (Ollama, Hugging Face), checks it, converts it on this machine and keeps it.</summary>
        public const string DefaultCatalog = "https://cavchat-api.bitlakelab.com/v1/models/catalog";

        /// <summary>This package's version.</summary>
        public const string Version = "0.1.2";

        // The native engine works on this thread; mobile systems give a secondary thread little stack.
        private const int StackBytes = 8 * 1024 * 1024;

        // Held until disposed, so CloseAll finds them.
        private static readonly HashSet<CavRuntime> Live = new HashSet<CavRuntime>();
        private static readonly List<Task> Opening = new List<Task>();
        private static string _defaultDataDirectory;

        /// <summary>Where models are kept unless the options say otherwise. In Unity,
        /// cav-runtime in Application.persistentDataPath.</summary>
        public static string DefaultDataDirectory
        {
            get => _defaultDataDirectory ?? Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "cav-runtime");
            set => _defaultDataDirectory = value;
        }

        /// <summary>The native library's version (for instance 0.13.0), or null when it does not load here.</summary>
        public static string RuntimeVersion
        {
            get
            {
                try { return Marshal.PtrToStringUTF8(Native.cavs_mesh_version()); }
                catch (Exception e) when (CavRuntimeException.IsLoadFailure(e)) { return null; }
            }
        }

        /// <summary>The configuration the runtime was opened with, tokens left out.</summary>
        public JObject Config { get; }

        /// <summary>Where this runtime keeps its models.</summary>
        public string DataDirectory { get; }

        private readonly object _gate = new object();
        private readonly HashSet<CallState> _calls = new HashSet<CallState>();
        private readonly TaskCompletionSource<bool> _closed =
            new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly bool _catalogOnly;
        private IntPtr _handle;
        private int _active;
        private bool _disposed;

        // ---- opening and closing ---------------------------------------------------------

        /// <summary>Opens a runtime off the calling thread. One data folder serves one open runtime at a time.</summary>
        public static Task<CavRuntime> OpenAsync(CavRuntimeOptions options = null)
        {
            options = options ?? new CavRuntimeOptions();
            lock (Live)
            {
                var task = OnThread(() => new CavRuntime(options));
                Opening.RemoveAll(t => t.IsCompleted);
                Opening.Add(task);
                return task;
            }
        }

        /// <summary>Opens a runtime on the calling thread; <see cref="OpenAsync"/> does it on another.</summary>
        public CavRuntime(CavRuntimeOptions options = null)
        {
            options = options ?? new CavRuntimeOptions();
            var root = Path.GetFullPath(options.Root);
            Directory.CreateDirectory(root);
            DataDirectory = root;
            var source = options.Source;
            if (string.IsNullOrEmpty(source))
            {
                // The runtime needs a source. An unpacked model pack may have converted models here;
                // otherwise an empty folder stands in, and models come from the catalog alone.
                source = Path.Combine(root, "source");
                Directory.CreateDirectory(source);
                _catalogOnly = !File.Exists(Path.Combine(source, "superblock.json"));
            }
            var cfg = new JObject { ["data_dir"] = root, ["source"] = source };
            if (!string.IsNullOrEmpty(options.Catalog)) cfg["catalog"] = options.Catalog;
            if (options.Requires != null && options.Requires.Count > 0) cfg["requires"] = new JArray(options.Requires);
            if (!string.IsNullOrEmpty(options.Gateway)) cfg["gateway"] = options.Gateway;
            Json.Merge(cfg, options.Extra);
            Config = (JObject)cfg.DeepClone();
            Config.Remove("cavs_token");
            Config.Remove("gateway_token");
            if (!string.IsNullOrEmpty(options.Token)) cfg["cavs_token"] = options.Token;
            if (!string.IsNullOrEmpty(options.GatewayToken)) cfg["gateway_token"] = options.GatewayToken;
            try
            {
                _handle = Native.cavs_mesh_open(Native.Utf8(Json.Write(cfg)), out var err);
                if (_handle == IntPtr.Zero) throw CavRuntimeException.FromJson(Native.Take(err));
            }
            catch (Exception e) when (CavRuntimeException.IsLoadFailure(e))
            {
                throw CavRuntimeException.FromLoad(e);
            }
            lock (Live) Live.Add(this);
        }

        /// <summary>True once <see cref="Dispose"/> was called.</summary>
        public bool IsDisposed
        {
            get { lock (_gate) return _disposed; }
        }

        /// <summary>Stops the calls in flight and closes the runtime. It does not wait: with calls still
        /// stopping, the last of them closes it (see <see cref="CloseAsync"/> and <see cref="WaitForClose"/>).
        /// Calling it twice is fine.</summary>
        public void Dispose()
        {
            CallState[] calls;
            bool closeNow;
            lock (_gate)
            {
                if (_disposed) return;
                _disposed = true;
                calls = _calls.ToArray();
                closeNow = _active == 0;
            }
            foreach (var c in calls) c.Cancelled = true;
            if (closeNow) CloseHandle();
        }

        /// <summary>Disposes the runtime and completes once it is closed and its folder is free.</summary>
        public Task CloseAsync()
        {
            Dispose();
            return _closed.Task;
        }

        /// <summary>Disposes the runtime and waits, blocking, until it is closed. A text being written or a
        /// download stops within moments; an embedding or a transcription runs to its end first.
        /// False when <paramref name="timeout"/> passed before.</summary>
        public bool WaitForClose(TimeSpan timeout)
        {
            Dispose();
            return _closed.Task.Wait(timeout);
        }

        /// <summary>Disposes every open runtime and waits for them: what a game does when it quits and the
        /// editor before it reloads its scripts. False when <paramref name="timeout"/> passed before.</summary>
        public static bool CloseAll(TimeSpan timeout)
        {
            var clock = Stopwatch.StartNew();
            Task[] opening;
            CavRuntime[] all;
            lock (Live) opening = Opening.ToArray();
            foreach (var t in opening)
                if (!((IAsyncResult)t).AsyncWaitHandle.WaitOne(Left())) return false;
            lock (Live) all = Live.ToArray();
            foreach (var rt in all) rt.Dispose();
            return Task.WaitAll(all.Select(rt => (Task)rt._closed.Task).ToArray(), Left());

            TimeSpan Left() => timeout > clock.Elapsed ? timeout - clock.Elapsed : TimeSpan.Zero;
        }

        private void CloseHandle()
        {
            IntPtr handle;
            lock (_gate)
            {
                handle = _handle;
                _handle = IntPtr.Zero;
            }
            try { if (handle != IntPtr.Zero) Native.cavs_mesh_close(handle); }
            finally
            {
                lock (Live) Live.Remove(this);
                _closed.TrySetResult(true);
            }
        }

        // ---- calls -----------------------------------------------------------------------

        private static Task<T> OnThread<T>(Func<T> work)
        {
            var done = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
            var thread = new Thread(() =>
            {
                try { done.TrySetResult(work()); }
                catch (Exception e) { done.TrySetException(e); }
            }, StackBytes) { IsBackground = true, Name = "CAV Runtime" };
            thread.Start();
            return done.Task;
        }

        /// <summary>Runs one C call on a thread of its own and parses what it returns.</summary>
        private Task<JObject> Run(Native.PlainCall call, CallState state = null)
        {
            lock (_gate)
            {
                if (_disposed) return Task.FromException<JObject>(new CavRuntimeException(CavRuntimeException.Invalid, "the runtime is closed"));
                _active++;
                if (state != null) _calls.Add(state);
            }
            Task<JObject> task;
            try
            {
                task = OnThread(() =>
                {
                    try
                    {
                        var p = call(_handle, out var err);
                        if (p == IntPtr.Zero) throw CavRuntimeException.FromJson(Native.Take(err));
                        return Json.Parse(Native.Take(p) ?? "{}");
                    }
                    catch (Exception e) when (CavRuntimeException.IsLoadFailure(e))
                    {
                        throw CavRuntimeException.FromLoad(e);
                    }
                    finally
                    {
                        End(state);
                    }
                });
            }
            catch
            {
                // The system had no thread to give.
                End(state);
                throw;
            }
            return task;
        }

        private void End(CallState state)
        {
            bool close;
            lock (_gate)
            {
                if (state != null) _calls.Remove(state);
                close = --_active == 0 && _disposed;
            }
            if (close) CloseHandle();
        }

        private Task<JObject> Run(string text, Native.TextCall call)
        {
            var bytes = Native.Utf8(text);
            return Run((IntPtr h, out IntPtr err) => call(h, bytes, out err));
        }

        /// <summary>Calls one of the functions that take a model and a JSON request.</summary>
        private Task<JObject> Run(string model, JObject request, Native.ModelCall call)
        {
            var name = Native.Utf8(model);
            var body = Native.Utf8(Json.Write(request));
            return Run((IntPtr h, out IntPtr err) => call(h, name, body, out err));
        }

        /// <summary>A call that takes the C callback. <paramref name="onPiece"/> gets each piece on the
        /// call's own thread.</summary>
        private async Task<JObject> Stream(string model, JObject request, Action<CallState, byte[]> onPiece, CancellationToken ct,
            Func<IntPtr, byte[], byte[], Native.Callback, IntPtr, (IntPtr Result, IntPtr Err)> call)
        {
            var name = Native.Utf8(model);
            var body = Native.Utf8(Json.Write(request));
            var state = new CallState(onPiece);
            var pin = GCHandle.Alloc(state);
            try
            {
                using (ct.Register(() => state.Cancelled = true))
                {
                    var user = GCHandle.ToIntPtr(pin);
                    var result = await Run((IntPtr h, out IntPtr err) =>
                    {
                        var (p, e) = call(h, name, body, OnPiece, user);
                        err = e;
                        return p;
                    }, state).ConfigureAwait(false);
                    state.Rethrow();
                    return result;
                }
            }
            catch (CavRuntimeException)
            {
                state.Rethrow();
                throw;
            }
            finally
            {
                state.Over = true;
                pin.Free();
            }
        }

        // One delegate for good: the native side may hold it as long as a call runs.
        private static readonly Native.Callback OnPiece = HandlePiece;

        [MonoPInvokeCallback(typeof(Native.Callback))]
        private static int HandlePiece(IntPtr text, IntPtr user)
        {
            CallState state = null;
            try
            {
                state = GCHandle.FromIntPtr(user).Target as CallState;
                if (state == null || state.Cancelled) return 0;
                state.OnPiece(state, Native.Bytes(text));
                return state.Cancelled ? 0 : 1;
            }
            catch (Exception e)
            {
                state?.Fail(e);
                return 0;
            }
        }

        /// <summary>One call that reports as it goes.</summary>
        private sealed class CallState
        {
            private readonly SynchronizationContext _context = SynchronizationContext.Current;
            private ExceptionDispatchInfo _failure;
            public readonly Action<CallState, byte[]> OnPiece;
            public volatile bool Cancelled;
            public volatile bool Over;

            public CallState(Action<CallState, byte[]> onPiece) { OnPiece = onPiece; }

            /// <summary>Stops the call, which then throws <paramref name="e"/>.</summary>
            public void Fail(Exception e)
            {
                Interlocked.CompareExchange(ref _failure, ExceptionDispatchInfo.Capture(e), null);
                Cancelled = true;
            }

            public void Rethrow() => _failure?.Throw();

            /// <summary>Runs <paramref name="action"/> where the call was made: through its
            /// SynchronizationContext, or here when it had none.</summary>
            public void Report(Action action)
            {
                if (_context == null)
                {
                    action();
                    return;
                }
                _context.Post(_ =>
                {
                    if (Cancelled) return;
                    try { action(); }
                    catch (Exception e)
                    {
                        // The call ended while this waited its turn: nobody is left to tell but the context.
                        if (Over) throw;
                        Fail(e);
                    }
                }, null);
            }
        }

        // ---- models ----------------------------------------------------------------------

        /// <summary>Makes <paramref name="model"/> ready: downloads what is missing, checks it, converts it
        /// and loads it. With the model already here, it only loads it, offline too. Cancelling stops it with a
        /// <see cref="CavRuntimeException"/> whose IsCancelled is true; what was downloaded stays for the next time.</summary>
        public async Task<JObject> EnsureAsync(string model, Action<CavProgress> onProgress = null, EnsureOptions options = null,
            CancellationToken ct = default)
        {
            try
            {
                return await Stream(model, (options ?? new EnsureOptions()).ToJson(), (state, piece) =>
                {
                    if (onProgress == null) return;
                    var p = CavProgress.FromJson(Json.Parse(Encoding.UTF8.GetString(piece)));
                    state.Report(() => onProgress(p));
                }, ct, (h, name, body, callback, user) =>
                {
                    var p = Native.cavs_mesh_ensure_progress(h, name, body, callback, user, out var err);
                    return (p, err);
                }).ConfigureAwait(false);
            }
            catch (CavRuntimeException e) when (e.Code == "MESH-E-NOT-FOUND" && _catalogOnly)
            {
                throw new CavRuntimeException(e.Code, "'" + model + "' is not in the catalog", e);
            }
        }

        /// <summary>The models on this machine.</summary>
        public async Task<IReadOnlyList<InstalledModel>> InstalledAsync()
        {
            var o = await Run(Native.cavs_mesh_installed).ConfigureAwait(false);
            return Json.Array(o["models"]).OfType<JObject>().Select(m => new InstalledModel(m)).ToList();
        }

        /// <summary>The models of the catalog, checked against its signing key; of the source when there is no catalog.</summary>
        public async Task<IReadOnlyList<CatalogModel>> CatalogAsync()
        {
            var o = await CatalogJsonAsync().ConfigureAwait(false);
            return Json.Array(o["models"]).OfType<JObject>().Select(m => new CatalogModel(m)).ToList();
        }

        /// <summary><see cref="CatalogAsync"/>, as the runtime gives it.</summary>
        public Task<JObject> CatalogJsonAsync() =>
            Config["catalog"] != null ? Run(Native.cavs_mesh_sources_catalog) : Run(Native.cavs_mesh_catalog);

        /// <summary>The licence of a catalog model as its publisher writes it, or null.</summary>
        public async Task<string> LicenseAsync(string model) =>
            Json.Text((await Run(model, Native.cavs_mesh_license).ConfigureAwait(false))["text"]);

        /// <summary>Takes the model out of memory and deletes what of it no other model shares. The bytes freed.</summary>
        public async Task<long> RemoveAsync(string model) =>
            Json.Integer((await Run(model, Native.cavs_mesh_remove).ConfigureAwait(false))["bytes_freed"]);

        /// <summary>Takes the model out of memory; its files stay. False when it was not there.</summary>
        public async Task<bool> UnloadAsync(string model) =>
            Json.Flag((await Run(model, Native.cavs_mesh_unload).ConfigureAwait(false))["unloaded"]);

        /// <summary>The runtime's version and engines, and this machine's CPU, GPUs and memory.</summary>
        public Task<JObject> DeviceInfoAsync() => Run(Native.cavs_mesh_device_info);

        /// <summary>A file your <see cref="CavRuntimeOptions.Source"/> publishes beside its models:
        /// {"key", "bytes", "text"}, or "data" (base64) for one that is not UTF-8.</summary>
        public Task<JObject> ReadFileAsync(string key) => Run(key, Native.cavs_mesh_read_file);

        // ---- chat ------------------------------------------------------------------------

        /// <summary>Asks a chat model. <paramref name="onText"/> gets the answer piece by piece as it is
        /// written. Cancelling does not throw: the reply is what there was, with IsCancelled true.</summary>
        public async Task<ChatReply> ChatAsync(string model, ChatRequest request, Action<string> onText = null, CancellationToken ct = default) =>
            new ChatReply(await ChatJsonAsync(model, request.ToJson(), onText, ct).ConfigureAwait(false));

        /// <summary><see cref="ChatAsync"/> with an OpenAI chat request in, and its response out.</summary>
        public Task<JObject> ChatJsonAsync(string model, JObject request, Action<string> onText = null, CancellationToken ct = default)
        {
            var decoder = Encoding.UTF8.GetDecoder();
            return Stream(model, request, (state, piece) =>
            {
                if (onText == null) return;
                // A character may come in two pieces.
                var chars = new char[decoder.GetCharCount(piece, 0, piece.Length, false)];
                if (decoder.GetChars(piece, 0, piece.Length, chars, 0, false) == 0) return;
                var text = new string(chars);
                state.Report(() => onText(text));
            }, ct, (h, name, body, callback, user) =>
            {
                var p = Native.cavs_mesh_chat_stream(h, name, body, callback, user, out var err);
                return (p, err);
            });
        }

        /// <summary>The answer's text as the model writes it, for <c>await foreach</c>. Leaving the loop stops the model.</summary>
        public async IAsyncEnumerable<string> ChatStreamAsync(string model, ChatRequest request, [EnumeratorCancellation] CancellationToken ct = default)
        {
            var pieces = new ConcurrentQueue<string>();
            using (var ready = new SemaphoreSlim(0))
            using (var stop = CancellationTokenSource.CreateLinkedTokenSource(ct))
            {
                var context = SynchronizationContext.Current;
                Task<ChatReply> run;
                // The pieces go to the queue straight from the call's thread, not through the caller's context.
                SynchronizationContext.SetSynchronizationContext(null);
                try
                {
                    run = ChatAsync(model, request, piece =>
                    {
                        pieces.Enqueue(piece);
                        ready.Release();
                    }, stop.Token);
                }
                finally { SynchronizationContext.SetSynchronizationContext(context); }
                var end = run.ContinueWith(_ => ready.Release(), CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
                try
                {
                    while (true)
                    {
                        await ready.WaitAsync();
                        if (!pieces.TryDequeue(out var piece)) break;
                        yield return piece;
                    }
                }
                finally
                {
                    stop.Cancel();
                    await end.ConfigureAwait(false);
                }
                await run;
                ct.ThrowIfCancellationRequested();
            }
        }

        /// <summary>Asks a chat model that calls tools: runs the <see cref="CavTool.Handler"/> of each tool it
        /// asks for, where this was called from, tells it the answer and goes on until it replies in words
        /// (or after <paramref name="maxRounds"/> rounds). The messages exchanged are added to the request.</summary>
        public async Task<ChatReply> ChatWithToolsAsync(string model, ChatRequest request, Action<string> onText = null, int maxRounds = 4,
            CancellationToken ct = default)
        {
            for (var round = 1; ; round++)
            {
                var reply = await ChatAsync(model, request, onText, ct);
                if (reply.ToolCalls.Count == 0 || reply.IsCancelled || round > maxRounds) return reply;
                request.Messages.Add(reply.Message);
                foreach (var call in reply.ToolCalls)
                {
                    var tool = request.Tools.FirstOrDefault(t => t.Name == call.Name);
                    if (tool != null && tool.Handler == null) return reply;
                    ct.ThrowIfCancellationRequested();
                    var answer = tool == null ? "error: there is no tool called " + call.Name : await tool.Handler(call.Arguments);
                    request.Messages.Add(ChatMessage.Tool(call.Id, answer ?? ""));
                }
            }
        }

        /// <summary>Asks the local model, or <paramref name="remote"/> on the gateway when the local answer's
        /// confidence is below <paramref name="threshold"/>.</summary>
        public async Task<ChatReply> ChatOrEscalateAsync(string local, string remote, ChatRequest request, float threshold = 0.5f)
        {
            var there = Native.Utf8(remote);
            return new ChatReply(await Run(local, request.ToJson(), (IntPtr h, byte[] here, byte[] body, out IntPtr err) =>
                Native.cavs_mesh_chat_or_escalate(h, here, there, body, threshold, out err)).ConfigureAwait(false));
        }

        /// <summary>Forgets the context a <see cref="ChatRequest.Session"/> kept. False when there was none.</summary>
        public async Task<bool> ResetSessionAsync(string session) =>
            Json.Flag((await Run(session, Native.cavs_mesh_session_reset).ConfigureAwait(false))["reset"]);

        // ---- decisions, embeddings, speech -----------------------------------------------

        /// <summary>Answers typed questions about a state: a probability for every option, nothing written.
        /// Any chat model of the catalog answers, but the smallest ones little better than by chance: prefer one
        /// made to decide, such as tev1-0.8b.</summary>
        public async Task<DecisionResult> DecideAsync(string model, DecisionRequest request) =>
            new DecisionResult(await DecideJsonAsync(model, request.ToJson()).ConfigureAwait(false));

        /// <summary><see cref="DecideAsync"/>, JSON in and out.</summary>
        public Task<JObject> DecideJsonAsync(string model, JObject request) => Run(model, request, Native.cavs_mesh_decide);

        /// <summary>One vector for each text, to compare meanings with.</summary>
        public async Task<float[][]> EmbedAsync(string model, params string[] texts)
        {
            var o = await EmbedJsonAsync(model, new JObject { ["input"] = new JArray(texts) }).ConfigureAwait(false);
            return Json.Array(o["data"]).OrderBy(d => Json.Integer(d["index"]))
                .Select(d => Json.Array(d["embedding"]).Select(v => (float)Json.Number(v)).ToArray()).ToArray();
        }

        /// <summary><see cref="EmbedAsync"/> with an OpenAI embeddings request in, and its response out.</summary>
        public Task<JObject> EmbedJsonAsync(string model, JObject request) => Run(model, request, Native.cavs_mesh_embed);

        /// <summary>Speech to text, from a WAV file of any rate.</summary>
        public async Task<Transcription> TranscribeAsync(string model, byte[] wav, bool timestamps = false, string language = null)
        {
            var o = new JObject { ["audio"] = new JObject { ["data"] = Convert.ToBase64String(wav) }, ["timestamps"] = timestamps };
            if (!string.IsNullOrEmpty(language)) o["language"] = language;
            return new Transcription(await Run(model, o, Native.cavs_mesh_transcribe).ConfigureAwait(false));
        }

        /// <summary>Text to speech; <paramref name="voice"/> is one of <see cref="Speech.Voices"/>, or null for the model's own.</summary>
        public async Task<Speech> SpeakAsync(string model, string text, string voice = null, float speed = 1f)
        {
            var o = new JObject { ["input"] = text, ["speed"] = (decimal)speed };
            if (!string.IsNullOrEmpty(voice)) o["voice"] = voice;
            return new Speech(await Run(model, o, Native.cavs_mesh_speak).ConfigureAwait(false));
        }

        /// <summary>Interactive segmentation: an image and the points or strokes on it, as cavs_mesh.h describes.</summary>
        public Task<JObject> SegmentAsync(string model, JObject request) => Run(model, request, Native.cavs_mesh_segment);

        /// <summary>Runs a tensor model: {"x": {"dtype": "f32", "shape": [...], "data": [...]}}.</summary>
        public Task<JObject> InferAsync(string model, JObject inputs) => Run(model, inputs, Native.cavs_mesh_infer);
    }
}
