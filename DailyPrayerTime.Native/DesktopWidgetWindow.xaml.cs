using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using Batoulapps.Adhan;

namespace DailyPrayerTime.Native
{
    /// <summary>
    /// Desktop widget: a small card that sits below other windows and shows the
    /// next prayer, a countdown, the Hijri date and today's times.
    /// </summary>
    public partial class DesktopWidgetWindow : Window
    {
        public sealed class TimeRow
        {
            public string Name { get; init; } = "";
            public string Time { get; init; } = "";
            public bool IsCurrent { get; init; }
            public bool IsNext { get; init; }
            public bool IsPassive { get; init; }
        }

        /// <summary>Raised when the user picks "Open app" from the widget's menu.</summary>
        public event EventHandler? OpenAppRequested;

        private string _rowsKey = "";

        public DesktopWidgetWindow()
        {
            InitializeComponent();
            SourceInitialized += (_, _) =>
            {
                var hwnd = new WindowInteropHelper(this).Handle;
                int ex = GetWindowLong(hwnd, GWL_EXSTYLE);
                SetWindowLong(hwnd, GWL_EXSTYLE, ex | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE); // no Alt+Tab, no focus steal
                SendToBottom();
            };
            Loaded += (_, _) => PlaceWindow();
            Activated += (_, _) => SendToBottom();
        }

        public void Update(CombinedPrayerTimes today, Prayer current, Prayer next,
            string status, string countdown, string hijri, string timeFormat)
        {
            HijriText.Text = hijri;
            StatusText.Text = status;
            CountdownText.Text = countdown;

            string key = $"{today.Fajr:yyyyMMddHHmm}|{current}|{next}|{timeFormat}|{LocalizationManager.Instance.CurrentLanguage}";
            if (key == _rowsKey) return;
            _rowsKey = key;

            var lm = LocalizationManager.Instance;
            bool friday = today.Dhuhr.DayOfWeek == DayOfWeek.Friday;
            TimeRow Row(Prayer p, string nameKey, DateTime t, bool passive = false) => new()
            {
                Name = lm.GetString(nameKey),
                Time = t.ToUiTime(timeFormat),
                IsCurrent = p == current && !passive,
                IsNext = p == next,
                IsPassive = passive,
            };
            TimesList.ItemsSource = new List<TimeRow>
            {
                Row(Prayer.FAJR, "Prayer_Fajr", today.Fajr),
                Row(Prayer.SUNRISE, "Prayer_Sunrise", today.Sunrise, passive: true),
                Row(Prayer.DHUHR, friday ? "Prayer_Jumuah" : "Prayer_Dhuhr", today.Dhuhr),
                Row(Prayer.ASR, "Prayer_Asr", today.Asr),
                Row(Prayer.MAGHRIB, "Prayer_Maghrib", today.Maghrib),
                Row(Prayer.ISHA, "Prayer_Isha", today.Isha),
            };
        }

        private void PlaceWindow()
        {
            var s = SettingsManager.Current;
            var work = SystemParameters.WorkArea;
            double left = s.WidgetX, top = s.WidgetY;

            bool onScreen = left >= SystemParameters.VirtualScreenLeft &&
                            top >= SystemParameters.VirtualScreenTop &&
                            left + 40 <= SystemParameters.VirtualScreenLeft + SystemParameters.VirtualScreenWidth &&
                            top + 40 <= SystemParameters.VirtualScreenTop + SystemParameters.VirtualScreenHeight;
            if (s.WidgetX < 0 || s.WidgetY < 0 || !onScreen)
            {
                left = work.Right - ActualWidth - 16;
                top = work.Top + 16;
            }
            Left = left;
            Top = top;
        }

        private void Card_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            if (e.ButtonState != MouseButtonState.Pressed) return;
            try { DragMove(); } catch (InvalidOperationException) { return; }
            SettingsManager.Current.WidgetX = Math.Round(Left);
            SettingsManager.Current.WidgetY = Math.Round(Top);
            SettingsManager.Save();
            SendToBottom();
        }

        private void OpenApp_Click(object sender, RoutedEventArgs e) => OpenAppRequested?.Invoke(this, EventArgs.Empty);

        private void Hide_Click(object sender, RoutedEventArgs e)
        {
            SettingsManager.Current.ShowDesktopWidget = false;
            SettingsManager.Save();
            Close();
        }

        private void SendToBottom()
        {
            var hwnd = new WindowInteropHelper(this).Handle;
            if (hwnd != IntPtr.Zero)
                SetWindowPos(hwnd, HWND_BOTTOM, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE);
        }

        private const int GWL_EXSTYLE = -20;
        private const int WS_EX_TOOLWINDOW = 0x00000080;
        private const int WS_EX_NOACTIVATE = 0x08000000;
        private static readonly IntPtr HWND_BOTTOM = new(1);
        private const uint SWP_NOSIZE = 0x0001, SWP_NOMOVE = 0x0002, SWP_NOACTIVATE = 0x0010;

        [DllImport("user32.dll")] private static extern int GetWindowLong(IntPtr hWnd, int nIndex);
        [DllImport("user32.dll")] private static extern int SetWindowLong(IntPtr hWnd, int nIndex, int dwNewLong);
        [DllImport("user32.dll")]
        private static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int x, int y, int cx, int cy, uint uFlags);
    }
}
