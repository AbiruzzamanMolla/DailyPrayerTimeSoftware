using System;
using System.Collections.Generic;
using System.Globalization;

namespace DailyPrayerTime.Native.Services
{
    public readonly record struct HijriDate(int Year, int Month, int Day);

    public readonly record struct BanglaDate(int Year, int Month, int Day);

    public class CalendarEvent
    {
        public DateTime Date { get; init; }
        public HijriDate Hijri { get; init; }
        /// <summary>i18n key for the event name, e.g. "Cal_Event_Ashura".</summary>
        public string Key { get; init; } = "";
        public string EnglishName { get; init; } = "";
        /// <summary>Night-time observance that begins at Maghrib of <see cref="Date"/>.</summary>
        public bool IsNight { get; init; }
    }

    /// <summary>
    /// Hijri (Umm al-Qura + user adjustment), Bangla (Bangladesh revised calendar, 2019)
    /// and Islamic event calculations. Hijri dates are astronomical estimates; real dates
    /// depend on local moon sighting, which is why the user's Hijri adjustment is applied.
    /// </summary>
    public static class IslamicCalendarService
    {
        private static readonly UmAlQuraCalendar UmAlQura = new();

        private record EventDef(int Month, int Day, string Key, string EnglishName, bool IsNight = false);

        // Night observances are listed on the Hijri date whose night they are;
        // the event is shown on the previous Gregorian day, since the Islamic day starts at Maghrib.
        private static readonly EventDef[] EventDefs =
        {
            new(1, 1, "Cal_Event_NewYear", "Islamic New Year"),
            new(1, 9, "Cal_Event_Tasua", "Tasu'a (fast of 9 Muharram)"),
            new(1, 10, "Cal_Event_Ashura", "Day of Ashura"),
            new(3, 12, "Cal_Event_12Rabi", "12 Rabi' al-Awwal"),
            new(7, 27, "Cal_Event_Miraj", "Laylat al-Mi'raj", IsNight: true),
            new(8, 15, "Cal_Event_MidShaban", "Mid-Sha'ban night (Shab-e-Barat)", IsNight: true),
            new(9, 1, "Cal_Event_RamadanStart", "Ramadan begins"),
            new(9, 21, "Cal_Event_LastTenNights", "Last ten nights begin", IsNight: true),
            new(9, 27, "Cal_Event_Qadr27", "27th night of Ramadan", IsNight: true),
            new(10, 1, "Cal_Event_EidFitr", "Eid al-Fitr"),
            new(12, 1, "Cal_Event_DhulHijjah10", "First ten days of Dhu al-Hijjah"),
            new(12, 8, "Cal_Event_Tarwiyah", "Day of Tarwiyah (Hajj begins)"),
            new(12, 9, "Cal_Event_Arafah", "Day of Arafah"),
            new(12, 10, "Cal_Event_EidAdha", "Eid al-Adha"),
            new(12, 11, "Cal_Event_Tashriq", "Days of Tashriq (11-13)"),
        };

        public static bool IsSupported(DateTime date)
            => date >= UmAlQura.MinSupportedDateTime && date <= UmAlQura.MaxSupportedDateTime;

        public static HijriDate GetHijri(DateTime date, int adjustmentDays)
        {
            var d = date.Date.AddDays(adjustmentDays);
            if (!IsSupported(d)) return new HijriDate(0, 0, 0);
            return new HijriDate(UmAlQura.GetYear(d), UmAlQura.GetMonth(d), UmAlQura.GetDayOfMonth(d));
        }

        /// <summary>
        /// Bangladesh revised Bangla calendar (in force since 1426 / 2019):
        /// 1 Boishakh = 14 April; Boishakh–Ashwin 31 days; Kartik–Magh and Chaitra 30 days;
        /// Falgun 29 days, or 30 when the Gregorian year it falls in is a leap year.
        /// </summary>
        public static BanglaDate GetBangla(DateTime date)
        {
            date = date.Date;
            int startYear = date >= new DateTime(date.Year, 4, 14) ? date.Year : date.Year - 1;
            var yearStart = new DateTime(startYear, 4, 14);
            int dayIndex = (date - yearStart).Days;

            bool falgunLeap = DateTime.IsLeapYear(startYear + 1);
            for (int month = 1; month <= 12; month++)
            {
                int len = BanglaMonthLength(month, falgunLeap);
                if (dayIndex < len) return new BanglaDate(startYear - 593, month, dayIndex + 1);
                dayIndex -= len;
            }
            // Unreachable: the twelve months always sum to the Gregorian year length.
            return new BanglaDate(startYear - 593, 12, 30);
        }

        private static int BanglaMonthLength(int month, bool falgunLeap) => month switch
        {
            <= 6 => 31,
            11 => falgunLeap ? 30 : 29,
            _ => 30,
        };

        /// <summary>Islamic events whose display date falls in [from, to].</summary>
        public static List<CalendarEvent> GetEvents(DateTime from, DateTime to, int adjustmentDays)
        {
            var result = new List<CalendarEvent>();
            // A night event belongs to the Hijri date of the following Gregorian day.
            for (var day = from.Date; day <= to.Date; day = day.AddDays(1))
            {
                var hijriToday = GetHijri(day, adjustmentDays);
                var hijriTomorrow = GetHijri(day.AddDays(1), adjustmentDays);
                if (hijriToday.Year == 0) continue;

                foreach (var def in EventDefs)
                {
                    var h = def.IsNight ? hijriTomorrow : hijriToday;
                    if (h.Month == def.Month && h.Day == def.Day)
                    {
                        result.Add(new CalendarEvent
                        {
                            Date = day,
                            Hijri = h,
                            Key = def.Key,
                            EnglishName = def.EnglishName,
                            IsNight = def.IsNight,
                        });
                    }
                }
            }
            return result;
        }

        /// <summary>Next events from today, searching up to about one Hijri year ahead.</summary>
        public static List<CalendarEvent> GetUpcoming(DateTime today, int adjustmentDays, int count)
        {
            var events = GetEvents(today, today.AddDays(370), adjustmentDays);
            return events.GetRange(0, Math.Min(count, events.Count));
        }
    }
}
