using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using DailyPrayerTime.Native.Services;

namespace DailyPrayerTime.Native.Views
{
    /// <summary>
    /// Month calendar showing Gregorian, Hijri and (optionally) Bangla dates with Islamic events.
    /// </summary>
    public partial class CalendarView : System.Windows.Controls.UserControl
    {
        private DateTime _month = new(DateTime.Today.Year, DateTime.Today.Month, 1);
        private bool _loading;

        private static readonly string[] BanglaMonthsEnglish =
        {
            "Boishakh", "Jyoishtho", "Asharh", "Shrabon", "Bhadro", "Ashwin",
            "Kartik", "Ogrohayon", "Poush", "Magh", "Falgun", "Choitro"
        };

        public CalendarView()
        {
            InitializeComponent();
        }

        public void LoadData()
        {
            _loading = true;
            ShowBanglaInput.IsChecked = SettingsManager.Current.CalendarShowBangla;
            _loading = false;
            Render();
        }

        private void PrevMonth_Click(object sender, RoutedEventArgs e) { _month = _month.AddMonths(-1); Render(); }
        private void NextMonth_Click(object sender, RoutedEventArgs e) { _month = _month.AddMonths(1); Render(); }

        private void Today_Click(object sender, System.Windows.Input.MouseButtonEventArgs e)
        {
            _month = new DateTime(DateTime.Today.Year, DateTime.Today.Month, 1);
            Render();
        }

        private void ShowBangla_Changed(object sender, RoutedEventArgs e)
        {
            if (_loading) return;
            SettingsManager.Current.CalendarShowBangla = ShowBanglaInput.IsChecked ?? true;
            SettingsManager.Save();
            Render();
        }

        // ---------- Rendering ----------

        private void Render()
        {
            int adj = SettingsManager.Current.HijriAdjustment;
            bool showBangla = SettingsManager.Current.CalendarShowBangla;
            var monthEnd = _month.AddMonths(1).AddDays(-1);

            if (!IslamicCalendarService.IsSupported(_month.AddDays(adj)) || !IslamicCalendarService.IsSupported(monthEnd.AddDays(adj)))
            {
                // Outside the Umm al-Qura range (1900–2077): go back to the current month.
                _month = new DateTime(DateTime.Today.Year, DateTime.Today.Month, 1);
                monthEnd = _month.AddMonths(1).AddDays(-1);
            }

            MonthTitleText.Text = $"{L($"Month_Gregorian_{_month.Month}", _month.ToString("MMMM"))} {Num(_month.Year)}";
            HijriRangeText.Text = HijriRange(_month, monthEnd, adj);
            BanglaRangeText.Text = BanglaRange(_month, monthEnd);
            BanglaRangeText.Visibility = showBangla ? Visibility.Visible : Visibility.Collapsed;

            var events = IslamicCalendarService.GetEvents(_month, monthEnd, adj);
            var eventsByDay = events.GroupBy(ev => ev.Date).ToDictionary(g => g.Key, g => g.ToList());

            DayOfWeek firstDay = WeekStartsSaturday() ? DayOfWeek.Saturday : DayOfWeek.Sunday;
            RenderWeekdayHeader(firstDay);

            DaysGrid.Children.Clear();
            int leading = ((int)_month.DayOfWeek - (int)firstDay + 7) % 7;
            for (int i = 0; i < leading; i++) DaysGrid.Children.Add(new Border());

            for (var day = _month; day <= monthEnd; day = day.AddDays(1))
            {
                eventsByDay.TryGetValue(day, out var dayEvents);
                DaysGrid.Children.Add(BuildDayCell(day, adj, showBangla, dayEvents));
            }

            int cells = leading + monthEnd.Day;
            DaysGrid.Rows = (cells + 6) / 7;

            RenderEventList(MonthEventsPanel, events, adj, L("Cal_NoEvents", "No Islamic events this month."));
            RenderEventList(UpcomingPanel, IslamicCalendarService.GetUpcoming(DateTime.Today, adj, 5), adj, "");
        }

        private void RenderWeekdayHeader(DayOfWeek firstDay)
        {
            WeekdayHeader.Children.Clear();
            for (int i = 0; i < 7; i++)
            {
                var dow = (DayOfWeek)(((int)firstDay + i) % 7);
                string full = L($"Day_{(int)dow}", dow.ToString());
                var tb = new TextBlock
                {
                    Text = ShortDayName(full),
                    FontSize = 10,
                    FontWeight = FontWeights.SemiBold,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    ToolTip = full,
                };
                tb.SetResourceReference(TextBlock.ForegroundProperty, dow == DayOfWeek.Friday ? "ThemeSecondaryBrush" : "ThemeTextBrush");
                if (dow != DayOfWeek.Friday) tb.Opacity = 0.6;
                WeekdayHeader.Children.Add(tb);
            }
        }

        private FrameworkElement BuildDayCell(DateTime day, int adj, bool showBangla, List<CalendarEvent>? dayEvents)
        {
            var hijri = IslamicCalendarService.GetHijri(day, adj);
            var bangla = IslamicCalendarService.GetBangla(day);
            bool isToday = day == DateTime.Today;

            var grid = new Grid();
            var stack = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };

