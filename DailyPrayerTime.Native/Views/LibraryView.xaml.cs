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

        public LibraryView()
        {
            InitializeComponent();
            _searchDebounce = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(300) };
            _searchDebounce.Tick += (_, _) => { _searchDebounce.Stop(); ApplyHadithFilter(); };
            _positionSave = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1.5) };
            _positionSave.Tick += (_, _) => { _positionSave.Stop(); SettingsManager.Save(); };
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

                string section = SettingsManager.Current.LibraryLastSection;
                if (section == "hadith") SectionHadith.IsChecked = true;
                else if (section == "adhkar") SectionAdhkar.IsChecked = true;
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
                SectionHadith.IsChecked == true ? "hadith" : SectionAdhkar.IsChecked == true ? "adhkar" : "quran";
            SettingsManager.Save();
            ShowSection();
        }

        private void ShowSection()
        {
            bool quran = SectionQuran.IsChecked == true;
            HadithPanel.Visibility = quran ? Visibility.Collapsed : Visibility.Visible;
            if (quran)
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
                OpenSura(item.Number, 1);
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
