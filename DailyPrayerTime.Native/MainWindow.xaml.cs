using System;
using System.Linq;
using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;
using System.Diagnostics;
using Forms = System.Windows.Forms;
using Batoulapps.Adhan;
using Microsoft.Toolkit.Uwp.Notifications;
using WColor = System.Windows.Media.Color;
using WColorConverter = System.Windows.Media.ColorConverter;
using System.Net.Http;
using System.IO;
using System.Threading.Tasks;
using System.Windows.Input;
using System.Text.Json;

namespace DailyPrayerTime.Native
{
    using DailyPrayerTime.Native.Models;
    using DailyPrayerTime.Native.Services;
    public partial class MainWindow : Window
    {
        private const string TimeFmtFull = "hh:mm tt";
        private const string TimeFmtShort = "hh:mm";

        private DispatcherTimer? _timer;
        private CombinedPrayerTimes? _todayPrayerTimes;
        private CombinedPrayerTimes? _tomorrowPrayerTimes;
        private OverlayWindow? _overlay;
        private DesktopWidgetWindow? _widget;
        private Forms.ToolStripMenuItem? _trayWidgetItem;
        private TaskbarWindow? _taskbarWindow;
        private EnhancedTaskbarWindow? _enhancedTaskbarWindow;
        private Prayer _lastJamaatPopupPrayer = Prayer.NONE;
        private Forms.NotifyIcon? _notifyIcon;
        private System.Collections.Generic.List<Window> _activeJamaatPopups = new System.Collections.Generic.List<Window>();
        private bool _isClosingAllPopups = false;
        private void CloseAllActiveJamaatPopups()
        {
            if (_isClosingAllPopups) return;
            _isClosingAllPopups = true;
            try
            {
                var popups = _activeJamaatPopups.ToList();
                _activeJamaatPopups.Clear();
                foreach (var win in popups)
                {
                    try { win.Close(); } catch { }
                }
            }
            finally
            {
                _isClosingAllPopups = false;
            }
        }
        private Views.TaskbarMenuWindow? _activeTaskbarMenu;
        private DateTime _lastFlyoutCloseTime = DateTime.MinValue;
        
        private bool _sunriseProhibActive = false;
        private bool _zawalProhibActive = false;
        private bool _sunsetProhibActive = false;
        private string _prohibNotifyDate = "";
        
        private Forms.ToolStripMenuItem? _trayCurrentPrayerItem;
        private Forms.ToolStripMenuItem? _trayStartTimeItem;
        private Forms.ToolStripMenuItem? _trayEndTimeItem;

        private static string GetTimeFmt() => SettingsManager.Current.TimeFormat == "24h" ? "HH:mm" : "hh:mm tt";
        private MediaPlayer _adhanPlayer = new MediaPlayer();
        private Prayer _lastAdhanPrayer = Prayer.NONE;
        private string _lastAdhanDate = "";
        private Prayer _lastStartNotificationPrayer = Prayer.NONE;
        private Prayer _lastEndSoundPrayer = Prayer.NONE;
        private string _lastTahajjudSoundDate = "";
        private Prayer _lastJamaatNotificationID = Prayer.NONE;
        private Prayer _lastEndNotificationID = Prayer.NONE;
        private Prayer _lastDeedPopupPrayer = Prayer.NONE;
        private string _lastDeedPopupDate = "";
        private string _lastSummaryPopupDate = "";
        private string _lastSuhurAlarmDate = "";
        private string _lastIftarAlarmDate = "";
        private Prayer _lastPreAdhanNotificationID = Prayer.NONE;
        private string _lastShuruqWarningDate = "";
        private string _lastSunriseNotificationDate = "";
        private string _lastEidTakbeerDate = "";
        private UpdateInfo? _currentUpdate;
        private bool _isZenMode = false;
        private bool _isFullScreen = false;
        private Rect? _savedWindowBounds;
        private bool _isRamadanMode = false;
        private bool _isFastingNoteExpanded = false;
        private bool _isTrackerMode = false;
        private DailyDeeds _currentDeeds;
        private DateTime _currentDeedsDay;
        internal DateTime? _autoDndEndTime = null;
        internal bool _isAutoDndActive = false;

        private DateTime _lastDhikrTime = DateTime.MinValue;
        private DateTime _lastDuroodTime = DateTime.MinValue;
        private MediaPlayer _dhikrPlayer = new MediaPlayer();

        private bool IsWindows11 => Environment.OSVersion.Version.Major >= 10 && Environment.OSVersion.Version.Build >= 22000;

        public MainWindow()
        {
            SettingsManager.Load();
            InitializeComponent();
            
            // Apply initial tab state
            if (TabHome.IsChecked == true) TabHome_Checked(null, null);
            else if (TabPrayers.IsChecked == true) TabPrayers_Checked(null, null);
            else if (TabTracker.IsChecked == true) TabTracker_Checked(null, null);

            _currentDeeds = TrackerService.Instance.LoadDay(DateTime.Today);
            _currentDeedsDay = DateTime.Today;
            this.Height = SystemParameters.WorkArea.Height * 0.85;
            ApplySettingsTheme();
            FontSizeHelper.InitializeFromSettings();
            SetupTimer();
            SetupTrayIcon();
            _ = CalculatePrayerTimes();
            Task.Run(async () => await DownloadDefaultAdhan());
            Task.Run(async () => await DownloadDefaultDhikrAndDuroodAssets());
            _ = CheckForUpdates();
            _ = CheckApiNoticeAsync();
            ManageOverlay();
            ManageIntegratedTaskbar();
            ManageEnhancedTaskbar();
            AnalyticsService.Instance.Start();

            // Initialize volume state based on DND settings
            if (SettingsManager.Current.DndModeEnabled)
            {
                Helpers.VolumeHelper.SetMute(true);
            }

            // Refresh AutoStart registry path in case the app was moved (Portable Mode support)
            if (SettingsManager.Current.AutoStart)
            {
                SettingsView.SetAutoStart(true, SettingsManager.Current.SilentStart);
            }

            InitBasmalaHeader();
            SyncToolbarIcons();
#if DEBUG
            // Developer aid: DailyPrayerTime.Native.exe --preview=all|adhan|jamaat|jamaatfull|suhur|iftarfull|deed|summary|toast
            string? previewArg = Environment.GetCommandLineArgs().FirstOrDefault(a => a.StartsWith("--preview="));
            if (previewArg != null) Loaded += (_, _) => RunPopupPreview(previewArg.Substring("--preview=".Length));
#endif

            SettingsViewControl.OnCloseRequested += async (isSaved) =>
            {
                SettingsViewControl.Visibility = Visibility.Collapsed;
                FooterNavigationBar.Visibility = Visibility.Visible;
                
                if (isSaved)
                {
                    ApplySettingsTheme();
                    await CalculatePrayerTimes();
                    ManageOverlay();
                    ManageIntegratedTaskbar();
                    ManageEnhancedTaskbar();
                }
                
                if (TabHome.IsChecked == true) TabHome_Checked(null, null);
                else if (TabPrayers.IsChecked == true) TabPrayers_Checked(null, null);
                else if (TabTracker.IsChecked == true) TabTracker_Checked(null, null);
                else if (TabQibla.IsChecked == true) TabQibla_Checked(null, null);
                else if (TabTasbih.IsChecked == true) TabTasbih_Checked(null, null);
                else if (TabRamadan.IsChecked == true) TabRamadan_Checked(null, null);
                else if (TabCalendar.IsChecked == true) TabCalendar_Checked(null, null);
                else if (TabLibrary.IsChecked == true) TabLibrary_Checked(null, null);
                
                SyncToolbarIcons();
            };
        }

        internal async Task CheckForUpdates()
        {
            try
            {
                _currentUpdate = await UpdateService.CheckForUpdateAsync();
                if (_currentUpdate != null && _currentUpdate.IsUpdateAvailable
                    && _currentUpdate.LatestVersion != SettingsManager.Current.DismissedUpdateVersion)
                {
                    Dispatcher.Invoke(() =>
                    {
                        UpdateVersionText.Text = string.Format(LocalizationManager.Instance.GetString("Update_VersionAvailable"), _currentUpdate.LatestVersion);
                        UpdateBanner.Visibility = Visibility.Visible;
                    });

                    if (SettingsManager.Current.AutoInstallUpdates && !string.IsNullOrEmpty(_currentUpdate.AssetDownloadUrl))
                    {
                        _ = Task.Run(async () =>
                        {
                            await UpdateService.StartBackgroundDownloadAsync(_currentUpdate.AssetDownloadUrl, _currentUpdate.AssetName);
                        });
                    }
                }
            }
            catch (Exception ex)
            {
                Debug.WriteLine("Update check UI error: " + ex.Message);
            }
        }

