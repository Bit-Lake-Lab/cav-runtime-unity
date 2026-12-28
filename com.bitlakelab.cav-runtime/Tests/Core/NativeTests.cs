using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json.Linq;
using NUnit.Framework;

namespace BitLakeLab.Cav.Runtime.Tests
{
    /// <summary>
    /// The real library and a real model: smollm-135m (92 MB, downloaded the first time), or the one
    /// CAV_RUNTIME_TEST_MODEL names; "none" skips these. CAV_RUNTIME_TEST_DATA keeps its folder between
    /// runs. CAV_RUNTIME_TEST_CONVERTED and CAV_RUNTIME_TEST_CONVERTED_MODEL name a folder of converted models
    /// and one in it. CAV_RUNTIME_TEST_SPEECH and CAV_RUNTIME_TEST_ASR name models for speech, skipped without them.
    /// </summary>
    public class NativeTests
    {
        private static readonly string Model = Env("CAV_RUNTIME_TEST_MODEL") ?? "smollm-135m";
        private static readonly string Data = Env("CAV_RUNTIME_TEST_DATA") ?? Path.Combine(Path.GetTempPath(), "cav-runtime-tests");
        private static string ModelDir => Path.Combine(Data, "models");

        private static string Env(string name)
        {
            var v = Environment.GetEnvironmentVariable(name);
            return string.IsNullOrEmpty(v) ? null : v;
        }

        /// <summary>Runs an async test off the editor's main thread, with a limit: a hang is a failure.</summary>
        private static void Run(Func<Task> test, int seconds = 300)
        {
            var task = Task.Run(test);
            if (Task.WhenAny(task, Task.Delay(TimeSpan.FromSeconds(seconds))).GetAwaiter().GetResult() != task)
                Assert.Fail("still running after " + seconds + " s");
            task.GetAwaiter().GetResult();
        }

        private static async Task<CavRuntimeException> Fails(Func<Task> call)
        {
            try { await call(); }
            catch (CavRuntimeException e) { return e; }
            Assert.Fail("it did not fail");
            return null;
        }

        private static string Fresh(string name)
        {
            var dir = Path.Combine(Data, name);
            if (Directory.Exists(dir)) Directory.Delete(dir, true);
            return dir;
        }

        private static async Task WithModel(Func<CavRuntime, Task> test)
        {
            if (Model == "none") Assert.Ignore("CAV_RUNTIME_TEST_MODEL is none");
            var rt = await CavRuntime.OpenAsync(new CavRuntimeOptions { DataDirectory = ModelDir });
            try
            {
                await rt.EnsureAsync(Model);
                await test(rt);
            }
            finally { await rt.CloseAsync(); }
        }

        private static ChatRequest Story() => new ChatRequest("Tell me a long story about a dragon.") { MaxTokens = 400, Temperature = 0 };

        [Test]
        public void OpenCallAndClose() => Run(async () =>
        {
            StringAssert.StartsWith("0.", CavRuntime.RuntimeVersion);
            var dir = Fresh("open");
            var rt = await CavRuntime.OpenAsync(new CavRuntimeOptions { DataDirectory = dir });
            Assert.AreEqual(CavRuntime.RuntimeVersion, (string)(await rt.DeviceInfoAsync())["version"]);
            Assert.AreEqual(0, (await rt.InstalledAsync()).Count);
            // The folder is this runtime's while it is open, and free once it is closed.
            await rt.CloseAsync();
            rt.Dispose();
            Assert.IsTrue(rt.IsDisposed);
            Assert.AreEqual("MESH-E-INVALID", (await Fails(() => rt.InstalledAsync())).Code);
            using (new CavRuntime(new CavRuntimeOptions { DataDirectory = dir })) { }
        });

