using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json;

namespace DailyPrayerTime.Native.Services
{
    // ---------- Quran models (Assets/Content/quran) ----------

    public class QuranTranslationInfo
    {
        [JsonProperty("language")] public string Language { get; set; } = "";
        [JsonProperty("key")] public string Key { get; set; } = "";
        [JsonProperty("title")] public string Title { get; set; } = "";
        [JsonProperty("version")] public string Version { get; set; } = "";
    }

    public class QuranManifest
    {
        [JsonProperty("translations")] public List<QuranTranslationInfo> Translations { get; set; } = new();
        /// <summary>language -> sura number (string) -> name</summary>
        [JsonProperty("sura_names")] public Dictionary<string, Dictionary<string, string>> SuraNames { get; set; } = new();
        [JsonProperty("fetched")] public string Fetched { get; set; } = "";
    }

    public class QuranTranslation
    {
        [JsonProperty("key")] public string Key { get; set; } = "";
        [JsonProperty("language")] public string Language { get; set; } = "";
        [JsonProperty("title")] public string Title { get; set; } = "";
        [JsonProperty("version")] public string Version { get; set; } = "";
        [JsonProperty("url")] public string Url { get; set; } = "";
        /// <summary>Suras[s-1][a-1] = [translation, footnotes]</summary>
        [JsonProperty("suras")] public List<List<List<string>>> Suras { get; set; } = new();
    }

    public class QuranArabic
    {
        [JsonProperty("suras")] public List<List<string>> Suras { get; set; } = new();
    }

    // ---------- Hadith models (Assets/Content/hadith) ----------

    public class HadithCategory
    {
        [JsonProperty("id")] public string Id { get; set; } = "";
        [JsonProperty("title")] public string Title { get; set; } = "";
        [JsonProperty("parent_id")] public string ParentId { get; set; } = "";
        [JsonProperty("count")] public int Count { get; set; }
    }

    public class HadithItem
    {
        [JsonProperty("id")] public string Id { get; set; } = "";
        [JsonProperty("title")] public string Title { get; set; } = "";
        [JsonProperty("hadeeth")] public string Hadeeth { get; set; } = "";
        [JsonProperty("attribution")] public string Attribution { get; set; } = "";
        [JsonProperty("grade")] public string Grade { get; set; } = "";
        [JsonProperty("explanation")] public string Explanation { get; set; } = "";
        [JsonProperty("hints")] public List<string> Hints { get; set; } = new();
        [JsonProperty("categories")] public List<string> Categories { get; set; } = new();
        [JsonProperty("hadeeth_ar")] public string HadeethAr { get; set; } = "";
    }

    public class HadithCollection
    {
        [JsonProperty("language")] public string Language { get; set; } = "";
        [JsonProperty("scope")] public string Scope { get; set; } = "";
        [JsonProperty("fetched")] public string Fetched { get; set; } = "";
        [JsonProperty("dhikr_categories")] public List<string> DhikrCategories { get; set; } = new();
        [JsonProperty("categories")] public List<HadithCategory> Categories { get; set; } = new();
        [JsonProperty("hadeeths")] public List<HadithItem> Hadeeths { get; set; } = new();
    }

    /// <summary>
    /// Loads the bundled QuranEnc.com / HadeethEnc.com content. Text is shown exactly as
    /// published (content policy: no alteration, cite source, keep version info).
    /// </summary>
    public static class ContentService
    {
        public const string QuranSourceUrl = "https://quranenc.com";
        public const string HadithSourceUrl = "https://hadeethenc.com";

        private static readonly object Gate = new();
        private static QuranManifest? _manifest;
        private static QuranArabic? _arabic;
        private static readonly Dictionary<string, QuranTranslation> Translations = new();
        private static readonly Dictionary<string, HadithCollection?> Hadith = new();

        private static string ContentDir => Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Assets", "Content");

        private static T? Load<T>(params string[] parts) where T : class
        {
            string path = Path.Combine(new[] { ContentDir }.Concat(parts).ToArray());
            if (!File.Exists(path)) return null;
            try
            {
                return JsonConvert.DeserializeObject<T>(File.ReadAllText(path));
            }
            catch (Exception ex)
            {
                AppLogger.Log($"Content load failed ({path}): {ex.Message}");
                return null;
            }
        }

        // ---------- Quran ----------

        public static QuranManifest? GetQuranManifest()
        {
            lock (Gate) return _manifest ??= Load<QuranManifest>("quran", "manifest.json");
        }

