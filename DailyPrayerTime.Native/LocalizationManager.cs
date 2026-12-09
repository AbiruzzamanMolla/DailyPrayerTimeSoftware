using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using Newtonsoft.Json;
using WpfApp = System.Windows.Application;

namespace DailyPrayerTime.Native
{
    public class SoundLanguage
    {
        public string Code { get; set; } = "en";
        public string DisplayName { get; set; } = "English";
    }

    public class LocalizationManager
    {
        private static LocalizationManager? _instance;
        public static LocalizationManager Instance => _instance ??= new LocalizationManager();

        private System.Windows.ResourceDictionary _i18nDictionary = new System.Windows.ResourceDictionary();
        private string _currentLanguage = "en";

        private LocalizationManager()
        {
            // Find the i18n dictionary in app resources if it exists, or add it
            foreach (var dict in WpfApp.Current.Resources.MergedDictionaries)
            {
                if (dict.Contains("is_i18n_dict"))
                {
                    _i18nDictionary = dict;
                    return;
                }
            }
            
            _i18nDictionary.Add("is_i18n_dict", true);
            WpfApp.Current.Resources.MergedDictionaries.Add(_i18nDictionary);
        }

        public void SetLanguage(string langCode)
        {
            try
            {
                string basePath = AppDomain.CurrentDomain.BaseDirectory;
                string filePath = Path.Combine(basePath, "i18n", $"{langCode}.json");

                if (!File.Exists(filePath))
                {
                    // Fallback to English if file missing
                    if (langCode == "en") return;
                    SetLanguage("en");
                    return;
                }

                string json = File.ReadAllText(filePath);
                var data = JsonConvert.DeserializeObject<Dictionary<string, string>>(json);

                if (data != null)
                {
                    _currentLanguage = langCode;
                    ApplyFlowDirectionToOpenWindows();
                    
                    // Store each key in BOTH forms:
                    // 1. With i18n_ prefix → used by C# GetString() calls
                    // 2. Without prefix    → used by XAML {DynamicResource Prayer_Fajr} bindings
                    foreach (var kvp in data)
                    {
                        string bareKey = kvp.Key.StartsWith("i18n_") ? kvp.Key.Substring(5) : kvp.Key;
                        string prefixedKey = kvp.Key.StartsWith("i18n_") ? kvp.Key : "i18n_" + kvp.Key;

                        SetOrAdd(bareKey, kvp.Value);
                        SetOrAdd(prefixedKey, kvp.Value);
                    }
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Error loading language {langCode}: {ex.Message}");
            }
        }

        /// <summary>Arabic is written right-to-left; every other UI language is left-to-right.</summary>
        public bool IsRightToLeft => _currentLanguage == "ar";

        public System.Windows.FlowDirection FlowDirection =>
            IsRightToLeft ? System.Windows.FlowDirection.RightToLeft : System.Windows.FlowDirection.LeftToRight;

        private void ApplyFlowDirectionToOpenWindows()
        {
            if (WpfApp.Current == null) return;
            foreach (System.Windows.Window w in WpfApp.Current.Windows)
                ApplyToWindow(w);
        }

        private static readonly System.Globalization.CultureInfo BanglaCulture =
            System.Globalization.CultureInfo.GetCultureInfo("bn-BD");

        /// <summary>
        /// Applies the UI language's text direction and digit shapes to a window.
        /// Bangla digits are drawn by WPF number substitution, so the underlying strings
        /// (and anything parsed or saved) keep ASCII digits.
        /// </summary>
        public void ApplyToWindow(System.Windows.Window w)
        {
            w.FlowDirection = FlowDirection;
            if (_currentLanguage == "bn")
            {
                System.Windows.Media.NumberSubstitution.SetCultureSource(w, System.Windows.Media.NumberCultureSource.Override);
                System.Windows.Media.NumberSubstitution.SetCultureOverride(w, BanglaCulture);
                System.Windows.Media.NumberSubstitution.SetSubstitution(w, System.Windows.Media.NumberSubstitutionMethod.NativeNational);
            }
            else
            {
                w.ClearValue(System.Windows.Media.NumberSubstitution.CultureSourceProperty);
                w.ClearValue(System.Windows.Media.NumberSubstitution.CultureOverrideProperty);
                w.ClearValue(System.Windows.Media.NumberSubstitution.SubstitutionProperty);
            }
        }

        private void SetOrAdd(string key, string value)
        {
            if (_i18nDictionary.Contains(key))
                _i18nDictionary[key] = value;
            else
                _i18nDictionary.Add(key, value);
        }

        public string GetString(string key)
        {
            // Try both prefixed and non-prefixed as fallback
            string resourceKey = key.StartsWith("i18n_") ? key : "i18n_" + key;
            
            if (_i18nDictionary.Contains(resourceKey))
            {
                return _i18nDictionary[resourceKey] as string ?? key;
            }
            
            // Fallback to exact key if i18n_ prefixed not found
            if (_i18nDictionary.Contains(key))
            {
                return _i18nDictionary[key] as string ?? key;
            }

            return key;
        }

        public string CurrentLanguage => _currentLanguage;
        
        public List<SoundLanguage> GetAvailableSoundLanguages()
        {
            var langs = new List<SoundLanguage>();
            try
            {
                string path = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Assets", "prayer_notificaitons");
                if (Directory.Exists(path))
                {
                    foreach (var dir in Directory.GetDirectories(path))
                    {
                        string code = Path.GetFileName(dir);
                        string displayName = code switch
                        {
                            "en" => "English",
                            "bn" => "বাংলা",
                            "ar" => "العربية",
                            _ => code
                        };
                        langs.Add(new SoundLanguage { Code = code, DisplayName = displayName });
                    }
                }
            }
            catch { }
            return langs.Count > 0 ? langs : new List<SoundLanguage> { new SoundLanguage { Code = "en", DisplayName = "English" } };
        }
    }
}