        [Test]
        public void BadConfigurationIsRefused() => Run(async () =>
        {
            var e = await Fails(() => CavRuntime.OpenAsync(new CavRuntimeOptions
            {
                DataDirectory = Fresh("bad"),
                Extra = new JObject { ["requires"] = "not a list" },
            }));
            StringAssert.Contains("config", e.Message);
        });

        [Test]
        public void UnknownModelIsNotFound() => Run(async () =>
        {
            using (var rt = new CavRuntime(new CavRuntimeOptions { DataDirectory = Fresh("unknown") }))
                Assert.AreEqual("MESH-E-NOT-FOUND", (await Fails(() => rt.EnsureAsync("no-such-model-anywhere"))).Code);
        });

        [Test]
        public void EnsureReportsAndListsAndCancels() => Run(() => WithModel(async rt =>
        {
            var steps = new ConcurrentQueue<CavProgress>();
            await rt.UnloadAsync(Model);
            await rt.EnsureAsync(Model, steps.Enqueue);
            Assert.AreEqual("load", steps.Last().Phase);
            var here = (await rt.InstalledAsync()).Single(m => m.Name == Model);
            Assert.IsTrue(here.Loaded);
            Assert.Greater(here.BytesOnDisk, 1000000);
            Assert.IsTrue((await rt.CatalogAsync()).Single(m => m.Id == Model).Installed);
            Assert.IsNotEmpty(await rt.LicenseAsync(Model));

            await rt.UnloadAsync(Model);
            using (var stop = new CancellationTokenSource())
            {
                stop.Cancel();
                Assert.IsTrue((await Fails(() => rt.EnsureAsync(Model, null, null, stop.Token))).IsCancelled);
            }
            // An error in the caller's own callback stops the call and is what it throws.
            try
            {
                await rt.EnsureAsync(Model, _ => throw new InvalidOperationException("mine"));
                Assert.Fail("it did not throw");
            }
            catch (InvalidOperationException e) { Assert.AreEqual("mine", e.Message); }
        }));

        [Test]
        public void ChatStreamsWhatItReturns() => Run(() => WithModel(async rt =>
        {
            var pieces = new ConcurrentQueue<string>();
            var reply = await rt.ChatAsync(Model, new ChatRequest("Say hello.") { MaxTokens = 24, Temperature = 0 }, pieces.Enqueue);
            Assert.IsNotEmpty(reply.Text);
            Assert.AreEqual(reply.Text, string.Concat(pieces));
            Assert.Greater(pieces.Count, 1);
            Assert.IsNotNull(reply.Raw["mesh"]);
        }));

        [Test]
        public void ChatCancels() => Run(() => WithModel(async rt =>
        {
            using (var stop = new CancellationTokenSource())
            {
                var n = 0;
                var reply = await rt.ChatAsync(Model, Story(), _ => { if (++n == 3) stop.Cancel(); }, stop.Token);
                Assert.IsTrue(reply.IsCancelled);
                Assert.AreEqual(3, n);
            }
            var pieces = new List<string>();
            await foreach (var piece in rt.ChatStreamAsync(Model, Story()))
            {
                pieces.Add(piece);
                if (pieces.Count == 2) break;
            }
            Assert.AreEqual(2, pieces.Count);
            Assert.AreEqual((await rt.ChatAsync(Model, new ChatRequest("Hi") { MaxTokens = 9, Temperature = 0 })).Text,
                string.Concat(await Collect(rt.ChatStreamAsync(Model, new ChatRequest("Hi") { MaxTokens = 9, Temperature = 0 }))));
        }));

        private static async Task<List<string>> Collect(IAsyncEnumerable<string> pieces)
        {
            var all = new List<string>();
            await foreach (var p in pieces) all.Add(p);
            return all;
        }

