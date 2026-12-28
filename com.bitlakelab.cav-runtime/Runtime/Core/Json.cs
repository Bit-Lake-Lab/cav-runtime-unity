using System.IO;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace BitLakeLab.Cav.Runtime
{
    internal static class Json
    {
        /// <summary>Parses an object. Text that looks like a date stays text.</summary>
        internal static JObject Parse(string text)
        {
            using (var reader = new JsonTextReader(new StringReader(text)) { DateParseHandling = DateParseHandling.None })
                return JToken.ReadFrom(reader) as JObject ?? new JObject();
        }

        internal static string Write(JToken json) => json.ToString(Formatting.None);

        internal static JObject Object(JToken t) => t as JObject;
        internal static JArray Array(JToken t) => t as JArray ?? new JArray();

        internal static string Text(JToken t) =>
            t == null || t.Type == JTokenType.Null ? null : t.Type == JTokenType.String ? (string)t : Write(t);

        internal static double Number(JToken t, double missing = 0) =>
            t != null && (t.Type == JTokenType.Float || t.Type == JTokenType.Integer) ? (double)t : missing;

        internal static long Integer(JToken t) =>
            t != null && (t.Type == JTokenType.Float || t.Type == JTokenType.Integer) ? (long)(double)t : 0;

        internal static bool Flag(JToken t) => t != null && t.Type == JTokenType.Boolean && (bool)t;

        /// <summary>Copies every field of <paramref name="extra"/> over <paramref name="target"/>'s.</summary>
        internal static void Merge(JObject target, JObject extra)
        {
            if (extra == null) return;
            foreach (var p in extra.Properties()) target[p.Name] = p.Value.DeepClone();
        }
    }
}
