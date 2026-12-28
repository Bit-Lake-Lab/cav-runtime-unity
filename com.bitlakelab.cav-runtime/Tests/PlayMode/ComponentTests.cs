using System;
using System.Collections;
using System.Threading;
using System.Threading.Tasks;
using BitLakeLab.Cav.Runtime;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace BitLakeLab.Cav.Unity.Tests
{
    /// <summary>The components with the real library and smollm-135m (92 MB, downloaded the first time).
    /// They also run in a player: Test Runner &gt; Run all in player.</summary>
    public class ComponentTests
    {
        private GameObject _npc;

        private static IEnumerator Until(Task task, float seconds = 300)
        {
            var end = Time.realtimeSinceStartup + seconds;
            while (!task.IsCompleted)
            {
                Assert.Less(Time.realtimeSinceStartup, end, "still running");
                yield return null;
            }
            if (task.IsFaulted) throw task.Exception.InnerException;
        }

        private T Npc<T>() where T : Component
        {
            _npc = new GameObject("NPC");
            _npc.AddComponent<CavRuntimeBehaviour>();
            return _npc.AddComponent<T>();
        }

        [UnityTearDown]
        public IEnumerator TearDown()
        {
            if (_npc != null) UnityEngine.Object.Destroy(_npc);
            yield return null;
        }

        [UnityTest]
        public IEnumerator ChatStreamsOnTheMainThread()
        {
            var chat = Npc<CavChat>();
            var main = Thread.CurrentThread.ManagedThreadId;
            var pieces = "";
            var frames = Time.frameCount;
            chat.MaxTokens = 24;
            chat.OnPiece.AddListener(p =>
            {
                Assert.AreEqual(main, Thread.CurrentThread.ManagedThreadId);
                pieces += p;
            });
            var ask = chat.AskAsync("Who are you?");
            yield return Until(ask);
            Assert.IsNotEmpty(ask.Result);
            Assert.AreEqual(ask.Result, pieces);
            Assert.AreEqual(2, chat.History.Count);
            Assert.Greater(Time.frameCount, frames + 1, "the game stopped while it answered");
        }

        [UnityTest]
        public IEnumerator DestroyedHalfWayAndBackAgain()
        {
            var chat = Npc<CavChat>();
            chat.MaxTokens = 400;
            var writing = false;
            chat.OnPiece.AddListener(_ => writing = true);
            var ask = chat.AskAsync("Tell me a long story about a dragon.");
            while (!writing && !ask.IsCompleted) yield return null;
            UnityEngine.Object.Destroy(_npc);
            while (!ask.IsCompleted) yield return null;
            Assert.IsInstanceOf<OperationCanceledException>(ask.Exception?.InnerException ?? new OperationCanceledException());
            Assert.AreNotEqual(TaskStatus.RanToCompletion, ask.Status);
            // The next scene opens the same folder at once.
            chat = Npc<CavChat>();
            chat.MaxTokens = 8;
            yield return Until(chat.AskAsync("Hello"));
        }

        [UnityTest]
        public IEnumerator TwoCharactersShareARuntime()
        {
            var a = Npc<CavRuntimeBehaviour>();
            var other = new GameObject("other").AddComponent<CavRuntimeBehaviour>();
            var first = a.LoadAsync();
            var second = other.LoadAsync();
            yield return Until(Task.WhenAll(first, second));
            Assert.AreSame(first.Result, second.Result);
            UnityEngine.Object.Destroy(other.gameObject);
            yield return null;
            Assert.IsFalse(first.Result.IsDisposed);
        }

        [Test]
        public void SpeechBecomesAClip()
        {
            var samples = new float[4410];
            for (var i = 0; i < samples.Length; i++) samples[i] = Mathf.Sin(i * 0.05f);
            var clip = AudioClip.Create("tone", samples.Length, 1, 44100, false);
            clip.SetData(samples, 0);
            var back = CavWav.Decode(clip.ToWav(), out var channels, out var rate);
            Assert.AreEqual(1, channels);
            Assert.AreEqual(44100, rate);
            Assert.AreEqual(samples.Length, back.Length);
        }
    }
}