        [Test]
        public void SessionsKeepTheContext() => Run(() => WithModel(async rt =>
        {
            var request = new ChatRequest(ChatMessage.System("You are a guard at the castle gate."), ChatMessage.User("Who are you?"))
            {
                MaxTokens = 12, Temperature = 0, Session = "guard",
            };
            var first = await rt.ChatAsync(Model, request);
            request.Messages.Add(first.Message);
            request.Messages.Add(ChatMessage.User("Open the gate."));
            var second = await rt.ChatAsync(Model, request);
            Assert.Greater((int)second.Raw["mesh"]["timings"]["reused_tokens"], 0);
            Assert.IsTrue(await rt.ResetSessionAsync("guard"));
            Assert.IsFalse(await rt.ResetSessionAsync("guard"));
        }));

        [Test]
        public void SeveralCallsAtOnce() => Run(() => WithModel(async rt =>
        {
            var replies = await Task.WhenAll(Enumerable.Range(0, 3).Select(i =>
                rt.ChatAsync(Model, new ChatRequest("Count to " + (i + 3)) { MaxTokens = 10, Temperature = 0 })));
            Assert.IsTrue(replies.All(r => r.Text.Length > 0));
        }));

        /// <summary>What the editor's script reload and a game that quits rely on.</summary>
        [Test]
        public void ClosingStopsACallHalfWay() => Run(() => WithModel(async outer =>
        {
            await outer.CloseAsync();
            var rt = new CavRuntime(new CavRuntimeOptions { DataDirectory = ModelDir });
            await rt.EnsureAsync(Model);
            var writing = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            var n = 0;
            var chat = rt.ChatAsync(Model, Story(), _ => { n++; writing.TrySetResult(true); });
            await writing.Task;
            var clock = Stopwatch.StartNew();
            Assert.IsTrue(CavRuntime.CloseAll(TimeSpan.FromSeconds(20)));
            Assert.Less(clock.ElapsedMilliseconds, 5000);
            Assert.IsTrue((await chat).IsCancelled);
            Assert.Less(n, 390);
            Assert.AreEqual("MESH-E-INVALID", (await Fails(() => rt.ChatAsync(Model, Story()))).Code);
            // And the folder can be opened again at once.
            using (new CavRuntime(new CavRuntimeOptions { DataDirectory = ModelDir })) { }
        }));

        /// <summary>A main thread that never waits: every callback and continuation runs on it.</summary>
        [Test]
        public void CallbacksComeBackToTheCallersContext() => Run(() => WithModel(rt =>
        {
            var done = new TaskCompletionSource<bool>();
            var main = new Thread(() =>
            {
                var loop = new Loop();
                SynchronizationContext.SetSynchronizationContext(loop);
                var me = Thread.CurrentThread.ManagedThreadId;
                async Task Body()
                {
                    var pieces = "";
                    var reply = await rt.ChatAsync(Model, new ChatRequest("Say hello.") { MaxTokens = 16, Temperature = 0 }, p =>
                    {
                        Assert.AreEqual(me, Thread.CurrentThread.ManagedThreadId);
                        pieces += p;
                    });
                    Assert.AreEqual(me, Thread.CurrentThread.ManagedThreadId);
                    // Every piece was handed over before the answer.
                    Assert.AreEqual(reply.Text, pieces);
                    await foreach (var _ in rt.ChatStreamAsync(Model, new ChatRequest("Hi") { MaxTokens = 4 }))
                        Assert.AreEqual(me, Thread.CurrentThread.ManagedThreadId);
                    Assert.AreSame(loop, SynchronizationContext.Current);
                    try
                    {
                        await rt.ChatAsync(Model, Story(), _ => throw new InvalidOperationException("mine"));
                        Assert.Fail("it did not throw");
                    }
                    catch (InvalidOperationException e) { Assert.AreEqual("mine", e.Message); }
                }
                var body = Body();
                body.ContinueWith(_ => loop.Post(__ => loop.Stop = true, null), TaskScheduler.Default);
                loop.Pump();
                if (body.IsFaulted) done.SetException(body.Exception.InnerExceptions); else done.SetResult(true);
            }) { IsBackground = true };
            main.Start();
            return done.Task;
        }));

