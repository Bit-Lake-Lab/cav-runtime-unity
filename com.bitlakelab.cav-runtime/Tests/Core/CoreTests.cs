using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Newtonsoft.Json.Linq;
using NUnit.Framework;

namespace BitLakeLab.Cav.Runtime.Tests
{
    /// <summary>What needs no native library.</summary>
    public class CoreTests
    {
        [Test]
        public void ChatRequestJson()
        {
            var r = new ChatRequest(ChatMessage.System("Be brief."), ChatMessage.User("Hi")) { MaxTokens = 8, Temperature = 0.7f, Session = "npc-1" };
            r.Extra = new JObject { ["min_p"] = 0.05 };
            Assert.AreEqual("{\"messages\":[{\"role\":\"system\",\"content\":\"Be brief.\"},{\"role\":\"user\",\"content\":\"Hi\"}]," +
                "\"max_tokens\":8,\"temperature\":0.7,\"session\":\"npc-1\",\"min_p\":0.05}", Json.Write(r.ToJson()));
        }

        [Test]
        public void ChatReplyWithToolCalls()
        {
            var r = new ChatReply(Json.Parse("{\"choices\":[{\"finish_reason\":\"tool_calls\",\"message\":{\"role\":\"assistant\",\"content\":null," +
                "\"tool_calls\":[{\"id\":\"c1\",\"type\":\"function\",\"function\":{\"name\":\"open\",\"arguments\":\"{\\\"door\\\":\\\"north\\\"}\"}}," +
                "{\"id\":\"c2\",\"function\":{\"name\":\"broken\",\"arguments\":\"{oops\"}}]}}]}"));
            Assert.AreEqual("", r.Text);
            Assert.AreEqual("open", r.ToolCalls[0].Name);
            Assert.AreEqual("north", (string)r.ToolCalls[0].Arguments["door"]);
            Assert.AreEqual(0, r.ToolCalls[1].Arguments.Count);
        }

        [Test]
        public void TextThatLooksLikeADateStaysText()
        {
            var r = new ChatReply(Json.Parse("{\"choices\":[{\"message\":{\"role\":\"assistant\",\"content\":\"2026-01-02T03:04:05Z\"}}]}"));
            Assert.AreEqual("2026-01-02T03:04:05Z", r.Text);
        }

        [Test]
        public void DecisionRequestJson()
        {
            var r = new DecisionRequest("A bribe of 5 coins.")
                .Choice("action", "What does the guard do?", "accept", "refuse")
                .Noul("offended", "Is he offended?")
                .Score("trust", null, "none", "full");
            Assert.AreEqual("{\"state\":\"A bribe of 5 coins.\",\"questions\":{" +
                "\"action\":{\"type\":\"choice\",\"instructions\":\"What does the guard do?\",\"criteria\":{\"accept\":null,\"refuse\":null}}," +
                "\"offended\":{\"type\":\"noul\",\"instructions\":\"Is he offended?\"}," +
                "\"trust\":{\"type\":\"score\",\"criteria\":[\"none\",\"full\"]}}}", Json.Write(r.ToJson()));
        }

        [Test]
        public void DecisionResultFields()
        {
            var d = new DecisionResult(Json.Parse("{\"answers\":{\"a\":{\"type\":\"noul\",\"noul\":0.98}," +
                "\"b\":{\"type\":\"choice\",\"choice\":\"refuse\",\"probabilities\":{\"accept\":0.1,\"refuse\":0.9},\"confidence\":0.8}," +
                "\"c\":{\"type\":\"score\",\"score\":1.7,\"probabilities\":{\"0\":0.1,\"1\":0.1,\"2\":0.8},\"confidence\":0.6}," +
                "\"d\":{\"type\":\"choice\",\"choices\":[\"x\",\"y\"],\"probabilities\":{\"x\":0.9,\"y\":0.7}}}}"));
            Assert.AreEqual(0.98, d["a"].Noul, 1e-9);
            Assert.AreEqual("true", d["a"].ToString());
            Assert.AreEqual("refuse", d["b"].Choice);
            Assert.AreEqual(0.9, d["b"].Probabilities["refuse"], 1e-9);
            Assert.AreEqual(0.8, d["b"].Confidence, 1e-9);
            Assert.AreEqual("1.7", d["c"].ToString());
            Assert.AreEqual(new[] { "x", "y" }, d["d"].Choices.ToArray());
        }

        [Test]
        public void ErrorsCarryTheirCode()
        {
            var e = CavRuntimeException.FromJson("{\"error\":{\"message\":\"unavailable: MESH-E-NO-SPACE: 3 GB needed\",\"code\":\"MESH-E-UNAVAILABLE\"}}");
            Assert.AreEqual("MESH-E-UNAVAILABLE", e.Code);
            Assert.AreEqual("MESH-E-NO-SPACE", e.Reason);
            Assert.AreEqual("MESH-E-UNKNOWN", CavRuntimeException.FromJson("not json").Code);
            Assert.IsTrue(new CavRuntimeException("MESH-E-CANCELLED", "stopped").IsCancelled);
        }

        [Test]
        public void WavRoundTrip()
        {
            var samples = Enumerable.Range(0, 1000).Select(i => (float)Math.Sin(i * 0.1)).ToArray();
            var back = CavWav.Decode(CavWav.Encode(samples, 2, 22050), out var channels, out var rate);
            Assert.AreEqual(2, channels);
            Assert.AreEqual(22050, rate);
            Assert.AreEqual(samples.Length, back.Length);
            for (var i = 0; i < samples.Length; i++) Assert.AreEqual(samples[i], back[i], 1e-4f);
            Assert.Throws<FormatException>(() => CavWav.Decode(new byte[] { 1, 2, 3 }, out _, out _));
        }

        [Test]
        public void PackRefusesWhatIsNotOne()
        {
            var dir = Path.Combine(Path.GetTempPath(), "cavpack-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            try
            {
                var file = Path.Combine(dir, "bad.cavpack");
                File.WriteAllText(file, "this is no pack at all");
                Assert.Throws<InvalidDataException>(() => Wait(file, dir));
                // A path that climbs out of the folder.
                var index = Encoding.UTF8.GetBytes("{\"id\":\"ab\",\"models\":[],\"files\":[{\"path\":\"../escaped\",\"size\":1}]}");
                File.WriteAllBytes(file, Encoding.ASCII.GetBytes("CAVPACK1").Concat(BitConverter.GetBytes((long)index.Length)).Concat(index).Concat(new byte[] { 7 }).ToArray());
                Assert.Throws<InvalidDataException>(() => Wait(file, Path.Combine(dir, "in")));
                Assert.IsFalse(File.Exists(Path.Combine(dir, "in", "escaped")));
            }
            finally { Directory.Delete(dir, true); }

            void Wait(string file, string parent) => CavModelPack.InstallAsync(file, parent).GetAwaiter().GetResult();
        }
    }
}
