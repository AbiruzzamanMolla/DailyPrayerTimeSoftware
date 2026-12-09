using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.ML.OnnxRuntime;
using Microsoft.ML.OnnxRuntime.Tensors;

namespace DailyPrayerTime.Native.Services.Ai
{
    /// <summary>
    /// multilingual-e5-small sentence embeddings on the CPU with ONNX Runtime:
    /// mean pooling over tokens, L2-normalised, 384 dimensions.
    /// Texts must carry the e5 prefixes ("query: " / "passage: ").
    /// </summary>
    public sealed class EmbeddingModel : IDisposable
    {
        public const int Dimensions = 384;

        private readonly InferenceSession _session;
        private readonly UnigramTokenizer _tokenizer;
        private readonly bool _hasTokenTypes;

        public EmbeddingModel(string onnxPath, string tokenizerPath)
        {
            var options = new SessionOptions
            {
                GraphOptimizationLevel = GraphOptimizationLevel.ORT_ENABLE_ALL,
                // Leave cores for the UI; search runs in the background.
                IntraOpNumThreads = Math.Max(1, Math.Min(4, Environment.ProcessorCount / 2)),
            };
            _session = new InferenceSession(onnxPath, options);
            _tokenizer = UnigramTokenizer.Load(tokenizerPath);
            _hasTokenTypes = _session.InputMetadata.ContainsKey("token_type_ids");
        }

        public float[] Embed(string text, int maxTokens = 128) => EmbedBatch(new[] { text }, maxTokens)[0];

        public float[][] EmbedBatch(IReadOnlyList<string> texts, int maxTokens = 128)
        {
            var encoded = texts.Select(t => _tokenizer.Encode(t, maxTokens)).ToList();
            int batch = encoded.Count;
            int seq = encoded.Max(e => e.Count);

            var ids = new DenseTensor<long>(new[] { batch, seq });
            var mask = new DenseTensor<long>(new[] { batch, seq });
            var types = new DenseTensor<long>(new[] { batch, seq });
            for (int b = 0; b < batch; b++)
            {
                var e = encoded[b];
                for (int i = 0; i < seq; i++)
                {
                    bool real = i < e.Count;
                    ids[b, i] = real ? e[i] : _tokenizer.PadId;
                    mask[b, i] = real ? 1 : 0;
                }
            }

            var inputs = new List<NamedOnnxValue>
            {
                NamedOnnxValue.CreateFromTensor("input_ids", ids),
                NamedOnnxValue.CreateFromTensor("attention_mask", mask),
            };
            if (_hasTokenTypes) inputs.Add(NamedOnnxValue.CreateFromTensor("token_type_ids", types));

            using var results = _session.Run(inputs);
            var hidden = results.First().AsTensor<float>(); // [batch, seq, 384]

            var output = new float[batch][];
            for (int b = 0; b < batch; b++)
            {
                var v = new float[Dimensions];
                int count = encoded[b].Count;
                for (int i = 0; i < count; i++)
                    for (int d = 0; d < Dimensions; d++)
                        v[d] += hidden[b, i, d];
                double norm = 0;
                for (int d = 0; d < Dimensions; d++) { v[d] /= count; norm += v[d] * v[d]; }
                float inv = norm > 0 ? (float)(1.0 / Math.Sqrt(norm)) : 0f;
                for (int d = 0; d < Dimensions; d++) v[d] *= inv;
                output[b] = v;
            }
            return output;
        }

        public void Dispose() => _session.Dispose();
    }
}