        private sealed class Loop : SynchronizationContext
        {
            private readonly BlockingCollection<Action> _queue = new BlockingCollection<Action>();
            public bool Stop;
            public override void Post(SendOrPostCallback d, object state) => _queue.Add(() => d(state));
            public override SynchronizationContext CreateCopy() => this;
            public void Pump() { while (!Stop) _queue.Take()(); }
        }

        [Test]
        public void DecideAnswersEveryQuestion() => Run(() => WithModel(async rt =>
        {
            var options = new[] { "open_gate", "refuse", "call_for_help" };
            var d = await rt.DecideAsync(Model, new DecisionRequest("The player shouts: open the gate or I will burn this castle down!")
                .Choice("action", "What does the guard do?", options)
                .Noul("threat", "Is the player threatening the guard?")
                .Score("anger", "How angry is the player?", "calm", "annoyed", "furious"));
            Assert.AreEqual(3, d.Answers.Count);

            var action = d["action"];
            Assert.AreEqual("choice", action.Type);
            CollectionAssert.AreEquivalent(options, action.Probabilities.Keys);
            Assert.AreEqual(1, action.Probabilities.Values.Sum(), 0.01);
            Assert.AreEqual(action.Probabilities.Values.Max(), action.Probabilities[action.Choice], 1e-9);
            Assert.That(action.Confidence, Is.InRange(0, 1));

            Assert.AreEqual("noul", d["threat"].Type);
            Assert.That(d["threat"].Noul, Is.InRange(0, 1));
            Assert.IsNotNull(d["threat"].Raw["noul"]);

            var anger = d["anger"];
            Assert.AreEqual("score", anger.Type);
            CollectionAssert.AreEquivalent(new[] { "0", "1", "2" }, anger.Probabilities.Keys);
            Assert.AreEqual(anger.Probabilities["1"] + 2 * anger.Probabilities["2"], anger.Score, 0.01);
            Assert.That(anger.Confidence, Is.InRange(0, 1));

            // The state may be JSON, and the same question has the same answer.
            var state = new JObject { ["player"] = "bows", ["gold"] = 5 };
            var once = await rt.DecideAsync(Model, new DecisionRequest(state).Choice("action", "What does the guard do?", options));
            var again = await rt.DecideAsync(Model, new DecisionRequest(state).Choice("action", "What does the guard do?", options));
            Assert.AreEqual(once["action"].Choice, again["action"].Choice);
            TestContext.WriteLine(d.Raw);
        }));

        [Test]
        public void DecideRefusesABadQuestion() => Run(() => WithModel(async rt =>
        {
            var e = await Fails(() => rt.DecideAsync(Model, new DecisionRequest("Hello").Score("anger", "How angry?", "only one level")));
            Assert.AreEqual("MESH-E-INVALID", e.Code);
            StringAssert.Contains("anger", e.Message);
            Assert.AreEqual("MESH-E-INVALID", (await Fails(() => rt.DecideAsync(Model, new DecisionRequest("Hello")))).Code);
        }));

        [Test]
        public void EmbeddingsOrAClearError() => Run(() => WithModel(async rt =>
        {
            try
            {
                var v = await rt.EmbedAsync(Model, "a sword", "a blade");
                Assert.AreEqual(2, v.Length);
                Assert.AreEqual(v[0].Length, v[1].Length);
            }
            catch (CavRuntimeException e) { StringAssert.StartsWith("MESH-E-", e.Code); }
        }));

