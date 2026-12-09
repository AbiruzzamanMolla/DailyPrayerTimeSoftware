using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using DailyPrayerTime.Native.Services;
using DailyPrayerTime.Native.Services.Ai;

namespace DailyPrayerTime.Native.Views
{
    public abstract class NotifyBase : INotifyPropertyChanged
    {
        public event PropertyChangedEventHandler? PropertyChanged;
        protected void Set<T>(ref T field, T value, [CallerMemberName] string? name = null)
        {
            if (EqualityComparer<T>.Default.Equals(field, value)) return;
            field = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
        }
    }

    public class SuraListItem
    {
        public int Number { get; init; }
        public string NumberText { get; init; } = "";
        public string Name { get; init; } = "";
        public string Arabic { get; init; } = "";
        public string Meta { get; init; } = "";
        public string SearchKey { get; init; } = "";
        /// <summary>Set for a verse found by meaning; opens the reader at that verse.</summary>
        public int Ayah { get; init; }
    }

    public class AyahItem : NotifyBase
    {
        public int Sura { get; init; }
        public int Number { get; init; }
        public string Arabic { get; init; } = "";
        public string Translation { get; init; } = "";
        public string Footnotes { get; init; } = "";
        public bool HasTranslation => !string.IsNullOrWhiteSpace(Translation);
        public bool HasFootnotes => !string.IsNullOrWhiteSpace(Footnotes);

        private bool _showFootnotes;
        public bool ShowFootnotes { get => _showFootnotes; set => Set(ref _showFootnotes, value); }

        private bool _isPlaying;
        public bool IsPlaying { get => _isPlaying; set => Set(ref _isPlaying, value); }
    }

    /// <summary>One answer in the Ask section: a stored text with its reference.</summary>
    public class AskResultItem
    {
        public string Kind { get; init; } = "";
        public string Arabic { get; init; } = "";
        public string Text { get; init; } = "";
        public string Reference { get; init; } = "";
        public string Source { get; init; } = "";
        public bool HasArabic => !string.IsNullOrWhiteSpace(Arabic);
        public int Sura { get; init; }
        public int Ayah { get; init; }
        public string HadithId { get; init; } = "";
    }

    public class HadithCardItem : NotifyBase
    {
        public HadithItem Source { get; init; } = new();
        public string Title => Source.Title;
        public string Grade => Source.Grade;
        public string Attribution => Source.Attribution;
        public string Hadeeth => Source.Hadeeth;
        public string Preview => Source.Hadeeth.Length > 240 ? Source.Hadeeth.Substring(0, 240) : Source.Hadeeth;
        public string Arabic => Source.HadeethAr;
        public string Explanation => Source.Explanation;
        public string HintsText => string.Join(Environment.NewLine, Source.Hints.Where(h => !string.IsNullOrWhiteSpace(h)).Select(h => "•  " + h));
        public bool HasGrade => !string.IsNullOrWhiteSpace(Grade);
        public bool HasArabic => !string.IsNullOrWhiteSpace(Arabic);
        public bool HasExplanation => !string.IsNullOrWhiteSpace(Explanation);
        public bool HasHints => Source.Hints.Any(h => !string.IsNullOrWhiteSpace(h));
        public string SourceLine => $"HadeethEnc.com · #{Source.Id}";

        private bool _isExpanded;
        public bool IsExpanded { get => _isExpanded; set => Set(ref _isExpanded, value); }
    }

    /// <summary>
    /// Offline library: Quran (Arabic + translation from QuranEnc.com), hadith and adhkar
    /// (HadeethEnc.com). Content is displayed verbatim with its source and version.
    /// </summary>
    public partial class LibraryView : System.Windows.Controls.UserControl
    {
        // HadeethEnc category ids (identical in every language)
        private static readonly string[] AdhkarQuickTopics = { "301", "465", "313", "302", "307", "308" };
        // Hadith section: "Hajj and Umrah" (with sub-topics such as how to perform Hajj, pillars, rulings)
        private static readonly string[] HadithFeaturedTopics = { "138" };

        private bool _loading;
        private string _lang = "en";
        private List<SuraListItem> _suras = new();
        private int _readerSura = 1;
        private bool _inReader;
        private HadithCollection? _hadithSource;
        private List<HadithItem> _hadithFiltered = new();
        private string _chipCategory = "";
        private readonly DispatcherTimer _searchDebounce;
        private readonly DispatcherTimer _positionSave;

        // Recitation playback
        private readonly System.Windows.Media.MediaPlayer _player = new();
        private int _playSura;          // 0 = nothing loaded
        private int _playAyah;
        private bool _playBasmala;      // playing the basmala before verse 1
        private bool _paused;
        private System.Threading.CancellationTokenSource? _downloadCts;

        // Optional on-device search by meaning
        private int _aiVersion;
        private readonly DispatcherTimer _quranAiDebounce;

