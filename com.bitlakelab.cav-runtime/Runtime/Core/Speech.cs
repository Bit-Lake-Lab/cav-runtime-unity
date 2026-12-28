using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;

namespace BitLakeLab.Cav.Runtime
{
    /// <summary>What was said, and when.</summary>
    public readonly struct SpokenText
    {
        /// <summary>The words.</summary>
        public string Text { get; }
        /// <summary>Where they start, in milliseconds.</summary>
        public long StartMs { get; }
        /// <summary>Where they end, in milliseconds.</summary>
        public long EndMs { get; }

        internal SpokenText(JObject o)
        {
            Text = Json.Text(o["text"]);
            StartMs = Json.Integer(o["start_ms"]);
            EndMs = Json.Integer(o["end_ms"]);
        }
    }

    /// <summary>What a speech-to-text model heard.</summary>
    public sealed class Transcription
    {
        /// <summary>The whole text.</summary>
        public string Text { get; }
        /// <summary>The sentences.</summary>
        public IReadOnlyList<SpokenText> Segments { get; }
        /// <summary>The words, when timestamps were asked for.</summary>
        public IReadOnlyList<SpokenText> Words { get; }
        /// <summary>The whole response.</summary>
        public JObject Raw { get; }

        internal Transcription(JObject o)
        {
            Raw = o;
            Text = Json.Text(o["text"]) ?? "";
            Segments = Json.Array(o["segments"]).OfType<JObject>().Select(s => new SpokenText(s)).ToList();
            Words = Json.Array(o["words"]).OfType<JObject>().Select(s => new SpokenText(s)).ToList();
        }
    }

    /// <summary>What a text-to-speech model said.</summary>
    public sealed class Speech
    {
        /// <summary>The audio, a WAV file. <see cref="CavWav.Decode"/> gives its samples.</summary>
        public byte[] Wav { get; }
        /// <summary>Samples a second.</summary>
        public int SampleRate { get; }
        /// <summary>The voices the model has.</summary>
        public IReadOnlyList<string> Voices { get; }
        /// <summary>The response, without the audio.</summary>
        public JObject Raw { get; }

        internal Speech(JObject o)
        {
            var audio = o["audio"] as JObject ?? new JObject();
            Wav = Convert.FromBase64String(Json.Text(audio["data"]) ?? "");
            audio.Remove("data");
            SampleRate = (int)Json.Integer(audio["sample_rate"]);
            Voices = Json.Array(o["voices"]).Select(v => v is JObject b ? Json.Text(b["id"] ?? b["name"]) : Json.Text(v)).ToList();
            Raw = o;
        }
    }

    /// <summary>WAV files to samples and back.</summary>
    public static class CavWav
    {
        /// <summary>A 16-bit WAV file of these samples (-1 to 1, channels interleaved).</summary>
        public static byte[] Encode(float[] samples, int channels, int sampleRate)
        {
            var data = samples.Length * 2;
            var wav = new byte[44 + data];
            void Tag(int at, string s) { for (var i = 0; i < 4; i++) wav[at + i] = (byte)s[i]; }
            void Int(int at, int v, int bytes) { for (var i = 0; i < bytes; i++) wav[at + i] = (byte)(v >> (8 * i)); }
            Tag(0, "RIFF"); Int(4, 36 + data, 4); Tag(8, "WAVE");
            Tag(12, "fmt "); Int(16, 16, 4); Int(20, 1, 2); Int(22, channels, 2);
            Int(24, sampleRate, 4); Int(28, sampleRate * channels * 2, 4); Int(32, channels * 2, 2); Int(34, 16, 2);
            Tag(36, "data"); Int(40, data, 4);
            for (var i = 0; i < samples.Length; i++)
                Int(44 + 2 * i, (int)Math.Round(Math.Max(-1f, Math.Min(1f, samples[i])) * 32767f), 2);
            return wav;
        }

        /// <summary>The samples of a WAV file (8-, 16-, 24- or 32-bit PCM, or 32-bit float), -1 to 1, channels interleaved.</summary>
        public static float[] Decode(byte[] wav, out int channels, out int sampleRate)
        {
            string Tag(int at) => new string(new[] { (char)wav[at], (char)wav[at + 1], (char)wav[at + 2], (char)wav[at + 3] });
            if (wav == null || wav.Length < 12 || Tag(0) != "RIFF" || Tag(8) != "WAVE") throw new FormatException("not a WAV file");
            int format = 0, bits = 0;
            channels = 0;
            sampleRate = 0;
            for (long pos = 12; pos + 8 <= wav.Length;)
            {
                var at = (int)pos;
                long size = BitConverter.ToUInt32(wav, at + 4);
                var body = at + 8;
                var tag = Tag(at);
                if (tag == "fmt " && size >= 16 && body + size <= wav.Length)
                {
                    format = BitConverter.ToUInt16(wav, body);
                    channels = BitConverter.ToUInt16(wav, body + 2);
                    sampleRate = BitConverter.ToInt32(wav, body + 4);
                    bits = BitConverter.ToUInt16(wav, body + 14);
                    if (format == 0xFFFE && size >= 26) format = BitConverter.ToUInt16(wav, body + 24);
                }
                else if (tag == "data")
                {
                    if (channels == 0) break;
                    // A streamed file does not know its size: the data goes to the end.
                    var length = (int)Math.Min(size, wav.Length - body);
                    return Samples(wav, body, length, format, bits);
                }
                pos = body + size + (size & 1);
            }
            throw new FormatException("a WAV file with no audio");
        }

        private static float[] Samples(byte[] wav, int at, int length, int format, int bits)
        {
            var step = bits / 8;
            var isFloat = format == 3 && bits == 32;
            if (!isFloat && !(format == 1 && (bits == 8 || bits == 16 || bits == 24 || bits == 32)))
                throw new FormatException("a WAV of format " + format + ", " + bits + " bits");
            var samples = new float[length / step];
            for (var i = 0; i < samples.Length; i++)
            {
                var p = at + i * step;
                switch (bits)
                {
                    case 8: samples[i] = (wav[p] - 128) / 128f; break;
                    case 16: samples[i] = BitConverter.ToInt16(wav, p) / 32768f; break;
                    case 24: samples[i] = ((wav[p] << 8 | wav[p + 1] << 16 | wav[p + 2] << 24) >> 8) / 8388608f; break;
                    default: samples[i] = isFloat ? BitConverter.ToSingle(wav, p) : BitConverter.ToInt32(wav, p) / 2147483648f; break;
                }
            }
            return samples;
        }
    }
}
