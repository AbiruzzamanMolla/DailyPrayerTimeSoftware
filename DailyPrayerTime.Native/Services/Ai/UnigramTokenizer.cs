using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.Json;

namespace DailyPrayerTime.Native.Services.Ai
{
    /// <summary>
    /// SentencePiece Unigram tokenizer read from a Hugging Face tokenizer.json
    /// (XLM-RoBERTa family, e.g. multilingual-e5). Implements NFKC normalisation,
    /// the Metaspace pre-tokenizer and Viterbi segmentation, and adds &lt;s&gt; ... &lt;/s&gt;.
    /// </summary>
    public sealed class UnigramTokenizer
    {
        private const char Space = '▁';
        private const float UnkPenalty = 10f;

        private readonly Dictionary<string, (int Id, float Score)> _vocab;
        private readonly int _maxPieceLength;
        private readonly float _unkScore;

        public int BosId { get; } = 0;
        public int PadId { get; } = 1;
        public int EosId { get; } = 2;
        public int UnkId { get; } = 3;

        private UnigramTokenizer(Dictionary<string, (int, float)> vocab, int maxPieceLength, float minScore, int unkId)
        {
            _vocab = vocab;
            _maxPieceLength = maxPieceLength;
            _unkScore = minScore - UnkPenalty;
            UnkId = unkId;
        }

        public static UnigramTokenizer Load(string tokenizerJsonPath)
        {
            using var stream = File.OpenRead(tokenizerJsonPath);
            using var doc = JsonDocument.Parse(stream);
            var model = doc.RootElement.GetProperty("model");
            if (model.GetProperty("type").GetString() != "Unigram")
                throw new InvalidDataException("tokenizer.json is not a Unigram model");

            int unkId = model.TryGetProperty("unk_id", out var u) && u.ValueKind == JsonValueKind.Number ? u.GetInt32() : 3;
            var vocab = new Dictionary<string, (int, float)>(260_000, StringComparer.Ordinal);
            int id = 0, maxLen = 1;
            float minScore = 0;
            foreach (var entry in model.GetProperty("vocab").EnumerateArray())
            {
                string piece = entry[0].GetString() ?? "";
                float score = (float)entry[1].GetDouble();
                vocab.TryAdd(piece, (id, score));
                if (piece.Length > maxLen) maxLen = piece.Length;
                if (score < minScore) minScore = score;
                id++;
            }
            return new UnigramTokenizer(vocab, maxLen, minScore, unkId);
        }

        /// <summary>Token ids including &lt;s&gt; and &lt;/s&gt;, at most maxTokens long.</summary>
        public List<int> Encode(string text, int maxTokens)
        {
            var ids = new List<int>(Math.Min(maxTokens, 64)) { BosId };
            int budget = maxTokens - 2;

            string normalized = Normalize(text);
            if (normalized.Length > 0)
            {
                // Metaspace: spaces become '▁' and every word starts with '▁'.
                foreach (var word in normalized.Split(' ', StringSplitOptions.RemoveEmptyEntries))
                {
                    if (ids.Count - 1 >= budget) break;
                    SegmentWord(Space + word, ids, budget);
                }
            }
            ids.Add(EosId);
            return ids;
        }

        private static string Normalize(string text)
        {
            if (string.IsNullOrEmpty(text)) return "";
            string s = text.Normalize(NormalizationForm.FormKC);
            var sb = new StringBuilder(s.Length);
            bool lastSpace = true; // trims leading whitespace
            foreach (char c in s)
            {
                if (char.IsWhiteSpace(c))
                {
                    if (!lastSpace) sb.Append(' ');
                    lastSpace = true;
                }
                else if (char.IsControl(c) || c == '​' || c == '﻿')
                {
                    // dropped, like SentencePiece's nmt normalisation
                }
                else
                {
                    sb.Append(c);
                    lastSpace = false;
                }
            }
            return sb.ToString().TrimEnd();
        }

        /// <summary>Viterbi segmentation of one '▁'-prefixed word; consecutive unknowns are fused.</summary>
        private void SegmentWord(string w, List<int> ids, int budget)
        {
            // Positions on code point boundaries so surrogate pairs are never split.
            var bounds = new List<int>(w.Length + 1) { 0 };
            for (int i = 0; i < w.Length;)
            {
                i += char.IsSurrogatePair(w, i) ? 2 : 1;
                bounds.Add(i);
            }
            int n = bounds.Count - 1;
            var best = new float[n + 1];
            var from = new int[n + 1];
            var pieceId = new int[n + 1];
            for (int i = 1; i <= n; i++) best[i] = float.NegativeInfinity;

            for (int end = 1; end <= n; end++)
            {
                bool singleKnown = false;
                for (int start = end - 1; start >= 0; start--)
                {
                    int len = bounds[end] - bounds[start];
                    if (len > _maxPieceLength) break;
                    if (_vocab.TryGetValue(w.Substring(bounds[start], len), out var p))
                    {
                        if (start == end - 1) singleKnown = true;
                        if (float.IsNegativeInfinity(best[start])) continue;
                        float score = best[start] + p.Score;
                        if (score > best[end]) { best[end] = score; from[end] = start; pieceId[end] = p.Id; }
                    }
                }
                if (!singleKnown)
                {
                    // A code point with no piece of its own becomes <unk>.
                    float score = best[end - 1] + _unkScore;
                    if (score > best[end]) { best[end] = score; from[end] = end - 1; pieceId[end] = UnkId; }
                }
            }

            var seq = new List<int>();
            for (int pos = n; pos > 0; pos = from[pos]) seq.Add(pieceId[pos]);
            seq.Reverse();

            int prev = -1;
            foreach (int id in seq)
            {
                if (id == UnkId && prev == UnkId) continue; // fuse_unk
                if (ids.Count - 1 >= budget) return;
                ids.Add(id);
                prev = id;
            }
        }
    }
}
