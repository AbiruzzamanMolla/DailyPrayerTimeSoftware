using System;
using System.Globalization;
using System.Text;

namespace DailyPrayerTime.Native
{
    /// <summary>
    /// Formatting for text shown in the UI: clock times in the UI language's form and,
    /// for Bangla, Bangla digits. Never use these for values that are parsed back or saved.
    /// </summary>
    public static class UiFormat
    {
        private static CultureInfo? _arabic;

        // Gregorian Arabic culture: "ص"/"م" designators, Latin digits.
        private static CultureInfo Arabic => _arabic ??= CreateArabic();

        private static CultureInfo CreateArabic()
        {
            var c = (CultureInfo)CultureInfo.GetCultureInfo("ar-EG").Clone();
            c.DateTimeFormat.Calendar = new GregorianCalendar();
            return c;
        }

        private static string Lang => LocalizationManager.Instance.CurrentLanguage;

        /// <summary>Formats a clock time (e.g. "hh:mm tt") for display.</summary>
        public static string ToUiTime(this DateTime time, string format)
        {
            string s = Lang == "ar"
                ? time.ToString(format, Arabic)
                : time.ToString(format, CultureInfo.InvariantCulture);
            return LocalDigits(s);
        }

        /// <summary>Replaces 0-9 with Bangla digits when the UI language is Bangla.</summary>
        public static string LocalDigits(string? text)
        {
            if (string.IsNullOrEmpty(text) || Lang != "bn") return text ?? "";
            var sb = new StringBuilder(text.Length);
            foreach (char ch in text)
                sb.Append(ch >= '0' && ch <= '9' ? (char)('০' + (ch - '0')) : ch);
            return sb.ToString();
        }

        /// <summary>
        /// Short countdown such as "2h 5m 9s" in the UI language
        /// ("2:05:09" for right-to-left languages).
        /// </summary>
        public static string Countdown(int hours, int minutes, int? seconds = null)
        {
            var lm = LocalizationManager.Instance;
            // Mixed digits + Arabic unit letters reorder unpredictably under bidi,
            // so right-to-left languages get a plain clock-style countdown.
            if (lm.IsRightToLeft)
                return seconds.HasValue ? $"{hours}:{minutes:00}:{seconds.Value:00}" : $"{hours}:{minutes:00}";
            string s = $"{hours}{lm.GetString("Unit_Hour_Short")} {minutes}{lm.GetString("Unit_Min_Short")}";
            if (seconds.HasValue) s += $" {seconds.Value}{lm.GetString("Unit_Sec_Short")}";
            return s;
        }

        /// <summary>
        /// Converts Bangla, Arabic-Indic, Eastern Arabic and Devanagari digits typed by the
        /// user into ASCII 0-9 so the text can be parsed.
        /// </summary>
        public static string AsciiDigits(string? text)
        {
            if (string.IsNullOrEmpty(text)) return text ?? "";
            var sb = new StringBuilder(text.Length);
            foreach (char ch in text)
            {
                int d = ch switch
                {
                    >= '০' and <= '৯' => ch - '০', // Bangla
                    >= '٠' and <= '٩' => ch - '٠', // Arabic-Indic
                    >= '۰' and <= '۹' => ch - '۰', // Eastern Arabic
                    >= '०' and <= '९' => ch - '०', // Devanagari
                    _ => -1
                };
                sb.Append(d >= 0 ? (char)('0' + d) : ch);
            }
            return sb.ToString();
        }

        public static string LocalDigits(int value) => LocalDigits(value.ToString(CultureInfo.InvariantCulture));
    }
}