        [Test]
        public void SpeaksAndHears() => Run(async () =>
        {
            var tts = Env("CAV_RUNTIME_TEST_SPEECH");
            var asr = Env("CAV_RUNTIME_TEST_ASR");
            if (tts == null) Assert.Ignore("set CAV_RUNTIME_TEST_SPEECH");
            using (var rt = new CavRuntime(new CavRuntimeOptions { DataDirectory = ModelDir }))
            {
                await rt.EnsureAsync(tts);
                var said = await rt.SpeakAsync(tts, "The dragon sleeps under the mountain.");
                var samples = CavWav.Decode(said.Wav, out var channels, out var rate);
                Assert.AreEqual(said.SampleRate, rate);
                Assert.Greater(samples.Length, rate * channels / 2);
                Assert.Greater(samples.Max(), 0.01f);
                if (asr == null) return;
                await rt.EnsureAsync(asr);
                var heard = await rt.TranscribeAsync(asr, CavWav.Encode(samples, channels, rate), timestamps: true);
                StringAssert.Contains("dragon", heard.Text.ToLowerInvariant());
                Assert.IsNotEmpty(heard.Words);
            }
        }, 1200);

        [Test]
        public void ToolsAreCalled() => Run(async () =>
        {
            var model = Env("CAV_RUNTIME_TEST_TOOLS");
            if (model == null) Assert.Ignore("set CAV_RUNTIME_TEST_TOOLS");
            using (var rt = new CavRuntime(new CavRuntimeOptions { DataDirectory = ModelDir }))
            {
                await rt.EnsureAsync(model);
                JObject got = null;
                var request = new ChatRequest("Use the tool to open the north door.") { MaxTokens = 400, Temperature = 0 };
                request.Tools.Add(new CavTool("open_door", "Opens a door of the castle.",
                    JObject.Parse("{\"type\":\"object\",\"properties\":{\"door\":{\"type\":\"string\",\"enum\":[\"north\",\"south\"]}},\"required\":[\"door\"]}"),
                    args => { got = args; return Task.FromResult("the door is open"); }));
                var reply = await rt.ChatWithToolsAsync(model, request);
                Assert.AreEqual("north", (string)got["door"]);
                Assert.IsNotEmpty(reply.Text);
            }
        }, 1200);

        /// <summary>A game with its model inside: built here, unpacked there, run with a catalog that cannot be reached.</summary>
        [Test]
        public void ModelPackRunsWithoutANetwork() => Run(async () =>
        {
            if (Model == "none") Assert.Ignore("CAV_RUNTIME_TEST_MODEL is none");
            var file = Path.Combine(Data, "npc" + CavModelPack.Extension);
            await CavModelPack.BuildAsync(new[] { Model }, file, Path.Combine(Data, "pack-work"));
            Assert.AreEqual(new[] { Model }, CavModelPack.Models(file).ToArray());
            var parent = Fresh("player");
            var dir = await CavModelPack.InstallAsync(file, parent);
            Assert.AreEqual(dir, await CavModelPack.InstallAsync(file, parent));
            using (var rt = new CavRuntime(new CavRuntimeOptions { DataDirectory = dir, Catalog = "http://127.0.0.1:9/catalog" }))
            {
                var ready = await rt.EnsureAsync(Model);
                Assert.AreEqual(0, (long)ready["bytes_fetched"]);
                Assert.IsNotEmpty((await rt.ChatAsync(Model, new ChatRequest("Hi") { MaxTokens = 8 })).Text);
            }
        });

        // A folder CavChat's converter wrote and a model in it; the repository's own unless told.
        private static readonly string Converted = Env("CAV_RUNTIME_TEST_CONVERTED") ?? typeof(NativeTests).Assembly
            .GetCustomAttributes(typeof(AssemblyMetadataAttribute), false).Cast<AssemblyMetadataAttribute>()
            .FirstOrDefault(a => a.Key == "ConvertedModel")?.Value;
        private static readonly string ConvertedModel = Env("CAV_RUNTIME_TEST_CONVERTED_MODEL") ?? "tiny-stories";

