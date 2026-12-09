using System;
using System.Collections.Generic;

namespace DailyPrayerTime.Native.Models
{
    public enum DeedType
    {
        Fard,
        Sunnah,
        Nafl,
        Witr,
        Adhkar,
        Custom
    }

    public class DeedEntry
    {
        public string Label { get; set; } = "";
        public int Count { get; set; }
        public bool IsChecked { get; set; }
        public DeedType Type { get; set; }
        public int Value { get; set; } // For counters (e.g., Rakat count for Nafal)
        
        [System.Text.Json.Serialization.JsonIgnore]
        public bool IsEnabled { get; set; } = true;

        /// <summary>
        /// Label in the current UI language. <see cref="Label"/> stays English on disk
        /// because RakatParser and stored tracker files depend on it.
        /// </summary>
        [System.Text.Json.Serialization.JsonIgnore]
        [Newtonsoft.Json.JsonIgnore]
        public string DisplayLabel
        {
            get
            {
                var loc = LocalizationManager.Instance;
                string T(string key, string fallback)
                {
                    string v = loc.GetString(key);
                    return string.IsNullOrEmpty(v) || v == key ? fallback : v;
                }
                if (Label == "Adhkar") return T("Lib_Adhkar", Label);
                if (Label == "Morning Adhkar") return T("Deed_MorningAdhkar", Label);
                if (Label == "Evening Adhkar") return T("Deed_EveningAdhkar", Label);
                var m = System.Text.RegularExpressions.Regex.Match(Label, @"^(\d+)\s+(Sunnah|Fard|Nafl|Witr|Wajib)\s*(?:\((.+)\))?$",
                    System.Text.RegularExpressions.RegexOptions.IgnoreCase);
                if (!m.Success) return Label;
                string type = char.ToUpper(m.Groups[2].Value[0]) + m.Groups[2].Value.Substring(1).ToLower();
                string text = $"{m.Groups[1].Value} {T("Deed_Type" + type, m.Groups[2].Value)}";
                if (m.Groups[3].Success)
                {
                    string sfx = m.Groups[3].Value.Trim();
                    string sfxKey = sfx.ToLowerInvariant() switch
                    {
                        "mu'akkadah" => "Deed_SfxMuakkadah",
                        "ghair mu'akkadah" => "Deed_SfxGhairMuakkadah",
                        "wajib" => "Deed_SfxWajib",
                        "congregation" => "Deed_SfxCongregation",
                        _ => ""
                    };
                    text += $" ({(sfxKey.Length > 0 ? T(sfxKey, sfx) : sfx)})";
                }
                return text;
            }
        }
    }

    public class DailyDeeds
    {
        public string Date { get; set; } = ""; // Format: YYYY-MM-DD
        public Dictionary<string, List<DeedEntry>> Prayers { get; set; } = new Dictionary<string, List<DeedEntry>>();
        public bool Sawm { get; set; }
        public List<string> ExtraAmols { get; set; } = new List<string>();
        public Dictionary<string, int> TasbihCounts { get; set; } = new Dictionary<string, int>();

        public int TotalTasbihCount
        {
            get
            {
                int total = 0;
                foreach (var count in TasbihCounts.Values)
                    total += count;
                return total;
            }
        }

        public void EnsurePrayer(string prayerName)
        {
            if (!Prayers.ContainsKey(prayerName))
            {
                Prayers[prayerName] = new List<DeedEntry>();
            }
        }
    }
}
