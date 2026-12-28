using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;

namespace BitLakeLab.Cav.Runtime
{
    /// <summary>
    /// Typed questions about a state of the game. The model gives a probability to every option and
    /// writes nothing, so an answer is always one of those you offered.
    /// <code>
    /// var d = await rt.DecideAsync(model, new DecisionRequest("The player offers a bribe of 5 coins.")
    ///     .Choice("action", "What does the guard do?", "accept", "refuse", "call_for_help")
    ///     .Noul("offended", "Is the guard offended?"));
    /// if (d["action"].Choice == "refuse") ...
    /// </code>
    /// </summary>
    public sealed class DecisionRequest
    {
        private readonly JObject _questions = new JObject();

        /// <summary>What the questions are about: a text, or JSON.</summary>
        public JToken State { get; set; }
        /// <summary>More request fields, passed as they are.</summary>
        public JObject Extra { get; set; }
        /// <summary>How many questions there are.</summary>
        public int Count => _questions.Count;

        /// <summary>Questions about this state (a text, or a JObject).</summary>
        public DecisionRequest(JToken state) { State = state; }

        /// <summary>Is this true? Answered in <see cref="DecisionAnswer.Noul"/>, from 0 (no) to 1 (yes).</summary>
        public DecisionRequest Noul(string id, string instructions) => Ask(id, "noul", instructions, null);

        /// <summary>Which of these? Answered in <see cref="DecisionAnswer.Choice"/>.</summary>
        public DecisionRequest Choice(string id, string instructions, params string[] options) =>
            Choice(id, instructions, options.Select(o => new KeyValuePair<string, string>(o, null)));

        /// <summary>Which of these? Each option with what it means (or null).</summary>
        public DecisionRequest Choice(string id, string instructions, IEnumerable<KeyValuePair<string, string>> options)
        {
            var criteria = new JObject();
            foreach (var o in options) criteria[o.Key] = string.IsNullOrEmpty(o.Value) ? JValue.CreateNull() : new JValue(o.Value);
            return Ask(id, "choice", instructions, criteria);
        }

        /// <summary>Where on this scale? What each level means, the lowest first; answered in
        /// <see cref="DecisionAnswer.Score"/> (0 is the first level).</summary>
        public DecisionRequest Score(string id, string instructions, params string[] levels) =>
            Ask(id, "score", instructions, new JArray(levels));

        /// <summary>A question from its JSON, for what the methods above do not cover.</summary>
        public DecisionRequest Ask(string id, JObject question)
        {
            _questions[id] = question;
            return this;
        }

        private DecisionRequest Ask(string id, string type, string instructions, JToken criteria)
        {
            var q = new JObject { ["type"] = type };
            if (!string.IsNullOrEmpty(instructions)) q["instructions"] = instructions;
            if (criteria != null) q["criteria"] = criteria;
            return Ask(id, q);
        }

        /// <summary>The request as it goes to the runtime.</summary>
        public JObject ToJson()
        {
            var o = new JObject { ["state"] = State?.DeepClone(), ["questions"] = _questions.DeepClone() };
            Json.Merge(o, Extra);
            return o;
        }
    }

    /// <summary>The answer to one question.</summary>
    public sealed class DecisionAnswer
    {
        /// <summary>"noul", "choice", "score" or "entities".</summary>
        public string Type { get; }
        /// <summary>The probability that it is true (a noul).</summary>
        public double Noul { get; }
        /// <summary>The option chosen (a choice).</summary>
        public string Choice { get; }
        /// <summary>The options chosen (a choice asked with "multiple": true).</summary>
        public IReadOnlyList<string> Choices { get; }
        /// <summary>The place on the scale (a score): 0 is the first level, 1.5 half way from the second to the third.</summary>
        public double Score { get; }
        /// <summary>How far the answer is from a guess, 0 to 1 (a choice, a score).</summary>
        public double Confidence { get; }
        /// <summary>Every option's probability.</summary>
        public IReadOnlyDictionary<string, double> Probabilities { get; }
        /// <summary>The answer as the runtime gave it.</summary>
        public JObject Raw { get; }

        internal DecisionAnswer(JObject o)
        {
            Raw = o;
            Type = Json.Text(o["type"]);
            Noul = Json.Number(o["noul"]);
            Choice = Json.Text(o["choice"]);
            Choices = o["choices"] is JArray many ? many.Select(Json.Text).ToList()
                : Choice != null ? new List<string> { Choice } : new List<string>();
            Score = Json.Number(o["score"]);
            Confidence = Json.Number(o["confidence"]);
            var p = new Dictionary<string, double>();
            if (o["probabilities"] is JObject table)
                foreach (var e in table.Properties()) p[e.Name] = Json.Number(e.Value);
            Probabilities = p;
        }

        /// <summary>The answer in a word: the choice, "true" or "false", or the score.</summary>
        public override string ToString()
        {
            switch (Type)
            {
                case "noul": return Noul >= 0.5 ? "true" : "false";
                case "choice": return string.Join(", ", Choices);
                case "score": return Score.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture);
                default: return Json.Write(Raw);
            }
        }
    }

    /// <summary>The answers to a <see cref="DecisionRequest"/>.</summary>
    public sealed class DecisionResult
    {
        /// <summary>Each question's answer, by its id.</summary>
        public IReadOnlyDictionary<string, DecisionAnswer> Answers { get; }
        /// <summary>The whole response.</summary>
        public JObject Raw { get; }
        /// <summary>The answer to the question <paramref name="id"/>.</summary>
        public DecisionAnswer this[string id] => Answers[id];

        internal DecisionResult(JObject o)
        {
            Raw = o;
            var all = new Dictionary<string, DecisionAnswer>();
            if (o["answers"] is JObject answers)
                foreach (var a in answers.Properties())
                    if (a.Value is JObject body) all[a.Name] = new DecisionAnswer(body);
            Answers = all;
        }
    }
}
