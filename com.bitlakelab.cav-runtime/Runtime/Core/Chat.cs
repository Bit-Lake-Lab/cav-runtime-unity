using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace BitLakeLab.Cav.Runtime
{
    /// <summary>One message of a conversation, in OpenAI's shape.</summary>
    public sealed class ChatMessage
    {
        /// <summary>The message as it goes to the model.</summary>
        public JObject Raw { get; }

        /// <summary>A message from its JSON.</summary>
        public ChatMessage(JObject json) { Raw = json ?? throw new ArgumentNullException(nameof(json)); }

        /// <summary>A text message.</summary>
        public ChatMessage(string role, string content) : this(new JObject { ["role"] = role, ["content"] = content }) { }

        /// <summary>"system", "user", "assistant" or "tool".</summary>
        public string Role => Json.Text(Raw["role"]);
        /// <summary>The text; null for a message made of parts or of tool calls only.</summary>
        public string Content => Raw["content"] is JValue v ? Json.Text(v) : null;

        /// <summary>What the model must be and know.</summary>
        public static ChatMessage System(string text) => new ChatMessage("system", text);
        /// <summary>What the player says.</summary>
        public static ChatMessage User(string text) => new ChatMessage("user", text);
        /// <summary>What the model said.</summary>
        public static ChatMessage Assistant(string text) => new ChatMessage("assistant", text);
        /// <summary>What a tool the model called answered.</summary>
        public static ChatMessage Tool(string callId, string result) =>
            new ChatMessage(new JObject { ["role"] = "tool", ["tool_call_id"] = callId, ["content"] = result });
        /// <summary>A question about a picture (PNG or JPEG bytes), for a model with vision.</summary>
        public static ChatMessage UserWithImage(string text, byte[] image)
        {
            var mime = image.Length > 1 && image[0] == 0xFF && image[1] == 0xD8 ? "image/jpeg" : "image/png";
            var url = "data:" + mime + ";base64," + Convert.ToBase64String(image);
            return new ChatMessage(new JObject
            {
                ["role"] = "user",
                ["content"] = new JArray
                {
                    new JObject { ["type"] = "image_url", ["image_url"] = new JObject { ["url"] = url } },
                    new JObject { ["type"] = "text", ["text"] = text },
                },
            });
        }
    }

    /// <summary>A function of the game the model may call.</summary>
    public sealed class CavTool
    {
        /// <summary>Its name.</summary>
        public string Name { get; }
        /// <summary>What it does, for the model to read.</summary>
        public string Description { get; }
        /// <summary>The JSON schema of its arguments.</summary>
        public JObject Parameters { get; }
        /// <summary>Runs it: the arguments in, what the model is told out. Null when the caller handles
        /// <see cref="ChatReply.ToolCalls"/> itself.</summary>
        public Func<JObject, Task<string>> Handler { get; }

        /// <summary>A tool with this JSON schema (null: no arguments).</summary>
        public CavTool(string name, string description, JObject parameters = null, Func<JObject, Task<string>> handler = null)
        {
            Name = name;
            Description = description;
            Parameters = parameters ?? new JObject { ["type"] = "object", ["properties"] = new JObject() };
            Handler = handler;
        }

        internal JObject ToJson() => new JObject
        {
            ["type"] = "function",
            ["function"] = new JObject { ["name"] = Name, ["description"] = Description, ["parameters"] = Parameters.DeepClone() },
        };
    }

    /// <summary>A tool the model asked for.</summary>
    public sealed class ToolCall
    {
        /// <summary>The call's id, for <see cref="ChatMessage.Tool"/>.</summary>
        public string Id { get; }
        /// <summary>The tool's name.</summary>
        public string Name { get; }
        /// <summary>The arguments; empty when the model wrote something that is not JSON.</summary>
        public JObject Arguments { get; }

        internal ToolCall(JObject o)
        {
            Id = Json.Text(o["id"]);
            var f = o["function"] as JObject ?? new JObject();
            Name = Json.Text(f["name"]);
            try { Arguments = f["arguments"] as JObject ?? Json.Parse(Json.Text(f["arguments"]) ?? "{}"); }
            catch (JsonException) { Arguments = new JObject(); }
        }
    }

    /// <summary>What is asked of a chat model.</summary>
    public sealed class ChatRequest
    {
        /// <summary>The conversation so far.</summary>
        public List<ChatMessage> Messages { get; } = new List<ChatMessage>();
        /// <summary>Functions the model may call.</summary>
        public List<CavTool> Tools { get; } = new List<CavTool>();
        /// <summary>The longest answer, in tokens.</summary>
        public int? MaxTokens { get; set; }
        /// <summary>0 for the likeliest answer always; higher for more variety.</summary>
        public float? Temperature { get; set; }
        /// <summary>Nucleus sampling.</summary>
        public float? TopP { get; set; }
        /// <summary>The same seed gives the same answer.</summary>
        public long? Seed { get; set; }
        /// <summary>Texts that end the answer.</summary>
        public List<string> Stop { get; set; }
        /// <summary>A name you choose: the runtime keeps this conversation's context, so the next turn
        /// computes only what is new. See <see cref="CavRuntime.ResetSessionAsync"/>.</summary>
        public string Session { get; set; }
        /// <summary>A reasoning model's thinking, on or off.</summary>
        public bool? Reasoning { get; set; }
        /// <summary>More request fields, passed as they are.</summary>
        public JObject Extra { get; set; }

        /// <summary>A request with these messages.</summary>
        public ChatRequest(params ChatMessage[] messages) { Messages.AddRange(messages); }

        /// <summary>A request with one question.</summary>
        public ChatRequest(string question) : this(ChatMessage.User(question)) { }

        /// <summary>The request as it goes to the runtime.</summary>
        public JObject ToJson()
        {
            var o = new JObject { ["messages"] = new JArray(Messages.Select(m => m.Raw.DeepClone())) };
            if (Tools.Count > 0) o["tools"] = new JArray(Tools.Select(t => t.ToJson()));
            if (MaxTokens != null) o["max_tokens"] = MaxTokens;
            // Through decimal, so 0.7f is written 0.7.
            if (Temperature != null) o["temperature"] = (decimal)Temperature.Value;
            if (TopP != null) o["top_p"] = (decimal)TopP.Value;
            if (Seed != null) o["seed"] = Seed;
            if (Stop != null && Stop.Count > 0) o["stop"] = new JArray(Stop);
            if (!string.IsNullOrEmpty(Session)) o["session"] = Session;
            if (Reasoning != null) o["reasoning"] = Reasoning;
            Json.Merge(o, Extra);
            return o;
        }
    }

    /// <summary>What a chat model answered.</summary>
    public sealed class ChatReply
    {
        /// <summary>The answer; what there was of it when it was cancelled.</summary>
        public string Text { get; }
        /// <summary>"stop", "length", "tool_calls" or "cancelled".</summary>
        public string FinishReason { get; }
        /// <summary>True when the answer was stopped before its end.</summary>
        public bool IsCancelled => FinishReason == "cancelled";
        /// <summary>The model's thoughts, when it was asked to reason.</summary>
        public string Reasoning { get; }
        /// <summary>The tools the model wants run.</summary>
        public IReadOnlyList<ToolCall> ToolCalls { get; }
        /// <summary>The answer as a message, for the next request.</summary>
        public ChatMessage Message { get; }
        /// <summary>The whole response, with the runtime's timings under "mesh".</summary>
        public JObject Raw { get; }

        internal ChatReply(JObject o)
        {
            Raw = o;
            var choice = Json.Array(o["choices"]).FirstOrDefault() as JObject ?? new JObject();
            var message = choice["message"] as JObject ?? new JObject { ["role"] = "assistant", ["content"] = "" };
            Message = new ChatMessage(message);
            Text = Message.Content ?? "";
            FinishReason = Json.Text(choice["finish_reason"]);
            Reasoning = Json.Text(message["reasoning_content"]);
            ToolCalls = Json.Array(message["tool_calls"]).OfType<JObject>().Select(t => new ToolCall(t)).ToList();
        }
    }
}