        private static string CopyOfConverted(string name)
        {
            if (Converted == null) Assert.Ignore("CAV_RUNTIME_TEST_CONVERTED is not set");
            var to = Fresh(name);
            foreach (var f in Directory.GetFiles(Converted, "*", SearchOption.AllDirectories))
            {
                var copy = Path.Combine(to, f.Substring(Converted.Length).TrimStart('/', '\\'));
                Directory.CreateDirectory(Path.GetDirectoryName(copy));
                File.Copy(f, copy);
            }
            return to;
        }

        private static async Task Talks(CavRuntime rt, string model)
        {
            Assert.AreEqual(0, (long)(await rt.EnsureAsync(model))["bytes_fetched"]);
            Assert.IsNotEmpty((await rt.ChatAsync(model, new ChatRequest("Once upon a time") { MaxTokens = 16, Temperature = 0 })).Text);
        }

        /// <summary>A pack of converted models alone, with no catalog anywhere and their folder gone.</summary>
        [Test]
        public void ConvertedModelRunsFromItsFolderAndFromAPack() => Run(async () =>
        {
            var folder = CopyOfConverted("converted");
            using (var rt = new CavRuntime(new CavRuntimeOptions { DataDirectory = Fresh("converted-data"), Catalog = "", Source = folder }))
            {
                await Talks(rt, ConvertedModel);
                // The toy model has no tokens to answer a choice with.
                if (ConvertedModel != "tiny-stories")
                {
                    var d = await rt.DecideAsync(ConvertedModel, new DecisionRequest("The player offers a coin.").Choice("action", "What now?", "open", "refuse"));
                    Assert.Contains(d["action"].Choice, new[] { "open", "refuse" });
                }
            }

            var file = Path.Combine(Data, "converted" + CavModelPack.Extension);
            await CavModelPack.BuildAsync(new[] { ConvertedModel }, file, Fresh("converted-work"), new CavRuntimeOptions { Catalog = "", Source = folder });
            Directory.Delete(folder, true);
            var dir = await CavModelPack.InstallAsync(file, Fresh("converted-player"));
            for (var start = 0; start < 2; start++)
                using (var rt = new CavRuntime(new CavRuntimeOptions { DataDirectory = dir, Catalog = "" })) await Talks(rt, ConvertedModel);
        });

        /// <summary>One pack with a catalog model and a converted one, run when the catalog cannot be reached.</summary>
        [Test]
        public void ConvertedAndCatalogModelsShareAPack() => Run(() => WithModel(async first =>
        {
            await first.CatalogAsync();
            // The signed catalog as a file, so that it can go away.
            var kept = JObject.Parse(File.ReadAllText(Path.Combine(ModelDir, "catalog-v5.json")));
            var catalog = Path.Combine(Data, "catalog.json");
            File.WriteAllText(catalog, kept[CavRuntime.DefaultCatalog]["envelope"].ToString());
            var folder = CopyOfConverted("converted-shared");

            var file = Path.Combine(Data, "shared" + CavModelPack.Extension);
            await CavModelPack.BuildAsync(new[] { Model, ConvertedModel }, file, Fresh("shared-work"), new CavRuntimeOptions { Catalog = catalog, Source = folder });
            Directory.Delete(folder, true);
            File.Delete(catalog);
            var dir = await CavModelPack.InstallAsync(file, Fresh("shared-player"));
            using (var rt = new CavRuntime(new CavRuntimeOptions { DataDirectory = dir, Catalog = catalog }))
            {
                await Talks(rt, ConvertedModel);
                await Talks(rt, Model);
            }
        }));

        [Test]
        public void PackRefusesAFolderWithoutConvertedModels()
        {
            var e = Assert.Throws<ArgumentException>(() => CavModelPack.BuildAsync(new[] { "x" }, Path.Combine(Data, "x.cavpack"), Path.Combine(Data, "x"),
                new CavRuntimeOptions { Source = Data }).GetAwaiter().GetResult());
            StringAssert.Contains("superblock.json", e.Message);
        }
    }
}
