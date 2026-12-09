using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;

namespace DailyPrayerTime.Native.Services.Ai
{
    /// <summary>
    /// Optional on-device semantic search ("search by meaning") for the Library.
    /// Off by default. The model (multilingual-e5-small, MIT licence, ~135 MB) is only
    /// downloaded when the user turns the feature on, and all inference runs locally:
    /// no query or text ever leaves the computer.
    /// </summary>
    public static class SemanticSearchService
    {
        public const string ModelName = "multilingual-e5-small";
        public const string ModelPage = "https://huggingface.co/intfloat/multilingual-e5-small";
        private const string Revision = "761b726dd34fb83930e26aab4e9ac3899aa1fa78";
        private const string RepoUrl = "https://huggingface.co/Xenova/multilingual-e5-small/resolve/" + Revision + "/";
        private const int IndexFormat = 1;

        private sealed record ModelFile(string RemotePath, string LocalName, long Size, string Sha256);

        private static readonly ModelFile[] Files =
        {
            new("onnx/model_quantized.onnx", "model_quantized.onnx", 118_308_185, "f80102d3f2a1229f387d3c81909990d8945513e347b0eab049f7de3c6f98c193"),
            new("tokenizer.json", "tokenizer.json", 17_082_730, "0b44a9d7b51c3c62626640cda0e2c2f70fdacdc25bbbd68038369d14ebdf4c39"),
        };

        public static long DownloadSize => Files.Sum(f => f.Size);

        private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromMinutes(30) };
        private static readonly object ModelLock = new();
        private static EmbeddingModel? _model;
        private static readonly ConcurrentDictionary<string, Task<float[]>> Indexes = new();

        private static string ModelDir => Path.Combine(StorageService.GetAppDataPath(), "AiModels", ModelName);
        private static string IndexDir => Path.Combine(StorageService.GetAppDataPath(), "AiModels", "index");

        public static bool IsModelInstalled =>
            Files.All(f => File.Exists(Path.Combine(ModelDir, f.LocalName)) &&
                           new FileInfo(Path.Combine(ModelDir, f.LocalName)).Length == f.Size);

        /// <summary>True when the user turned the feature on and the model is on disk.</summary>
        public static bool IsEnabled => SettingsManager.Current.AiSemanticSearch && IsModelInstalled;

        // ---------- Model files ----------

        /// <summary>Downloads and verifies the model. Progress is reported in bytes.</summary>
        public static async Task DownloadModelAsync(IProgress<long>? progress, CancellationToken ct)
        {
            Directory.CreateDirectory(ModelDir);
            long doneBefore = 0;
            foreach (var f in Files)
            {
                string path = Path.Combine(ModelDir, f.LocalName);
                if (File.Exists(path) && new FileInfo(path).Length == f.Size)
                {
                    doneBefore += f.Size;
                    progress?.Report(doneBefore);
                    continue;
                }

                string tmp = path + ".part";
                using (var resp = await Http.GetAsync(RepoUrl + f.RemotePath, HttpCompletionOption.ResponseHeadersRead, ct))
                {
                    resp.EnsureSuccessStatusCode();
                    await using var src = await resp.Content.ReadAsStreamAsync(ct);
                    await using var dst = File.Create(tmp);
                    using var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
                    var buffer = new byte[1 << 16];
                    long done = 0;
                    int read;
                    while ((read = await src.ReadAsync(buffer, ct)) > 0)
                    {
                        await dst.WriteAsync(buffer.AsMemory(0, read), ct);
                        sha.AppendData(buffer, 0, read);
                        done += read;
                        progress?.Report(doneBefore + done);
                    }
                    string hash = Convert.ToHexString(sha.GetHashAndReset()).ToLowerInvariant();
                    if (hash != f.Sha256)
                        throw new InvalidDataException($"Checksum mismatch for {f.LocalName}");
                }
                File.Move(tmp, path, overwrite: true);
                doneBefore += f.Size;
            }
        }

        /// <summary>Unloads the model and deletes it together with the search indexes.</summary>
        public static void RemoveModel()
        {
            lock (ModelLock)
            {
                _model?.Dispose();
                _model = null;
            }
            Indexes.Clear();
            string root = Path.Combine(StorageService.GetAppDataPath(), "AiModels");
            if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
        }

        private static EmbeddingModel GetModel()
        {
            lock (ModelLock)
            {
                return _model ??= new EmbeddingModel(
                    Path.Combine(ModelDir, Files[0].LocalName),
                    Path.Combine(ModelDir, Files[1].LocalName));
            }
        }