        public static QuranArabic? GetQuranArabic()
        {
            lock (Gate) return _arabic ??= Load<QuranArabic>("quran", "arabic.json");
        }

        public static QuranTranslation? GetQuranTranslation(string key)
        {
            lock (Gate)
            {
                if (Translations.TryGetValue(key, out var t)) return t;
                t = Load<QuranTranslation>("quran", key + ".json");
                if (t != null) Translations[key] = t;
                return t;
            }
        }

        /// <summary>Translation key for a UI language; English for languages without one (e.g. Arabic).</summary>
        public static string DefaultTranslationKey(string uiLanguage)
        {
            var m = GetQuranManifest();
            return m?.Translations.FirstOrDefault(t => t.Language == uiLanguage)?.Key
                ?? m?.Translations.FirstOrDefault(t => t.Language == "en")?.Key
                ?? "english_saheeh";
        }

        public static string SuraName(int sura, string uiLanguage)
        {
            var names = GetQuranManifest()?.SuraNames;
            string n = sura.ToString();
            if (names != null)
            {
                if (names.TryGetValue(uiLanguage, out var byLang) && byLang.TryGetValue(n, out var name)) return name;
                if (names.TryGetValue("en", out var en) && en.TryGetValue(n, out var enName)) return enName;
            }
            return $"Surah {sura}";
        }

        public static string SuraNameArabic(int sura)
            => GetQuranManifest()?.SuraNames.GetValueOrDefault("ar")?.GetValueOrDefault(sura.ToString()) ?? "";

        // ---------- Hadith ----------

        private static HadithCollection? GetHadithRaw(string lang)
        {
            lock (Gate)
            {
                if (Hadith.TryGetValue(lang, out var h)) return h;
                h = Load<HadithCollection>("hadith", lang + ".json");
                if (h != null) h.DhikrCategories = Subtree(h.Categories, DhikrRootCategories).ToList();
                Hadith[lang] = h;
                return h;
            }
        }

        /// <summary>
        /// Full hadith library for the UI language; falls back to English when only the
        /// adhkar subset (or nothing) exists in that language.
        /// </summary>
        public static HadithCollection? GetHadithLibrary(string uiLanguage)
        {
            var h = GetHadithRaw(uiLanguage);
            if (h != null && h.Scope == "full") return h;
            return GetHadithRaw("en");
        }

        /// <summary>Adhkar &amp; dua hadith in the UI language (subset files exist for hi/id/ml/ta/te).</summary>
        public static HadithCollection? GetAdhkar(string uiLanguage)
            => GetHadithRaw(uiLanguage) ?? GetHadithRaw("en");

        /// <summary>HadeethEnc category ids (same in every language): 268 = supplication &amp; remembrance, 465 = adhkar of salah.</summary>
        private static readonly string[] DhikrRootCategories = { "268", "465" };

        /// <summary>Root category 5 = virtues &amp; manners; used for the daily hadith.</summary>
        private const string VirtuesRootCategory = "5";

        private static HashSet<string> Subtree(List<HadithCategory> cats, IEnumerable<string> roots)
        {
            var result = new HashSet<string>();
            var stack = new Stack<string>(roots.Where(r => cats.Any(c => c.Id == r)));
            while (stack.Count > 0)
            {
                string id = stack.Pop();
                if (!result.Add(id)) continue;
                foreach (var c in cats.Where(c => c.ParentId == id)) stack.Push(c.Id);
            }
            return result;
        }

        /// <summary>Deterministic "hadith of the day" from the full library.</summary>
        public static HadithItem? GetDailyHadith(string uiLanguage, DateTime date)
        {
            var lib = GetHadithLibrary(uiLanguage);
            if (lib == null || lib.Hadeeths.Count == 0) return null;
            // Short hadith on virtues & manners: fits the card and reads well on its own.
            var virtues = Subtree(lib.Categories, new[] { VirtuesRootCategory });
            var pool = lib.Hadeeths.Where(h => h.Hadeeth.Length <= 400 && h.Categories.Any(virtues.Contains)).ToList();
            if (pool.Count < 30) pool = lib.Hadeeths.Where(h => h.Hadeeth.Length <= 400).ToList();
            if (pool.Count < 30) pool = lib.Hadeeths;
            // Knuth multiplicative hash spreads consecutive days across the collection
            // (neighbouring ids usually share a topic).
            ulong day = (ulong)(date.Date.Ticks / TimeSpan.TicksPerDay);
            int index = (int)((day * 2654435761UL) % (ulong)pool.Count);
            return pool[index];
        }
    }
}
