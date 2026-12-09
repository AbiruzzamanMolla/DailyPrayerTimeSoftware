using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media.Animation;
using System.Runtime.InteropServices;

namespace DailyPrayerTime.Native
{
    public partial class OverlayWindow : Window
    {
        private const int GWL_EXSTYLE = -20;
        private const int WS_EX_NOACTIVATE = 0x08000000;
        private const int WS_EX_TOOLWINDOW = 0x00000080;
        private const int WS_EX_TRANSPARENT = 0x00000020;

        private bool _isClickThrough;

        [DllImport("user32.dll")]
        private static extern int GetWindowLong(IntPtr hwnd, int index);
        [DllImport("user32.dll")]
        private static extern int SetWindowLong(IntPtr hwnd, int index, int newStyle);
        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int X, int Y, int cx, int cy, uint uFlags);

        private static readonly IntPtr HWND_TOPMOST = new IntPtr(-1);
        private const uint SWP_NOSIZE = 0x0001;
        private const uint SWP_NOMOVE = 0x0002;
        private const uint SWP_NOACTIVATE = 0x0010;

        public OverlayWindow()
        {
            InitializeComponent();
            FontSizeHelper.AutoScaleOnLoaded(this);
            this.Loaded += (s, e) => { LoadPosition(); EnsureVisible(); };
            // Width follows the text (Bangla/Tamil countdowns are wider). Never shrink by a few pixels,
            // otherwise proportional digits make the window jitter every second.
            this.SizeChanged += (s, e) =>
            {
                if (e.WidthChanged && ActualWidth > MinWidth) MinWidth = ActualWidth;
                if (e.WidthChanged) EnsureVisible();
            };
            // Watch for taskbar changes to ensure it's still visible
            SystemParameters.StaticPropertyChanged += OnSystemParametersChanged;
            this.Closed += (s, e) => SystemParameters.StaticPropertyChanged -= OnSystemParametersChanged;
        }

        private void OnSystemParametersChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
        {
            if (e.PropertyName == "WorkArea") EnsureVisible();
        }

        protected override void OnSourceInitialized(EventArgs e)
        {
            base.OnSourceInitialized(e);
            var hwnd = new WindowInteropHelper(this).Handle;
            int exStyle = GetWindowLong(hwnd, GWL_EXSTYLE);
            SetWindowLong(hwnd, GWL_EXSTYLE, exStyle | WS_EX_NOACTIVATE | WS_EX_TOOLWINDOW);

            if (SettingsManager.Current.OverlayClickThrough)
            {
                SetClickThrough(true);
            }
        }

        public void SetClickThrough(bool enabled)
        {
            _isClickThrough = enabled;
            var hwnd = new WindowInteropHelper(this).Handle;
            int exStyle = GetWindowLong(hwnd, GWL_EXSTYLE);

            if (enabled)
            {
                SetWindowLong(hwnd, GWL_EXSTYLE, exStyle | WS_EX_TRANSPARENT);
                this.Opacity = SettingsManager.Current.OverlayClickThroughOpacity / 100.0;
            }
            else
            {
                SetWindowLong(hwnd, GWL_EXSTYLE, exStyle & ~WS_EX_TRANSPARENT);
                this.Opacity = 1.0;
            }
        }

        public void ForceTopmost()
        {
            var hwnd = new WindowInteropHelper(this).Handle;
            SetWindowPos(hwnd, HWND_TOPMOST, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE);
        }

        private void LoadPosition()
        {
            var s = SettingsManager.Current;
            // Force reset on first launch after update to fix the Top docking issue
            // Using range-based checks for floating-point values
            if (s.OverlayX < 0 || s.OverlayY < 0 || s.OverlayY > SystemParameters.WorkArea.Bottom - 90)
            {
                RepositionDefault();
            }
            else
            {
                this.Left = s.OverlayX;
                this.Top = s.OverlayY;
            }
        }

        private void RepositionDefault()
        {
            var workArea = SystemParameters.WorkArea;
            this.Left = workArea.Right - (ActualWidth > 0 ? ActualWidth : MinWidth) - 10; 
            this.Top = workArea.Bottom - this.Height; // Use full height (90) to stay docked at bottom
            SavePosition();
        }

        private void EnsureVisible()
        {
            // Saved position may be on a monitor that is no longer attached.
            double vl = SystemParameters.VirtualScreenLeft, vt = SystemParameters.VirtualScreenTop;
            double vr = vl + SystemParameters.VirtualScreenWidth, vb = vt + SystemParameters.VirtualScreenHeight;
            double w = ActualWidth > 0 ? ActualWidth : MinWidth;
            if (Left < vl || Top < vt || Left > vr - 40 || Top > vb - 20) { RepositionDefault(); return; }
            var workArea = SystemParameters.WorkArea;
            if (Left >= workArea.Left && Left < workArea.Right && Left + w > workArea.Right) Left = workArea.Right - w - 10;
            if (Top >= workArea.Top && Top < workArea.Bottom && Top + Height > workArea.Bottom) Top = workArea.Bottom - Height;
        }

        private void SavePosition()
        {
            SettingsManager.Current.OverlayX = this.Left;
            SettingsManager.Current.OverlayY = this.Top;
            SettingsManager.Save();
        }

        private void Border_MouseEnter(object sender, System.Windows.Input.MouseEventArgs e)
        {
            if (_isClickThrough) return;
            var sb = (Storyboard)this.Resources["ExpandAnim"];
            sb.Begin();
        }

        private void Border_MouseLeave(object sender, System.Windows.Input.MouseEventArgs e)
        {
            if (_isClickThrough) return;
            var sb = (Storyboard)this.Resources["CollapseAnim"];
            sb.Begin();
        }

        private void Border_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            if (_isClickThrough) return;
            if (e.ChangedButton == MouseButton.Left)
            {
                this.DragMove();
                SavePosition();
            }
        }
    }
}