        // ---------- Indexes ----------

        /// <summary>True when the index for this key is already in memory.</summary>
        public static bool IsIndexReady(string key) =>
            Indexes.TryGetValue(key, out var t) && t.IsCompletedSuccessfully;

        /// <summary>
        /// Embeddings for a list of passages, cached on disk under the key. The key must
        /// change whenever the passages change (e.g. include language and content version).
        /// Progress is reported as 0..1 while building.
        /// </summary>
        public static Task<float[]> GetIndexAsync(string key, Func<IReadOnlyList<string>> passages, IProgress<double>? progress)
        {
            var task = Indexes.GetOrAdd(key, k => Task.Run(() => LoadOrBuild(k, passages, progress)));
            if (task.IsFaulted) Indexes.TryRemove(key, out _); // allow a retry next time
            return task;
        }

        private static float[] LoadOrBuild(string key, Func<IReadOnlyList<string>> passagesFactory, IProgress<double>? progress)
        {
            string file = Path.Combine(IndexDir, SafeName(key) + ".bin");
            var passages = passagesFactory();
            if (TryLoad(file, passages.Count, out var cached)) return cached;

            var model = GetModel();
            var data = new float[passages.Count * EmbeddingModel.Dimensions];
            const int batch = 16;
            // Sorting by length keeps padding small inside each batch.
            var order = Enumerable.Range(0, passages.Count).OrderBy(i => passages[i].Length).ToArray();
            for (int start = 0; start < order.Length; start += batch)
            {
                var idx = order.Skip(start).Take(batch).ToArray();
                var vectors = model.EmbedBatch(idx.Select(i => "passage: " + passages[i]).ToList());
                for (int j = 0; j < idx.Length; j++)
                    Array.Copy(vectors[j], 0, data, idx[j] * EmbeddingModel.Dimensions, EmbeddingModel.Dimensions);
                progress?.Report(Math.Min(1.0, (start + idx.Length) / (double)order.Length));
            }

            try
            {
                Directory.CreateDirectory(IndexDir);
                using var w = new BinaryWriter(File.Create(file));
                w.Write(IndexFormat);
                w.Write(passages.Count);
                w.Write(EmbeddingModel.Dimensions);
                foreach (float f in data) w.Write(f);
            }
            catch (Exception ex)
            {
                AppLogger.Log($"Semantic index save failed: {ex.Message}");
            }
            return data;
        }

        private static bool TryLoad(string file, int count, out float[] data)
        {
            data = Array.Empty<float>();
            try
            {
                if (!File.Exists(file)) return false;
                using var r = new BinaryReader(File.OpenRead(file));
                if (r.ReadInt32() != IndexFormat || r.ReadInt32() != count || r.ReadInt32() != EmbeddingModel.Dimensions) return false;
                data = new float[count * EmbeddingModel.Dimensions];
                for (int i = 0; i < data.Length; i++) data[i] = r.ReadSingle();
                return true;
            }
            catch
            {
                return false;
            }
        }

        private static string SafeName(string key) =>
            string.Concat(key.Select(c => char.IsLetterOrDigit(c) || c == '-' || c == '_' ? c : '_'));

        // ---------- Search ----------

        /// <summary>
        /// Indexes of the passages closest in meaning to the query, best first. Only results
        /// near the best score are kept so unrelated passages are not padded in.
        /// </summary>
        public static List<(int Index, float Score)> Search(float[] index, string query, int topK,
            Func<int, bool>? include = null)
        {
            var q = GetModel().Embed("query: " + query.Trim());
            int dims = EmbeddingModel.Dimensions;
            int count = index.Length / dims;
            var scored = new List<(int, float)>(count);
            for (int i = 0; i < count; i++)
            {
                if (include != null && !include(i)) continue;
                float dot = 0;
                int o = i * dims;
                for (int d = 0; d < dims; d++) dot += index[o + d] * q[d];
                scored.Add((i, dot));
            }
            scored.Sort((a, b) => b.Item2.CompareTo(a.Item2));
            if (scored.Count == 0) return scored;
            // e5 scores are compressed (unrelated text still scores ~0.80-0.82), so keep only
            // results above an absolute floor and close to the best match.
            float floor = Math.Max(0.83f, scored[0].Item2 - 0.035f);
            return scored.Take(topK).Where(s => s.Item2 >= floor).ToList();
        }
    }
}
