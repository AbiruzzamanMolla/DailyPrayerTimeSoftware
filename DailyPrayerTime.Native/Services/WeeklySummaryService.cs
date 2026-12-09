using System;
using System.Collections.Generic;
using System.Linq;
using DailyPrayerTime.Native.Helpers;
using DailyPrayerTime.Native.Models;

namespace DailyPrayerTime.Native.Services
{
    /// <summary>Tracker numbers for the current week (Saturday to today) and the same days a week earlier.</summary>
    public sealed record WeekStats(
        DateTime Start, int Days,
        int FardDone, int FardDue, int FullDays,
        string? MostMissed, int MostMissedCount,
        int PrevFardDone,
        int SunnahDone, int TahajjudDays, int AdhkarDays, int FastDays, int Tasbih)
    {
        public bool HasData => FardDone + SunnahDone + TahajjudDays + AdhkarDays + FastDays + Tasbih > 0;
    }

    /// <summary>
    /// Weekly progress summary in plain sentences. Every number comes from <see cref="TrackerService"/>
    /// and is placed into fixed, translated sentences, so the text is always exact.
    /// </summary>
    public static class WeeklySummaryService
    {
        public static WeekStats Compute(DateTime today, Func<string, bool> prayerEndedToday)
        {
            today = today.Date;
            int diff = (7 + (int)today.DayOfWeek - (int)DayOfWeek.Saturday) % 7;
            var start = today.AddDays(-diff);
            int days = diff + 1;

            int fardDone = 0, fardDue = 0, fullDays = 0, sunnah = 0, tahajjud = 0, adhkar = 0, fast = 0, tasbih = 0;
            var missed = new Dictionary<string, int>();
            for (int i = 0; i < days; i++)
            {
                var date = start.AddDays(i);
                var deeds = TrackerService.Instance.LoadDay(date);
                int doneToday = 0;
                foreach (var key in FardKeys(date))
                {
                    if (!deeds.Prayers.TryGetValue(key, out var list)) continue;
                    bool done = list.FirstOrDefault(d => d.Type == DeedType.Fard)?.IsChecked == true;
                    bool due = done || date < today || prayerEndedToday(key);
                    if (done) { fardDone++; doneToday++; }
                    if (due) fardDue++;
                    if (due && !done)
                    {
                        string name = key == "Jumuah" ? "Dhuhr" : key;
                        missed[name] = missed.GetValueOrDefault(name) + 1;
                    }
                    sunnah += list.Count(d => d.Type == DeedType.Sunnah && d.IsChecked);
                }
                if (doneToday == 5) fullDays++;
                if (deeds.Prayers.TryGetValue("Tahajjud", out var t) && t.Any(d => d.IsChecked || d.Value > 0)) tahajjud++;
                if (deeds.Prayers.TryGetValue("Adhkar", out var a) && a.Any(d => d.IsChecked)) adhkar++;
                if (deeds.Sawm) fast++;
                tasbih += deeds.TotalTasbihCount;
            }

            int prevDone = 0;
            for (int i = 0; i < days; i++)
            {
                var date = start.AddDays(i - 7);
                var deeds = TrackerService.Instance.LoadDay(date);
                foreach (var key in FardKeys(date))
                    if (deeds.Prayers.TryGetValue(key, out var list) && list.FirstOrDefault(d => d.Type == DeedType.Fard)?.IsChecked == true)
                        prevDone++;
            }

            var worst = missed.OrderByDescending(kv => kv.Value).FirstOrDefault();
            return new WeekStats(start, days, fardDone, fardDue, fullDays, worst.Value > 0 ? worst.Key : null, worst.Value,
                prevDone, sunnah, tahajjud, adhkar, fast, tasbih);
        }

        private static IEnumerable<string> FardKeys(DateTime date)
        {
            yield return "Fajr";
            yield return date.DayOfWeek == DayOfWeek.Friday ? "Jumuah" : "Dhuhr";
            yield return "Asr";
            yield return "Maghrib";
            yield return "Isha";
        }

        private static string L(string key, string fallback)
        {
            string v = LocalizationManager.Instance.GetString(key);
            return string.IsNullOrEmpty(v) || v == key ? fallback : v;
        }

        private static string N(int n) => UiFormat.LocalDigits(n);

        public static string Text(WeekStats s)
        {
            if (!s.HasData) return L("Wk_Empty", "Nothing has been tracked this week yet.");
            var parts = new List<string>
            {
                string.Format(L("Wk_FardFmt", "This week you prayed {0} of {1} obligatory prayers."), N(s.FardDone), N(s.FardDue))
            };
            if (s.FullDays > 0)
                parts.Add(string.Format(L("Wk_FullDaysFmt", "On {0} days you prayed all five."), N(s.FullDays)));
            if (s.MostMissed != null)
                parts.Add(string.Format(L("Wk_MissedFmt", "{0} was missed most often ({1} times)."),
                    L("Prayer_" + s.MostMissed, s.MostMissed), N(s.MostMissedCount)));
            if (s.PrevFardDone > 0 || s.FardDone > 0)
            {
                int d = s.FardDone - s.PrevFardDone;
                parts.Add(d > 0 ? string.Format(L("Wk_MoreFmt", "That is {0} more than on the same days last week."), N(d))
                        : d < 0 ? string.Format(L("Wk_FewerFmt", "That is {0} fewer than on the same days last week."), N(-d))
                        : L("Wk_Same", "That is the same as on the same days last week."));
            }
            var extras = new List<string>();
            if (s.SunnahDone > 0) extras.Add(string.Format(L("Wk_SunnahFmt", "{0} sunnah prayers"), N(s.SunnahDone)));
            if (s.TahajjudDays > 0) extras.Add(string.Format(L("Wk_TahajjudFmt", "tahajjud on {0} days"), N(s.TahajjudDays)));
            if (s.AdhkarDays > 0) extras.Add(string.Format(L("Wk_AdhkarFmt", "adhkar on {0} days"), N(s.AdhkarDays)));
            if (s.FastDays > 0) extras.Add(string.Format(L("Wk_FastFmt", "{0} days of fasting"), N(s.FastDays)));
            if (s.Tasbih > 0) extras.Add(string.Format(L("Wk_TasbihFmt", "{0} tasbih"), N(s.Tasbih)));
            if (extras.Count > 0)
                parts.Add(string.Format(L("Wk_AlsoFmt", "Also: {0}."), string.Join(L("Wk_ListSep", ", "), extras)));
            return string.Join(" ", parts);
        }
    }
}