            var gDay = new TextBlock
            {
                Text = Num(day.Day),
                FontSize = 14,
                FontWeight = FontWeights.Bold,
                HorizontalAlignment = HorizontalAlignment.Center,
            };
            gDay.SetResourceReference(TextBlock.ForegroundProperty, day.DayOfWeek == DayOfWeek.Friday ? "ThemeSecondaryBrush" : "ThemeTextBrush");
            stack.Children.Add(gDay);

            // Second line: Hijri day (accent) · Bangla day (muted), kept inside the cell.
            var sub = new TextBlock { FontSize = 9, HorizontalAlignment = HorizontalAlignment.Center };
            var hRun = new System.Windows.Documents.Run(Num(hijri.Day));
            hRun.SetResourceReference(System.Windows.Documents.TextElement.ForegroundProperty, "ThemeSecondaryBrush");
            sub.Inlines.Add(hRun);
            if (showBangla)
            {
                var sep = new System.Windows.Documents.Run(" · ");
                sep.SetResourceReference(System.Windows.Documents.TextElement.ForegroundProperty, "ThemeTextMutedBrush");
                var bRun = new System.Windows.Documents.Run(Num(bangla.Day));
                bRun.SetResourceReference(System.Windows.Documents.TextElement.ForegroundProperty, "ThemeTextMutedBrush");
                sub.Inlines.Add(sep);
                sub.Inlines.Add(bRun);
            }
            stack.Children.Add(sub);
            grid.Children.Add(stack);

            if (dayEvents != null && dayEvents.Count > 0)
            {
                var dot = new System.Windows.Shapes.Ellipse
                {
                    Width = 6,
                    Height = 6,
                    HorizontalAlignment = HorizontalAlignment.Right,
                    VerticalAlignment = VerticalAlignment.Top,
                    Margin = new Thickness(0, 3, 0, 0),
                };
                dot.SetResourceReference(System.Windows.Shapes.Shape.FillProperty, "ThemeWarningBrush");
                grid.Children.Add(dot);
            }

            var cell = new Border
            {
                Child = grid,
                Height = 46,
                Margin = new Thickness(2),
                Padding = new Thickness(3),
                CornerRadius = new CornerRadius(8),
                BorderThickness = new Thickness(isToday ? 1.5 : 0),
                ToolTip = DayTooltip(day, hijri, bangla, showBangla, dayEvents),
            };
            if (isToday)
            {
                cell.SetResourceReference(Border.BorderBrushProperty, "ThemeSecondaryBrush");
                cell.SetResourceReference(Border.BackgroundProperty, "ThemePrimaryTranslucentBrush");
            }
            else
            {
                cell.SetResourceReference(Border.BackgroundProperty, "ThemeCardBgBrush");
            }
            return cell;
        }

        private string DayTooltip(DateTime day, HijriDate hijri, BanglaDate bangla, bool showBangla, List<CalendarEvent>? dayEvents)
        {
            var sb = new StringBuilder();
            sb.Append(L($"Day_{(int)day.DayOfWeek}", day.DayOfWeek.ToString())).Append(", ")
              .Append(Num(day.Day)).Append(' ').Append(L($"Month_Gregorian_{day.Month}", day.ToString("MMMM"))).Append(' ').Append(Num(day.Year));
            sb.AppendLine().Append(FormatHijri(hijri));
            if (showBangla) sb.AppendLine().Append(FormatBangla(bangla));
            if (dayEvents != null)
            {
                foreach (var ev in dayEvents) sb.AppendLine().Append("• ").Append(EventName(ev));
            }
            return sb.ToString();
        }