        internal async Task CheckApiNoticeAsync()
        {
            try
            {
                var s = SettingsManager.Current;
                string lang = LocalizationManager.Instance.CurrentLanguage;
                if (lang != "bn" && lang != "en") lang = "en";

                bool shouldFetch = true;
                if (!string.IsNullOrEmpty(s.LastNoticeFetchTime) && DateTime.TryParse(s.LastNoticeFetchTime, out DateTime lastFetch))
                {
                    if ((DateTime.Now - lastFetch).TotalHours < 6)
                    {
                        shouldFetch = false;
                    }
                }

                NoticeApiResponse? apiResponse = null;

                if (shouldFetch)
                {
                    using var client = new HttpClient();
                    string url = $"https://audiobookbangla.com/api/dpt-notice?lang={lang}";
                    var response = await client.GetAsync(url);
                    if (response.IsSuccessStatusCode)
                    {
                        string json = await response.Content.ReadAsStringAsync();
                        string trimmed = json.TrimStart();
                        if (trimmed.StartsWith("<"))
                        {
                            AppLogger.Log("CheckApiNoticeAsync: Received HTML response instead of JSON. (Likely captive portal or server error)");
                            return;
                        }
                        if (!trimmed.StartsWith("{"))
                        {
                            AppLogger.Log("CheckApiNoticeAsync: Received invalid non-JSON response.");
                            return;
                        }

                        apiResponse = JsonSerializer.Deserialize<NoticeApiResponse>(json);
                        
                        s.CachedNoticeResponseJson = json;
                        s.LastNoticeFetchTime = DateTime.Now.ToString("o");
                        SettingsManager.Save();
                    }
                }
                else if (!string.IsNullOrEmpty(s.CachedNoticeResponseJson))
                {
                    apiResponse = JsonSerializer.Deserialize<NoticeApiResponse>(s.CachedNoticeResponseJson);
                }

                if (apiResponse != null && apiResponse.Success && apiResponse.Notice != null)
                {
                    var notice = apiResponse.Notice;
                    DateTime now = DateTime.Now;

                    if (notice.StartDate.HasValue && notice.ExpiryDate.HasValue &&
                        now >= notice.StartDate.Value && now <= notice.ExpiryDate.Value)
                    {
                        // Show Banner
                        Dispatcher.Invoke(() =>
                        {
                            ApiNoticeTitleText.Text = notice.Title;
                            ApiNoticeHeaderText.Text = notice.NotificationMessage;
                            DailyPrayerTime.Native.Helpers.HtmlTextBlockHelper.ParseHtmlToTextBlock(ApiNoticeMessageText, notice.Message ?? "");
                            ApiNoticeBanner.Visibility = _isZenMode ? Visibility.Collapsed : Visibility.Visible;
                        });

                        // Show Native Notification on 35s delay if not shown yet
                        string noticeId = $"{notice.Title}_{notice.StartDateString}";
                        if (s.NoticeLastShownVersion != noticeId)
                        {
                            // Start delay task
                            _ = Task.Run(async () =>
                            {
                                await Task.Delay(TimeSpan.FromSeconds(35));
                                Dispatcher.Invoke(() =>
                                {
                                    if (_notifyIcon != null)
                                    {
                                        _notifyIcon.ShowBalloonTip(5000, notice.NotificationMessage ?? "", notice.Message ?? "", Forms.ToolTipIcon.Info);
                                    }
                                });
                                s.NoticeLastShownVersion = noticeId;
                                SettingsManager.Save();
                            });
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                AppLogger.Log($"CheckApiNoticeAsync error: {ex.Message}");
            }
        }

        private void ApiNoticeDismiss_Click(object sender, RoutedEventArgs e)
        {
            ApiNoticeBanner.Visibility = Visibility.Collapsed;
        }

        private void SetupTrayIcon()
        {
            _notifyIcon = new Forms.NotifyIcon();
            try {
                _notifyIcon.Icon = System.Drawing.Icon.ExtractAssociatedIcon(Process.GetCurrentProcess().MainModule?.FileName ?? "icon.ico");
            } catch { /* Fallback */ }
            _notifyIcon.Visible = true;
            _notifyIcon.Text = LocalizationManager.Instance.GetString("AppTitle");

            var cms = new Forms.ContextMenuStrip();
            
            cms.Items.Add(LocalizationManager.Instance.GetString("Tray_Open"), null, (s, e) => { Show(); WindowState = WindowState.Normal; Activate(); });
            cms.Items.Add(new Forms.ToolStripSeparator());

            _trayCurrentPrayerItem = new Forms.ToolStripMenuItem(string.Format(LocalizationManager.Instance.GetString("Tray_CurrentPrayer"), "--"));
            _trayCurrentPrayerItem.Enabled = false;
            cms.Items.Add(_trayCurrentPrayerItem);

            _trayStartTimeItem = new Forms.ToolStripMenuItem(string.Format(LocalizationManager.Instance.GetString("Tray_StartTime"), "--"));
            _trayStartTimeItem.Enabled = false;
            cms.Items.Add(_trayStartTimeItem);

            _trayEndTimeItem = new Forms.ToolStripMenuItem(string.Format(LocalizationManager.Instance.GetString("Tray_EndTime"), "--"));
            _trayEndTimeItem.Enabled = false;
            cms.Items.Add(_trayEndTimeItem);

            cms.Items.Add(new Forms.ToolStripSeparator());

            var overlayItem = new Forms.ToolStripMenuItem(LocalizationManager.Instance.GetString("Tray_ShowOverlay"));
            overlayItem.CheckOnClick = true;
            overlayItem.Checked = SettingsManager.Current.ShowOverlay;
            overlayItem.Click += (s, e) => {
                SettingsManager.Current.ShowOverlay = overlayItem.Checked;
                SettingsManager.Save();
                ManageOverlay();
            };
            cms.Items.Add(overlayItem);

            _trayWidgetItem = new Forms.ToolStripMenuItem(LocalizationManager.Instance.GetString("Tray_ShowWidget"));
            _trayWidgetItem.CheckOnClick = true;
            _trayWidgetItem.Checked = SettingsManager.Current.ShowDesktopWidget;
            _trayWidgetItem.Click += (s, e) => {
                SettingsManager.Current.ShowDesktopWidget = _trayWidgetItem.Checked;
                SettingsManager.Save();
                ManageDesktopWidget();
            };
            cms.Items.Add(_trayWidgetItem);

            var clickThroughItem = new Forms.ToolStripMenuItem(LocalizationManager.Instance.GetString("Tray_OverlayClickThrough"));
            clickThroughItem.CheckOnClick = true;
            clickThroughItem.Checked = SettingsManager.Current.OverlayClickThrough;
            clickThroughItem.Click += (s, e) => {
                SettingsManager.Current.OverlayClickThrough = clickThroughItem.Checked;
                SettingsManager.Save();
                _overlay?.SetClickThrough(clickThroughItem.Checked);
            };

            var opacityMenu = new Forms.ToolStripMenuItem(LocalizationManager.Instance.GetString("Tray_Opacity"));
            int[] opacityPresets = { 30, 50, 70, 90 };
            foreach (var opacity in opacityPresets)
            {
                var opacityItem = new Forms.ToolStripMenuItem(opacity + "%");
                opacityItem.Checked = SettingsManager.Current.OverlayClickThroughOpacity == opacity;
                opacityItem.Click += (s, e) => {
                    SettingsManager.Current.OverlayClickThroughOpacity = opacity;
                    SettingsManager.Save();
                    foreach (var item in opacityMenu.DropDownItems)
                    {
                        if (item is Forms.ToolStripMenuItem mi) mi.Checked = (mi.Text == opacity + "%");
                    }
                    if (SettingsManager.Current.OverlayClickThrough)
                    {
                        _overlay?.SetClickThrough(true);
                    }
                };
                opacityMenu.DropDownItems.Add(opacityItem);
            }
            clickThroughItem.DropDownItems.Add(opacityMenu);
            cms.Items.Add(clickThroughItem);

            var dndItem = new Forms.ToolStripMenuItem(LocalizationManager.Instance.GetString("Tray_DNDMode"));
            dndItem.CheckOnClick = true;
            dndItem.Checked = SettingsManager.Current.DndModeEnabled;
            dndItem.Click += (s, e) => {
                SettingsManager.Current.DndModeEnabled = dndItem.Checked;
                SettingsManager.Save();
                Helpers.VolumeHelper.SetMute(dndItem.Checked);
                _isAutoDndActive = false;
                _autoDndEndTime = null;
            };
            cms.Items.Add(dndItem);

            var taskbarTimerItem = new Forms.ToolStripMenuItem(LocalizationManager.Instance.GetString("Tray_ShowTaskbarTimer"));
            taskbarTimerItem.CheckOnClick = true;
            taskbarTimerItem.Checked = SettingsManager.Current.ShowTaskbarTimer;
            taskbarTimerItem.Click += (s, e) => {
                SettingsManager.Current.ShowTaskbarTimer = taskbarTimerItem.Checked;
                SettingsManager.Save();
                if (!taskbarTimerItem.Checked) {
                    // Temporarily hide them
                    ManageIntegratedTaskbar(forceHide: true);
                    ManageEnhancedTaskbar(forceHide: true);
                } else {
                    ManageIntegratedTaskbar();
                    ManageEnhancedTaskbar();
                }
            };
            cms.Items.Add(taskbarTimerItem);

            cms.Items.Add(new Forms.ToolStripSeparator());
            cms.Items.Add(LocalizationManager.Instance.GetString("Tray_Settings"), null, (s, e) => { 
                this.Dispatcher.Invoke(() => {
                    this.Show();
                    this.WindowState = WindowState.Normal;
                    this.Activate();
                    ShowSettingsView();
                });
            });

            cms.Items.Add(new Forms.ToolStripSeparator());
            cms.Items.Add(LocalizationManager.Instance.GetString("Tray_Exit"), null, (s, e) => System.Windows.Application.Current.Shutdown());

            _notifyIcon.ContextMenuStrip = cms;

            // Ensure checkmarks and labels stay in sync when menu opens
            cms.Opening += (s, e) => {
                overlayItem.Checked = SettingsManager.Current.ShowOverlay;
                if (_trayWidgetItem != null) _trayWidgetItem.Checked = SettingsManager.Current.ShowDesktopWidget;
                dndItem.Checked = SettingsManager.Current.DndModeEnabled;
                taskbarTimerItem.Checked = SettingsManager.Current.ShowTaskbarTimer;
                clickThroughItem.Checked = SettingsManager.Current.OverlayClickThrough;
                foreach (var item in opacityMenu.DropDownItems)
                {
                    if (item is Forms.ToolStripMenuItem mi)
                        mi.Checked = (mi.Text == SettingsManager.Current.OverlayClickThroughOpacity + "%");
                }
            };

            _notifyIcon.MouseClick += (s, e) =>
            {
                if (e.Button == Forms.MouseButtons.Left)
                {
                    this.Dispatcher.Invoke(() =>
                    {
                        if ((DateTime.Now - _lastFlyoutCloseTime).TotalMilliseconds < 300)
                        {
                            return;
                        }

                        if (_activeTaskbarMenu != null)
                        {
                            if (!_activeTaskbarMenu.IsClosing)
                            {
                                try
                                {
                                    _activeTaskbarMenu.Close();
                                }
                                catch { }
                            }
                            _activeTaskbarMenu = null;
                            return;
                        }

                        if (_todayPrayerTimes != null && _tomorrowPrayerTimes != null)
                        {
                            _activeTaskbarMenu = new Views.TaskbarMenuWindow(_todayPrayerTimes, _tomorrowPrayerTimes, this);
                            _activeTaskbarMenu.Closed += (sender, args) =>
                            {
                                _activeTaskbarMenu = null;
                                _lastFlyoutCloseTime = DateTime.Now;
                            };
                            _activeTaskbarMenu.Show();
                        }
                        else
                        {
                            ShowWindow();
                        }
                    });
                }
            };

            // Disabled double click handler to prevent accidentally opening the main app window.
            // _notifyIcon.DoubleClick += (s, e) => { ShowWindow(); };
            
            this.Closing += (s, e) =>
            {
                e.Cancel = true;
                this.Hide();
            };
        }

        private void ShowWindow()
        {
            Show();
            WindowState = WindowState.Normal;
            Activate();
        }

        protected override void OnStateChanged(EventArgs e)
        {
            if (WindowState == WindowState.Minimized)
            {
                this.Hide();
                if (_notifyIcon != null)
                {
                    _notifyIcon.ShowBalloonTip(2000, LocalizationManager.Instance.GetString("AppTitle"), LocalizationManager.Instance.GetString("Tray_RunningInBackground"), Forms.ToolTipIcon.Info);
                }
            }
            base.OnStateChanged(e);
        }



        private void Maximize_Click(object sender, RoutedEventArgs e)
        {
            if (this.WindowState == WindowState.Maximized)
            {
                this.WindowState = WindowState.Normal;
            }
            else
            {
                this.WindowState = WindowState.Maximized;
            }
        }

        private void Minimize_Click(object sender, RoutedEventArgs e)
        {
            this.WindowState = WindowState.Minimized;
        }

        private void Close_Click(object sender, RoutedEventArgs e)
        {
            this.Close();
        }

        private void RamadanMode_Click(object sender, RoutedEventArgs e)
        {
            _isRamadanMode = !_isRamadanMode;
            SyncToolbarIcons();
            HeroRamadanGrid.Visibility = _isRamadanMode ? Visibility.Visible : Visibility.Collapsed;
            HeroDefaultGrid.Visibility = _isRamadanMode ? Visibility.Collapsed : Visibility.Visible;
            RefreshUIDisplay();
        }

        private void Window_KeyDown(object sender, System.Windows.Input.KeyEventArgs e)
        {
            if (e.Key == Key.F11)
            {
                FullScreen_Click(this, new RoutedEventArgs());
                e.Handled = true;
            }

            if (e.Key == Key.OemPlus || e.Key == Key.Add)
            {
                if (System.Windows.Input.Keyboard.Modifiers == ModifierKeys.Control)
                {
                    FontIncrease_Click(sender, e);
                    e.Handled = true;
                }
            }

            if (e.Key == Key.OemMinus || e.Key == Key.Subtract)
            {
                if (System.Windows.Input.Keyboard.Modifiers == ModifierKeys.Control)
                {
                    FontDecrease_Click(sender, e);
                    e.Handled = true;
                }
            }

            if (e.Key == Key.D0 || e.Key == Key.NumPad0)
            {
                if (System.Windows.Input.Keyboard.Modifiers == ModifierKeys.Control)
                {
                    FontReset_Click(sender, e);
                    e.Handled = true;
                }
            }
        }

        private void FontIncrease_Click(object sender, RoutedEventArgs e)
        {
            FontSizeHelper.Increase();
        }

        private void FontDecrease_Click(object sender, RoutedEventArgs e)
        {
            FontSizeHelper.Decrease();
        }

        private void FontReset_Click(object sender, RoutedEventArgs e)
        {
            FontSizeHelper.Reset();
        }

        private void FullScreen_Click(object sender, RoutedEventArgs e)
        {
            _isFullScreen = !_isFullScreen;
            
            if (_isFullScreen)
            {
                _savedWindowBounds = new System.Windows.Rect(this.Left, this.Top, this.Width, this.Height);

                this.WindowStyle = WindowStyle.None;
                this.ResizeMode = ResizeMode.NoResize;
                this.Topmost = true;
                this.WindowState = WindowState.Normal;

                this.Left = 0;
                this.Top = 0;
                this.Width = SystemParameters.PrimaryScreenWidth;
                this.Height = SystemParameters.PrimaryScreenHeight;

                MainGrid.RowDefinitions[0].Height = new System.Windows.GridLength(0);
                FooterRow.Height = new System.Windows.GridLength(0);
            }
            else
            {
                this.Topmost = false;
                this.WindowStyle = WindowStyle.None;
                this.ResizeMode = ResizeMode.CanResize;
                this.WindowState = WindowState.Normal;

                if (_savedWindowBounds.HasValue)
                {
                    var b = _savedWindowBounds.Value;
                    this.Left = b.Left;
                    this.Top = b.Top;
                    this.Width = Math.Max(570, b.Width);
                    this.Height = Math.Max(480, b.Height);
                }
                else
                {
                    this.Width = Math.Max(570, this.Width);
                    this.Height = Math.Max(480, this.Height);
                }

                MainGrid.RowDefinitions[0].Height = new System.Windows.GridLength(40);
                FooterRow.Height = System.Windows.GridLength.Auto;
            }
        }

        private void FastingNote_Toggle_Click(object sender, RoutedEventArgs e)
        {
            _isFastingNoteExpanded = !_isFastingNoteExpanded;
            FastingNoteToggleIcon.Text = _isFastingNoteExpanded ? "▲" : "▼";
            FastingNoteExtraContent.Visibility = _isFastingNoteExpanded ? Visibility.Visible : Visibility.Collapsed;
        }

        private void ShowSettingsView()
        {
            // Hide all tab views
            if (HeroBorder != null) HeroBorder.Visibility = Visibility.Collapsed;
            if (PrayerListScroll != null) PrayerListScroll.Visibility = Visibility.Collapsed;
            if (HighlightsHeader != null) HighlightsHeader.Visibility = Visibility.Collapsed;
            if (HighlightsGrid != null) HighlightsGrid.Visibility = Visibility.Collapsed;
            if (FastingNoteBorder != null) FastingNoteBorder.Visibility = Visibility.Collapsed;
            if (ProhibitedHeader != null) ProhibitedHeader.Visibility = Visibility.Collapsed;
            if (ProhibitedGrid != null) ProhibitedGrid.Visibility = Visibility.Collapsed;
            if (FardHeader != null) FardHeader.Visibility = Visibility.Collapsed;
            if (FardCardsPanel != null) FardCardsPanel.Visibility = Visibility.Collapsed;
            if (NafalHeader != null) NafalHeader.Visibility = Visibility.Collapsed;
            if (NafalCardsPanel != null) NafalCardsPanel.Visibility = Visibility.Collapsed;

            if (TrackerViewControl != null) TrackerViewControl.Visibility = Visibility.Collapsed;
            if (QiblaViewControl != null) QiblaViewControl.Visibility = Visibility.Collapsed;
            if (TasbihViewControl != null) TasbihViewControl.Visibility = Visibility.Collapsed;
            if (RamadanViewControl != null) RamadanViewControl.Visibility = Visibility.Collapsed;
            if (CalendarViewControl != null) CalendarViewControl.Visibility = Visibility.Collapsed;
            if (LibraryViewControl != null) LibraryViewControl.Visibility = Visibility.Collapsed;

            // Hide Footer and Show SettingsView
            FooterNavigationBar.Visibility = Visibility.Collapsed;
            SettingsViewControl.Initialize(_todayPrayerTimes, _tomorrowPrayerTimes);
            SettingsViewControl.Visibility = Visibility.Visible;
        }

        private async void Settings_Click(object? sender, RoutedEventArgs? e)
        {
            await Task.Delay(50);
            ShowSettingsView();
            SyncToolbarIcons();
        }

        private void ZenMode_Click(object sender, RoutedEventArgs e)
        {
            _isZenMode = !_isZenMode;
            SyncToolbarIcons();

            // 1. Visibility Toggles
            // HeroBorder is now inside PrayerListScroll's MainContentStack
            // Zen mode shows ONLY the HeroBorder in the center
            var otherItemsVisibility = _isZenMode ? Visibility.Collapsed : Visibility.Visible;
            
            HighlightsHeader.Visibility = otherItemsVisibility;
            HighlightsGrid.Visibility = otherItemsVisibility;
            ProhibitedHeader.Visibility = otherItemsVisibility;
            ProhibitedGrid.Visibility = otherItemsVisibility;
            FardHeader.Visibility = Visibility.Collapsed; // Always hidden in zen
            FardCardsPanel.Visibility = Visibility.Collapsed;
            NafalHeader.Visibility = Visibility.Collapsed;
            NafalCardsPanel.Visibility = Visibility.Collapsed;
            
            UpdateBanner.Visibility = Visibility.Collapsed; 
            ApiNoticeBanner.Visibility = Visibility.Collapsed;

            // Zen Mode specific: Hide Footer Tabs, Rakat Tracker Box & Fasting Note
            if (FooterNavigationBar != null) FooterNavigationBar.Visibility = otherItemsVisibility;
            if (HeroTrackerBox != null) HeroTrackerBox.Visibility = otherItemsVisibility;
            if (FastingNoteBorder != null) FastingNoteBorder.Visibility = otherItemsVisibility;

            // 2. Layout Adjustments
            MainContentStack.VerticalAlignment = _isZenMode ? VerticalAlignment.Center : VerticalAlignment.Top;
            HeroBorder.Visibility = Visibility.Visible; // Always show hero in zen
            PrayerListScroll.Visibility = Visibility.Visible; // Must be visible to see hero now

            // 3. Background Transition
            if (_isZenMode)
            {
                // Deep dark navy background from reference image
                MainGrid.SetResourceReference(System.Windows.Controls.Panel.BackgroundProperty, "ThemeBgBrush");
            }
            else
            {
                // Restore original gradient
                MainGrid.SetResourceReference(System.Windows.Controls.Panel.BackgroundProperty, "ThemeBgBrush");
            }
        }

        /// <summary>Exits Zen Mode if currently active. Safe to call even when not in zen mode.</summary>
        private void ExitZenMode()
        {
            if (!_isZenMode) return;
            _isZenMode = false;
            SyncToolbarIcons();

            HighlightsHeader.Visibility = Visibility.Visible;
            HighlightsGrid.Visibility = Visibility.Visible;
            ProhibitedHeader.Visibility = Visibility.Visible;
            ProhibitedGrid.Visibility = Visibility.Visible;

            if (FooterNavigationBar != null) FooterNavigationBar.Visibility = Visibility.Visible;
            if (HeroTrackerBox != null) HeroTrackerBox.Visibility = Visibility.Visible;
            UpdateFastingHighlights();

            MainContentStack.VerticalAlignment = VerticalAlignment.Top;
            MainGrid.SetResourceReference(System.Windows.Controls.Panel.BackgroundProperty, "ThemeBgBrush");

            // Restore remote API notice banners cleanly
            _ = CheckApiNoticeAsync();
        }

        private void ManageDesktopWidget()
        {
            bool show = SettingsManager.Current.ShowDesktopWidget;
            if (show && _widget == null)
            {
                _widget = new DesktopWidgetWindow();
                _widget.OpenAppRequested += (_, _) => ShowWindow();
                _widget.Closed += (_, _) =>
                {
                    _widget = null;
                    if (_trayWidgetItem != null) _trayWidgetItem.Checked = SettingsManager.Current.ShowDesktopWidget;
                };
                _widget.Show();
            }
            else if (!show && _widget != null)
            {
                _widget.Close();
            }
        }

        private void ManageOverlay()
        {
            ManageDesktopWidget();
            bool shouldShowOverlay = SettingsManager.Current.ShowOverlay;

            if (shouldShowOverlay && _overlay == null)
            {
                _overlay = new OverlayWindow();
                _overlay.Show();
            }
            else if (!shouldShowOverlay && _overlay != null)
            {
                _overlay.Close();
                _overlay = null;
            }
        }

        private void ManageIntegratedTaskbar(bool forceHide = false)
        {
            bool shouldShow = SettingsManager.Current.UseIntegratedTaskbar && SettingsManager.Current.ShowTaskbarTimer && !forceHide;

            if (shouldShow && _taskbarWindow == null)
            {
                _taskbarWindow = new TaskbarWindow();
                // Ensure data is pushed immediately as soon as the window handle is ready
                _taskbarWindow.OnReady = () => Dispatcher.Invoke(() => UpdateCountdown());
                _taskbarWindow.Show();
                UpdateCountdown();
            }
            else if (!shouldShow && _taskbarWindow != null)
            {
                _taskbarWindow.Close();
                _taskbarWindow = null;
            }
        }

        public void ManageEnhancedTaskbar(bool forceHide = false)
        {
            bool shouldShow = SettingsManager.Current.UseEnhancedTaskbar && SettingsManager.Current.ShowTaskbarTimer && !forceHide;

            if (shouldShow && _enhancedTaskbarWindow == null)
            {
                _enhancedTaskbarWindow = new EnhancedTaskbarWindow();
                _enhancedTaskbarWindow.Show();
                UpdateCountdown();
            }
            else if (!shouldShow && _enhancedTaskbarWindow != null)
            {
                _enhancedTaskbarWindow.Close();
                _enhancedTaskbarWindow = null;
            }
        }

        public void OpenSettings()
        {
            Settings_Click(null, null);
        }

        private void UpdateBannerDismiss_Click(object sender, RoutedEventArgs e)
        {
            UpdateBanner.Visibility = Visibility.Collapsed;
            if (_currentUpdate != null)
            {
                SettingsManager.Current.DismissedUpdateVersion = _currentUpdate.LatestVersion;
                SettingsManager.Save();
            }
        }

        private void UpdateBanner_Click(object sender, System.Windows.Input.MouseButtonEventArgs e)
        {            if (_currentUpdate != null && !string.IsNullOrEmpty(_currentUpdate.ReleaseUrl))
            {
                try
                {
                    Process.Start(new ProcessStartInfo
                    {
                        FileName = _currentUpdate.ReleaseUrl,
                        UseShellExecute = true
                    });
                }
                catch (Exception ex)
                {
                    System.Windows.MessageBox.Show(
                        string.Format(LocalizationManager.Instance.GetString("Msg_UpdateLinkFailed"), ex.Message), 
                        LocalizationManager.Instance.GetString("Title_Error"), 
                        MessageBoxButton.OK, 
                        MessageBoxImage.Warning);
                }
            }
        }
        
        private void ApplySettingsTheme()
        {
            var s = SettingsManager.Current;
            HeroLocationText.Text = s.LocationName;
            
            DailyPrayerTime.Native.Helpers.ThemeHelper.ApplyTheme();

            // Refresh basmala translation any time settings (language) change
            InitBasmalaHeader();

            // Enforce tracker visibility centralizing through countdown updates
            UpdateCountdown();
        }

        private void InitBasmalaHeader()
        {
            string lang = LocalizationManager.Instance.CurrentLanguage;
            // Set the translation text from localization
            BasmalaTranslationText.Text = LocalizationManager.Instance.GetString("Header_Basmala_Translation");
            // In Arabic mode, disable hover interaction entirely (text is already Arabic)
            BasmalaHeaderGrid.Cursor = lang == "ar" ? System.Windows.Input.Cursors.Arrow : System.Windows.Input.Cursors.Hand;
            BasmalaHeaderGrid.IsEnabled = lang != "ar";
            // Reset to default state
            BasmalaArabicText.Opacity = 0.8;
            BasmalaTranslationText.Opacity = 0;
        }

        private void BasmalaHeader_MouseEnter(object sender, System.Windows.Input.MouseEventArgs e)
        {
            if (LocalizationManager.Instance.CurrentLanguage == "ar") return;
            AnimateOpacity(BasmalaArabicText, 0.8, 0.0, 300);
            AnimateOpacity(BasmalaTranslationText, 0.0, 1.0, 300);
        }

        private void BasmalaHeader_MouseLeave(object sender, System.Windows.Input.MouseEventArgs e)
        {
            if (LocalizationManager.Instance.CurrentLanguage == "ar") return;
            AnimateOpacity(BasmalaArabicText, 0.0, 0.8, 300);
            AnimateOpacity(BasmalaTranslationText, 1.0, 0.0, 300);
        }

        private static void AnimateOpacity(System.Windows.UIElement element, double from, double to, int durationMs)
        {
            var anim = new System.Windows.Media.Animation.DoubleAnimation
            {
                From = from,
                To = to,
                Duration = TimeSpan.FromMilliseconds(durationMs),
                EasingFunction = new System.Windows.Media.Animation.CubicEase { EasingMode = System.Windows.Media.Animation.EasingMode.EaseInOut }
            };
            element.BeginAnimation(System.Windows.UIElement.OpacityProperty, anim);
        }

        private void SetupTimer()
        {
            _timer = new DispatcherTimer();
            _timer.Interval = TimeSpan.FromSeconds(1);
            _timer.Tick += Timer_Tick;
            _timer.Start();
        }

        private bool _recalcRunning;

        /// <summary>Timer-driven refresh; skips while one is already running (API calls can take seconds).</summary>
        private async void RequestRecalculation()
        {
            if (_recalcRunning) return;
            _recalcRunning = true;
            try { await CalculatePrayerTimes(); }
            catch (Exception ex) { AppLogger.Log($"Prayer time refresh failed: {ex.Message}"); }
            finally { _recalcRunning = false; }
        }

        private async Task CalculatePrayerTimes()
        {
            var s = SettingsManager.Current;
            _todayPrayerTimes = await PrayerService.GetPrayerTimesAsync(s.Latitude, s.Longitude, s.Method, s.School);
            
            // Tomorrow's times with the same method/school/source as today (next Fajr, Tahajjud, Isha end).
            _tomorrowPrayerTimes = await PrayerService.GetPrayerTimesAsync(s.Latitude, s.Longitude, s.Method, s.School, DateTime.Today.AddDays(1));
            
            Dispatcher.Invoke(() =>
            {
                HeroSubDate.Text = GetLocalizedDate(DateTime.Now);
                HeroSubDay.Text = GetLocalizedDayName(DateTime.Now);
                
                // Force local Hijri calculation for non-English locales (API returns English month names)
                HeroSubHijri.Text = GetHijriDate(_todayPrayerTimes.HijriDay, _todayPrayerTimes.HijriMonth, _todayPrayerTimes.HijriYear, _todayPrayerTimes.HijriWeekday);
                RefreshUIDisplay();
                
                // Force an explicit update to the taskbar window now that data is loaded
                if (_taskbarWindow != null)
                {
                   UpdateCountdown();
                }
            });
        }

        private static async Task DownloadDefaultAdhan()
        {
            var s = SettingsManager.Current;
            if (!string.IsNullOrEmpty(s.AdhanSoundPath)) return;

            string appData = StorageService.GetAppDataPath();
            string assets = Path.Combine(appData, "assets");
            if (!Directory.Exists(assets)) Directory.CreateDirectory(assets);

            string destPath = Path.Combine(assets, "default_adhan.mp3");
            if (File.Exists(destPath)) 
            {
                s.AdhanSoundPath = destPath;
                SettingsManager.Save();
                return;
            }

            try
            {
                using var client = new HttpClient();
                // A reliable public domain adhan MP3
                string adhanUrl = "https://www.islamcan.com/audio/adhan/azan1.mp3"; 
                var data = await client.GetByteArrayAsync(adhanUrl);
                await File.WriteAllBytesAsync(destPath, data);
                
                s.AdhanSoundPath = destPath;
                SettingsManager.Save();
                Debug.WriteLine("Default Adhan downloaded to: " + destPath);
            }
            catch (Exception ex)
            {
                Debug.WriteLine("Failed to download default Adhan: " + ex.Message);
            }
        }

        internal static string GetHijriDate(int d = 0, int m = 0, int y = 0, string wd = "")
        {
            try {
                int day, month, year;

                if (d > 0 && m > 0 && y > 0)
                {
                    // Use API Provided Data
                    day = d;
                    month = m;
                    year = y;
                }
                else
                {
                    // Local Fallback
                    var now = DateTime.Now.AddDays(SettingsManager.Current.HijriAdjustment);
                    var hijri = new System.Globalization.UmAlQuraCalendar();
                    year = hijri.GetYear(now);
                    month = hijri.GetMonth(now);
                    day = hijri.GetDayOfMonth(now);
                }

                string[] months = {
                    LocalizationManager.Instance.GetString("Month_Hijri_1"),
                    LocalizationManager.Instance.GetString("Month_Hijri_2"),
                    LocalizationManager.Instance.GetString("Month_Hijri_3"),
                    LocalizationManager.Instance.GetString("Month_Hijri_4"),
                    LocalizationManager.Instance.GetString("Month_Hijri_5"),
                    LocalizationManager.Instance.GetString("Month_Hijri_6"),
                    LocalizationManager.Instance.GetString("Month_Hijri_7"),
                    LocalizationManager.Instance.GetString("Month_Hijri_8"),
                    LocalizationManager.Instance.GetString("Month_Hijri_9"),
                    LocalizationManager.Instance.GetString("Month_Hijri_10"),
                    LocalizationManager.Instance.GetString("Month_Hijri_11"),
                    LocalizationManager.Instance.GetString("Month_Hijri_12")
                };

                string suffix = LocalizationManager.Instance.GetString("Label_HijriSuffix");
                string datePart = $"{day} {months[month - 1]} {year} {suffix}";
                return string.IsNullOrEmpty(wd) ? datePart : $"{wd}, {datePart}";
            } catch { return "Hijri Date N/A"; }
        }

        private void RefreshUIDisplay()
        {
            if (_todayPrayerTimes == null || _tomorrowPrayerTimes == null) return;
            
            Dispatcher.Invoke(() =>
            {
                string timeFmt = GetTimeFmt();
                FajrTimeText.Text = $"{_todayPrayerTimes.Fajr.ToUiTime(timeFmt)} - {_todayPrayerTimes.Sunrise.ToUiTime(timeFmt)}";
                SunriseTimeText.Text = _todayPrayerTimes.Sunrise.ToUiTime(timeFmt);
                DhuhrTimeText.Text = $"{_todayPrayerTimes.Dhuhr.ToUiTime(timeFmt)} - {_todayPrayerTimes.Asr.ToUiTime(timeFmt)}";
                AsrTimeText.Text = $"{_todayPrayerTimes.Asr.ToUiTime(timeFmt)} - {_todayPrayerTimes.Maghrib.ToUiTime(timeFmt)}";
                MaghribTimeText.Text = $"{_todayPrayerTimes.Maghrib.ToUiTime(timeFmt)} - {_todayPrayerTimes.Isha.ToUiTime(timeFmt)}";
                IshaTimeText.Text = $"{_todayPrayerTimes.Isha.ToUiTime(timeFmt)} - {_tomorrowPrayerTimes.Fajr.ToUiTime(timeFmt)}";

                // Populate Rakat Notes
                FajrRakatNote.Text = LocalizationManager.Instance.GetString("Note_Fajr");
                DhuhrRakatNote.Text = LocalizationManager.Instance.GetString("Note_Dhuhr");
                AsrRakatNote.Text = LocalizationManager.Instance.GetString("Note_Asr");
                MaghribRakatNote.Text = LocalizationManager.Instance.GetString("Note_Maghrib");
                IshaRakatNote.Text = LocalizationManager.Instance.GetString("Note_Isha");

                // Friday Jumu'ah Support
                bool isFriday = DateTime.Now.DayOfWeek == DayOfWeek.Friday;
                bool showJumuah = false;
                if (isFriday)
                {
                    DateTime? jamatTime = GetJamaatTime(Prayer.DHUHR, SettingsManager.Current, DateTime.Now);
                    // If it's Friday and Jumu'ah (Dhuhr) jamaat hasn't passed yet, show Jumu'ah instead of Dhuhr
                    if (jamatTime.HasValue && DateTime.Now < jamatTime.Value)
                    {
                        showJumuah = true;
                    }
                }

                JumuahCard.Visibility = showJumuah ? Visibility.Visible : Visibility.Collapsed;
                DhuhrCard.Visibility = showJumuah ? Visibility.Collapsed : Visibility.Visible;

                if (showJumuah)
                {
                    JumuahTimeText.Text = DhuhrTimeText.Text;
                    JumuahRakatNote.Text = LocalizationManager.Instance.GetString("Note_Jumuah");
                    JumuahJamatText.Text = $"{LocalizationManager.Instance.GetString("Label_Jamaat")}: {FormatJamat(SettingsManager.Current.DhuhrJamaatTime, timeFmt)}";
                }

                // Populate Jamat Times
                FajrJamatText.Text = $"{LocalizationManager.Instance.GetString("Label_Jamaat")}: {FormatJamat(SettingsManager.Current.FajrJamaatTime, timeFmt)}";
                DhuhrJamatText.Text = $"{LocalizationManager.Instance.GetString("Label_Jamaat")}: {FormatJamat(SettingsManager.Current.DhuhrJamaatTime, timeFmt)}";
                AsrJamatText.Text = $"{LocalizationManager.Instance.GetString("Label_Jamaat")}: {FormatJamat(SettingsManager.Current.AsrJamaatTime, timeFmt)}";
                MaghribJamatText.Text = $"{LocalizationManager.Instance.GetString("Label_Jamaat")}: {FormatJamat(SettingsManager.Current.MaghribJamaatTime, timeFmt)}";
                IshaJamatText.Text = $"{LocalizationManager.Instance.GetString("Label_Jamaat")}: {FormatJamat(SettingsManager.Current.IshaJamaatTime, timeFmt)}";
                
                // Hero Section Sub-Card (Slot Swapping & Ranges)
                DateTime now = DateTime.Now;
                DateTime duhaStart = _todayPrayerTimes.Sunrise.AddMinutes(15);
                DateTime duhaEnd = _todayPrayerTimes.Dhuhr.AddMinutes(-15);
                
                // Slot Swapping: Duha (After Fajr, before Dhuhr)
                if (now > _todayPrayerTimes.Sunrise && now < _todayPrayerTimes.Dhuhr)
                {
                    DhuhrLabel.Text = LocalizationManager.Instance.GetString("Prayer_Duha");
                    SubDhuhrTime.Text = $"{duhaStart.ToUiTime(timeFmt)} - {duhaEnd.ToUiTime(timeFmt)}";
                    DhuhrLabel.Foreground = ThemeBrush("ThemeWarningBrush", System.Windows.Media.Brushes.White);
                }
                else
                {
                    DhuhrLabel.Text = showJumuah ? LocalizationManager.Instance.GetString("Prayer_Jumuah") : LocalizationManager.Instance.GetString("Prayer_Dhuhr");
                    SubDhuhrTime.Text = $"{_todayPrayerTimes.Dhuhr.ToUiTime(timeFmt)} - {_todayPrayerTimes.Asr.ToUiTime(timeFmt)}";
                    DhuhrLabel.Foreground = ThemeBrush("ThemeTextBrush", System.Windows.Media.Brushes.White);
                }

                // Slot Swapping: Tahajjud (After Midnight)
                DateTime sunset = _todayPrayerTimes.Maghrib;
                DateTime nextSunrise = _tomorrowPrayerTimes.Sunrise;
                TimeSpan nightLength = nextSunrise - sunset;
                DateTime midnight = sunset.AddTicks(nightLength.Ticks / 2);

                if (now >= midnight && now < _tomorrowPrayerTimes.Fajr)
                {
                    IshaLabel.Text = LocalizationManager.Instance.GetString("Prayer_Tahajjud");
                    IshaLabel.Foreground = ThemeBrush("ThemeAccentBrush", System.Windows.Media.Brushes.White);
                    SubIshaTime.Text = $"{midnight.ToUiTime(timeFmt)} - {_tomorrowPrayerTimes.Fajr.ToUiTime(timeFmt)}";
                }
                else
                {
                    IshaLabel.Text = LocalizationManager.Instance.GetString("Prayer_Isha");
                    IshaLabel.Foreground = ThemeBrush("ThemeTextBrush", System.Windows.Media.Brushes.White);
                    SubIshaTime.Text = $"{_todayPrayerTimes.Isha.ToUiTime(timeFmt)} - {_tomorrowPrayerTimes.Fajr.ToUiTime(timeFmt)}";
                }

                SubFajrTime.Text = $"{_todayPrayerTimes.Fajr.ToUiTime(timeFmt)} - {_todayPrayerTimes.Sunrise.ToUiTime(timeFmt)}";
                // SubDhuhr is handled above
                SubAsrTime.Text = $"{_todayPrayerTimes.Asr.ToUiTime(timeFmt)} - {_todayPrayerTimes.Maghrib.ToUiTime(timeFmt)}";
                SubMaghribTime.Text = $"{_todayPrayerTimes.Maghrib.ToUiTime(timeFmt)} - {_todayPrayerTimes.Isha.ToUiTime(timeFmt)}";
                SubIshaTime.Text = $"{_todayPrayerTimes.Isha.ToUiTime(timeFmt)} - {_tomorrowPrayerTimes.Fajr.ToUiTime(timeFmt)}";

                // Ramadan Mode Hero Data
                HeroSuhurTime.Text = _todayPrayerTimes.Suhur.ToUiTime(timeFmt);
                HeroIftarTime.Text = _todayPrayerTimes.Iftar.ToUiTime(timeFmt);
                
                SuhurTimeText.Text = $"{_todayPrayerTimes.Suhur.ToUiTime(timeFmt)}";
                IftarTimeText.Text = $"{_todayPrayerTimes.Iftar.ToUiTime(timeFmt)}";

                // Hide cards if redundant in Ramadan mode
                SuhurCard.Visibility = _isRamadanMode ? Visibility.Collapsed : Visibility.Visible;
                IftarCard.Visibility = _isRamadanMode ? Visibility.Collapsed : Visibility.Visible;

                string todayDateShort = DateTime.Now.ToString("ddd, MMM d", new System.Globalization.CultureInfo(SettingsManager.Current.Language ?? "en"));
                SuhurDateText.Text = todayDateShort;
                IftarDateText.Text = todayDateShort;
                
                UpdateFastingHighlights();
                UpdateNafalTimes();
                UpdateCountdown();
            });
        }

        private string FormatJamat(string timeStr, string timeFmt)
        {
            if (string.IsNullOrEmpty(timeStr)) return "--:--";
            try
            {
                var parts = timeStr.Split(':');
                if (parts.Length < 2) return timeStr;
                var dt = new DateTime(DateTime.Now.Year, DateTime.Now.Month, DateTime.Now.Day, int.Parse(parts[0]), int.Parse(parts[1]), 0);
                return dt.ToUiTime(timeFmt);
            }
            catch { return timeStr; }
        }

        private (DateTime start, DateTime end) GetNightBoundaries(DateTime now)
        {
            if (_todayPrayerTimes == null || _tomorrowPrayerTimes == null) return (now, now);
            DateTime todayPDate = _todayPrayerTimes.Fajr.Date;
            DateTime maghrib, nextFajr;

            if (todayPDate == now.Date)
            {
                if (now < _todayPrayerTimes.Fajr)
                {
                    maghrib = _todayPrayerTimes.Maghrib.AddDays(-1);
                    nextFajr = _todayPrayerTimes.Fajr;
                }
                else
                {
                    maghrib = _todayPrayerTimes.Maghrib;
                    nextFajr = _tomorrowPrayerTimes.Fajr;
                }
            }
            else if (todayPDate == now.Date.AddDays(-1))
            {
                if (now < _tomorrowPrayerTimes.Fajr)
                {
                    maghrib = _todayPrayerTimes.Maghrib;
                    nextFajr = _tomorrowPrayerTimes.Fajr;
                }
                else
                {
                    maghrib = _tomorrowPrayerTimes.Maghrib;
                    nextFajr = _tomorrowPrayerTimes.Fajr.AddDays(1);
                }
            }
            else
            {
                maghrib = _todayPrayerTimes.Maghrib;
                nextFajr = _tomorrowPrayerTimes.Fajr;
                if (now.Hour < 12) maghrib = maghrib.AddDays(-1);
            }
            return (maghrib, nextFajr);
        }

        private void UpdateNafalTimes()
        {
            if (_todayPrayerTimes == null || _tomorrowPrayerTimes == null) return;
            var s = SettingsManager.Current;
            var timeFmt = GetTimeFmt();

            // 1. Salat al-Duha (Ishraq)
            // Starts ~15-20 mins after sunrise, ends ~15 mins before Dhuhr
            DateTime duhaStart = _todayPrayerTimes.Sunrise.AddMinutes(15);
            DateTime duhaEnd = _todayPrayerTimes.Dhuhr.AddMinutes(-15);
            DuhaTimeText.Text = $"{duhaStart.ToUiTime(timeFmt)} - {duhaEnd.ToUiTime(timeFmt)}";
            DuhaRakatNote.Text = LocalizationManager.Instance.GetString("Note_Duha");

            // 2. Awwabin
            // Between Maghrib and Isha
            AwwabinTimeText.Text = $"{_todayPrayerTimes.Maghrib.ToUiTime(timeFmt)} - {_todayPrayerTimes.Isha.ToUiTime(timeFmt)}";
            AwwabinRakatNote.Text = LocalizationManager.Instance.GetString("Note_Awwabin");

            // 3. Tahajjud
            // After Isha until Fajr. Optimized after 1/2 or 1/3 of the night.
            var (nightStart, nightEnd) = GetNightBoundaries(DateTime.Now);
            DateTime ishaTime = nightStart.AddTicks((_todayPrayerTimes.Isha - _todayPrayerTimes.Maghrib).Ticks);
            TahajjudTimeText.Text = $"{ishaTime.ToUiTime(timeFmt)} - {nightEnd.ToUiTime(timeFmt)}";
            TahajjudRakatNote.Text = LocalizationManager.Instance.GetString("Note_Tahajjud");

            // Last 1/3 calculation
            TimeSpan nightDuration = nightEnd - nightStart;
            TimeSpan oneThird = new TimeSpan(nightDuration.Ticks / 3);
            DateTime lastThirdStart = nightEnd - oneThird;
            LastThirdTimeText.Text = string.Format(LocalizationManager.Instance.GetString("Label_LastThird"), lastThirdStart.ToUiTime(timeFmt));
            NightThirdNote.Text = LocalizationManager.Instance.GetString("Note_NightThird");
        }

        private bool _isFirstBoot = true;

        private void Timer_Tick(object? sender, EventArgs e)
        {
            if (_todayPrayerTimes == null) return;
            
            DateTime now = DateTime.Now;

            // New day (app left running overnight): refresh times so Suhur, Tahajjud and
            // Fajr checks use today's values instead of yesterday's.
            if (_currentDeedsDay != now.Date)
            {
                // Deed popups and the hero tracker must write to the new day's file.
                _currentDeedsDay = now.Date;
                _currentDeeds = TrackerService.Instance.LoadDay(now.Date);
                ReloadHeroTrackerFromDisk();
            }

            if (_todayPrayerTimes.Dhuhr.Date != now.Date)
            {
                RequestRecalculation();
                return;
            }

            var currentPrayer = _todayPrayerTimes.CurrentPrayer(now);

            if (_isFirstBoot)
            {
                _lastStartNotificationPrayer = currentPrayer;
                _lastEndSoundPrayer = currentPrayer;
                _lastAdhanPrayer = currentPrayer;
                _lastJamaatNotificationID = currentPrayer;
                _lastEndNotificationID = currentPrayer;
                _lastJamaatPopupPrayer = currentPrayer;
                var nextResult = GetNextPrayerInfo(now);
                _lastPreAdhanNotificationID = nextResult.nextPrayer;
                _lastDhikrTime = now;
                _lastDuroodTime = now;
                _isFirstBoot = false;
            }

            UpdateCountdown();
            CheckEnhancedNotifications(now, currentPrayer);
            CheckTahajjudStartSound(now);
            CheckProhibitedTimes();
            CheckAndShowJamaatAlarm();
            CheckAndShowSuhurIftarAlarms(now);
            CheckAndPlayAdhanAlarm(currentPrayer);
            CheckTahajjudAdhanAlarm(now);
            CheckAutoBackup(now);
            CheckEidTakbeer(now);
            CheckAutoDndExpiration(now);
            CheckDhikrAndDuroodReminders(now);
        }

        private void ActivateAutoDnd()
        {
            var s = SettingsManager.Current;
            if (s.DndModeEnabled) return; // Already in DND/mute

            s.DndModeEnabled = true;
            SettingsManager.Save();
            Helpers.VolumeHelper.SetMute(true);

            _isAutoDndActive = true;
            _autoDndEndTime = DateTime.Now.AddMinutes(s.DndDurationMinutes);
            AppLogger.Log($"Auto-DND activated. Volume muted for {s.DndDurationMinutes} minutes.");
        }

        private void CheckAutoDndExpiration(DateTime now)
        {
            if (_isAutoDndActive && _autoDndEndTime.HasValue && now >= _autoDndEndTime.Value)
            {
                var s = SettingsManager.Current;
                _isAutoDndActive = false;
                _autoDndEndTime = null;

                if (s.DndModeEnabled)
                {
                    s.DndModeEnabled = false;
                    SettingsManager.Save();
                    Helpers.VolumeHelper.SetMute(false);
                    AppLogger.Log("Auto-DND expired. Volume unmuted.");
                }
            }
        }

        private void CheckAutoBackup(DateTime now)
        {
            var s = SettingsManager.Current;
            if (s.AutoBackupSchedule == "NONE" || string.IsNullOrEmpty(s.AutoBackupLocation)) return;

            bool due = false;
            if (DateTime.TryParse(s.LastAutoBackupDate, out DateTime lastBackup))
            {
                if (s.AutoBackupSchedule == "DAILY" && (now - lastBackup).TotalDays >= 1) due = true;
                else if (s.AutoBackupSchedule == "WEEKLY" && (now - lastBackup).TotalDays >= 7) due = true;
                else if (s.AutoBackupSchedule == "MONTHLY" && now.Month != lastBackup.Month) due = true;
            }
            else
            {
                // Never backed up, do it now
                due = true;
            }

            if (!due) return;

            try
            {
                if (!Directory.Exists(s.AutoBackupLocation)) return;
                string filename = $"DailyPrayerTracker_Backup_{now:yyyyMMdd_HHmm}.zip";
                string dest = Path.Combine(s.AutoBackupLocation, filename);
                TrackerService.Instance.BackupData(dest);

                s.LastAutoBackupDate = now.ToString("o");
                SettingsManager.Save();
            }
            catch { /* Skip and try again later */ }
        }

        private void CheckEidTakbeer(DateTime now)
        {
            if (!SettingsManager.Current.EidTakbeerEnabled) return;
            if (!DailyPrayerTime.Native.Services.RamadanData.IsEid(now.Date)) return;
            string todayKey = now.ToString("yyyy-MM-dd");
            if (_lastEidTakbeerDate == todayKey) return;
            _lastEidTakbeerDate = todayKey;

            try
            {
                ShowNotification(
                    LocalizationManager.Instance.GetString("Ramadan_EidTakbeerTitle"),
                    LocalizationManager.Instance.GetString("Ramadan_EidTakbeerMsg")
                );
            }
            catch { /* Skip */ }
        }

        private void CheckEnhancedNotifications(DateTime now, Prayer currentPrayer)
        {
            var s = SettingsManager.Current;

            // 0. Sound Notification Transitions
            if (s.PrayerSoundEnabled && currentPrayer != _lastEndSoundPrayer)
            {
                if (currentPrayer == Prayer.SUNRISE) 
                    NotificationSoundService.PlayPrayerSound(Prayer.FAJR, "end");
                else if (currentPrayer == Prayer.ASR) 
                    NotificationSoundService.PlayPrayerSound(Prayer.DHUHR, "end");
                else if (currentPrayer == Prayer.MAGHRIB) 
                    NotificationSoundService.PlayPrayerSound(Prayer.ASR, "end");
                else if (currentPrayer == Prayer.ISHA) 
                    NotificationSoundService.PlayPrayerSound(Prayer.MAGHRIB, "end");
                else if (currentPrayer == Prayer.FAJR && _lastEndSoundPrayer == Prayer.ISHA) 
                    NotificationSoundService.PlayPrayerSound(Prayer.ISHA, "end");

                _lastEndSoundPrayer = currentPrayer;
            }

            if (!s.NotificationsEnabled) return;

            // 1. Prayer Start Notification
            if (currentPrayer != _lastStartNotificationPrayer && currentPrayer != Prayer.NONE && currentPrayer != Prayer.SUNRISE)
            {
                if (IsReminderEnabled(currentPrayer, s))
                {
                    ShowNotification(
                        string.Format(LocalizationManager.Instance.GetString("Notify_PrayerStarted"), FormatPrayerName(currentPrayer)),
                        string.Format(LocalizationManager.Instance.GetString("Notify_PrayerStartedMsg"), FormatPrayerName(currentPrayer), now.ToUiTime(GetTimeFmt()))
                    );
                }
                
                // Sound
                if (s.PrayerSoundEnabled)
                {
                    NotificationSoundService.PlayPrayerSound(currentPrayer, "start");
                }

                // Trigger DND auto-mute
                if (s.AutoDndOnPrayer)
                {
                    ActivateAutoDnd();
                }

                _lastStartNotificationPrayer = currentPrayer;
            }

            // 2. Pre-Adhan Reminder
            var nextResult = GetNextPrayerInfo(now);
            if (nextResult.nextTime != DateTime.MinValue && _lastPreAdhanNotificationID != nextResult.nextPrayer)
            {
                TimeSpan timeToNext = nextResult.nextTime - now;
                if (timeToNext.TotalMinutes > 0 && timeToNext.TotalMinutes <= s.PreAdhanOffset)
                {
                    if (IsReminderEnabled(nextResult.nextPrayer, s))
                    {
                        ShowNotification(
                            string.Format(LocalizationManager.Instance.GetString("Notify_StartingSoon"), FormatPrayerName(nextResult.nextPrayer)),
                            string.Format(LocalizationManager.Instance.GetString("Notify_StartingSoonMsg"), FormatPrayerName(nextResult.nextPrayer), Math.Ceiling(timeToNext.TotalMinutes)),
                            true
                        );
                    }
                    _lastPreAdhanNotificationID = nextResult.nextPrayer;
                }
            }
            if (currentPrayer == nextResult.nextPrayer) _lastPreAdhanNotificationID = Prayer.NONE;

            // 3. Shuruq / Sunrise Notifications
            string today = now.ToShortDateString();
            if (s.ReminderShuruq)
            {
                // Warning: Fajr ending soon (10 mins before sunrise)
                TimeSpan timeToSunrise = _todayPrayerTimes!.Sunrise - now;
                if (timeToSunrise.TotalMinutes > 0 && timeToSunrise.TotalMinutes <= 10 && _lastShuruqWarningDate != today)
                {
                    ShowNotification(
                        LocalizationManager.Instance.GetString("Notify_FajrEnding"),
                        string.Format(LocalizationManager.Instance.GetString("Notify_FajrEndingMsg"), _todayPrayerTimes.Sunrise.ToUiTime(GetTimeFmt()), Math.Ceiling(timeToSunrise.TotalMinutes))
                    );
                    _lastShuruqWarningDate = today;
                }

                // Notification: Sunrise started
                if (currentPrayer == Prayer.SUNRISE && _lastSunriseNotificationDate != today)
                {
                    ShowNotification(
                        LocalizationManager.Instance.GetString("Notify_SunriseStarted"),
                        string.Format(LocalizationManager.Instance.GetString("Notify_SunriseStartedMsg"), now.ToUiTime(GetTimeFmt()))
                    );
                    _lastSunriseNotificationDate = today;
                }
            }

            // 4. Jamaat Notification
            var jamaatTime = GetJamaatTime(currentPrayer, s, now);
            if (jamaatTime.HasValue && _lastJamaatNotificationID != currentPrayer)
            {
                if (now >= jamaatTime.Value && now < jamaatTime.Value.AddMinutes(1))
                {
                    if (IsEstablishedEnabled(currentPrayer, s))
                    {
                        ShowNotification(
                            string.Format(LocalizationManager.Instance.GetString("Notify_JamaatNow"), FormatPrayerName(currentPrayer)),
                            string.Format(LocalizationManager.Instance.GetString("Notify_JamaatNowMsg"), FormatPrayerName(currentPrayer), jamaatTime.Value.ToUiTime(GetTimeFmt()))
                        );
                    }
                    _lastJamaatNotificationID = currentPrayer;
                }
            }

            // 5. Prayer End Warning (Generic, 10 mins before)
            if (nextResult.nextTime != DateTime.MinValue && _lastEndNotificationID != currentPrayer
                && currentPrayer != Prayer.NONE && currentPrayer != Prayer.SUNRISE)
            {
                TimeSpan timeToNext = nextResult.nextTime - now;
                if (timeToNext.TotalMinutes > 0 && timeToNext.TotalMinutes <= 10)
                {
                    // For Fajr, we already handled Shuruq warning above
                    if (currentPrayer != Prayer.FAJR && IsReminderEnabled(currentPrayer, s))
                    {
                        ShowNotification(
                            string.Format(LocalizationManager.Instance.GetString("Notify_EndingSoon"), FormatPrayerName(currentPrayer)),
                            string.Format(LocalizationManager.Instance.GetString("Notify_EndingSoonMsg"), FormatPrayerName(currentPrayer), Math.Ceiling(timeToNext.TotalMinutes))
                        );
                    }
                    _lastEndNotificationID = currentPrayer;
                }
            }
        }

        private static void ShowNotification(string title, string message, bool withSound = false)
        {
            var builder = new ToastContentBuilder()
                .AddText(title)
                .AddText(message);

            if (withSound)
            {
                builder.AddAudio(new Uri("ms-winsoundevent:Notification.Default"));
            }

            try
            {
                builder.Show();
            }
            catch (Exception ex)
            {
                // Toasts can fail when notifications are blocked by Windows; don't break the timer.
                AppLogger.Log($"Toast failed: {ex.Message}");
            }
        }

        private readonly HashSet<string> _adhanFired = new();

        // Adhan alarm: fires AdhanAlarmOffset minutes before each prayer's jamaat time.
        // Every prayer is checked on its own, so an alarm that falls before the prayer's
        // start time (e.g. Fajr jamaat soon after Fajr begins) still fires.
        private void CheckAndPlayAdhanAlarm(Prayer currentPrayer)
        {
            var s = SettingsManager.Current;
            if (string.IsNullOrEmpty(s.AdhanSoundPath)) return;

            DateTime now = DateTime.Now;
            string today = now.ToString("yyyy-MM-dd");

            foreach (var prayer in new[] { Prayer.FAJR, Prayer.DHUHR, Prayer.ASR, Prayer.MAGHRIB, Prayer.ISHA })
            {
                if (!IsAdhanEnabled(prayer, s)) continue;
                DateTime? jamaatTime = GetJamaatTime(prayer, s, now);
                if (!jamaatTime.HasValue) continue;

                DateTime trigger = jamaatTime.Value.AddMinutes(-s.AdhanAlarmOffset);
                if (now < trigger || now >= trigger.AddSeconds(30)) continue;

                string key = $"{prayer}|{today}";
                if (!_adhanFired.Add(key)) continue;
                if (_adhanFired.Count > 20) _adhanFired.RemoveWhere(k => !k.EndsWith(today));
                _lastAdhanPrayer = prayer;
                _lastAdhanDate = now.ToShortDateString();

                string soundPath = prayer == Prayer.FAJR && !string.IsNullOrEmpty(s.FajrAdhanSoundPath)
                    ? s.FajrAdhanSoundPath : s.AdhanSoundPath;
                string prayerName = FormatPrayerName(prayer);
                string timeFmt = GetTimeFmt();

                if (s.AdhanPopupEnabled)
                {
                    string range = GetPrayerTimeRange(prayer, _todayPrayerTimes, _tomorrowPrayerTimes, timeFmt);
                    string jt = jamaatTime.Value.ToUiTime(timeFmt);
                    var popup = new AdhanNotificationWindow(prayerName, range, jt, soundPath);
                    popup.Volume = s.AdhanVolume / 100.0;
                    popup.Show();
                    AudioLogger.Log($"Adhan popup shown: prayer={prayer}, path={soundPath}");
                }
                else
                {
                    PlayAdhanDirect(soundPath, s.AdhanVolume, prayer.ToString());
                }
            }
        }

        private void PlayAdhanDirect(string soundPath, int volume, string label)
        {
            try
            {
                if (!System.IO.File.Exists(soundPath))
                {
                    AudioLogger.Log($"Adhan ({label}) sound file missing: {soundPath}");
                    return;
                }
                _adhanPlayer.Open(new Uri(soundPath));
                _adhanPlayer.Volume = volume / 100.0;
                _adhanPlayer.Play();
                AudioLogger.Log($"Adhan ({label}) direct play: {soundPath}");
            }
            catch (Exception ex)
            {
                AudioLogger.Log($"Adhan ({label}) play error: {soundPath} - {ex.Message}");
            }
        }

        private string GetPrayerTimeRange(Prayer p, CombinedPrayerTimes? t, CombinedPrayerTimes? nextDay, string fmt)
        {
            if (t == null) return "";
            return p switch
            {
                Prayer.FAJR => $"{t.Fajr.ToUiTime(fmt)} - {t.Sunrise.ToUiTime(fmt)}",
                Prayer.DHUHR => $"{t.Dhuhr.ToUiTime(fmt)} - {t.Asr.ToUiTime(fmt)}",
                Prayer.ASR => $"{t.Asr.ToUiTime(fmt)} - {t.Maghrib.ToUiTime(fmt)}",
                Prayer.MAGHRIB => $"{t.Maghrib.ToUiTime(fmt)} - {t.Isha.ToUiTime(fmt)}",
                Prayer.ISHA => $"{t.Isha.ToUiTime(fmt)} - {(nextDay != null ? nextDay.Fajr.ToUiTime(fmt) : LocalizationManager.Instance.GetString("Prayer_Fajr"))}",
                _ => ""
            };
        }

        private string _lastTahajjudAdhanDate = "";
        private void CheckTahajjudAdhanAlarm(DateTime now)
        {
            var s = SettingsManager.Current;
            if (!s.TahajjudAdhanEnabled || _todayPrayerTimes == null || _tomorrowPrayerTimes == null) return;

            // Only trigger once per night
            string today = now.ToShortDateString();
            if (_lastTahajjudAdhanDate == today) return;

            // Best Time calculation (same as UpdateNafalTimes)
            var (nightStart, nightEnd) = GetNightBoundaries(now);
            TimeSpan nightDuration = nightEnd - nightStart;
            TimeSpan oneThird = new TimeSpan(nightDuration.Ticks / 3);
            DateTime lastThirdStart = nightEnd - oneThird;

            // Within 30 seconds of the last third of the night
            if (now < lastThirdStart || now >= lastThirdStart.AddSeconds(30)) return;

            string soundPath = !string.IsNullOrEmpty(s.TahajjudAdhanSoundPath) ? s.TahajjudAdhanSoundPath : s.AdhanSoundPath;
            _lastTahajjudAdhanDate = today;
            if (string.IsNullOrEmpty(soundPath) || !System.IO.File.Exists(soundPath))
            {
                AudioLogger.Log($"Tahajjud adhan skipped: sound file not found: {soundPath}");
                return;
            }

            if (s.AdhanPopupEnabled)
            {
                string timeFmt = GetTimeFmt();
                string range = $"{lastThirdStart.ToUiTime(timeFmt)} - {nightEnd.ToUiTime(timeFmt)}";
                var popup = new AdhanNotificationWindow(LocalizationManager.Instance.GetString("Prayer_Tahajjud"), range, "N/A", soundPath);
                popup.Volume = s.AdhanVolume / 100.0;
                popup.Show();
                AudioLogger.Log($"Tahajjud adhan popup shown: path={soundPath}");
            }
            else
            {
                PlayAdhanDirect(soundPath, s.AdhanVolume, "Tahajjud");
            }
        }

        private void CheckTahajjudStartSound(DateTime now)
        {
            var s = SettingsManager.Current;
            if (!s.PrayerSoundEnabled || _todayPrayerTimes == null || _tomorrowPrayerTimes == null) return;

            string today = now.ToShortDateString();
            if (_lastTahajjudSoundDate == today) return;

            // Islamic Midnight (Halfway between Maghrib/Sunset and Fajr)
            var (nightStart, nightEnd) = GetNightBoundaries(now);
            TimeSpan nightDuration = nightEnd - nightStart;
            TimeSpan halfNight = new TimeSpan(nightDuration.Ticks / 2);
            DateTime islamicMidnight = nightStart + halfNight;

            // Trigger at Midnight (within 30s window)
            if (now >= islamicMidnight && now < islamicMidnight.AddSeconds(30))
            {
                NotificationSoundService.PlayTahajjudSound();
                _lastTahajjudSoundDate = today;
            }
        }
    
        private void CheckAndShowJamaatAlarm()
        {
            if (_todayPrayerTimes == null || _tomorrowPrayerTimes == null) return;

            DateTime now = DateTime.Now;
            var s = SettingsManager.Current;

            // List of prayers to check for jamaat
            Prayer[] prayers = { Prayer.FAJR, Prayer.DHUHR, Prayer.ASR, Prayer.MAGHRIB, Prayer.ISHA };

            foreach (var p in prayers)
            {
                if (IsEstablishedEnabled(p, s))
                {
                    if (CheckAndShowJamaatAlarm(p, now, s)) return;
                    if (s.DeedPopupEnabled) CheckAndShowDeedPopup(p, now, s);
                }
            }

            if (s.DailySummaryPopupEnabled) CheckAndShowDailySummary(now, s);
            ResetJamaatAlarmState(now, s);
        }

        private int GetJamaatPopupOffset(Prayer p, AppSettings s)
        {
            if (s.UseSeparateJamaatOffsets)
            {
                return p switch
                {
                    Prayer.FAJR => s.JamaatOffsetFajr,
                    Prayer.DHUHR => s.JamaatOffsetDhuhr,
                    Prayer.ASR => s.JamaatOffsetAsr,
                    Prayer.MAGHRIB => s.JamaatOffsetMaghrib,
                    Prayer.ISHA => s.JamaatOffsetIsha,
                    _ => s.JamaatPopupOffset
                };
            }
            return s.JamaatPopupOffset;
        }

        private int GetJamaatEndOffset(Prayer p, AppSettings s)
        {
            if (s.UseSeparateJamaatOffsets)
            {
                return p switch
                {
                    Prayer.FAJR => s.JamaatEndOffsetFajr,
                    Prayer.DHUHR => s.JamaatEndOffsetDhuhr,
                    Prayer.ASR => s.JamaatEndOffsetAsr,
                    Prayer.MAGHRIB => s.JamaatEndOffsetMaghrib,
                    Prayer.ISHA => s.JamaatEndOffsetIsha,
                    _ => s.JamaatCloseOffset
                };
            }
            return s.JamaatCloseOffset;
        }

        private bool CheckAndShowJamaatAlarm(Prayer p, DateTime now, AppSettings s)
        {
            DateTime? jamaatTime = GetJamaatTime(p, s, now);
            if (!jamaatTime.HasValue) return false;
            
            DateTime startTime = _todayPrayerTimes!.TimeForPrayer(p);
            DateTime endTime = GetPrayerEndTime(p);

            // Validation: Ensure Jamaat is between Start and End
            DateTime validatedJamaat = jamaatTime.Value;
            if (validatedJamaat < startTime) validatedJamaat = startTime;
            if (validatedJamaat >= endTime) validatedJamaat = endTime.AddMinutes(-1);

            DateTime popupTriggerTime = validatedJamaat.AddMinutes(-GetJamaatPopupOffset(p, s));
            DateTime popupEndTime = validatedJamaat.AddMinutes(GetJamaatEndOffset(p, s));

            if (now >= popupTriggerTime && now < popupEndTime)
            {
                if (_lastJamaatPopupPrayer != p)
                {
                    string timeFmt = GetTimeFmt();
                    string range = GetPrayerTimeRange(p, _todayPrayerTimes, _tomorrowPrayerTimes, timeFmt);
                    ShowJamaatPopup(FormatPrayerName(p), validatedJamaat, popupEndTime, range);
                    _lastJamaatPopupPrayer = p;
                }
                return true;
            }
            return false;
        }

        private void CheckAndShowSuhurIftarAlarms(DateTime now)
        {
            if (_todayPrayerTimes == null) return;

            var s = SettingsManager.Current;
            string today = now.ToString("yyyy-MM-dd");

            // 1. Suhur Alarm
            if (s.SuhurAlarmEnabled && _lastSuhurAlarmDate != today)
            {
                DateTime suhurTime = _todayPrayerTimes.Suhur;
                DateTime triggerTime = suhurTime.AddMinutes(-s.SuhurAlarmOffset);

                if (now >= triggerTime && now < suhurTime)
                {
                    _lastSuhurAlarmDate = today;
                    ShowSuhurIftarAlarm(LocalizationManager.Instance.GetString("Label_SuhurEnds") ?? "Suhur Ends", suhurTime, s.SuhurAlarmMode);
                }
            }

            // 2. Iftar Alarm
            if (s.IftarAlarmEnabled && _lastIftarAlarmDate != today)
            {
                DateTime iftarTime = _todayPrayerTimes.Iftar;
                DateTime triggerTime = iftarTime.AddMinutes(-s.IftarAlarmOffset);

                if (now >= triggerTime && now < iftarTime)
                {
                    _lastIftarAlarmDate = today;
                    ShowSuhurIftarAlarm(LocalizationManager.Instance.GetString("Label_IftarBegins") ?? "Iftar Begins", iftarTime, s.IftarAlarmMode);
                }
            }
        }

        private void ShowSuhurIftarAlarm(string name, DateTime targetTime, string mode)
        {
            CloseAllActiveJamaatPopups();

            if (mode == "FullScreen")
            {
                foreach (var screen in Forms.Screen.AllScreens)
                {
                    var fullscreen = new CongregationTimerFullScreenWindow(name, targetTime, true, "");
                    fullscreen.WindowStartupLocation = WindowStartupLocation.Manual;
                    fullscreen.Left = screen.Bounds.Left;
                    fullscreen.Top = screen.Bounds.Top;
                    fullscreen.Width = screen.Bounds.Width;
                    fullscreen.Height = screen.Bounds.Height;
                    fullscreen.Closed += (sender, args) => CloseAllActiveJamaatPopups();
                    _activeJamaatPopups.Add(fullscreen);
                    fullscreen.Show();
                }
            }
            else
            {
                var popup = new CongregationTimerPopup(name, targetTime);
                popup.Closed += (sender, args) => CloseAllActiveJamaatPopups();
                _activeJamaatPopups.Add(popup);
                popup.Show();
            }
        }

        private void CheckAndShowDeedPopup(Prayer p, DateTime now, AppSettings s)
        {
            if (_lastDeedPopupPrayer == p && _lastDeedPopupDate == now.ToString("yyyy-MM-dd")) return;

            DateTime? jamaatTime = GetJamaatTime(p, s, now);
            if (!jamaatTime.HasValue) return;

            // Show popup some minutes after jamaat
            DateTime popupTime = jamaatTime.Value.AddMinutes(s.DeedPopupOffsetMinutes);

            if (now >= popupTime && now < popupTime.AddMinutes(30)) // 30 min window
            {
                // Map Prayer enum to title-case keys used in Deeds dictionary
                string pKey = ToPrayerKey(p);
                if (p == Prayer.DHUHR && now.DayOfWeek == DayOfWeek.Friday) pKey = "Jumuah";

                if (_currentDeeds.Prayers.TryGetValue(pKey, out var entries))
                {
                    _lastDeedPopupPrayer = p;
                    _lastDeedPopupDate = now.ToString("yyyy-MM-dd");

                    var popup = new DeedPopup(pKey, entries, _currentDeeds);
                    if (this.IsVisible) popup.Owner = this;
                    popup.Show();
                }
            }
        }

        private void CheckAndShowDailySummary(DateTime now, AppSettings s)
        {
            if (_lastSummaryPopupDate == now.ToString("yyyy-MM-dd")) return;

            if (TimeSpan.TryParse(s.DailySummaryPopupTime, out var summaryTime))
            {
                DateTime target = now.Date.Add(summaryTime);
                if (now >= target && now < target.AddMinutes(30))
                {
                    _lastSummaryPopupDate = now.ToString("yyyy-MM-dd");
                    var summary = new DailySummaryPopup(_currentDeeds);
                    if (this.IsVisible) summary.Owner = this;
                    summary.Show();
                }
            }
        }

        private static DateTime? GetJamaatTime(Prayer p, AppSettings s, DateTime now)
        {
            string? timeStr = p switch
            {
                Prayer.FAJR => s.FajrJamaatTime,
                Prayer.DHUHR => s.DhuhrJamaatTime,
                Prayer.ASR => s.AsrJamaatTime,
                Prayer.MAGHRIB => s.MaghribJamaatTime,
                Prayer.ISHA => s.IshaJamaatTime,
                _ => null
            };

            if (string.IsNullOrEmpty(timeStr)) return null;

            if (TimeSpan.TryParse(timeStr, System.Globalization.CultureInfo.InvariantCulture, out TimeSpan ts))
            {
                DateTime jamaat = now.Date.Add(ts);
                
                // If it's already passed and it's early next morning (common for Isha/Tahajjud area)
                // but usually prayer times follow the sunrise-sunset cycle of the "current Islamic day".
                // We'll just stick to today's date mostly.
                return jamaat;
            }
            return null;
        }

        private void ResetJamaatAlarmState(DateTime now, AppSettings s)
        {
            if (_lastJamaatPopupPrayer == Prayer.NONE) return;

            DateTime? lastJamaatTime = GetJamaatTime(_lastJamaatPopupPrayer, s, now);
            if (lastJamaatTime.HasValue && now > lastJamaatTime.Value.AddMinutes(1))
            {
                _lastJamaatPopupPrayer = Prayer.NONE;
            }
        }


        private void UpdateProhibCard(System.Windows.Controls.Border card, System.Windows.Controls.TextBlock timerText, System.Windows.Controls.TextBlock? stickyStatus, DateTime now, DateTime start, DateTime end)
        {
            if (now >= start && now <= end)
            {
                card.Background = ThemeBrush("ThemeProhibitedBgBrush", new SolidColorBrush(WColor.FromArgb(150, 239, 68, 68)));
                TimeSpan rem = end - now;
                timerText.Text = $"{rem.Hours}h {rem.Minutes}m {rem.Seconds}s";
                if (stickyStatus != null)
                {
                    stickyStatus.Text = "ACTIVE";
                    stickyStatus.Foreground = ThemeBrush("ThemeWarningBrush", new SolidColorBrush(WColor.FromRgb(251, 191, 36)));
                }
            }
            else
            {
                card.Background = ThemeBrush("ThemeCardBgBrush", new SolidColorBrush(WColor.FromArgb(26, 255, 255, 255)));
                if (now < start)
                {
                    TimeSpan rem = start - now;
                    string t = rem.TotalHours < 24
                        ? UiFormat.Countdown(rem.Hours, rem.Minutes, rem.Seconds)
                        : LocalizationManager.Instance.GetString("Label_Upcoming");
                    timerText.Text = t;
                    if (stickyStatus != null)
                    {
                        stickyStatus.Text = rem.TotalHours < 24
                            ? string.Format(LocalizationManager.Instance.GetString("Label_StartsInShort"), rem.Hours, rem.Minutes)
                            : LocalizationManager.Instance.GetString("Label_Upcoming");
                        stickyStatus.Foreground = ThemeBrush("ThemeTextMutedBrush", System.Windows.Media.Brushes.White);
                    }
                }
                else
                {
                    timerText.Text = LocalizationManager.Instance.GetString("Label_Passed");
                    if (stickyStatus != null)
                    {
                        stickyStatus.Text = LocalizationManager.Instance.GetString("Label_Passed");
                        stickyStatus.Foreground = ThemeBrush("ThemeTextMutedBrush", System.Windows.Media.Brushes.White);
                    }
                }
            }
        }
        
        private void UpdateCountdown()
        {
            if (_todayPrayerTimes == null || _tomorrowPrayerTimes == null) return;
            
            DateTime now = DateTime.Now;

            var nextResult = GetNextPrayerInfo(now);
            Prayer nextPrayer = nextResult.nextPrayer;
            DateTime nextTime = nextResult.nextTime;

            TimeSpan remaining = nextTime - now;
            if (remaining.TotalSeconds < 0)
            {
                 RequestRecalculation();
                 return;
            }

            string countStr = FormatCountdown(remaining.Hours, remaining.Minutes, remaining.Seconds);
            var nextName = FormatPrayerName(nextPrayer);
            
            var currentPrayer = _todayPrayerTimes.CurrentPrayer(now);
            // If it's before Fajr (early morning), we are in the Isha/Night window of the previous religious day.
            Prayer curPrayer = (currentPrayer == Prayer.NONE && (now > _todayPrayerTimes.Isha || now < _todayPrayerTimes.Fajr)) ? Prayer.ISHA : currentPrayer;
            string curName = FormatPrayerName(curPrayer);

            string heroCountStr = countStr;
            Prayer heroPrayer = curPrayer;

            if (currentPrayer.ToString() == "SUNRISE") // Adhan library enum may have SUNRISE
            {
                heroCountStr = "-" + countStr;
                heroPrayer = Prayer.NONE;
            }

            if (_trayCurrentPrayerItem != null) _trayCurrentPrayerItem.Text = string.Format(LocalizationManager.Instance.GetString("Tray_CurrentPrayer"), curName);
            
            try
            {
                DateTime startTime = _todayPrayerTimes.TimeForPrayer(curPrayer);
                if (curPrayer == Prayer.ISHA && now < _todayPrayerTimes.Fajr && _tomorrowPrayerTimes != null)
                {
                    if (_trayStartTimeItem != null) _trayStartTimeItem.Text = string.Format(LocalizationManager.Instance.GetString("Tray_StartTime"), startTime.ToUiTime(GetTimeFmt()));
                    if (_trayEndTimeItem != null) _trayEndTimeItem.Text = string.Format(LocalizationManager.Instance.GetString("Tray_EndTime"), _todayPrayerTimes.Fajr.ToUiTime(GetTimeFmt()));
                }
                else
                {
                    if (_trayStartTimeItem != null) _trayStartTimeItem.Text = string.Format(LocalizationManager.Instance.GetString("Tray_StartTime"), startTime.ToUiTime(GetTimeFmt()));
                    if (_trayEndTimeItem != null) _trayEndTimeItem.Text = string.Format(LocalizationManager.Instance.GetString("Tray_EndTime"), nextTime.ToUiTime(GetTimeFmt()));
                }
            } 
            catch { }

            UpdateHeroSection(heroPrayer, curName, nextName, heroCountStr, nextTime);
            UpdateOverlay(heroPrayer, curName, nextName, heroCountStr, nextTime);
            UpdateProgressBar(currentPrayer, nextTime, now);
            UpdatePrayerListHighlighting(curPrayer);
            UpdateHighlightsCountdown(now);
            UpdateDynamicBackgrounds(now);
        }

        public static class UIPaths
        {
            public const string Sun = "M12 7c-2.76 0-5 2.24-5 5s2.24 5 5 5 5-2.24 5-5-2.24-5-5-5zM2 13h2c.55 0 1-.45 1-1s-.45-1-1-1H2c-.55 0-1 .45-1 1s.45 1 1 1zm18 0h2c.55 0 1-.45 1-1s-.45-1-1-1h-2c-.55 0-1 .45-1 1s.45 1 1 1zM11 2v2c0 .55.45 1 1 1s1-.45 1-1V2c0-.55-.45-1-1-1s-1 .45-1 1zm0 18v2c0 .55.45 1 1 1s1-.45 1-1v-2c0-.55-.45-1-1-1s-1 .45-1 1zM5.99 4.58c-.39-.39-1.03-.39-1.41 0-.39.39-.39 1.03 0 1.41l1.06 1.06c.39.39 1.03.39 1.41 0 .39-.39.39-1.03 0-1.41L5.99 4.58zm12.37 12.37c-.39-.39-1.03-.39-1.41 0-.39.39-.39 1.03 0 1.41l1.06 1.06c.39.39 1.03.39 1.41 0 .39-.39.39-1.03 0-1.41l-1.06-1.06zm1.06-10.96c.39-.39.39-1.03 0-1.41-.39-.39-1.03-.39-1.41 0l-1.06 1.06c-.39.39-.39 1.03 0 1.41.39.39 1.03.39 1.41 0l1.06-1.06zM7.05 18.36c.39-.39.39-1.03 0-1.41-.39-.39-1.03-.39-1.41 0l-1.06 1.06c-.39.39-.39 1.03 0 1.41.39.39 1.03.39 1.41 0l1.06-1.06z";
            public const string Moon = "M12 3c-4.97 0-9 4.03-9 9s4.03 9 9 9 9-4.03 9-9c0-.46-.04-.92-.1-1.36-.98 1.37-2.58 2.26-4.4 2.26-3.03 0-5.5-2.47-5.5-5.5 0-1.82.89-3.42 2.26-4.4C12.92 3.04 12.46 3 12 3z";
        }

        private string _currentBgName = "";

        private void UpdateDynamicBackgrounds(DateTime now)
        {
            if (_todayPrayerTimes == null || _tomorrowPrayerTimes == null) return;

            string pathData;
            string keyName;
            
            DateTime sunriseStart = _todayPrayerTimes.Fajr;
            DateTime sunsetEnd = _todayPrayerTimes.Maghrib;

            if (now >= sunriseStart && now < sunsetEnd)
            {
                pathData = UIPaths.Sun;
                keyName = "Sun";
            }
            else
            {
                pathData = UIPaths.Moon;
                keyName = "Moon";
            }

            if (_currentBgName != keyName)
            {
                _currentBgName = keyName;
                try
                {
                    var geom = System.Windows.Media.Geometry.Parse(pathData);
                    HeroBackgroundPath.Data = geom;
                    if (_overlay != null)
                    {
                        _overlay.OverlayBackgroundPath.Data = geom;
                    }
                }
                catch { }
            }
        }

        private void UpdateHighlightsCountdown(DateTime now)
        {
            if (_todayPrayerTimes == null) return;

            UpdateSingleHighlight(SuhurCountdownText, now, _todayPrayerTimes.Suhur);
            UpdateSingleHighlight(IftarCountdownText, now, _todayPrayerTimes.Iftar);
        }

        private void UpdateSingleHighlight(System.Windows.Controls.TextBlock textBlock, DateTime now, DateTime target)
        {
            if (now > target)
            {
                textBlock.Text = LocalizationManager.Instance.GetString("Label_Passed");
                textBlock.Foreground = ThemeBrush("ThemeTextMutedBrush", new SolidColorBrush(WColor.FromRgb(156, 163, 175)));
            }
            else
            {
                TimeSpan rem = target - now;
                textBlock.Text = UiFormat.Countdown(rem.Hours, rem.Minutes, rem.Seconds);
                textBlock.Foreground = ThemeBrush("ThemeTextBrush", new SolidColorBrush(WColor.FromRgb(255, 255, 255)));
            }
        }

        private (Prayer nextPrayer, DateTime nextTime) GetNextPrayerInfo(DateTime now)
        {
            if (_todayPrayerTimes == null || _tomorrowPrayerTimes == null) return (Prayer.NONE, DateTime.MinValue);

            // Using local times throughout
            if (now < _todayPrayerTimes.Fajr) return (Prayer.FAJR, _todayPrayerTimes.Fajr);
            if (now < _todayPrayerTimes.Sunrise) return (Prayer.SUNRISE, _todayPrayerTimes.Sunrise);
            if (now < _todayPrayerTimes.Dhuhr) return (Prayer.DHUHR, _todayPrayerTimes.Dhuhr);
            if (now < _todayPrayerTimes.Asr) return (Prayer.ASR, _todayPrayerTimes.Asr);
            if (now < _todayPrayerTimes.Maghrib) return (Prayer.MAGHRIB, _todayPrayerTimes.Maghrib);
            if (now < _todayPrayerTimes.Isha) return (Prayer.ISHA, _todayPrayerTimes.Isha);

            return (Prayer.FAJR, _tomorrowPrayerTimes.Fajr);
        }

        private void UpdateHeroSection(Prayer currentPrayer, string curName, string nextName, string countStr, DateTime nextTime)
        {
            HeroTimeUntilLabel.Text = currentPrayer != Prayer.NONE 
                ? string.Format(LocalizationManager.Instance.GetString("Hero_TimeLeft"), curName) 
                : string.Format(LocalizationManager.Instance.GetString("Hero_TimeUntil"), nextName);
            HeroCountdownText.Text = countStr;

            if (_isTrackerMode)
            {
                string miniName = currentPrayer != Prayer.NONE ? curName : nextName;
                TrackerViewControl.UpdateMiniStatus(miniName, countStr);
            }

            SyncTrackerWithHero(currentPrayer);
            
            // Update Rakat Note for Hero Section
            bool isFriday = DateTime.Now.DayOfWeek == DayOfWeek.Friday;
            Prayer noteP = (currentPrayer == Prayer.NONE && nextName == "Shuruq") ? Prayer.FAJR : (currentPrayer != Prayer.NONE ? currentPrayer : Prayer.NONE);
            // If it's Friday and the current/next is Dhuhr, use Jumu'ah notes
            if (isFriday && (noteP == Prayer.DHUHR || (currentPrayer == Prayer.NONE && nextName == "Dhuhr")))
            {
                HeroPrayerNote.Text = LocalizationManager.Instance.GetString("Note_Jumuah");
            }
            else
            {
                HeroPrayerNote.Text = GetRakatNote(noteP);
            }
            HeroPrayerNote.Visibility = string.IsNullOrEmpty(HeroPrayerNote.Text) ? Visibility.Collapsed : Visibility.Visible;

            // Update Progress Row Labels
            DateTime now = DateTime.Now;
            var timeFmt = GetTimeFmt();
            
            // Previous and Next Prayer specifically for the Hero Row
            Prayer prevP = GetPreviousPrayer(now);
            DateTime prevT = _todayPrayerTimes!.TimeForPrayer(prevP);
            // Handling midnight crossover for previous prayer time label
            if (prevP == Prayer.ISHA && now < _todayPrayerTimes.Fajr) prevT = _todayPrayerTimes.Isha.AddDays(-1);

            HeroPrevPrayerName.Text = FormatPrayerName(prevP);
            HeroPrevPrayerTime.Text = prevT.ToUiTime(timeFmt);
            
            HeroNextPrayerName.Text = FormatPrayerName(currentPrayer != Prayer.NONE ? GetNextPrayerAfter(currentPrayer) : _todayPrayerTimes.CurrentPrayer(nextTime));
            // Actually, we already have nextName and nextTime from caller
            HeroNextPrayerName.Text = nextName;
            HeroNextPrayerTime.Text = nextTime.ToUiTime(timeFmt);

            // Progress Bar (Percent)
            TimeSpan total = nextTime - prevT;
            TimeSpan elapsed = now - prevT;
            double progress = (elapsed.Ticks / (double)total.Ticks) * 100;
            HeroProgressBar.Value = Math.Max(0, Math.Min(100, progress));

            // Show Jamaat time for the displayed next prayer
            DateTime? jamaatTime = GetJamaatTime(currentPrayer != Prayer.NONE ? currentPrayer : (nextName == "Fajr" ? Prayer.FAJR : (Prayer)Enum.Parse(typeof(Prayer), nextName.ToUpper())), SettingsManager.Current, DateTime.Now);
            // Fallback for enum parsing if nextName is custom
            try { if (currentPrayer == Prayer.NONE) jamaatTime = GetJamaatTime((Prayer)Enum.Parse(typeof(Prayer), nextName.ToUpper()), SettingsManager.Current, DateTime.Now); } catch { }
            
            // Note: I'll clean up the jamaat display since it's not explicitly in the new user design image 
            // but I can keep it or hide it. The user image doesn't show Jamaat. I'll hide it to be faithful to the image.
            // If the user wants it back, they can ask.

            // Show Context Notes (Makruh, Duha, Tahajjud)
            HeroContextNoteText.Visibility = Visibility.Collapsed;
            TahajjudHeroDisplay.Visibility = Visibility.Collapsed;
            NafalNoticeHero.Visibility = Visibility.Collapsed;
            
            if (_todayPrayerTimes != null && _tomorrowPrayerTimes != null)
            {
                HeroSunriseTime.Text = _todayPrayerTimes.Sunrise.ToUiTime(timeFmt);
                HeroSunsetTime.Text = _todayPrayerTimes.Maghrib.ToUiTime(timeFmt);

                // Visibility of Hero grids based on settings
                bool showGrid = SettingsManager.Current.ShowHeroPrayerGrid;
                HeroDefaultGrid.Visibility = (!_isRamadanMode && showGrid) ? Visibility.Visible : Visibility.Collapsed;
                HeroRamadanGrid.Visibility = (_isRamadanMode && showGrid) ? Visibility.Visible : Visibility.Collapsed;

                // Ramadan Hero Overrides
                if (_isRamadanMode)
                {
                    DateTime suhur = _todayPrayerTimes.Suhur;
                    DateTime iftar = _todayPrayerTimes.Iftar;
                    
                    if (now < suhur)
                    {
                        TimeSpan rem = suhur - now;
                        HeroSuhurStatus.Text = "-" + UiFormat.Countdown(rem.Hours, rem.Minutes, rem.Seconds);
                        HeroIftarStatus.Text = LocalizationManager.Instance.GetString("Status_Upcoming");
                    }
                    else if (now < iftar)
                    {
                        HeroSuhurStatus.Text = LocalizationManager.Instance.GetString("Status_Completed");
                        TimeSpan rem = iftar - now;
                        HeroIftarStatus.Text = "-" + UiFormat.Countdown(rem.Hours, rem.Minutes, rem.Seconds);

                        // NEW: Swap Asr countdown to Iftar if active
                        if (currentPrayer == Prayer.ASR || nextName == "Maghrib")
                        {
                            HeroTimeUntilLabel.Text = string.Format(LocalizationManager.Instance.GetString("Hero_TimeLeft"), LocalizationManager.Instance.GetString("Prayer_Maghrib"));
                            HeroCountdownText.Text = FormatCountdown(rem.Hours, rem.Minutes, rem.Seconds);
                        }
                    }
                    else
                    {
                        HeroSuhurStatus.Text = LocalizationManager.Instance.GetString("Label_Done");
                        HeroIftarStatus.Text = LocalizationManager.Instance.GetString("Label_Current");
                    }
                }

                // Makruh or Tahajjud (During Isha)
                if (curName.Equals("Isha", StringComparison.OrdinalIgnoreCase) || currentPrayer == Prayer.ISHA)
                {
                    var (nightStart, nightEnd) = GetNightBoundaries(now);
                    TimeSpan nightDuration = nightEnd - nightStart;
                    
                    // Islamic Midnight (Halfway)
                    TimeSpan halfNight = new TimeSpan(nightDuration.Ticks / 2);
                    DateTime islamicMidnight = nightStart + halfNight;

                    // Last Third of the Night (Tahajjud)
                    TimeSpan oneThird = new TimeSpan(nightDuration.Ticks / 3);
                    DateTime lastThirdStart = nightEnd - oneThird;
                    
                    DateTime tahajjudWindowEnd = nightEnd.AddMinutes(-10);
                    if (now < islamicMidnight && now >= nightStart)
                    {
                        HeroContextNoteText.Text = string.Format(LocalizationManager.Instance.GetString("Label_MakruhStarts"), islamicMidnight.ToUiTime(GetTimeFmt()));
                        HeroContextNoteText.Visibility = Visibility.Visible;
                    }
                    else if (now >= lastThirdStart && now < tahajjudWindowEnd)
                    {
                        // Dedicated Tahajjud Timer
                        TahajjudHeroDisplay.Visibility = Visibility.Visible;
                        TimeSpan rem = tahajjudWindowEnd - now;
                        TahajjudHeroTimerText.Text = FormatCountdown(rem.Hours, rem.Minutes, rem.Seconds);
                    }
                    else
                    {
                        HeroContextNoteText.Text = LocalizationManager.Instance.GetString("Label_TahajjudActive");
                        HeroContextNoteText.Foreground = new SolidColorBrush(Colors.White);
                        HeroContextNoteText.Visibility = Visibility.Visible;
                    }
                }
                // Salat al-Duha (Notice Card)
                else if (now > _todayPrayerTimes.Sunrise.AddMinutes(15) && now < _todayPrayerTimes.Dhuhr.AddMinutes(-5))
                {
                    NafalNoticeText.Text = string.Format(LocalizationManager.Instance.GetString("Label_DuhaActive"), _todayPrayerTimes.Dhuhr.AddMinutes(-15).ToUiTime(GetTimeFmt()));
                    NafalNoticeHero.Visibility = Visibility.Visible;
                }
                // Salat al-Awwabin (Notice Card)
                else if (now > _todayPrayerTimes.Maghrib.AddMinutes(15) && now < _todayPrayerTimes.Isha.AddMinutes(-15))
                {
                    NafalNoticeText.Text = LocalizationManager.Instance.GetString("Label_AwwabinActive");
                    NafalNoticeHero.Visibility = Visibility.Visible;
                }
                else
                {
                    HeroContextNoteText.Foreground = ThemeBrush("ThemeWarningBrush", new SolidColorBrush(WColor.FromRgb(251, 191, 36)));
                }
            }
        }

        private void UpdateOverlay(Prayer currentPrayer, string curName, string nextName, string countStr, DateTime nextTime)
        {
            DateTime? currentStart = _todayPrayerTimes?.TimeForPrayer(_todayPrayerTimes.CurrentPrayer(DateTime.Now));
            if (!currentStart.HasValue) currentStart = _todayPrayerTimes?.Isha;
            string rangeStr = currentStart.HasValue ? $"{currentStart.Value.ToUiTime(GetTimeFmt())} - {nextTime.ToUiTime(GetTimeFmt())}" : "N/A";

            // 1. Sync Data for DeskBand (Background)
            try
            {
                if (SettingsManager.Current.UseDeskBand)
                {
                    var data = new DeskBandData
                    {
                        Label = currentPrayer != Prayer.NONE 
                            ? string.Format(LocalizationManager.Instance.GetString("Label_EndsIn"), curName) 
                            : string.Format(LocalizationManager.Instance.GetString("Label_StartsIn"), nextName),
                        Countdown = countStr,
                        CurrentPrayer = curName,
                        NextPrayer = nextName,
                        NextTime = nextTime.ToUiTime(GetTimeFmt()),
                        PrimaryColor = SettingsManager.Current.PrimaryColor,
                        IsNight = _currentBgName == "Moon",
                        IsActive = true
                    };
                    DeskBandDataWriter.Write(data);
                }
            }
            catch (Exception ex)
            {
                Debug.WriteLine("DeskBand update failed: " + ex.Message);
            }

            // 2. Update Integrated Taskbar Window
            try
            {
                if (_taskbarWindow != null)
                {
                    string label = currentPrayer != Prayer.NONE ? curName : nextName;
                    _taskbarWindow.UpdateData(countStr, label);
                }
            }
            catch (Exception ex)
            {
                Debug.WriteLine("Integrated Taskbar update failed: " + ex.Message);
            }

            // 3. Update Enhanced Taskbar Window (TrafficMonitor-style)
            try
            {
                if (_enhancedTaskbarWindow != null)
                {
                    string compact;
                    if (currentPrayer != Prayer.NONE)
                        compact = $"\u25cf {curName} {countStr}  \u25b8 {nextName} {nextTime.ToUiTime(GetTimeFmt())}";
                    else
                        compact = $"\u25b8 {nextName} {nextTime.ToUiTime(GetTimeFmt())}";
                    string colorHex = GetStatusColorHex(currentPrayer, nextTime);
                    _enhancedTaskbarWindow.UpdateData(compact, colorHex);
                }
            }
            catch (Exception ex)
            {
                Debug.WriteLine("Enhanced Taskbar update failed: " + ex.Message);
            }

            // 4. Desktop widget
            if (_widget != null && _todayPrayerTimes != null)
            {
                try
                {
                    var now = DateTime.Now;
                    var (nextP, _) = GetNextPrayerInfo(now);
                    var t = _todayPrayerTimes;
                    string status = currentPrayer != Prayer.NONE
                        ? string.Format(LocalizationManager.Instance.GetString("Label_EndsIn"), curName)
                        : string.Format(LocalizationManager.Instance.GetString("Label_StartsIn"), nextName);
                    _widget.Update(t, t.CurrentPrayer(now), nextP, status, countStr,
                        GetHijriDate(t.HijriDay, t.HijriMonth, t.HijriYear, t.HijriWeekday), GetTimeFmt());
                }
                catch (Exception ex)
                {
                    Debug.WriteLine("Desktop widget update failed: " + ex.Message);
                }
            }

            // 5. Update Overlay Window (UI)
            if (_overlay == null) return;

            _overlay.OverlayNameText.Text = currentPrayer != Prayer.NONE 
                ? string.Format(LocalizationManager.Instance.GetString("Label_EndsIn"), curName)
                : string.Format(LocalizationManager.Instance.GetString("Label_StartsIn"), nextName);
            _overlay.OverlayCountdownText.Text = countStr;
            
            _overlay.ToolTipCurrentText.Text = string.Format(LocalizationManager.Instance.GetString("Label_CurrentWithRange"), curName, rangeStr);
            _overlay.ToolTipNextText.Text = string.Format(LocalizationManager.Instance.GetString("Label_NextStartsAt"), nextName, nextTime.ToUiTime(GetTimeFmt()));
            _overlay.ForceTopmost();
        }

        private double CalcPrayerProgress(Prayer currentPrayer, DateTime nextTime, DateTime now)
        {
            if (_todayPrayerTimes == null) return 0;
            Prayer prevP = GetPreviousPrayer(now);
            DateTime prevT = _todayPrayerTimes.TimeForPrayer(prevP);
            if (prevP == Prayer.ISHA && now < _todayPrayerTimes.Fajr)
                prevT = _todayPrayerTimes.Isha.AddDays(-1);
            TimeSpan total = nextTime - prevT;
            TimeSpan elapsed = now - prevT;
            if (total.TotalMilliseconds <= 0) return 0;
            return Math.Max(0, Math.Min(1.0, elapsed.TotalMilliseconds / total.TotalMilliseconds));
        }

        private string GetStatusColorHex(Prayer currentPrayer, DateTime nextTime)
        {
            if (_todayPrayerTimes == null) return GetThemeColorHex("ThemePrimaryBrush", "#10b981");

            DateTime now = DateTime.Now;
            if (_sunriseProhibActive || _zawalProhibActive || _sunsetProhibActive)
                return GetThemeColorHex("ThemeProhibitedBgBrush", "#ef4444");

            if (currentPrayer != Prayer.NONE)
            {
                var endTime = GetPrayerEndTime(currentPrayer);
                if (endTime != DateTime.MaxValue)
                {
                    double minsLeft = (endTime - now).TotalMinutes;
                    if (minsLeft < 10 && minsLeft > 0)
                        return GetThemeColorHex("ThemeWarningBrush", "#fbbf24");
                }
                return GetThemeColorHex("ThemePrimaryBrush", "#10b981");
            }

            return GetThemeColorHex("ThemeTextMutedBrush", "#9ca3af");
        }

        private string GetThemeColorHex(string key, string fallback)
        {
            try
            {
                if (Application.Current.Resources[key] is SolidColorBrush brush)
                {
                    return $"#{brush.Color.R:X2}{brush.Color.G:X2}{brush.Color.B:X2}";
                }
            }
            catch {}
            return fallback;
        }

        private void UpdateProgressBar(Prayer currentPrayer, DateTime nextTime, DateTime now)
        {
            if (_todayPrayerTimes == null || _tomorrowPrayerTimes == null) return;

            // We calculate progress between the "effective previous" and "effective next" prayer times
            // This ensures the progress bar moves even during Shuruq or before Fajr.
            
            Prayer prevP = GetPreviousPrayer(now);
            DateTime prevT = _todayPrayerTimes.TimeForPrayer(prevP);

            // Handle midnight / early morning crossover for Isha -> Fajr interval
            if (prevP == Prayer.ISHA && now < _todayPrayerTimes.Fajr)
            {
                prevT = _todayPrayerTimes.Isha.AddDays(-1);
            }
            else if (prevP == Prayer.ISHA && now >= _todayPrayerTimes.Isha)
            {
                // We are after Isha today, next is Fajr tomorrow
                // prevT is already today's Isha
            }

            TimeSpan total = nextTime - prevT;
            TimeSpan elapsed = now - prevT;

            if (total.TotalMilliseconds > 0)
            {
                double progress = (elapsed.TotalMilliseconds / total.TotalMilliseconds) * 100;
                HeroProgressBar.Value = Math.Max(0, Math.Min(100, progress));
            }
            else
            {
                HeroProgressBar.Value = 0;
            }
        }

        private DateTime GetPrayerEndTime(Prayer p)
        {
            if (_todayPrayerTimes == null || _tomorrowPrayerTimes == null) return DateTime.MaxValue;
            return p switch
            {
                Prayer.FAJR => _todayPrayerTimes.Sunrise,
                Prayer.DHUHR => _todayPrayerTimes.Asr,
                Prayer.ASR => _todayPrayerTimes.Maghrib,
                Prayer.MAGHRIB => _todayPrayerTimes.Isha,
                Prayer.ISHA => _tomorrowPrayerTimes.Fajr,
                _ => _todayPrayerTimes.Sunrise
            };
        }

#if DEBUG
        /// <summary>Shows each popup/notification with sample data (no sound) so they can be checked visually.</summary>
        private async void RunPopupPreview(string which)
        {
            await Task.Delay(2500);
            DateTime now = DateTime.Now;
            string fmt = GetTimeFmt();
            string L(string k) => LocalizationManager.Instance.GetString(k);
            Window FullScreen(Window w)
            {
                var b = Forms.Screen.PrimaryScreen!.Bounds;
                w.WindowStartupLocation = WindowStartupLocation.Manual;
                w.Left = b.Left; w.Top = b.Top; w.Width = b.Width; w.Height = b.Height;
                return w;
            }
            var steps = new List<(string name, Func<Window?> show)>
            {
                ("adhan", () => new AdhanNotificationWindow(FormatPrayerName(Prayer.ASR),
                    GetPrayerTimeRange(Prayer.ASR, _todayPrayerTimes, _tomorrowPrayerTimes, fmt), now.AddMinutes(10).ToUiTime(fmt), "")),
                ("jamaat", () => new CongregationTimerPopup(FormatPrayerName(Prayer.ASR), now.AddMinutes(4), now.AddMinutes(9))),
                ("jamaatfull", () => FullScreen(new CongregationTimerFullScreenWindow(FormatPrayerName(Prayer.MAGHRIB), now.AddMinutes(4), now.AddMinutes(9), true,
                    GetPrayerTimeRange(Prayer.MAGHRIB, _todayPrayerTimes, _tomorrowPrayerTimes, fmt)))),
                ("suhur", () => new CongregationTimerPopup(L("Label_SuhurEnds"), now.AddMinutes(10))),
                ("iftarfull", () => FullScreen(new CongregationTimerFullScreenWindow(L("Label_IftarBegins"), now.AddMinutes(10), true, ""))),
                ("deed", () => _currentDeeds.Prayers.TryGetValue("Asr", out var e) ? new DeedPopup("Asr", e, _currentDeeds) : null),
                ("summary", () => new DailySummaryPopup(_currentDeeds)),
                ("toast", () => { ShowNotification(string.Format(L("Notify_StartingSoon"), FormatPrayerName(Prayer.ASR)),
                    string.Format(L("Notify_StartingSoonMsg"), FormatPrayerName(Prayer.ASR), 10)); return null; }),
            };
            foreach (var (name, show) in steps)
            {
                if (which != "all" && which != name) continue;
                AppLogger.Log($"PREVIEW {name}");
                Window? w = show();
                w?.Show();
                if (which != "all") return;
                await Task.Delay(7000);
                w?.Close();
            }
        }
#endif

        private void ShowJamaatPopup(string prayerName, DateTime jamaatTime, DateTime endTime, string rangeStr)
        {
            CloseAllActiveJamaatPopups();
            
            var s = SettingsManager.Current;
            if (s.JamaatReminderMode == "FullScreen")
            {
                foreach (var screen in Forms.Screen.AllScreens)
                {
                    var fullscreen = new CongregationTimerFullScreenWindow(prayerName, jamaatTime, endTime, s.JamaatReminderEscable, rangeStr);
                    fullscreen.WindowStartupLocation = WindowStartupLocation.Manual;
                    fullscreen.Left = screen.Bounds.Left;
                    fullscreen.Top = screen.Bounds.Top;
                    fullscreen.Width = screen.Bounds.Width;
                    fullscreen.Height = screen.Bounds.Height;
                    fullscreen.Closed += (sender, args) => CloseAllActiveJamaatPopups();
                    _activeJamaatPopups.Add(fullscreen);
                    fullscreen.Show();
                }
            }
            else
            {
                var popup = new CongregationTimerPopup(prayerName, jamaatTime, endTime);
                popup.Closed += (sender, args) => CloseAllActiveJamaatPopups();
                _activeJamaatPopups.Add(popup);
                popup.Show();
            }
        }

        private void CheckProhibitedTimes()
        {
            if (_todayPrayerTimes == null) return;
            DateTime now = DateTime.Now;
            var s = SettingsManager.Current;
            string today = now.ToShortDateString();
            
            // Reset daily notification state
            if (_prohibNotifyDate != today)
            {
                _sunriseProhibActive = false;
                _zawalProhibActive = false;
                _sunsetProhibActive = false;
                _prohibNotifyDate = today;
            }

            DateTime sunrise = _todayPrayerTimes.Sunrise;
            DateTime dhuhr = _todayPrayerTimes.Dhuhr;
            DateTime maghrib = _todayPrayerTimes.Maghrib;

            DateTime sunrStart = sunrise, sunrEnd = sunrise.AddMinutes(15);
            DateTime zawlStart = dhuhr.AddMinutes(-30), zawlEnd = dhuhr;
            DateTime sunsStart = maghrib.AddMinutes(-15), sunsEnd = maghrib;

            UpdateProhibCard(SunriseProhibCard, SunriseProhibTimer, null, now, sunrStart, sunrEnd);
            UpdateProhibCard(ZawalProhibCard, ZawalProhibTimer, null, now, zawlStart, zawlEnd);
            UpdateProhibCard(SunsetProhibCard, SunsetProhibTimer, null, now, sunsStart, sunsEnd);
            
            // Populate Range Labels
            var timeFmt = GetTimeFmt();
            SunriseProhibRange.Text = $"{sunrStart.ToUiTime(timeFmt)} - {sunrEnd.ToUiTime(timeFmt)}";
            ZawalProhibRange.Text = $"{zawlStart.ToUiTime(timeFmt)} - {zawlEnd.ToUiTime(timeFmt)}";
            SunsetProhibRange.Text = $"{sunsStart.ToUiTime(timeFmt)} - {sunsEnd.ToUiTime(timeFmt)}";

            // Handle Notifications
            if (s.NotificationsEnabled)
            {
                CheckProhibNotify("Prohibited_Sunrise", now, sunrStart, sunrEnd, ref _sunriseProhibActive);
                CheckProhibNotify("Prohibited_Zawl", now, zawlStart, zawlEnd, ref _zawalProhibActive);
                CheckProhibNotify("Prohibited_Sunset", now, sunsStart, sunsEnd, ref _sunsetProhibActive);
            }

            bool isProhib = (now >= sunrStart && now <= sunrEnd) ||
                           (now >= zawlStart && now <= zawlEnd) ||
                           (now >= sunsStart && now <= sunsEnd);

            ProhibitedWarning.Visibility = isProhib ? Visibility.Visible : Visibility.Collapsed;
        }

        private static void CheckProhibNotify(string nameKey, DateTime now, DateTime start, DateTime end, ref bool isActive)
        {
            if (now >= start && now <= end)
            {
                if (!isActive)
                {
                    ShowNotification(
                        string.Format(LocalizationManager.Instance.GetString("Notify_ProhibitedStarted"), LocalizationManager.Instance.GetString(nameKey)),
                        string.Format(LocalizationManager.Instance.GetString("Notify_ProhibitedStartedMsg"), end.ToUiTime(GetTimeFmt()))
                    );
                    isActive = true;
                }
            }
            else if (now > end && isActive)
            {
                ShowNotification(
                    string.Format(LocalizationManager.Instance.GetString("Notify_ProhibitedEnded"), LocalizationManager.Instance.GetString(nameKey)),
                    LocalizationManager.Instance.GetString("Notify_ProhibitedEndedMsg")
                );
                isActive = false;
            }
        }

        private string? _dailyHadithId;
        private string? _dailyHadithStamp;

        /// <summary>Shows the bundled HadeethEnc.com "hadith of the day" on the Home tab.</summary>
        private async void UpdateDailyHadith()
        {
            if (DailyHadithCard == null) return;
            string stamp = $"{DateTime.Today:yyyyMMdd}|{LocalizationManager.Instance.CurrentLanguage}|{SettingsManager.Current.ShowDailyHadith}";
            if (stamp == _dailyHadithStamp) return;
            _dailyHadithStamp = stamp;
            string lang = LocalizationManager.Instance.CurrentLanguage;
            // The hadith file is several MB; parse it off the UI thread.
            var hadith = SettingsManager.Current.ShowDailyHadith
                ? await Task.Run(() => ContentService.GetDailyHadith(lang, DateTime.Today))
                : null;
            if (stamp != _dailyHadithStamp) return; // superseded by a newer call
            if (hadith == null)
            {
                DailyHadithCard.Visibility = Visibility.Collapsed;
                return;
            }
            _dailyHadithId = hadith.Id;
            DailyHadithText.Text = hadith.Hadeeth;
            string grade = string.IsNullOrWhiteSpace(hadith.Grade) ? "" : hadith.Grade + " · ";
            DailyHadithSource.Text = $"{grade}{hadith.Attribution} — HadeethEnc.com";
            DailyHadithCard.Visibility = Visibility.Visible;
        }

        private void DailyHadithCard_Click(object sender, System.Windows.Input.MouseButtonEventArgs e)
        {
            if (_dailyHadithId == null) return;
            TabLibrary.IsChecked = true;
            LibraryViewControl.OpenHadith(_dailyHadithId);
        }

        private void UpdateFastingHighlights()
        {
            UpdateDailyHadith();
            if (_todayPrayerTimes == null) return;

            int hijriDay = _todayPrayerTimes.HijriDay;
            int hijriMonth = _todayPrayerTimes.HijriMonth;

            if (hijriDay == 0 || hijriMonth == 0)
            {
                try {
                    var calendar = new System.Globalization.UmAlQuraCalendar();
                    var hijriNow = DateTime.Now.AddDays(SettingsManager.Current.HijriAdjustment);
                    hijriDay = calendar.GetDayOfMonth(hijriNow);
                    hijriMonth = calendar.GetMonth(hijriNow);
                } catch { }
            }

            var generalHighlights = new System.Collections.Generic.List<string>();
            var details = new System.Collections.Generic.List<string>();
            bool isFriday = DateTime.Now.DayOfWeek == DayOfWeek.Friday;

            // 1. Prohibited Days
            bool isProhibited = false;
            if (hijriMonth == 10 && hijriDay == 1) { generalHighlights.Add(LocalizationManager.Instance.GetString("Fasting_EidFitr")); isProhibited = true; }
            else if (hijriMonth == 12 && hijriDay == 10) { generalHighlights.Add(LocalizationManager.Instance.GetString("Fasting_EidAdha")); isProhibited = true; }
            else if (hijriMonth == 12 && (hijriDay == 11 || hijriDay == 12 || hijriDay == 13)) { generalHighlights.Add(LocalizationManager.Instance.GetString("Fasting_Tashreeq")); isProhibited = true; }

            if (!isProhibited)
            {
                // 2. Weekly Sunnah Fasts
                var dayOfWeek = DateTime.Now.DayOfWeek;
                if (dayOfWeek == DayOfWeek.Monday) generalHighlights.Add(LocalizationManager.Instance.GetString("Fasting_Monday"));
                else if (dayOfWeek == DayOfWeek.Thursday) generalHighlights.Add(LocalizationManager.Instance.GetString("Fasting_Thursday"));

                // 3. Monthly (White Days)
                if (hijriDay == 13 || hijriDay == 14 || hijriDay == 15) generalHighlights.Add(LocalizationManager.Instance.GetString("Fasting_WhiteDays"));

                // 4. Annual
                if (hijriMonth == 10 && hijriDay > 1 && hijriDay <= 30) generalHighlights.Add(LocalizationManager.Instance.GetString("Fasting_Shawwal"));
                if (hijriMonth == 12 && hijriDay == 9) generalHighlights.Add(LocalizationManager.Instance.GetString("Fasting_Arafah"));
                if (hijriMonth == 1 && hijriDay == 10) generalHighlights.Add(LocalizationManager.Instance.GetString("Fasting_Ashura"));
            }

            // Aggregate Titles and Details
            var aggregatedTitles = new System.Collections.Generic.List<string>(generalHighlights);
            
            if (isFriday)
            {
                aggregatedTitles.Insert(0, LocalizationManager.Instance.GetString("Sunnah_Friday_Title"));
                details.Add(LocalizationManager.Instance.GetString("Sunnah_Friday_Header"));
                details.Add(LocalizationManager.Instance.GetString("Sunnah_Ghusl"));
                details.Add(LocalizationManager.Instance.GetString("Sunnah_Cleaning"));
                details.Add(LocalizationManager.Instance.GetString("Sunnah_Miswak"));
                details.Add(LocalizationManager.Instance.GetString("Sunnah_Dress"));
                details.Add(LocalizationManager.Instance.GetString("Sunnah_Attar"));
                details.Add("\n" + LocalizationManager.Instance.GetString("Sunnah_Spiritual_Header"));
                details.Add(LocalizationManager.Instance.GetString("Sunnah_Kahf"));
                details.Add(LocalizationManager.Instance.GetString("Sunnah_Salawat"));
                details.Add(LocalizationManager.Instance.GetString("Sunnah_EarlyArrival"));
                details.Add(LocalizationManager.Instance.GetString("Sunnah_Khutbah"));
                details.Add("\n" + LocalizationManager.Instance.GetString("Sunnah_Dua_Header"));
                details.Add(LocalizationManager.Instance.GetString("Sunnah_PreMaghrib"));
                details.Add(LocalizationManager.Instance.GetString("Sunnah_DuringKhutbah"));
            }

            if (aggregatedTitles.Count > 0)
            {
                FastingNoteText.Text = string.Join(" | ", aggregatedTitles);
                FastingNoteDetailsText.Text = string.Join("\n", details);
                
                // Show toggle only if we have details
                FastingNoteToggleBtn.Visibility = details.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
                FastingNoteBorder.Visibility = _isZenMode ? Visibility.Collapsed : Visibility.Visible;
            }
            else
            {
                FastingNoteBorder.Visibility = Visibility.Collapsed;
            }
        }

        private bool IsReminderEnabled(Prayer p, AppSettings s)
        {
            return p switch
            {
                Prayer.FAJR => s.ReminderFajr,
                Prayer.SUNRISE => s.ReminderShuruq,
                Prayer.DHUHR => s.ReminderDhuhr,
                Prayer.ASR => s.ReminderAsr,
                Prayer.MAGHRIB => s.ReminderMaghrib,
                Prayer.ISHA => s.ReminderIsha,
                _ => false
            };
        }

        private bool IsAdhanEnabled(Prayer p, AppSettings s)
        {
            return p switch
            {
                Prayer.FAJR => s.AdhanFajr,
                Prayer.DHUHR => s.AdhanDhuhr,
                Prayer.ASR => s.AdhanAsr,
                Prayer.MAGHRIB => s.AdhanMaghrib,
                Prayer.ISHA => s.AdhanIsha,
                _ => false
            };
        }

        private bool IsEstablishedEnabled(Prayer p, AppSettings s)
        {
            return p switch
            {
                Prayer.FAJR => s.EstablishedFajr,
                Prayer.DHUHR => s.EstablishedDhuhr,
                Prayer.ASR => s.EstablishedAsr,
                Prayer.MAGHRIB => s.EstablishedMaghrib,
                Prayer.ISHA => s.EstablishedIsha,
                _ => false
            };
        }

        private static string FormatPrayerName(Prayer p)
        {
            if (p == Prayer.SUNRISE) return LocalizationManager.Instance.GetString("Prayer_Sunrise");
            if (p == Prayer.FAJR) return LocalizationManager.Instance.GetString("Prayer_Fajr");
            if (p == Prayer.DHUHR) return LocalizationManager.Instance.GetString("Prayer_Dhuhr");
            if (p == Prayer.ASR) return LocalizationManager.Instance.GetString("Prayer_Asr");
            if (p == Prayer.MAGHRIB) return LocalizationManager.Instance.GetString("Prayer_Maghrib");
            if (p == Prayer.ISHA) return LocalizationManager.Instance.GetString("Prayer_Isha");
            return p.ToString();
        }

        private Prayer GetPreviousPrayer(DateTime now)
        {
            if (_todayPrayerTimes == null) return Prayer.ISHA;
            
            if (now < _todayPrayerTimes.Fajr) return Prayer.ISHA; // Was Isha of yesterday
            if (now < _todayPrayerTimes.Sunrise) return Prayer.FAJR;
            if (now < _todayPrayerTimes.Dhuhr) return Prayer.SUNRISE;
            if (now < _todayPrayerTimes.Asr) return Prayer.DHUHR;
            if (now < _todayPrayerTimes.Maghrib) return Prayer.ASR;
            if (now < _todayPrayerTimes.Isha) return Prayer.MAGHRIB;
            
            return Prayer.ISHA;
        }

        private Prayer GetNextPrayerAfter(Prayer p)
        {
            return p switch
            {
                Prayer.FAJR => Prayer.SUNRISE,
                Prayer.SUNRISE => Prayer.DHUHR,
                Prayer.DHUHR => Prayer.ASR,
                Prayer.ASR => Prayer.MAGHRIB,
                Prayer.MAGHRIB => Prayer.ISHA,
                Prayer.ISHA => Prayer.FAJR,
                _ => Prayer.FAJR
            };
        }

        private void UpdatePrayerListHighlighting(Prayer curPrayer)
        {
            ResetHighlighting();
            var activeBg = ThemeBrush("ThemePrimaryTranslucentBrush", new SolidColorBrush(WColor.FromArgb(40, 255, 255, 255)));
            var activeNameBrush = ThemeBrush("ThemeAccentBrush", new SolidColorBrush(WColor.FromRgb(52, 211, 153)));
            var whiteBrush = ThemeBrush("ThemeTextBrush", new SolidColorBrush(Colors.White));

            switch (curPrayer)
            {
                case Prayer.FAJR: SetCardHighlight(FajrCard, FajrNameText, FajrTimeText, activeBg, activeNameBrush, whiteBrush); break;
                case Prayer.SUNRISE: SetCardHighlight(SunriseCard, SunriseNameText, SunriseTimeText, activeBg, activeNameBrush, whiteBrush); break;
                case Prayer.DHUHR: SetCardHighlight(DhuhrCard, DhuhrNameText, DhuhrTimeText, activeBg, activeNameBrush, whiteBrush); break;
                case Prayer.ASR: SetCardHighlight(AsrCard, AsrNameText, AsrTimeText, activeBg, activeNameBrush, whiteBrush); break;
                case Prayer.MAGHRIB: SetCardHighlight(MaghribCard, MaghribNameText, MaghribTimeText, activeBg, activeNameBrush, whiteBrush); break;
                case Prayer.ISHA: SetCardHighlight(IshaCard, IshaNameText, IshaTimeText, activeBg, activeNameBrush, whiteBrush); break;
            }
        }

        private void ResetHighlighting()
        {
            var transparentBg = ThemeBrush("ThemeCardBgBrush", new SolidColorBrush(WColor.FromArgb(26, 255, 255, 255)));
            var whiteBrush = ThemeBrush("ThemeTextBrush", new SolidColorBrush(Colors.White));
            var greenBrush = ThemeBrush("ThemeAccentBrush", new SolidColorBrush(WColor.FromRgb(52, 211, 153)));

            SetCardHighlight(FajrCard, FajrNameText, FajrTimeText, transparentBg, whiteBrush, greenBrush);
            SetCardHighlight(SunriseCard, SunriseNameText, SunriseTimeText, transparentBg, whiteBrush, greenBrush);
            SetCardHighlight(DhuhrCard, DhuhrNameText, DhuhrTimeText, transparentBg, whiteBrush, greenBrush);
            SetCardHighlight(AsrCard, AsrNameText, AsrTimeText, transparentBg, whiteBrush, greenBrush);
            SetCardHighlight(MaghribCard, MaghribNameText, MaghribTimeText, transparentBg, whiteBrush, greenBrush);
            SetCardHighlight(IshaCard, IshaNameText, IshaTimeText, transparentBg, whiteBrush, greenBrush);
        }

        private static void SetCardHighlight(System.Windows.Controls.Border card, System.Windows.Controls.TextBlock name, System.Windows.Controls.TextBlock time, Brush bg, Brush nameFg, Brush timeFg)
        {
            card.Background = bg;
            name.Foreground = nameFg;
            time.Foreground = timeFg;
        }
        private string GetRakatNote(Prayer p)
        {
            return p switch
            {
                Prayer.FAJR => LocalizationManager.Instance.GetString("Note_Fajr"),
                Prayer.DHUHR => LocalizationManager.Instance.GetString("Note_Dhuhr"),
                Prayer.ASR => LocalizationManager.Instance.GetString("Note_Asr"),
                Prayer.MAGHRIB => LocalizationManager.Instance.GetString("Note_Maghrib"),
                Prayer.ISHA => LocalizationManager.Instance.GetString("Note_Isha"),
                _ => ""
            };
        }

        // --- Localization Helpers ---

        private static string FormatCountdown(int hours, int minutes, int seconds)
        {
            var lm = LocalizationManager.Instance;
            return UiFormat.Countdown(hours, minutes, seconds);
        }

        private static string GetLocalizedDate(DateTime dt)
        {
            string month = LocalizationManager.Instance.GetString($"Month_Gregorian_{dt.Month}");
            return $"{dt.Day} {month} {dt.Year}";
        }

        private static string GetLocalizedDayName(DateTime dt)
        {
            return LocalizationManager.Instance.GetString($"Day_{(int)dt.DayOfWeek}");
        }

        // --- Tab Event Handlers ---

        private void TabHome_Checked(object? sender, RoutedEventArgs? e)
        {
            if (!IsInitialized || HeroBorder == null || TrackerViewControl == null) return;
            _isTrackerMode = false;
            TrackerViewControl.Visibility = Visibility.Collapsed;
            QiblaViewControl.Visibility = Visibility.Collapsed;
            TasbihViewControl.Visibility = Visibility.Collapsed;
            RamadanViewControl.Visibility = Visibility.Collapsed;
            CalendarViewControl.Visibility = Visibility.Collapsed;
            LibraryViewControl.Visibility = Visibility.Collapsed;
            
            MainContentStack.VerticalAlignment = _isZenMode ? VerticalAlignment.Center : VerticalAlignment.Top;
            HeroBorder.Visibility = Visibility.Visible;
            PrayerListScroll.Visibility = Visibility.Visible;
            
            HighlightsHeader.Visibility = Visibility.Visible;
            HighlightsGrid.Visibility = Visibility.Visible;
            UpdateFastingHighlights(); 
            ProhibitedHeader.Visibility = Visibility.Visible;
            ProhibitedGrid.Visibility = Visibility.Visible;

            FardHeader.Visibility = Visibility.Collapsed;
            FardCardsPanel.Visibility = Visibility.Collapsed;
            NafalHeader.Visibility = Visibility.Collapsed;
            NafalCardsPanel.Visibility = Visibility.Collapsed;

            // Zen Mode is only available on the Home tab — re-enable the button
            ZenModeBtn.IsEnabled = true;
            ZenModeBtn.Opacity = 1.0;
        }

        private void TabPrayers_Checked(object? sender, RoutedEventArgs? e)
        {
            if (!IsInitialized || HeroBorder == null || TrackerViewControl == null) return;
            _isTrackerMode = false;
            TrackerViewControl.Visibility = Visibility.Collapsed;
            QiblaViewControl.Visibility = Visibility.Collapsed;
            TasbihViewControl.Visibility = Visibility.Collapsed;
            RamadanViewControl.Visibility = Visibility.Collapsed;
            CalendarViewControl.Visibility = Visibility.Collapsed;
            LibraryViewControl.Visibility = Visibility.Collapsed;

            // Zen Mode is Home-tab only — exit it and disable the button
            ExitZenMode();
            ZenModeBtn.IsEnabled = false;
            ZenModeBtn.Opacity = 0.35;
            
            MainContentStack.VerticalAlignment = VerticalAlignment.Top;
            HeroBorder.Visibility = Visibility.Collapsed;
            PrayerListScroll.Visibility = Visibility.Visible;

            HighlightsHeader.Visibility = Visibility.Collapsed;
            HighlightsGrid.Visibility = Visibility.Collapsed;
            FastingNoteBorder.Visibility = Visibility.Collapsed;
            ProhibitedHeader.Visibility = Visibility.Collapsed;
            ProhibitedGrid.Visibility = Visibility.Collapsed;

            FardHeader.Visibility = Visibility.Visible;
            FardCardsPanel.Visibility = Visibility.Visible;
            NafalHeader.Visibility = Visibility.Visible;
            NafalCardsPanel.Visibility = Visibility.Visible;
        }

        private void TabTracker_Checked(object? sender, RoutedEventArgs? e)
        {
            if (!IsInitialized || HeroBorder == null || TrackerViewControl == null) return;
            _isTrackerMode = true;
            TrackerViewControl.Visibility = Visibility.Visible;
            QiblaViewControl.Visibility = Visibility.Collapsed;
            TasbihViewControl.Visibility = Visibility.Collapsed;
            RamadanViewControl.Visibility = Visibility.Collapsed;
            CalendarViewControl.Visibility = Visibility.Collapsed;
            LibraryViewControl.Visibility = Visibility.Collapsed;
            HeroBorder.Visibility = Visibility.Collapsed;
            PrayerListScroll.Visibility = Visibility.Collapsed;
            UpdateBanner.Visibility = Visibility.Collapsed;

            // Zen Mode is Home-tab only — exit it and disable the button
            ExitZenMode();
            ZenModeBtn.IsEnabled = false;
            ZenModeBtn.Opacity = 0.35;

            var enabledPrayers = GetEnabledTrackerPrayers();
            TrackerViewControl.LoadData(enabledPrayers);
        }

        private void TabQibla_Checked(object? sender, RoutedEventArgs? e)
        {
            if (!IsInitialized || QiblaViewControl == null) return;
            _isTrackerMode = false;
            TrackerViewControl.Visibility = Visibility.Collapsed;
            TasbihViewControl.Visibility = Visibility.Collapsed;
            RamadanViewControl.Visibility = Visibility.Collapsed;
            CalendarViewControl.Visibility = Visibility.Collapsed;
            LibraryViewControl.Visibility = Visibility.Collapsed;
            PrayerListScroll.Visibility = Visibility.Collapsed;
            QiblaViewControl.Visibility = Visibility.Visible;
            ExitZenMode();
            ZenModeBtn.IsEnabled = false;
            ZenModeBtn.Opacity = 0.35;
            QiblaViewControl.UpdateDirection();
        }

        private void TabTasbih_Checked(object? sender, RoutedEventArgs? e)
        {
            if (!IsInitialized || TasbihViewControl == null) return;
            _isTrackerMode = false;
            TrackerViewControl.Visibility = Visibility.Collapsed;
            QiblaViewControl.Visibility = Visibility.Collapsed;
            RamadanViewControl.Visibility = Visibility.Collapsed;
            CalendarViewControl.Visibility = Visibility.Collapsed;
            LibraryViewControl.Visibility = Visibility.Collapsed;
            PrayerListScroll.Visibility = Visibility.Collapsed;
            TasbihViewControl.Visibility = Visibility.Visible;
            ExitZenMode();
            ZenModeBtn.IsEnabled = false;
            ZenModeBtn.Opacity = 0.35;
            TasbihViewControl.LoadData();
        }

        private void TabRamadan_Checked(object? sender, RoutedEventArgs? e)
        {
            if (!IsInitialized || RamadanViewControl == null) return;
            _isTrackerMode = false;
            TrackerViewControl.Visibility = Visibility.Collapsed;
            QiblaViewControl.Visibility = Visibility.Collapsed;
            TasbihViewControl.Visibility = Visibility.Collapsed;
            PrayerListScroll.Visibility = Visibility.Collapsed;
            CalendarViewControl.Visibility = Visibility.Collapsed;
            LibraryViewControl.Visibility = Visibility.Collapsed;
            RamadanViewControl.Visibility = Visibility.Visible;
            ExitZenMode();
            ZenModeBtn.IsEnabled = false;
            ZenModeBtn.Opacity = 0.35;
            RamadanViewControl.LoadData();
        }

        private void TabCalendar_Checked(object? sender, RoutedEventArgs? e)
        {
            if (!IsInitialized || CalendarViewControl == null) return;
            _isTrackerMode = false;
            TrackerViewControl.Visibility = Visibility.Collapsed;
            QiblaViewControl.Visibility = Visibility.Collapsed;
            TasbihViewControl.Visibility = Visibility.Collapsed;
            RamadanViewControl.Visibility = Visibility.Collapsed;
            PrayerListScroll.Visibility = Visibility.Collapsed;
            LibraryViewControl.Visibility = Visibility.Collapsed;
            CalendarViewControl.Visibility = Visibility.Visible;
            ExitZenMode();
            ZenModeBtn.IsEnabled = false;
            ZenModeBtn.Opacity = 0.35;
            CalendarViewControl.LoadData();
        }

        private void TabLibrary_Checked(object? sender, RoutedEventArgs? e)
        {
            if (!IsInitialized || LibraryViewControl == null) return;
            _isTrackerMode = false;
            TrackerViewControl.Visibility = Visibility.Collapsed;
            QiblaViewControl.Visibility = Visibility.Collapsed;
            TasbihViewControl.Visibility = Visibility.Collapsed;
            RamadanViewControl.Visibility = Visibility.Collapsed;
            CalendarViewControl.Visibility = Visibility.Collapsed;
            PrayerListScroll.Visibility = Visibility.Collapsed;
            LibraryViewControl.Visibility = Visibility.Visible;
            ExitZenMode();
            ZenModeBtn.IsEnabled = false;
            ZenModeBtn.Opacity = 0.35;
            LibraryViewControl.LoadData();
        }

        public CombinedPrayerTimes? GetTodayPrayerTimes() => _todayPrayerTimes;

        private void SyncToolbarIcons()
        {
            var activeBg = ThemeBrush("ThemePrimaryTranslucentBrush", System.Windows.Media.Brushes.Transparent);
            var activeFg = ThemeBrush("ThemeAccentBrush", System.Windows.Media.Brushes.White);
            var idleFg = ThemeBrush("ThemeTextBrush", System.Windows.Media.Brushes.White);

            RamadanBtn.Background = _isRamadanMode ? activeBg : System.Windows.Media.Brushes.Transparent;
            RamadanBtn.Foreground = _isRamadanMode ? activeFg : idleFg;

            ZenModeBtn.Background = _isZenMode ? activeBg : System.Windows.Media.Brushes.Transparent;
            ZenModeBtn.Foreground = _isZenMode ? activeFg : idleFg;

            SettingsBtn.Foreground = idleFg;
        }

        /// <summary>Reads a theme brush so code-built visuals follow light and dark themes.</summary>
        private Brush ThemeBrush(string key, Brush fallback)
            => (TryFindResource(key) as Brush) ?? fallback;

        public HashSet<string> GetEnabledTrackerPrayers()
        {
            var enabled = new HashSet<string>();
            if (_todayPrayerTimes == null) return enabled;

            DateTime now = DateTime.Now;

            // Fajr & Adhkar
            if (now >= _todayPrayerTimes.Fajr) 
            {
                enabled.Add("Fajr");
                enabled.Add("Adhkar"); // Card + Morning Adhkar
            }
            
            // Duha / Ishraq
            if (now >= _todayPrayerTimes.Sunrise.AddMinutes(15))
            {
                enabled.Add("Ishraq");
                enabled.Add("Duha");
            }

            // On Fridays, enable "Jumuah" instead of "Dhuhr" — TrackerView shows the Jumuah section on Fridays
            if (now >= _todayPrayerTimes.Dhuhr)
            {
                if (now.DayOfWeek == DayOfWeek.Friday)
                    enabled.Add("Jumuah");
                else
                    enabled.Add("Dhuhr");
            }
            
            // Asr & Evening Adhkar
            if (now >= _todayPrayerTimes.Asr) 
            {
                enabled.Add("Asr");
                enabled.Add("Adhkar_Evening");
            }
            
            // Maghrib & Awwabin
            if (now >= _todayPrayerTimes.Maghrib) 
            {
                enabled.Add("Maghrib");
                enabled.Add("Awwabin");
            }
            
            // Isha & Tahajjud
            if (now >= _todayPrayerTimes.Isha) 
            {
                enabled.Add("Isha");
                enabled.Add("Tahajjud");
            }

            return enabled;
        }

        private void RakatCheck_Changed(object sender, RoutedEventArgs e)
        {
            if (HeroRakatList.ItemsSource is List<DeedEntry>)
            {
                TrackerService.Instance.SaveDay(_currentDeeds);
                UpdateOverallTrackerProgress();
                
                if (TrackerViewControl != null)
                {
                    TrackerViewControl.ReloadCurrentDate();
                }
            }
        }

        public void ReloadHeroTrackerFromDisk()
        {
            if (_currentDeeds == null || HeroTrackerTitle == null || string.IsNullOrEmpty(HeroTrackerTitle.Text)) return;
            
            _currentDeeds = TrackerService.Instance.LoadDay(DateTime.Today);
            string title = HeroTrackerTitle.Text; 
            string pKey = title.Replace(" TRACKER", ""); 
            
            pKey = pKey.ToLower();
            if (pKey == "fajr") pKey = "Fajr";
            else if (pKey == "dhuhr") pKey = "Dhuhr";
            else if (pKey == "jumu'ah" || pKey == "jumuah") pKey = "Jumuah";
            else if (pKey == "asr") pKey = "Asr";
            else if (pKey == "maghrib") pKey = "Maghrib";
            else if (pKey == "isha") pKey = "Isha";

            if (_currentDeeds.Prayers.TryGetValue(pKey, out var deeds))
            {
                HeroRakatList.ItemsSource = null;
                HeroRakatList.ItemsSource = deeds;
                UpdateOverallTrackerProgress();
            }
        }

        private void SawmTrack_Changed(object sender, RoutedEventArgs e)
        {
            if (_currentDeeds == null) return;
            bool isChecked = (sender as System.Windows.Controls.CheckBox)?.IsChecked ?? false;
            
            if (_currentDeeds.Sawm != isChecked)
            {
                _currentDeeds.Sawm = isChecked;
                TrackerService.Instance.SaveDay(_currentDeeds);
                
                // Sync UI
                if (HighlightsSawmTrack != null && HighlightsSawmTrack.IsChecked != isChecked) HighlightsSawmTrack.IsChecked = isChecked;
                
                if (TrackerViewControl != null)
                {
                    TrackerViewControl.SyncSawmRemote(isChecked);
                }
            }
        }

        public void SyncSawmRemote(bool isChecked)
        {
            if (_currentDeeds != null) _currentDeeds.Sawm = isChecked;
            if (HighlightsSawmTrack != null)
            {
                HighlightsSawmTrack.IsChecked = isChecked;
            }
        }

        private string ToPrayerKey(Prayer prayer)
        {
            return prayer switch
            {
                Prayer.FAJR    => "Fajr",
                Prayer.DHUHR   => "Dhuhr",
                Prayer.ASR     => "Asr",
                Prayer.MAGHRIB => "Maghrib",
                Prayer.ISHA    => "Isha",
                _              => "Fajr"
            };
        }

        private void SyncTrackerWithHero(Prayer currentPrayer)
        {
            if (_currentDeeds == null) return;

            // Map Prayer enum to title-case string keys used in the Deeds dictionary
            string pKey = ToPrayerKey(currentPrayer == Prayer.NONE ? Prayer.FAJR : currentPrayer);
            if (currentPrayer == Prayer.DHUHR && DateTime.Now.DayOfWeek == DayOfWeek.Friday) pKey = "Jumuah";

            if (_isZenMode)
            {
                HeroTrackerBox.Visibility = Visibility.Collapsed;
            }
            else if (_currentDeeds.Prayers.TryGetValue(pKey, out var deeds) && SettingsManager.Current.TrackerEnabled)
            {
                HeroTrackerBox.Visibility = Visibility.Visible;
                string pName = LocalizationManager.Instance.GetString("Prayer_" + pKey);
                if (pName.StartsWith("Prayer_")) pName = pKey;
                HeroTrackerTitle.Text = string.Format(LocalizationManager.Instance.GetString("Trk_HeroTitleFmt"), pName);
                HeroRakatList.ItemsSource = deeds;
                UpdateOverallTrackerProgress();
            }
            else
            {
                HeroTrackerBox.Visibility = Visibility.Collapsed;
            }

            // Fasting / Highlights Section Logic
            bool isSawmDay = TrackerService.Instance.IsSunnahSawmDay(DateTime.Today);
            // In normal mode, we always show the tracker if enabled. 
            // In Ramadan mode, we always show the tracker if enabled.
            bool showHighlightsSawm = SettingsManager.Current.TrackerEnabled;
            
            if (HighlightsSawmTrack != null)
            {
                HighlightsSawmTrack.Visibility = showHighlightsSawm ? Visibility.Visible : Visibility.Collapsed;
                HighlightsSawmTrack.IsChecked = _currentDeeds.Sawm;
            }

            if (HighlightsGrid != null)
            {
                if (_isRamadanMode) 
                {
                    // In Ramadan mode, Hero section already shows Suhur/Iftar
                    // So we only show the Fasting Tracker card here
                    if (SuhurCard != null) SuhurCard.Visibility = Visibility.Collapsed;
                    if (IftarCard != null) IftarCard.Visibility = Visibility.Collapsed;
                    HighlightsGrid.Columns = 1;
                }
                else 
                {
                    // In Normal mode, show all 3 cards
                    if (SuhurCard != null) SuhurCard.Visibility = Visibility.Visible;
                    if (IftarCard != null) IftarCard.Visibility = Visibility.Visible;
                    HighlightsGrid.Columns = showHighlightsSawm ? 3 : 2;
                }
            }
        }

        private void UpdateOverallTrackerProgress()
        {
            if (HeroRakatList.ItemsSource is List<DeedEntry> deeds && deeds.Count > 0)
            {
                int done = deeds.Count(d => d.IsChecked);
                HeroTrackerProgress.Text = string.Format(LocalizationManager.Instance.GetString("Trk_CompletedFmt"), done, deeds.Count);
            }
        }

        private void CheckDhikrAndDuroodReminders(DateTime now)
        {
            var s = SettingsManager.Current;
            bool dhikrIsTriggering = false;

            // 1. Dhikr Reminder Check
            if (s.DhikrReminderEnabled)
            {
                if (_lastDhikrTime == DateTime.MinValue)
                {
                    _lastDhikrTime = now;
                }
                else
                {
                    TimeSpan elapsed = now - _lastDhikrTime;
                    if (elapsed.TotalMinutes >= s.DhikrIntervalMinutes)
                    {
                        // Check if Durood was played very recently (within 1 minute)
                        if (s.DuroodReminderEnabled && _lastDuroodTime != DateTime.MinValue && (now - _lastDuroodTime).TotalMinutes < 1)
                        {
                            // Delay Dhikr by 1 minute
                            _lastDhikrTime = now - TimeSpan.FromMinutes(s.DhikrIntervalMinutes) + TimeSpan.FromMinutes(1);
                        }
                        else
                        {
                            _lastDhikrTime = now;
                            TriggerDhikrReminder();
                            dhikrIsTriggering = true;
                        }
                    }
                }
            }

            // 2. Durood Reminder Check
            if (s.DuroodReminderEnabled)
            {
                if (_lastDuroodTime == DateTime.MinValue)
                {
                    _lastDuroodTime = now;
                }
                else
                {
                    TimeSpan elapsed = now - _lastDuroodTime;
                    if (elapsed.TotalMinutes >= s.DuroodIntervalMinutes)
                    {
                        // Check if Dhikr is triggering now OR was played very recently (within 1 minute)
                        bool dhikrPlayedRecently = _lastDhikrTime != DateTime.MinValue && (now - _lastDhikrTime).TotalMinutes < 1;

                        if (dhikrIsTriggering || dhikrPlayedRecently)
                        {
                            // Delay Durood by 1 minute so they don't play simultaneously
                            _lastDuroodTime = now - TimeSpan.FromMinutes(s.DuroodIntervalMinutes) + TimeSpan.FromMinutes(1);
                        }
                        else
                        {
                            _lastDuroodTime = now;
                            TriggerDuroodReminder();
                        }
                    }
                }
            }
        }

        private void TriggerDhikrReminder()
        {
            var s = SettingsManager.Current;
            if (s.DndModeEnabled) return;

            string dhikrDir = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Assets", "Dhikr");
            if (!Directory.Exists(dhikrDir)) return;

            var allFiles = Directory.GetFiles(dhikrDir, "*.mp3")
                .Concat(Directory.GetFiles(dhikrDir, "*.wav"))
                .ToList();
            if (allFiles.Count == 0) return;

            var selectedSet = new HashSet<string>(
                (s.DhikrSelectedFiles ?? "").Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries),
                StringComparer.OrdinalIgnoreCase
            );

            List<string> candidateFiles;
            if (selectedSet.Count == 0)
            {
                candidateFiles = allFiles;
            }
            else
            {
                candidateFiles = allFiles
                    .Where(f => selectedSet.Contains(Path.GetFileName(f)))
                    .ToList();

                if (candidateFiles.Count == 0)
                {
                    candidateFiles = allFiles;
                }
            }

            var rand = new Random();
            string selectedFile = candidateFiles[rand.Next(candidateFiles.Count)];
            string fileName = Path.GetFileNameWithoutExtension(selectedFile).ToLower();

            string phraseTitle = LocalizationManager.Instance.GetString("Dhikr_Notification_Title");
            string phraseArabic = "";
            string phraseText = "";

            if (fileName.Contains("subhan_allah") && !fileName.Contains("alazeem") && !fileName.Contains("behamdih"))
            {
                phraseArabic = "سُبْحَانَ اللَّهِ";
                phraseText = LocalizationManager.Instance.GetString("Dhikr_SubhanAllah");
            }
            else if (fileName.Contains("subhanallah"))
            {
                phraseArabic = "سُبْحَانَ اللَّهِ";
                phraseText = LocalizationManager.Instance.GetString("Dhikr_SubhanAllah");
            }
            else if (fileName.Contains("alhamdulilah") || fileName.Contains("alhamdulillah"))
            {
                phraseArabic = "الْحَمْدُ لِلَّهِ";
                phraseText = LocalizationManager.Instance.GetString("Dhikr_Alhamdulillah");
            }
            else if (fileName.Contains("allah_akbar") || fileName.Contains("allahuakbar"))
            {
                phraseArabic = "اللَّهُ أَكْبَرُ";
                phraseText = LocalizationManager.Instance.GetString("Dhikr_AllahuAkbar");
            }
            else if (fileName.Contains("astafer_allah"))
            {
                phraseArabic = "أَسْتَغْفِرُ اللَّهَ";
                phraseText = LocalizationManager.Instance.GetString("Dhikr_Astaghfirullah");
            }
            else if (fileName.Contains("la_illah_ila_allahu") || fileName.Contains("la_illah_ila_allah"))
            {
                phraseArabic = "لَا إِلَٰهَ إِلَّا اللَّهُ";
                phraseText = LocalizationManager.Instance.GetString("Dhikr_LaIlahaIllaAllah");
            }
            else if (fileName.Contains("subhan_allah_wa_behamdih"))
            {
                phraseArabic = "سُبْحَانَ اللَّهِ وَبِحَمْدِهِ";
                phraseText = LocalizationManager.Instance.GetString("Dhikr_SubhanAllahiWaBihamdih");
            }
            else if (fileName.Contains("subhan_allah_alazeem"))
            {
                phraseArabic = "سُبْحَانَ اللَّهِ الْعَظِيمِ";
                phraseText = LocalizationManager.Instance.GetString("Dhikr_SubhanAllahAlAzeem");
            }
            else
            {
                phraseText = Path.GetFileNameWithoutExtension(selectedFile).Replace('_', ' ');
            }

            string displayMessage = !string.IsNullOrEmpty(phraseArabic) ? $"{phraseArabic} ({phraseText})" : phraseText;

            ShowNotification(phraseTitle, displayMessage, false);
            PlayDhikrOrDuroodSound(selectedFile);
        }

        private void TriggerDuroodReminder()
        {
            var s = SettingsManager.Current;
            if (s.DndModeEnabled) return;

            string path = s.DuroodSoundPath;
            if (string.IsNullOrEmpty(path))
            {
                path = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Assets", "Durood", "durood_default.mp3");
            }

            if (!File.Exists(path)) return;

            string phraseTitle = LocalizationManager.Instance.GetString("Durood_Notification_Title");
            string phraseArabic = "اللَّهُمَّ صَلِّ وَسَلِّمْ عَلَى نَبِيِّنَا مُحَمَّدٍ";
            string phraseText = LocalizationManager.Instance.GetString("Durood_Text");
            string displayMessage = $"{phraseArabic}\n({phraseText})";

            ShowNotification(phraseTitle, displayMessage, false);
            PlayDhikrOrDuroodSound(path);
        }

        private void PlayDhikrOrDuroodSound(string path)
        {
            if (string.IsNullOrEmpty(path) || !File.Exists(path)) return;
            try
            {
                Dispatcher.Invoke(() =>
                {
                    _dhikrPlayer.Open(new Uri(path));
                    _dhikrPlayer.Volume = SettingsManager.Current.AdhanVolume / 100.0;
                    _dhikrPlayer.Play();
                });
            }
            catch (Exception ex)
            {
                AppLogger.Log($"PlayDhikrOrDuroodSound error: {ex.Message}");
            }
        }

        private async Task DownloadDefaultDhikrAndDuroodAssets()
        {
            string baseDir = AppDomain.CurrentDomain.BaseDirectory;
            string dhikrDir = Path.Combine(baseDir, "Assets", "Dhikr");
            string duroodDir = Path.Combine(baseDir, "Assets", "Durood");

            if (!Directory.Exists(dhikrDir)) Directory.CreateDirectory(dhikrDir);
            if (!Directory.Exists(duroodDir)) Directory.CreateDirectory(duroodDir);

            var filesToDownload = new Dictionary<string, string>
            {
                { Path.Combine(dhikrDir, "SUBHAN_ALLAH.mp3"), "https://translate.google.com/translate_tts?ie=UTF-8&q=%D8%B3%D9%8F%D8%A8%D9%8F%D8%AD%D9%8E%D8%A7%D9%86%D9%8E%20%D8%A7%D9%84%D9%84%D9%91%D9%8E%D9%87%D9%90&tl=ar&client=tw-ob" },
                { Path.Combine(dhikrDir, "ALHAMDULILAH.mp3"), "https://translate.google.com/translate_tts?ie=UTF-8&q=%D8%A7%D9%84%D9%92%D8%AD%D9%8E%D9%85%D9%92%D8%AF%D9%8F%20%D9%84%D9%8B%D9%84%D9%91%D9%8E%D9%87%D9%90&tl=ar&client=tw-ob" },
                { Path.Combine(dhikrDir, "ALLAH_AKBAR.mp3"), "https://translate.google.com/translate_tts?ie=UTF-8&q=%D8%A7%D9%84%D9%84%D9%91%D9%8E%D9%87%D9%90%20%D8%A3%D9%8E%D9%83%D9%92%D8%A8%D9%8E%D8%B1%D9%8F&tl=ar&client=tw-ob" },
                { Path.Combine(duroodDir, "durood_default.mp3"), "https://translate.google.com/translate_tts?ie=UTF-8&q=%D8%A7%D9%84%D9%84%D9%91%D9%8E%D9%87%D9%90%D9%85%D9%91%D9%8E%20%D8%B5%D9%8E%D9%84%D9%91%D9%90%20%D9%88%D9%8E%D8%B3%D9%8E%D9%84%D9%91%D9%90%D9%85%D9%92%20%D8%B9%D9%8E%D9%84%D9%8E%D9%8A%D9%92%D9%85%D9%90%20%D9%86%D9%8E%D8%A8%D9%90%D9%8A%D9%91%D9%90%D9%86%D9%8E%D8%A7%20%D9%85%D9%8F%D8%AD%D9%8E%D9%85%D9%91%D9%8E%D8%AF%D9%90&tl=ar&client=tw-ob" }
            };

            using var client = new HttpClient();
            client.DefaultRequestHeaders.Add("User-Agent", "Mozilla/5.0 (Windows NT 10.0; Win64; x64)");

            foreach (var kvp in filesToDownload)
            {
                if (File.Exists(kvp.Key)) continue;

                try
                {
                    var data = await client.GetByteArrayAsync(kvp.Value);
                    await File.WriteAllBytesAsync(kvp.Key, data);
                    Debug.WriteLine($"Downloaded: {kvp.Key}");
                }
                catch (Exception ex)
                {
                    Debug.WriteLine($"Failed to download {kvp.Key}: {ex.Message}");
                }
            }
        }
    }
}
