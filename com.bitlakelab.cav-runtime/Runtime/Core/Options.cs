using System.Collections.Generic;
using Newtonsoft.Json.Linq;

namespace BitLakeLab.Cav.Runtime
{
    /// <summary>How a <see cref="CavRuntime"/> is opened.</summary>
    public sealed class CavRuntimeOptions
    {
        /// <summary>Where models are kept; null for <see cref="CavRuntime.DefaultDataDirectory"/>.
        /// One folder serves one open runtime at a time.</summary>
        public string DataDirectory { get; set; }
        /// <summary>The catalog models are named from: a URL, a file:// URL or a path. Null or empty for none.</summary>
        public string Catalog { get; set; } = CavRuntime.DefaultCatalog;
        /// <summary>Your own CAVS DB model repository: a server's URL, a static export's URL or a folder, such as
        /// the one CavChat's Model converter writes. A folder must exist and allow writing.
        /// Null: models come from <see cref="Catalog"/>, and from the model pack in the data folder if there is one.</summary>
        public string Source { get; set; }
        /// <summary>Bearer token for <see cref="Source"/>. Anything a game ships can be read by its players.</summary>
        public string Token { get; set; }
        /// <summary>Trust rules a model must meet, such as "signed-by &lt;hex key&gt;".</summary>
        public List<string> Requires { get; set; }
        /// <summary>A gateway <see cref="CavRuntime.ChatOrEscalateAsync"/> hands questions to.</summary>
        public string Gateway { get; set; }
        /// <summary>Bearer token for <see cref="Gateway"/>.</summary>
        public string GatewayToken { get; set; }
        /// <summary>More configuration keys, passed as they are.</summary>
        public JObject Extra { get; set; }

        internal string Root => string.IsNullOrEmpty(DataDirectory) ? CavRuntime.DefaultDataDirectory : DataDirectory;
    }

    /// <summary>How <see cref="CavRuntime.EnsureAsync"/> makes a model ready.</summary>
    public sealed class EnsureOptions
    {
        /// <summary>Install the catalog's later version when there is one.</summary>
        public bool Update { get; set; }
        /// <summary>"cpu", "gpu" or "auto"; null leaves it to the runtime.</summary>
        public string Device { get; set; }
        /// <summary>CPU threads; null leaves it to the runtime.</summary>
        public int? Threads { get; set; }
        /// <summary>Context length, in tokens; null for the model's.</summary>
        public int? Context { get; set; }
        /// <summary>More options, passed as they are.</summary>
        public JObject Extra { get; set; }

        internal JObject ToJson()
        {
            var o = new JObject();
            if (Device != null) o["device"] = Device;
            if (Threads != null) o["threads"] = Threads;
            if (Context != null) o["context"] = Context;
            if (Update) o["update"] = true;
            Json.Merge(o, Extra);
            return o;
        }
    }

    /// <summary>A step while a model is made ready.</summary>
    public readonly struct CavProgress
    {
        /// <summary>The model.</summary>
        public string Model { get; }
        /// <summary>"resolve", "download", "verify", "convert", "check", "cleanup", "load"...</summary>
        public string Phase { get; }
        /// <summary>Bytes (while downloading) or steps done.</summary>
        public long Done { get; }
        /// <summary>Bytes or steps in all; 0 when unknown.</summary>
        public long Total { get; }
        /// <summary>This phase's share done, 0 to 1; 0 when unknown.</summary>
        public float Fraction => Total > 0 ? (float)((double)Done / Total) : 0f;

        /// <summary>Creates the step.</summary>
        public CavProgress(string model, string phase, long done, long total)
        {
            Model = model;
            Phase = phase;
            Done = done;
            Total = total;
        }

        internal static CavProgress FromJson(JObject o) =>
            new CavProgress(Json.Text(o["model"]), Json.Text(o["phase"]), Json.Integer(o["done"]), Json.Integer(o["total"]));

        /// <inheritdoc/>
        public override string ToString() => Model + ": " + Phase + (Total > 0 ? " " + Done + "/" + Total : "");
    }

    /// <summary>A model on this machine.</summary>
    public sealed class InstalledModel
    {
        /// <summary>The name to call it by.</summary>
        public string Name { get; }
        /// <summary>The bytes it takes on disk.</summary>
        public long BytesOnDisk { get; }
        /// <summary>True while it is in memory.</summary>
        public bool Loaded { get; }
        /// <summary>Everything the runtime says of it.</summary>
        public JObject Raw { get; }

        internal InstalledModel(JObject o)
        {
            Raw = o;
            Name = Json.Text(o["model"]) ?? Json.Text(o["name"]);
            BytesOnDisk = Json.Integer(o["bytes_on_disk"]);
            Loaded = Json.Flag(o["loaded"]);
        }
    }

    /// <summary>A model the catalog offers.</summary>
    public sealed class CatalogModel
    {
        /// <summary>The id to give <see cref="CavRuntime.EnsureAsync"/>.</summary>
        public string Id { get; }
        /// <summary>Its name for people.</summary>
        public string Name { get; }
        /// <summary>"chat", "text_to_speech", "speech_to_text"...</summary>
        public string Kind { get; }
        /// <summary>The bytes it downloads.</summary>
        public long DownloadBytes { get; }
        /// <summary>Its publisher's licence. Read it before you ship the model.</summary>
        public string License { get; }
        /// <summary>True when it is on this machine.</summary>
        public bool Installed { get; }
        /// <summary>Everything the catalog says of it.</summary>
        public JObject Raw { get; }

        internal CatalogModel(JObject o)
        {
            Raw = o;
            Id = Json.Text(o["id"]) ?? Json.Text(o["name"]);
            Name = Json.Text(o["name"]);
            Kind = Json.Text(o["kind"]);
            DownloadBytes = Json.Integer(o["download_bytes"] ?? o["bytes"]);
            License = Json.Text(o["license"]);
            Installed = Json.Flag(o["installed"]);
        }

        /// <summary>True when the model has this capability: "tools", "vision", "reasoning", "audio"...</summary>
        public bool Can(string capability) => Raw["capabilities"] is JObject c && Json.Flag(c[capability]);
    }
}