        private void RenderEventList(StackPanel panel, List<CalendarEvent> events, int adj, string emptyText)
        {
            panel.Children.Clear();
            if (events.Count == 0)
            {
                if (string.IsNullOrEmpty(emptyText)) return;
                var empty = new TextBlock { Text = emptyText, FontSize = 11, Opacity = 0.55 };
                empty.SetResourceReference(TextBlock.ForegroundProperty, "ThemeTextBrush");
                panel.Children.Add(empty);
                return;
            }

            foreach (var ev in events)
            {
                var row = new Grid { Margin = new Thickness(0, 3, 0, 3) };
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

                var left = new StackPanel();
                var name = new TextBlock { Text = EventName(ev), FontSize = 12, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap };
                name.SetResourceReference(TextBlock.ForegroundProperty, "ThemeTextBrush");
                left.Children.Add(name);

                var hijriLine = new TextBlock { Text = FormatHijri(ev.Hijri), FontSize = 10 };
                hijriLine.SetResourceReference(TextBlock.ForegroundProperty, "ThemeSecondaryBrush");
                left.Children.Add(hijriLine);
                row.Children.Add(left);

                int daysAway = (ev.Date - DateTime.Today).Days;
                string when = $"{L($"Day_{(int)ev.Date.DayOfWeek}", ev.Date.DayOfWeek.ToString())}, {Num(ev.Date.Day)} {L($"Month_Gregorian_{ev.Date.Month}", ev.Date.ToString("MMMM"))}";
                string relative = daysAway switch
                {
                    0 => L("Cal_TodayLabel", "Today"),
                    1 => L("Cal_Tomorrow", "Tomorrow"),
                    > 1 => string.Format(L("Cal_InDays", "In {0} days"), Num(daysAway)),
                    _ => "",
                };

                var right = new StackPanel { HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(8, 0, 0, 0) };
                var whenText = new TextBlock { Text = when, FontSize = 11, HorizontalAlignment = HorizontalAlignment.Right };
                whenText.SetResourceReference(TextBlock.ForegroundProperty, "ThemeTextBrush");
                right.Children.Add(whenText);
                if (!string.IsNullOrEmpty(relative))
                {
                    var rel = new TextBlock { Text = relative, FontSize = 10, Opacity = 0.6, HorizontalAlignment = HorizontalAlignment.Right };
                    rel.SetResourceReference(TextBlock.ForegroundProperty, "ThemeTextBrush");
                    right.Children.Add(rel);
                }
                Grid.SetColumn(right, 1);
                row.Children.Add(right);

                panel.Children.Add(row);
            }
        }

        // ---------- Formatting ----------

        private string EventName(CalendarEvent ev)
        {
            string name = L(ev.Key, ev.EnglishName);
            return ev.IsNight ? $"{name} — {L("Cal_NightStarts", "night begins at Maghrib")}" : name;
        }

        private string FormatHijri(HijriDate h)
            => h.Year == 0 ? "" : $"{Num(h.Day)} {L($"Month_Hijri_{h.Month}", "")} {Num(h.Year)} {L("Cal_HijriSuffix", "AH")}";

        private string FormatBangla(BanglaDate b)
            => $"{Num(b.Day)} {BanglaMonthName(b.Month)} {Num(b.Year)} {L("Cal_BanglaSuffix", "BS")}";

        private string HijriRange(DateTime start, DateTime end, int adj)
        {
            var a = IslamicCalendarService.GetHijri(start, adj);
            var b = IslamicCalendarService.GetHijri(end, adj);
            string first = L($"Month_Hijri_{a.Month}", "");
            string last = L($"Month_Hijri_{b.Month}", "");
            if (a.Year != b.Year) return $"{first} {Num(a.Year)} – {last} {Num(b.Year)} {L("Cal_HijriSuffix", "AH")}";
            return a.Month == b.Month
                ? $"{first} {Num(a.Year)} {L("Cal_HijriSuffix", "AH")}"
                : $"{first} – {last} {Num(a.Year)} {L("Cal_HijriSuffix", "AH")}";
        }

        private string BanglaRange(DateTime start, DateTime end)
        {
            var a = IslamicCalendarService.GetBangla(start);
            var b = IslamicCalendarService.GetBangla(end);
            string suffix = L("Cal_BanglaSuffix", "BS");
            if (a.Year != b.Year) return $"{BanglaMonthName(a.Month)} {Num(a.Year)} – {BanglaMonthName(b.Month)} {Num(b.Year)} {suffix}";
            return a.Month == b.Month
                ? $"{BanglaMonthName(a.Month)} {Num(a.Year)} {suffix}"
                : $"{BanglaMonthName(a.Month)} – {BanglaMonthName(b.Month)} {Num(a.Year)} {suffix}";
        }

        private static string BanglaMonthName(int month) => L($"Month_Bangla_{month}", BanglaMonthsEnglish[month - 1]);

        private static bool WeekStartsSaturday()
        {
            string lang = LocalizationManager.Instance.CurrentLanguage;
            return lang == "bn" || lang == "ar";
        }

        private static string ShortDayName(string full)
        {
            // Arabic names do not abbreviate by truncation; show them whole.
            if (LocalizationManager.Instance.CurrentLanguage == "ar") return full;
            // Bangla day names end in "বার"; the rest (e.g. "বৃহস্পতি") fits, so keep it whole.
            if (full.EndsWith("বার")) return full[..^3];
            var info = new System.Globalization.StringInfo(full);
            return info.LengthInTextElements <= 3 ? full : info.SubstringByTextElements(0, 3);
        }

        /// <summary>Formats a number with Bangla digits when the UI language is Bangla.</summary>
        private static string Num(int value)
        {
            string s = value.ToString();
            if (LocalizationManager.Instance.CurrentLanguage != "bn") return s;
            var chars = s.ToCharArray();
            for (int i = 0; i < chars.Length; i++)
            {
                if (chars[i] >= '0' && chars[i] <= '9') chars[i] = (char)('০' + (chars[i] - '0'));
            }
            return new string(chars);
        }

        /// <summary>Localized string, falling back to English text when the key is missing.</summary>
        private static string L(string key, string fallback)
        {
            string value = LocalizationManager.Instance.GetString(key);
            return value == key || value == "i18n_" + key ? fallback : value;
        }
    }
}
