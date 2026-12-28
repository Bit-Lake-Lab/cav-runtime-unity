using System;
using System.Text.RegularExpressions;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace BitLakeLab.Cav.Runtime
{
    /// <summary>A call the runtime refused or that failed.</summary>
    public class CavRuntimeException : Exception
    {
        /// <summary>The native library is missing, or is not one for this machine.</summary>
        public const string NoLibrary = "MESH-E-NO-LIBRARY";
        /// <summary>The runtime, or the model, does not do what was asked.</summary>
        public const string Unsupported = "MESH-E-UNSUPPORTED";
        /// <summary>The call was stopped.</summary>
        public const string Cancelled = "MESH-E-CANCELLED";
        internal const string Invalid = "MESH-E-INVALID";
        internal const string Unknown = "MESH-E-UNKNOWN";

        /// <summary>The runtime's error code, for instance <c>MESH-E-NOT-FOUND</c>.</summary>
        public string Code { get; }

        /// <summary>The most precise code there is: the one the message names (<c>MESH-E-NO-SPACE</c>,
        /// <c>MESH-E-SOURCE-UNREACHABLE</c>...) or, when it names none, <see cref="Code"/>.</summary>
        public string Reason { get; }

        /// <summary>True when the call stopped because it was cancelled.</summary>
        public bool IsCancelled => Code == Cancelled;

        /// <summary>Creates the exception.</summary>
        public CavRuntimeException(string code, string message, Exception inner = null) : base(message, inner)
        {
            Code = code;
            var m = Regex.Match(message ?? "", "MESH-E-[A-Z0-9-]*[A-Z0-9]");
            Reason = m.Success ? m.Value : code;
        }

        /// <inheritdoc/>
        public override string ToString() => Code + ": " + Message + (StackTrace == null ? "" : "\n" + StackTrace);

        /// <summary>The exception for what the runtime returned in <c>err</c>.</summary>
        internal static CavRuntimeException FromJson(string text)
        {
            if (string.IsNullOrEmpty(text)) return new CavRuntimeException(Unknown, "the runtime failed without saying why");
            try
            {
                var body = Json.Parse(text);
                var err = body["error"] as JObject ?? body;
                var code = Json.Text(err["code"]) ?? Json.Text(err["type"]) ?? Unknown;
                return new CavRuntimeException(code, Json.Text(err["message"]) ?? text);
            }
            catch (JsonException)
            {
                return new CavRuntimeException(Unknown, text);
            }
        }

        /// <summary>The exception for a native library that would not load or lacks a function.</summary>
        internal static CavRuntimeException FromLoad(Exception e)
        {
            if (e is EntryPointNotFoundException)
                return new CavRuntimeException(Unsupported,
                    "the CAV Runtime library in this build (" + CavRuntime.RuntimeVersion + ") does not have this function; it needs a newer one", e);
            return new CavRuntimeException(NoLibrary,
                "the CAV Runtime library could not be loaded: install the package from its release (.tgz or .unitypackage), " +
                "which carries the libraries, and check that this platform is one of those it supports. " + e.Message, e);
        }

        internal static bool IsLoadFailure(Exception e) =>
            e is DllNotFoundException || e is EntryPointNotFoundException || e is BadImageFormatException;
    }
}