        public LibraryView()
        {
            InitializeComponent();
            _searchDebounce = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(300) };
            _searchDebounce.Tick += (_, _) => { _searchDebounce.Stop(); ApplyHadithFilter(); };
            _positionSave = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1.5) };
            _positionSave.Tick += (_, _) => { _positionSave.Stop(); SettingsManager.Save(); };
            _quranAiDebounce = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(450) };
            _quranAiDebounce.Tick += (_, _) => { _quranAiDebounce.Stop(); RunQuranSemantic(); };
            ApplyTextSizes();
            _player.MediaEnded += (_, _) => OnRecitationEnded();
            _player.MediaFailed += (_, _) =>
            {
                StopAudio();
                ShowAudioStatus(L("Lib_AudioError", "Could not play the recitation. Check your internet connection."));
            };
        }

        public void LoadData()
        {
            _loading = true;
            try
            {
                _lang = LocalizationManager.Instance.CurrentLanguage;
                BuildSuraList();
                PopulateTranslationCombo();
                PopulateReciterCombo();
                SuraSearchPlaceholder.SetResourceReference(TextBlock.TextProperty,
                    SemanticSearchService.IsEnabled ? "Lib_SearchSurahOrMeaning" : "Lib_SearchSurah");

                string section = SettingsManager.Current.LibraryLastSection;
                if (section == "hadith") SectionHadith.IsChecked = true;
                else if (section == "adhkar") SectionAdhkar.IsChecked = true;
                else if (section == "ask") SectionAsk.IsChecked = true;
                else SectionQuran.IsChecked = true;
            }
            finally
            {
                _loading = false;
            }
            ShowSection();
        }

        /// <summary>Opens a hadith expanded at the top of the list (home "hadith of the day" card).</summary>
        public void OpenHadith(string hadithId)
        {
            SettingsManager.Current.LibraryLastSection = "hadith";
            LoadData();
            int index = _hadithFiltered.FindIndex(h => h.Id == hadithId);
            if (index < 0 || HadithList.ItemsSource is not List<HadithCardItem> cards) return;
            var item = cards[index];
            item.IsExpanded = true;
            cards.RemoveAt(index);
            cards.Insert(0, item);
            HadithList.Items.Refresh();
            ScrollListToTop(HadithList);
        }

        // ---------- Sections ----------

        private void Section_Checked(object sender, RoutedEventArgs e)
        {
            if (_loading || !IsInitialized) return;
            SettingsManager.Current.LibraryLastSection =
                SectionHadith.IsChecked == true ? "hadith" : SectionAdhkar.IsChecked == true ? "adhkar"
                : SectionAsk.IsChecked == true ? "ask" : "quran";
            SettingsManager.Save();
            ShowSection();
        }

        private void ShowSection()
        {
            bool quran = SectionQuran.IsChecked == true;
            bool ask = SectionAsk.IsChecked == true;
            AskPanel.Visibility = ask ? Visibility.Visible : Visibility.Collapsed;
            HadithPanel.Visibility = quran || ask ? Visibility.Collapsed : Visibility.Visible;
            if (ask)
            {
                StopAudio();
                QuranIndexPanel.Visibility = Visibility.Collapsed;
                QuranReaderPanel.Visibility = Visibility.Collapsed;
                ShowEmpty(false);
                UpdateAskIntro();
                SetAttribution($"{L("Lib_HadithSourceLabel", "Hadith, translation and explanation")}: ", "HadeethEnc.com", ContentService.HadithSourceUrl);
            }
            else if (quran)
            {
                ShowQuranView(_inReader);
            }
            else
            {
                QuranIndexPanel.Visibility = Visibility.Collapsed;
                QuranReaderPanel.Visibility = Visibility.Collapsed;
                LoadHadithSection(adhkar: SectionAdhkar.IsChecked == true);
            }
        }

        // ---------- Quran: index ----------

        private void BuildSuraList()
        {
            var arabic = ContentService.GetQuranArabic();
            string ayatFmt = L("Lib_AyahCount", "{0} verses");
            _suras = Enumerable.Range(1, 114).Select(s =>
            {
                string name = ContentService.SuraName(s, _lang);
                string ar = ContentService.SuraNameArabic(s);
                int count = arabic?.Suras.ElementAtOrDefault(s - 1)?.Count ?? 0;
                return new SuraListItem
                {
                    Number = s,
                    NumberText = Digits(s),
                    Name = name,
                    Arabic = _lang == "ar" ? "" : ar,
                    Meta = string.Format(ayatFmt, Digits(count)),
                    SearchKey = $"{s} {name} {ar} {ContentService.SuraName(s, "en")}",
                };
            }).ToList();
            ApplySuraFilter();
        }

        private void ApplySuraFilter()
        {
            string q = SuraSearchBox.Text.Trim();
            SuraList.ItemsSource = q.Length == 0
                ? _suras
                : _suras.Where(s => s.SearchKey.Contains(q, StringComparison.OrdinalIgnoreCase) || s.NumberText == q).ToList();

            _aiVersion++;
            _quranAiDebounce.Stop();
            SuraAiStatus.Visibility = Visibility.Collapsed;
            if (WantsSemantic(q)) _quranAiDebounce.Start();
        }

        /// <summary>
        /// Small lexical boost on top of the embedding score: results that share more of the
        /// query's words move up (the small model alone favours surface-similar sentences).
        /// </summary>
        private static List<(int Index, float Score)> Rerank(List<(int Index, float Score)> hits, string query, Func<int, string> text)
        {
            var words = query.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)
                .Select(w => w.Trim('.', ',', '?', '!', '"', '\'', '(', ')'))
                .Where(w => w.Length >= 3)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();
            if (words.Count == 0) return hits;
            return hits
                .Select(h =>
                {
                    string t = text(h.Index);
                    int shared = words.Count(w => t.Contains(w, StringComparison.OrdinalIgnoreCase));
                    return (h.Index, Score: h.Score + 0.04f * shared / words.Count);
                })
                .OrderByDescending(h => h.Score)
                .ToList();
        }

        private static bool WantsSemantic(string query) =>
            SemanticSearchService.IsEnabled && query.Length >= 3 && !query.All(char.IsDigit);

        private sealed record QuranCorpus(string Key, List<(int Sura, int Ayah)> Refs, Func<int, string> Text, string SourceTitle);

        /// <summary>All verses in the selected translation (Arabic when "Arabic only").</summary>
        /// <param name="forLang">When set, use that language's default translation (Arabic text for "ar")
        /// instead of the reader's selection.</param>
        private QuranCorpus? GetQuranCorpus(string? forLang = null)
        {
            var arabic = ContentService.GetQuranArabic();
            if (arabic == null) return null;
            string trKey;
            if (forLang == "ar") trKey = "";
            else if (forLang != null) trKey = ContentService.DefaultTranslationKey(forLang) ?? "";
            else
            {
                trKey = TranslationCombo.SelectedItem is ComboBoxItem ti ? (string)ti.Tag : "";
                if (string.IsNullOrEmpty(trKey)) trKey = ContentService.DefaultTranslationKey(_lang) ?? "";
            }
            var translation = string.IsNullOrEmpty(trKey) ? null : ContentService.GetQuranTranslation(trKey);
            var refs = new List<(int, int)>();
            for (int s = 0; s < arabic.Suras.Count; s++)
                for (int a = 0; a < arabic.Suras[s].Count; a++) refs.Add((s + 1, a + 1));
            string Text(int i)
            {
                var (s, a) = refs[i];
                string? t = translation?.Suras.ElementAtOrDefault(s - 1)?.ElementAtOrDefault(a - 1)?.ElementAtOrDefault(0);
                return string.IsNullOrWhiteSpace(t) ? arabic.Suras[s - 1][a - 1] : t;
            }
            string key = translation != null ? $"quran-{trKey}-{translation.Version}" : "quran-ar";
            string title = translation != null ? $"{translation.Title} (v{translation.Version}) — QuranEnc.com" : "QuranEnc.com";
            return new QuranCorpus(key, refs, Text, title);
        }

        private static string HadithIndexKey(HadithCollection src) =>
            $"hadith-{src.Language}-{src.Scope}-{src.Fetched}-{src.Hadeeths.Count}";

        /// <summary>Adds verses that match the search by meaning below the surah matches.</summary>
        private async void RunQuranSemantic()
        {
            string query = SuraSearchBox.Text.Trim();
            if (!WantsSemantic(query)) return;
            int version = _aiVersion;

            var corpus = GetQuranCorpus();
            if (corpus == null) return;
            string key = corpus.Key;
            var refs = corpus.Refs;
            var Text = corpus.Text;

            var progress = new Progress<double>(p =>
            {
                if (version != _aiVersion) return;
                SuraAiStatus.Text = string.Format(L("Lib_AiPreparingFmt", "Preparing search by meaning… {0}%"), Digits((int)(p * 100)));
                SuraAiStatus.Visibility = Visibility.Visible;
            });
            try
            {
                var index = await SemanticSearchService.GetIndexAsync(key, () => refs.Select((_, i) => Text(i)).ToList(), progress);
                if (version != _aiVersion) return;
                var hits = await System.Threading.Tasks.Task.Run(() =>
                {
                    // Verses containing the whole phrase first, then meaning matches re-ranked by shared words.
                    var exact = Enumerable.Range(0, refs.Count)
                        .Where(i => Text(i).Contains(query, StringComparison.OrdinalIgnoreCase))
                        .Take(20).Select(i => (Index: i, Score: 2f)).ToList();
                    var seen = new HashSet<int>(exact.Select(e => e.Index));
                    var semantic = Rerank(SemanticSearchService.Search(index, query, 60), query, i => Text(i))
                        .Where(h => seen.Add(h.Index));
                    return exact.Concat(semantic).Take(20).ToList();
                });
                if (version != _aiVersion) return;

                var verses = hits.Select(h =>
                {
                    var (s, a) = refs[h.Index];
                    string text = Text(h.Index);
                    return new SuraListItem
                    {
                        Number = s,
                        Ayah = a,
                        NumberText = $"{Digits(s)}:{Digits(a)}",
                        Name = text.Length > 160 ? text[..160].TrimEnd() + "…" : text,
                        Meta = ContentService.SuraName(s, _lang),
                    };
                }).ToList();

                var current = (SuraList.ItemsSource as IEnumerable<SuraListItem>)?.Where(i => i.Ayah == 0).ToList() ?? new();
                SuraList.ItemsSource = current.Concat(verses).ToList();
                SuraAiStatus.Text = verses.Count > 0
                    ? string.Format(L("Lib_AiVersesFmt", "{0} verses related by meaning (on-device AI, may be imprecise)"), Digits(verses.Count))
                    : L("Lib_AiNoResults", "No verses found by meaning.");
                SuraAiStatus.Visibility = Visibility.Visible;
            }
            catch (Exception ex)
            {
                AppLogger.Log($"Quran semantic search failed: {ex.Message}");
                if (version == _aiVersion) SuraAiStatus.Visibility = Visibility.Collapsed;
            }
        }

        private void SuraSearch_TextChanged(object sender, TextChangedEventArgs e)
        {
            SuraSearchPlaceholder.Visibility = SuraSearchBox.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
            ContinueCard.Visibility = SuraSearchBox.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
            if (!_loading) ApplySuraFilter();
        }

        private void UpdateContinueCard()
        {
            var s = SettingsManager.Current;
            int sura = Math.Clamp(s.QuranLastSura, 1, 114);
            ContinueTitle.Text = ContentService.SuraName(sura, _lang);
            ContinueSub.Text = string.Format(L("Lib_AyahRef", "Verse {0}"), Digits(Math.Max(1, s.QuranLastAyah)));
            ContinueCard.Visibility = SuraSearchBox.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        }

        private void SuraItem_Click(object sender, RoutedEventArgs e)
        {
            if (sender is FrameworkElement fe && fe.Tag is SuraListItem item)
                OpenSura(item.Number, item.Ayah > 0 ? item.Ayah : 1);
        }

        private void ContinueReading_Click(object sender, MouseButtonEventArgs e)
        {
            var s = SettingsManager.Current;
            OpenSura(Math.Clamp(s.QuranLastSura, 1, 114), Math.Max(1, s.QuranLastAyah));
        }

        private void BackToIndex_Click(object sender, RoutedEventArgs e)
        {
            StopAudio();
            ShowQuranView(reader: false);
        }

        private void ShowQuranView(bool reader)
        {
            _inReader = reader;
            QuranIndexPanel.Visibility = reader ? Visibility.Collapsed : Visibility.Visible;
            QuranReaderPanel.Visibility = reader ? Visibility.Visible : Visibility.Collapsed;
            if (reader)
            {
                RenderSura(Math.Clamp(SettingsManager.Current.QuranLastAyah, 1, 300));
            }
            else
            {
                UpdateContinueCard();
                EmptyText.Visibility = ContentService.GetQuranArabic() == null ? Visibility.Visible : Visibility.Collapsed;
                SetAttribution($"{L("Lib_ArabicTextLabel", "Arabic text")}: ", "QuranEnc.com", ContentService.QuranSourceUrl);
            }
        }

        // ---------- Quran: reader ----------

        private void OpenSura(int sura, int ayah)
        {
            _readerSura = sura;
            SettingsManager.Current.QuranLastSura = sura;
            SettingsManager.Current.QuranLastAyah = ayah;
            SettingsManager.Save();
            _inReader = true;
            QuranIndexPanel.Visibility = Visibility.Collapsed;
            QuranReaderPanel.Visibility = Visibility.Visible;
            RenderSura(ayah);
        }

        private void PrevSura_Click(object sender, RoutedEventArgs e) { if (_readerSura > 1) OpenSura(_readerSura - 1, 1); }
        private void NextSura_Click(object sender, RoutedEventArgs e) { if (_readerSura < 114) OpenSura(_readerSura + 1, 1); }

        private void PopulateTranslationCombo()
        {
            var manifest = ContentService.GetQuranManifest();
            var items = new List<ComboBoxItem>
            {
                new() { Content = L("Lib_ArabicOnly", "Arabic only"), Tag = "" }
            };
            if (manifest != null)
            {
                foreach (var t in manifest.Translations)
                    items.Add(new ComboBoxItem { Content = t.Title, Tag = t.Key, ToolTip = $"{t.Title} (v{t.Version})" });
            }
            TranslationCombo.ItemsSource = items;

            string? key = SettingsManager.Current.QuranTranslationKey;
            if (key == null || (key != "" && items.All(i => (string)i.Tag != key)))
                key = ContentService.DefaultTranslationKey(_lang);
            TranslationCombo.SelectedItem = items.FirstOrDefault(i => (string)i.Tag == key) ?? items.ElementAtOrDefault(1) ?? items[0];
        }

        private void TranslationCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_loading || TranslationCombo.SelectedItem is not ComboBoxItem item) return;
            // Persist only choices the user made (dropdown or keyboard), not programmatic resets.
            if (TranslationCombo.IsDropDownOpen || TranslationCombo.IsKeyboardFocusWithin)
            {
                SettingsManager.Current.QuranTranslationKey = (string)item.Tag;
                SettingsManager.Save();
            }
            if (_inReader) RenderSura(CurrentTopAyah());
        }

        private void RenderSura(int scrollToAyah)
        {
            var arabic = ContentService.GetQuranArabic();
            if (arabic == null || arabic.Suras.Count < 114)
            {
                ShowEmpty(true);
                return;
            }
            ShowEmpty(false);

            int sura = _readerSura = Math.Clamp(SettingsManager.Current.QuranLastSura, 1, 114);
            string key = TranslationCombo.SelectedItem is ComboBoxItem ti ? (string)ti.Tag : "";
            var translation = string.IsNullOrEmpty(key) ? null : ContentService.GetQuranTranslation(key);

            var ayat = arabic.Suras[sura - 1];
            var tr = translation?.Suras.ElementAtOrDefault(sura - 1);
            var items = new List<AyahItem>(ayat.Count);
            for (int i = 0; i < ayat.Count; i++)
            {
                var pair = tr?.ElementAtOrDefault(i);
                items.Add(new AyahItem
                {
                    Sura = sura,
                    Number = i + 1,
                    Arabic = ayat[i],
                    Translation = pair?.ElementAtOrDefault(0) ?? "",
                    Footnotes = pair?.ElementAtOrDefault(1) ?? "",
                });
            }
            AyahList.ItemsSource = items;

            ReaderTitle.Text = $"{Digits(sura)}. {ContentService.SuraName(sura, _lang)}";
            string ar = ContentService.SuraNameArabic(sura);
            string count = string.Format(L("Lib_AyahCount", "{0} verses"), Digits(ayat.Count));
            ReaderSub.Text = count;
            ReaderArabic.Text = _lang == "ar" ? "" : ar;
            PrevSuraBtn.IsEnabled = sura > 1;
            NextSuraBtn.IsEnabled = sura < 114;

            // Keep playing across a translation change; a different surah stops the recitation.
            if (_playSura != 0 && _playSura != sura) StopAudio();
            else if (_playSura == sura && !_playBasmala && _playAyah <= items.Count) items[_playAyah - 1].IsPlaying = true;
            UpdateDownloadButton();

            int target = Math.Clamp(scrollToAyah, 1, ayat.Count) - 1;
            Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () =>
            {
                var sv = GetScroll(AyahList);
                if (sv == null) return;
                sv.ScrollChanged -= AyahScroll_ScrollChanged;
                sv.ScrollToVerticalOffset(target); // item-based offset (CanContentScroll)
                sv.ScrollChanged += AyahScroll_ScrollChanged;
            });

            if (translation != null)
                SetAttribution($"{L("Lib_TranslationLabel", "Translation")}: {translation.Title} (v{translation.Version}) — ", "QuranEnc.com", translation.Url);
            else
                SetAttribution($"{L("Lib_ArabicTextLabel", "Arabic text")}: ", "QuranEnc.com", ContentService.QuranSourceUrl);
        }

        private int CurrentTopAyah()
        {
            var sv = GetScroll(AyahList);
            return sv == null ? 1 : (int)sv.VerticalOffset + 1;
        }

        private void AyahScroll_ScrollChanged(object sender, ScrollChangedEventArgs e)
        {
            if (!_inReader || e.VerticalChange == 0) return;
            SettingsManager.Current.QuranLastAyah = CurrentTopAyah();
            _positionSave.Stop();
            _positionSave.Start();
        }

        private void ToggleFootnotes_Click(object sender, RoutedEventArgs e)
        {
            if (sender is FrameworkElement fe && fe.Tag is AyahItem ayah)
                ayah.ShowFootnotes = !ayah.ShowFootnotes;
        }

        private void CopyAyah_Click(object sender, RoutedEventArgs e)
        {
            if (sender is not FrameworkElement fe || fe.Tag is not AyahItem a) return;
            string key = TranslationCombo.SelectedItem is ComboBoxItem ti ? (string)ti.Tag : "";
            var translation = string.IsNullOrEmpty(key) ? null : ContentService.GetQuranTranslation(key);
            string reference = $"{ContentService.SuraName(a.Sura, _lang)} {a.Sura}:{a.Number}";
            string source = translation != null ? $"{translation.Title} — QuranEnc.com" : "QuranEnc.com";
            string text = string.Join(Environment.NewLine + Environment.NewLine,
                new[] { a.Arabic, a.Translation, $"[{reference}] {source}" }.Where(s => !string.IsNullOrWhiteSpace(s)));
            CopyToClipboard(text, fe);
        }

        // ---------- Recitation ----------

        private string ReciterId => QuranAudioService.Get(SettingsManager.Current.QuranReciter).Id;

        private List<AyahItem>? CurrentAyat => AyahList.ItemsSource as List<AyahItem>;

        private void PopulateReciterCombo()
        {
            var items = QuranAudioService.Reciters
                .Select(r => new ComboBoxItem { Content = _lang == "ar" ? r.ArabicName : r.Name, Tag = r.Id, ToolTip = $"{r.Name} — EveryAyah.com" })
                .ToList();
            ReciterCombo.ItemsSource = items;
            ReciterCombo.SelectedItem = items.FirstOrDefault(i => (string)i.Tag == ReciterId) ?? items[0];
        }

        private void ReciterCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_loading || ReciterCombo.SelectedItem is not ComboBoxItem item) return;
            if ((string)item.Tag == SettingsManager.Current.QuranReciter) return;
            SettingsManager.Current.QuranReciter = (string)item.Tag;
            SettingsManager.Save();
            UpdateDownloadButton();
            if (_playSura != 0 && !_paused) PlayCurrent(); // same verse, new voice
        }

        private void PlayPause_Click(object sender, RoutedEventArgs e)
        {
            if (_playSura == 0) { StartRecitation(CurrentTopAyah()); return; }
            if (_paused) { _player.Play(); _paused = false; }
            else { _player.Pause(); _paused = true; }
            UpdatePlayerButtons();
        }

        private void StopAudio_Click(object sender, RoutedEventArgs e) => StopAudio();

        private void PlayAyah_Click(object sender, RoutedEventArgs e)
        {
            if (sender is FrameworkElement fe && fe.Tag is AyahItem a) StartRecitation(a.Number);
        }

        private void StartRecitation(int ayah)
        {
            var ayat = CurrentAyat;
            if (ayat == null || ayat.Count == 0) return;
            _playSura = _readerSura;
            _playAyah = Math.Clamp(ayah, 1, ayat.Count);
            // Al-Fatihah has the basmala as verse 1; At-Tawbah has none.
            _playBasmala = _playAyah == 1 && _playSura != 1 && _playSura != 9;
            PlayCurrent();
        }

        private void PlayCurrent()
        {
            var ayat = CurrentAyat;
            if (ayat == null || _playSura == 0) return;
            foreach (var a in ayat) a.IsPlaying = false;

            var uri = _playBasmala
                ? QuranAudioService.GetSource(ReciterId, 1, 1)
                : QuranAudioService.GetSource(ReciterId, _playSura, _playAyah);
            _player.Open(uri);
            _player.Play();
            _paused = false;

            if (!_playBasmala)
            {
                ayat[_playAyah - 1].IsPlaying = true;
                BringAyahIntoView(_playAyah);
            }
            var reciter = QuranAudioService.Get(ReciterId);
            string verse = _playBasmala
                ? L("Lib_Basmala", "Basmala")
                : string.Format(L("Lib_VerseFmt", "Verse {0}"), Digits(_playAyah));
            ShowAudioStatus($"{(_lang == "ar" ? reciter.ArabicName : reciter.Name)} · {verse} · EveryAyah.com");
            UpdatePlayerButtons();
        }

        private void OnRecitationEnded()
        {
            var ayat = CurrentAyat;
            if (ayat == null || _playSura == 0) return;
            if (_playBasmala) _playBasmala = false;
            else if (_playAyah < ayat.Count) _playAyah++;
            else { StopAudio(); return; }
            PlayCurrent();
        }

        private void StopAudio()
        {
            bool wasPlaying = _playSura != 0;
            _player.Stop();
            _player.Close();
            _playSura = 0;
            _playBasmala = false;
            _paused = false;
            if (CurrentAyat is { } ayat) foreach (var a in ayat) a.IsPlaying = false;
            if (wasPlaying && _downloadCts == null) AudioStatus.Visibility = Visibility.Collapsed;
            UpdatePlayerButtons();
        }

        private void BringAyahIntoView(int ayah)
        {
            var sv = GetScroll(AyahList);
            if (sv == null) return;
            int index = ayah - 1;
            // Item-based scrolling: offsets are item indexes.
            if (index < sv.VerticalOffset || index >= sv.VerticalOffset + Math.Max(1, sv.ViewportHeight - 1))
                sv.ScrollToVerticalOffset(index);
        }

        private void UpdatePlayerButtons()
        {
            bool playing = _playSura != 0 && !_paused;
            PlayPauseIcon.Data = (System.Windows.Media.Geometry)FindResource(playing ? "IcoPause" : "IcoPlay");
            string tip = playing ? L("Lib_Pause", "Pause") : L("Lib_Play", "Play");
            PlayPauseBtn.ToolTip = tip;
            System.Windows.Automation.AutomationProperties.SetName(PlayPauseBtn, tip);
            StopBtn.IsEnabled = _playSura != 0;
        }

        private void ShowAudioStatus(string text)
        {
            AudioStatus.Text = text;
            AudioStatus.Visibility = Visibility.Visible;
        }

        private void UpdateDownloadButton()
        {
            if (_downloadCts != null) return; // keeps the cancel state while downloading
            int count = CurrentAyat?.Count ?? 0;
            bool downloaded = count > 0 && QuranAudioService.IsSuraDownloaded(ReciterId, _readerSura, count);
            DownloadIcon.Data = (System.Windows.Media.Geometry)FindResource(downloaded ? "IcoTrash" : "IcoDownload");
            string tip = downloaded
                ? L("Lib_RemoveDownload", "Remove downloaded audio")
                : L("Lib_DownloadSurah", "Download this surah for offline listening");
            DownloadBtn.ToolTip = tip;
            System.Windows.Automation.AutomationProperties.SetName(DownloadBtn, tip);
        }

        private async void DownloadSura_Click(object sender, RoutedEventArgs e)
        {
            if (_downloadCts != null) { _downloadCts.Cancel(); return; }

            int count = CurrentAyat?.Count ?? 0;
            if (count == 0) return;
            int sura = _readerSura;
            string reciter = ReciterId;

            if (QuranAudioService.IsSuraDownloaded(reciter, sura, count))
            {
                var owner = Window.GetWindow(this);
                var answer = owner != null
                    ? System.Windows.MessageBox.Show(owner,
                        L("Lib_RemoveDownloadConfirm", "Remove the downloaded audio of this surah? You can still stream it."),
                        ContentService.SuraName(sura, _lang), MessageBoxButton.YesNo, MessageBoxImage.Question)
                    : MessageBoxResult.No;
                if (answer != MessageBoxResult.Yes) return;
                if (_playSura == sura) StopAudio();
                try { QuranAudioService.DeleteSura(reciter, sura); }
                catch (Exception ex) { AppLogger.Log($"Quran audio delete failed: {ex.Message}"); }
                ShowAudioStatus(L("Lib_DownloadRemoved", "Downloaded audio removed."));
                UpdateDownloadButton();
                return;
            }

            _downloadCts = new System.Threading.CancellationTokenSource();
            DownloadIcon.Data = (System.Windows.Media.Geometry)FindResource("IcoClose");
            DownloadBtn.ToolTip = L("Lib_CancelDownload", "Cancel download");
            string fmt = L("Lib_DownloadingFmt", "Downloading {0} of {1}");
            ShowAudioStatus(string.Format(fmt, Digits(0), Digits(count)));
            var progress = new Progress<int>(n => ShowAudioStatus(string.Format(fmt, Digits(n), Digits(count))));
            try
            {
                await QuranAudioService.DownloadSuraAsync(reciter, sura, count, progress, _downloadCts.Token);
                ShowAudioStatus(L("Lib_Downloaded", "Saved for offline listening."));
            }
            catch (OperationCanceledException)
            {
                ShowAudioStatus(L("Lib_DownloadCancelled", "Download cancelled."));
            }
            catch (Exception ex)
            {
                AppLogger.Log($"Quran audio download failed: {ex.Message}");
                ShowAudioStatus(L("Lib_DownloadFailed", "Download failed. Check your internet connection."));
            }
            finally
            {
                _downloadCts.Dispose();
                _downloadCts = null;
                UpdateDownloadButton();
            }
        }

        // ---------- Ask ----------
        // Answers are only texts already in the Library, shown verbatim with their reference.
        // Nothing is generated; ruling (fatwa) questions are declined.

        private const float AskMinScore = 0.845f;

        /// <summary>Language of the question by its script; Latin keeps a Latin UI language (en/id), else English.</summary>
        private string QuestionLanguage(string q)
        {
            foreach (char c in q)
            {
                if (c >= 'ঀ' && c <= '৿') return "bn";
                if (c >= '؀' && c <= 'ۿ') return "ar";
                if (c >= 'ऀ' && c <= 'ॿ') return "hi";
                if (c >= 'ഀ' && c <= 'ൿ') return "ml";
                if (c >= '஀' && c <= '௿') return "ta";
                if (c >= 'ఀ' && c <= '౿') return "te";
            }
            return _lang is "en" or "id" ? _lang : "en";
        }

        private static int WordCount(string text) =>
            text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Length;

        private void UpdateAskIntro()
        {
            AskStatus.SetResourceReference(TextBlock.TextProperty,
                SemanticSearchService.IsEnabled ? "Ask_Intro" : "Ask_NeedsAi");
        }

        private void AskBox_TextChanged(object sender, TextChangedEventArgs e) =>
            AskPlaceholder.Visibility = AskBox.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;

        private void AskBox_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Enter) { e.Handled = true; RunAsk(); }
        }

        private void Ask_Click(object sender, RoutedEventArgs e) => RunAsk();

        private async void RunAsk()
        {
            string question = AskBox.Text.Trim();
            if (question.Length < 3) return;
            int version = ++_aiVersion;
            AskResults.ItemsSource = null;

            if (!SemanticSearchService.IsEnabled) { UpdateAskIntro(); return; }
            if (FatwaGuard.IsRulingQuestion(question))
            {
                AskStatus.SetResourceReference(TextBlock.TextProperty, "Ask_FatwaRefusal");
                return;
            }

            // Search the texts in the language the question is written in: the small model matches
            // poorly across languages (a Bangla question against English verses).
            string askLang = QuestionLanguage(question);
            var hadiths = ContentService.GetHadithLibrary(askLang);
            var corpus = GetQuranCorpus(askLang == _lang ? null : askLang);
            void Preparing(double p)
            {
                if (version != _aiVersion) return;
                AskStatus.Text = string.Format(L("Lib_AiPreparingFmt", "Preparing search by meaning… {0}%"), Digits((int)(p * 100)));
            }
            AskStatus.Text = L("Ask_Searching", "Searching the Library…");

            try
            {
                var results = new List<AskResultItem>();
                if (corpus != null)
                {
                    var index = await SemanticSearchService.GetIndexAsync(corpus.Key,
                        () => corpus.Refs.Select((_, i) => corpus.Text(i)).ToList(), new Progress<double>(Preparing));
                    if (version != _aiVersion) return;
                    var hits = await System.Threading.Tasks.Task.Run(() =>
                        Rerank(SemanticSearchService.Search(index, question, 30), question, corpus.Text)
                            // Very short verses ("The Most Merciful") sit close to almost any query; they are not answers.
                            .Where(h => h.Score >= AskMinScore && WordCount(corpus.Text(h.Index)) >= 6).Take(3).ToList());
                    var arabic = ContentService.GetQuranArabic();
                    foreach (var h in hits)
                    {
                        var (s, a) = corpus.Refs[h.Index];
                        string arText = arabic?.Suras.ElementAtOrDefault(s - 1)?.ElementAtOrDefault(a - 1) ?? "";
                        string text = corpus.Text(h.Index);
                        results.Add(new AskResultItem
                        {
                            Kind = L("Ask_KindQuran", "Quran"),
                            Arabic = arText,
                            Text = text == arText ? "" : text,
                            Reference = $"{ContentService.SuraName(s, _lang)} {Digits(s)}:{Digits(a)}",
                            Source = corpus.SourceTitle,
                            Sura = s,
                            Ayah = a,
                        });
                    }
                }

                if (hadiths != null)
                {
                    var all = hadiths.Hadeeths;
                    var index = await SemanticSearchService.GetIndexAsync(HadithIndexKey(hadiths),
                        () => all.Select(h => $"{h.Title} {h.Hadeeth}").ToList(), new Progress<double>(Preparing));
                    if (version != _aiVersion) return;
                    var hits = await System.Threading.Tasks.Task.Run(() =>
                        Rerank(SemanticSearchService.Search(index, question, 15), question, i => $"{all[i].Title} {all[i].Hadeeth}")
                            .Where(h => h.Score >= AskMinScore).Take(3).ToList());
                    foreach (var h in hits)
                    {
                        var item = all[h.Index];
                        string grade = string.IsNullOrWhiteSpace(item.Grade) ? "" : $" · {item.Grade}";
                        results.Add(new AskResultItem
                        {
                            Kind = L("Ask_KindHadith", "Hadith"),
                            Arabic = item.HadeethAr == item.Hadeeth ? "" : item.HadeethAr,
                            Text = item.Hadeeth,
                            Reference = $"{item.Attribution}{grade}",
                            Source = $"HadeethEnc.com · #{item.Id}",
                            HadithId = item.Id,
                        });
                    }
                }

                if (version != _aiVersion) return;
                // Every item carries its reference; with nothing above the score floor, show nothing.
                AskResults.ItemsSource = results;
                AskStatus.SetResourceReference(TextBlock.TextProperty, results.Count > 0 ? "Ask_ResultsNote" : "Ask_NoAnswer");
                ScrollListToTop(AskResults);
            }
            catch (Exception ex)
            {
                AppLogger.Log($"Ask failed: {ex.Message}");
                if (version == _aiVersion) AskStatus.SetResourceReference(TextBlock.TextProperty, "Ask_Error");
            }
        }

        private void AskOpen_Click(object sender, RoutedEventArgs e)
        {
            if (sender is not FrameworkElement fe || fe.Tag is not AskResultItem item) return;
            if (item.Sura > 0)
            {
                _loading = true;
                SectionQuran.IsChecked = true;
                _loading = false;
                SettingsManager.Current.LibraryLastSection = "quran";
                AskPanel.Visibility = Visibility.Collapsed;
                HadithPanel.Visibility = Visibility.Collapsed;
                OpenSura(item.Sura, item.Ayah);
            }
            else if (item.HadithId != "")
            {
                OpenHadith(item.HadithId);
            }
        }

        // ---------- Text size ----------

        private void TextSmaller_Click(object sender, RoutedEventArgs e) => ChangeTextSize(-1);
        private void TextLarger_Click(object sender, RoutedEventArgs e) => ChangeTextSize(+1);

        private void ChangeTextSize(int step)
        {
            var s = SettingsManager.Current;
            s.LibraryTextStep = Math.Clamp(s.LibraryTextStep + step, -2, 5);
            SettingsManager.Save();
            ApplyTextSizes();
        }

        private void ApplyTextSizes()
        {
            int step = Math.Clamp(SettingsManager.Current.LibraryTextStep, -2, 5);
            Resources["LibArabicSize"] = 26.0 + step * 3;
            Resources["LibTextSize"] = 13.0 + step * 1.5;
        }

        // ---------- Hadith / Adhkar ----------

        private void LoadHadithSection(bool adhkar)
        {
            _hadithSource = adhkar ? ContentService.GetAdhkar(_lang) : ContentService.GetHadithLibrary(_lang);
            if (_hadithSource == null)
            {
                ShowEmpty(true);
                return;
            }
            ShowEmpty(false);

            _loading = true;
            SearchBox.Text = "";
            _chipCategory = "";
            BuildChips(adhkar);
            UpdateSubTopics();
            _loading = false;

            ApplyHadithFilter();
            ScrollListToTop(HadithList);
            SetAttribution($"{L("Lib_HadithSourceLabel", "Hadith, translation and explanation")}: ", "HadeethEnc.com", ContentService.HadithSourceUrl);
        }

        private void BuildChips(bool adhkar)
        {
            ChipPanel.Children.Clear();
            var cats = _hadithSource!.Categories;
            IEnumerable<HadithCategory> chips;
            if (adhkar)
            {
                var allowed = new HashSet<string>(_hadithSource.DhikrCategories);
                chips = AdhkarQuickTopics.Select(id => cats.FirstOrDefault(c => c.Id == id && allowed.Contains(c.Id))).OfType<HadithCategory>();
            }
            else
            {
                var ids = new HashSet<string>(cats.Select(c => c.Id));
                chips = cats.Where(c => !ids.Contains(c.ParentId));
            }

            AddChip(L("Lib_All", "All"), "", true);
            if (!adhkar)
            {
                // Featured topics that sit deep in the tree (e.g. Hajj & Umrah under Fiqh).
                foreach (var id in HadithFeaturedTopics)
                {
                    var c = cats.FirstOrDefault(x => x.Id == id);
                    if (c != null) AddChip(c.Title, c.Id, false);
                }
            }
            foreach (var c in chips) AddChip(c.Title, c.Id, false);
            ChipScroller.ScrollToHorizontalOffset(0);
        }

        private void AddChip(string title, string id, bool isChecked)
        {
            var chip = new RadioButton
            {
                GroupName = "LibChips",
                Style = (Style)FindResource("ChipStyle"),
                Content = new TextBlock { Text = title, TextTrimming = TextTrimming.CharacterEllipsis },
                Tag = id,
                ToolTip = title,
                IsChecked = isChecked,
            };
            chip.Checked += Chip_Checked;
            ChipPanel.Children.Add(chip);
        }

        private void Chip_Checked(object sender, RoutedEventArgs e)
        {
            if (_loading || sender is not RadioButton rb) return;
            _chipCategory = (string)rb.Tag;
            _loading = true;
            UpdateSubTopics();
            _loading = false;
            ApplyHadithFilter();
        }

        /// <summary>Hadith section: once a top-level topic is picked, its sub-topics are offered in a dropdown.</summary>
        private void UpdateSubTopics()
        {
            bool adhkar = SectionAdhkar.IsChecked == true;
            var children = _hadithSource == null || adhkar || _chipCategory == ""
                ? new List<HadithCategory>()
                : _hadithSource.Categories.Where(c => c.ParentId == _chipCategory).ToList();
            if (children.Count == 0)
            {
                SubTopicCombo.ItemsSource = null;
                SubTopicCombo.Visibility = Visibility.Collapsed;
                return;
            }
            var items = new List<ComboBoxItem> { new() { Content = L("Lib_AllSubTopics", "All sub-topics"), Tag = "" } };
            AddCategoryItems(items, _hadithSource!.Categories, children, 0);
            SubTopicCombo.ItemsSource = items;
            SubTopicCombo.SelectedIndex = 0;
            SubTopicCombo.Visibility = Visibility.Visible;
        }

        private static void AddCategoryItems(List<ComboBoxItem> items, List<HadithCategory> all, List<HadithCategory> level, int depth)
        {
            foreach (var c in level)
            {
                items.Add(new ComboBoxItem { Content = new string(' ', depth * 4) + c.Title, Tag = c.Id });
                AddCategoryItems(items, all, all.Where(x => x.ParentId == c.Id).ToList(), depth + 1);
            }
        }

        private void SubTopicCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_loading) return;
            ApplyHadithFilter();
        }

        private void ChipScroller_PreviewMouseWheel(object sender, MouseWheelEventArgs e)
        {
            ChipScroller.ScrollToHorizontalOffset(ChipScroller.HorizontalOffset - e.Delta / 2.0);
            e.Handled = true;
        }

        private void SearchBox_TextChanged(object sender, TextChangedEventArgs e)
        {
            bool empty = string.IsNullOrEmpty(SearchBox.Text);
            SearchPlaceholder.Visibility = empty ? Visibility.Visible : Visibility.Collapsed;
            ClearSearchBtn.Visibility = empty ? Visibility.Collapsed : Visibility.Visible;
            if (_loading) return;
            _searchDebounce.Stop();
            _searchDebounce.Start();
        }

        private void ClearSearch_Click(object sender, RoutedEventArgs e)
        {
            SearchBox.Text = "";
            SearchBox.Focus();
        }

        private void ApplyHadithFilter()
        {
            if (_hadithSource == null) return;
            bool adhkar = SectionAdhkar.IsChecked == true;
            string subId = SubTopicCombo.Visibility == Visibility.Visible && SubTopicCombo.SelectedItem is ComboBoxItem si ? (string)si.Tag : "";
            string categoryId = subId != "" ? subId : _chipCategory;
            string query = SearchBox.Text.Trim();

            HashSet<string>? scope = null;
            if (!string.IsNullOrEmpty(categoryId))
                scope = Subtree(_hadithSource.Categories, categoryId);
            else if (adhkar)
                scope = new HashSet<string>(_hadithSource.DhikrCategories);

            IEnumerable<HadithItem> q = _hadithSource.Hadeeths;
            if (scope != null) q = q.Where(h => h.Categories.Any(scope.Contains));
            if (query.Length > 0)
            {
                q = q.Where(h =>
                    h.Title.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                    h.Hadeeth.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                    h.HadeethAr.Contains(query, StringComparison.Ordinal) ||
                    h.Id == query);
            }

            _hadithFiltered = q.ToList();
            HadithList.ItemsSource = _hadithFiltered.Select(h => new HadithCardItem { Source = h }).ToList();
            ScrollListToTop(HadithList);
            ResultCountText.Text = string.Format(L("Lib_ResultCount", "{0} hadith"), Digits(_hadithFiltered.Count));
            EmptyText.Visibility = _hadithFiltered.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

            _aiVersion++;
            if (WantsSemantic(query) && query != _hadithFiltered.FirstOrDefault()?.Id)
                RunHadithSemantic(_aiVersion, query, scope, _hadithFiltered);
        }

        /// <summary>Appends hadith that match the search by meaning after the keyword matches.</summary>
        private async void RunHadithSemantic(int version, string query, HashSet<string>? scope, List<HadithItem> keywordHits)
        {
            var src = _hadithSource;
            if (src == null) return;
            var all = src.Hadeeths;
            string key = HadithIndexKey(src);
            string keywordCount = string.Format(L("Lib_ResultCount", "{0} hadith"), Digits(keywordHits.Count));

            var progress = new Progress<double>(p =>
            {
                if (version != _aiVersion) return;
                ResultCountText.Text = keywordCount + " · " +
                    string.Format(L("Lib_AiPreparingFmt", "Preparing search by meaning… {0}%"), Digits((int)(p * 100)));
            });
            try
            {
                var index = await SemanticSearchService.GetIndexAsync(key, () => all.Select(h => $"{h.Title} {h.Hadeeth}").ToList(), progress);
                if (version != _aiVersion) return;
                var hits = await System.Threading.Tasks.Task.Run(() =>
                    Rerank(SemanticSearchService.Search(index, query, 60, i => scope == null || all[i].Categories.Any(scope.Contains)),
                        query, i => $"{all[i].Title} {all[i].Hadeeth}").Take(40).ToList());
                if (version != _aiVersion) return;

                var seen = new HashSet<string>(keywordHits.Select(h => h.Id));
                var extra = hits.Select(h => all[h.Index]).Where(h => seen.Add(h.Id)).ToList();
                ResultCountText.Text = keywordCount + " · " +
                    string.Format(L("Lib_AiRelatedFmt", "{0} related by meaning (on-device AI, may be imprecise)"), Digits(extra.Count));
                if (extra.Count == 0) return;

                _hadithFiltered = keywordHits.Concat(extra).ToList();
                HadithList.ItemsSource = _hadithFiltered.Select(h => new HadithCardItem { Source = h }).ToList();
                EmptyText.Visibility = Visibility.Collapsed;
            }
            catch (Exception ex)
            {
                AppLogger.Log($"Hadith semantic search failed: {ex.Message}");
                if (version == _aiVersion) ResultCountText.Text = keywordCount;
            }
        }

        private static HashSet<string> Subtree(List<HadithCategory> cats, string rootId)
        {
            var result = new HashSet<string>();
            var stack = new Stack<string>();
            stack.Push(rootId);
            while (stack.Count > 0)
            {
                string id = stack.Pop();
                if (!result.Add(id)) continue;
                foreach (var c in cats.Where(c => c.ParentId == id)) stack.Push(c.Id);
            }
            return result;
        }

        private void HadithCard_Click(object sender, MouseButtonEventArgs e)
        {
            if (sender is not FrameworkElement fe || fe.DataContext is not HadithCardItem item) return;
            // Inside an open card only the header row collapses it; text stays selectable.
            if (e.OriginalSource is DependencyObject d &&
                (FindParent<System.Windows.Controls.Primitives.TextBoxBase>(d) != null ||
                 FindParent<System.Windows.Controls.Primitives.ButtonBase>(d) != null)) return;
            if (item.IsExpanded && e.GetPosition(fe).Y > 48) return;
            item.IsExpanded = !item.IsExpanded;
        }

        private void CopyHadith_Click(object sender, RoutedEventArgs e)
        {
            if (sender is not FrameworkElement fe || fe.Tag is not HadithCardItem item) return;
            var h = item.Source;
            string text = string.Join(Environment.NewLine + Environment.NewLine, new[]
            {
                h.HadeethAr, h.Hadeeth,
                string.IsNullOrWhiteSpace(h.Grade) ? h.Attribution : $"{h.Grade} — {h.Attribution}",
                HadithUrl(h),
            }.Where(s => !string.IsNullOrWhiteSpace(s)));
            CopyToClipboard(text, fe);
        }

        private void OpenHadithSource_Click(object sender, RoutedEventArgs e)
        {
            if (sender is FrameworkElement fe && fe.Tag is HadithCardItem item)
                OpenUrl(HadithUrl(item.Source));
        }

        private string HadithUrl(HadithItem h)
        {
            string lang = _hadithSource?.Language is { Length: > 0 } l ? l : _lang;
            return $"{ContentService.HadithSourceUrl}/{lang}/browse/hadith/{h.Id}";
        }

        // ---------- Helpers ----------

        private void CopyToClipboard(string text, FrameworkElement origin)
        {
            try
            {
                System.Windows.Clipboard.SetText(text);
                var tip = new System.Windows.Controls.ToolTip { Content = L("Lib_Copied", "Copied"), PlacementTarget = origin, IsOpen = true };
                var close = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1.2) };
                close.Tick += (_, _) => { close.Stop(); tip.IsOpen = false; };
                close.Start();
            }
            catch { /* clipboard busy */ }
        }

        private void ShowEmpty(bool empty)
        {
            EmptyText.Visibility = empty ? Visibility.Visible : Visibility.Collapsed;
            if (empty)
            {
                AyahList.ItemsSource = null;
                HadithList.ItemsSource = null;
            }
        }

        private string _attributionUrl = "";

        private void SetAttribution(string prefix, string linkText, string url)
        {
            AttributionRun.Text = prefix;
            AttributionLinkRun.Text = linkText;
            _attributionUrl = url;
        }

        private void AttributionLink_Click(object sender, RoutedEventArgs e) => OpenUrl(_attributionUrl);

        private static void OpenUrl(string url)
        {
            if (string.IsNullOrEmpty(url)) return;
            try
            {
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(url) { UseShellExecute = true });
            }
            catch (Exception ex)
            {
                AppLogger.Log($"Open link failed: {ex.Message}");
            }
        }

        private string Digits(int n)
        {
            string s = n.ToString();
            if (_lang != "bn") return s;
            return new string(s.Select(c => c is >= '0' and <= '9' ? (char)('০' + (c - '0')) : c).ToArray());
        }

        private static ScrollViewer? GetScroll(ItemsControl list)
            => list.Template?.FindName("Scroll", list) as ScrollViewer ?? FindChild<ScrollViewer>(list);

        private static void ScrollListToTop(ItemsControl list) => GetScroll(list)?.ScrollToTop();

        private static T? FindParent<T>(DependencyObject child) where T : DependencyObject
        {
            var current = child;
            while (current != null)
            {
                if (current is T match) return match;
                current = current is System.Windows.Media.Visual || current is System.Windows.Media.Media3D.Visual3D
                    ? System.Windows.Media.VisualTreeHelper.GetParent(current)
                    : LogicalTreeHelper.GetParent(current);
            }
            return null;
        }

        private static T? FindChild<T>(DependencyObject parent) where T : DependencyObject
        {
            int n = System.Windows.Media.VisualTreeHelper.GetChildrenCount(parent);
            for (int i = 0; i < n; i++)
            {
                var c = System.Windows.Media.VisualTreeHelper.GetChild(parent, i);
                if (c is T t) return t;
                var deeper = FindChild<T>(c);
                if (deeper != null) return deeper;
            }
            return null;
        }

        private static string L(string key, string fallback)
        {
            string value = LocalizationManager.Instance.GetString(key);
            return value == key || value == "i18n_" + key ? fallback : value;
        }
    }
}
