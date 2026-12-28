using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace BitLakeLab.Cav.Runtime
{
    /// <summary>
    /// A model pack: one file with models already converted, that a game ships so its players need no
    /// download. Build it on the developer's machine (<see cref="BuildAsync"/>), unpack it once on the
    /// player's (<see cref="InstallAsync"/>) and open a runtime on the folder that gives.
    /// <para>The file: "CAVPACK1", the length of an index (8 bytes, little endian), the index
    /// ({"id", "models", "files": [{"path", "size"}]}) and the files one after the other.</para>
    /// </summary>
    public static class CavModelPack
    {
        /// <summary>The usual extension.</summary>
        public const string Extension = ".cavpack";

        private const string Magic = "CAVPACK1";
        private const string Marker = "pack.json";
        private const int MaxIndex = 64 * 1024 * 1024;

        // The folder a runtime opened without a source uses as one: converted models, if a pack brings them.
        private const string Repository = "source/";
        // The signed catalog last read. Without a network the runtime looks there before it looks in a source.
        private const string KeptCatalog = "catalog-v5.json";

        // What a runtime makes again by itself, or belongs to the machine it ran on.
        private static readonly string[] Skipped = { "cache/views/", "cache/in-use/", "downloads/", Repository, KeptCatalog, "cache/tensors/.verified" };

        /// <summary>Downloads and converts <paramref name="models"/> into <paramref name="workDirectory"/>, a
        /// folder of its own that later builds reuse, and writes them to <paramref name="file"/>.
        /// <para>With a folder of converted models as the options' <see cref="CavRuntimeOptions.Source"/>, the whole
        /// folder goes in the pack, with every model it holds. A runtime opened on the unpacked folder, with no
        /// Source of its own, finds them.</para></summary>
        /// <param name="models">The models, by catalog id or by the name they were converted with. The catalog's come first.</param>
        /// <param name="file">The pack to write.</param>
        /// <param name="workDirectory">Where the models are made. Models left there by earlier builds and not asked for now are removed.</param>
        /// <param name="options">The catalog and the folder of converted models to take them from; its data folder is ignored.
        /// Open the unpacked pack with the same Catalog.</param>
        /// <param name="onProgress">Each model's progress, where this was called from.</param>
        /// <param name="ct">Stops it.</param>
        public static async Task BuildAsync(IReadOnlyCollection<string> models, string file, string workDirectory,
            CavRuntimeOptions options = null, Action<CavProgress> onProgress = null, CancellationToken ct = default)
        {
            if (models.Count == 0) throw new ArgumentException("a pack needs at least one model", nameof(models));
            options = options ?? new CavRuntimeOptions();
            var source = string.IsNullOrEmpty(options.Source) ? null : Path.GetFullPath(options.Source);
            if (source != null && !File.Exists(Path.Combine(source, "superblock.json")))
                throw new ArgumentException("not a folder of converted models (it has no superblock.json): " + options.Source, nameof(options));
            var rt = await CavRuntime.OpenAsync(new CavRuntimeOptions
            {
                DataDirectory = workDirectory,
                Catalog = options.Catalog,
                Source = source,
                Token = options.Token,
                Requires = options.Requires,
                Extra = options.Extra,
            });
            try
            {
                foreach (var old in await rt.InstalledAsync())
                    if (!models.Contains(old.Name)) await rt.RemoveAsync(old.Name);
                // On the CPU: nothing a player's machine may lack is asked of this one.
                foreach (var model in models)
                {
                    await rt.EnsureAsync(model, onProgress, new EnsureOptions { Device = "cpu" }, ct);
                    await rt.UnloadAsync(model);
                }
            }
            finally
            {
                await rt.CloseAsync();
            }
            await Task.Run(() => Write(models, file, workDirectory, source, ct), ct);
        }

        /// <summary>The models a pack holds.</summary>
        public static IReadOnlyList<string> Models(string file)
        {
            using (var s = File.OpenRead(file)) return Json.Array(ReadIndex(s)["models"]).Select(Json.Text).ToList();
        }

        /// <summary>Unpacks <paramref name="file"/> under <paramref name="parentDirectory"/> and gives the folder to
        /// open a runtime on (<see cref="CavRuntimeOptions.DataDirectory"/>). Done once: later calls find it there.
        /// Other packs' folders under the same parent, those of earlier versions of the game, are deleted.</summary>
        /// <param name="file">The pack.</param>
        /// <param name="parentDirectory">A folder for this pack and its successors only.</param>
        /// <param name="onProgress">The share done, 0 to 1, where this was called from.</param>
        /// <param name="ct">Stops it; nothing half unpacked is used later.</param>
        public static Task<string> InstallAsync(string file, string parentDirectory, IProgress<float> onProgress = null, CancellationToken ct = default) =>
            Task.Run(() => Install(file, parentDirectory, onProgress, ct), ct);

        private static void Write(IReadOnlyCollection<string> models, string file, string root, string source, CancellationToken ct)
        {
            // Each file by its path in the pack.
            var files = new SortedDictionary<string, string>(StringComparer.Ordinal);
            foreach (var f in FilesOf(root))
                if (!Skipped.Any(s => f.Key.StartsWith(s, StringComparison.Ordinal))) files.Add(f.Key, f.Value);
            if (source != null)
            {
                foreach (var f in FilesOf(source)) files.Add(Repository + f.Key, f.Value);
                var catalog = Path.Combine(root, KeptCatalog);
                if (File.Exists(catalog)) files.Add(KeptCatalog, catalog);
            }
            var index = new JObject { ["models"] = new JArray(models) };
            var list = new JArray();
            foreach (var f in files) list.Add(new JObject { ["path"] = f.Key, ["size"] = new FileInfo(f.Value).Length });
            var temporary = file + ".part";
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(file)));
            try
            {
                using (var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256))
                {
                    // The id names the content, so a new pack is told from the one a player has.
                    var buffer = new byte[1 << 20];
                    hash.AppendData(Encoding.UTF8.GetBytes(Json.Write(list)));
                    foreach (var f in files)
                        using (var s = File.OpenRead(f.Value))
                            for (int n; (n = s.Read(buffer, 0, buffer.Length)) > 0;)
                            {
                                ct.ThrowIfCancellationRequested();
                                hash.AppendData(buffer, 0, n);
                            }
                    index["id"] = BitConverter.ToString(hash.GetHashAndReset(), 0, 8).Replace("-", "").ToLowerInvariant();
                }
                index["files"] = list;
                var header = Encoding.UTF8.GetBytes(Json.Write(index));
                using (var o = File.Create(temporary))
                {
                    o.Write(Encoding.ASCII.GetBytes(Magic), 0, 8);
                    for (var i = 0; i < 8; i++) o.WriteByte((byte)((long)header.Length >> (8 * i)));
                    o.Write(header, 0, header.Length);
                    foreach (var f in files)
                    {
                        ct.ThrowIfCancellationRequested();
                        using (var s = File.OpenRead(f.Value)) s.CopyTo(o, 1 << 20);
                    }
                }
                if (File.Exists(file)) File.Delete(file);
                File.Move(temporary, file);
            }
            finally
            {
                if (File.Exists(temporary)) File.Delete(temporary);
            }
        }

        private static IEnumerable<KeyValuePair<string, string>> FilesOf(string directory)
        {
            directory = Path.GetFullPath(directory).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            return Directory.GetFiles(directory, "*", SearchOption.AllDirectories)
                .Select(f => new KeyValuePair<string, string>(f.Substring(directory.Length + 1).Replace('\\', '/'), f));
        }

        private static JObject ReadIndex(Stream s)
        {
            var head = ReadExactly(s, 16);
            var size = BitConverter.ToInt64(head, 8);
            if (Encoding.ASCII.GetString(head, 0, 8) != Magic || size <= 0 || size > MaxIndex) throw new InvalidDataException("not a model pack");
            try { return Json.Parse(Encoding.UTF8.GetString(ReadExactly(s, (int)size))); }
            catch (JsonException e) { throw new InvalidDataException("a damaged model pack", e); }
        }

        private static string Install(string file, string parent, IProgress<float> onProgress, CancellationToken ct)
        {
            parent = Path.GetFullPath(parent);
            using (var s = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 20))
            {
                var index = ReadIndex(s);
                var id = Json.Text(index["id"]) ?? "";
                if (id.Length == 0 || !id.All(c => c >= '0' && c <= '9' || c >= 'a' && c <= 'f')) throw new InvalidDataException("a damaged model pack");
                var target = Path.Combine(parent, id);
                // The marker is written last: a folder without it was left half unpacked.
                if (!File.Exists(Path.Combine(target, Marker)))
                {
                    if (Directory.Exists(target)) Directory.Delete(target, true);
                    Unpack(s, index, target, onProgress, ct);
                    File.WriteAllText(Path.Combine(target, Marker), Json.Write(new JObject { ["id"] = id, ["models"] = index["models"]?.DeepClone() }));
                }
                foreach (var other in Directory.GetDirectories(parent))
                {
                    if (Path.GetFileName(other) == id || !File.Exists(Path.Combine(other, Marker))) continue;
                    try { Directory.Delete(other, true); }
                    catch (IOException) { /* in use: the next start deletes it */ }
                    catch (UnauthorizedAccessException) { }
                }
                onProgress?.Report(1f);
                return target;
            }
        }

        private static void Unpack(Stream s, JObject index, string target, IProgress<float> onProgress, CancellationToken ct)
        {
            Directory.CreateDirectory(target);
            var inside = target + Path.DirectorySeparatorChar;
            long done = 0, last = 0;
            var buffer = new byte[1 << 20];
            foreach (var f in Json.Array(index["files"]).OfType<JObject>())
            {
                var path = Path.GetFullPath(Path.Combine(target, Json.Text(f["path"]) ?? ""));
                if (!path.StartsWith(inside, StringComparison.Ordinal)) throw new InvalidDataException("a model pack with a file outside its folder");
                Directory.CreateDirectory(Path.GetDirectoryName(path));
                using (var o = File.Create(path))
                    for (var left = Json.Integer(f["size"]); left > 0;)
                    {
                        ct.ThrowIfCancellationRequested();
                        var n = s.Read(buffer, 0, (int)Math.Min(left, buffer.Length));
                        if (n == 0) throw new InvalidDataException("a model pack cut short");
                        o.Write(buffer, 0, n);
                        left -= n;
                        done += n;
                        if (done - last < s.Length / 100) continue;
                        last = done;
                        onProgress?.Report((float)((double)done / s.Length));
                    }
            }
        }

        private static byte[] ReadExactly(Stream s, int count)
        {
            var bytes = new byte[count];
            for (var at = 0; at < count;)
            {
                var n = s.Read(bytes, at, count - at);
                if (n == 0) throw new InvalidDataException("not a model pack");
                at += n;
            }
            return bytes;
        }
    }
}
