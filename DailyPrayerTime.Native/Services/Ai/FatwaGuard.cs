using System;
using System.Linq;

namespace DailyPrayerTime.Native.Services.Ai
{
    /// <summary>
    /// Recognises questions that ask for a religious ruling (fatwa): is X halal/haram,
    /// is it permissible, what is the ruling, may I... The Ask section declines those and
    /// points the user to a qualified scholar instead of showing search results.
    /// Patterns cover every UI language and are checked regardless of the current one.
    /// </summary>
    public static class FatwaGuard
    {
        private static readonly string[] Patterns =
        {
            // English
            "is it halal", "is it haram", "halal or haram", "haram or halal", "is it permissible", "is it permitted",
            "is it allowed", "allowed in islam", "permissible in islam", "is it a sin", "is it sinful", "fatwa",
            "ruling on", "what is the ruling", "islamic ruling", "can i ", "can we ", "may i ", "am i allowed", "should i ",
            "is it makruh", "is it wajib", "is it fard", "is it sunnah to", "is it bid'ah", "is it bidah",
            // Bangla
            "জায়েজ", "জায়েয", "জাইজ", "হালাল কি", "হারাম কি", "হালাল নাকি", "হারাম নাকি", "হালাল না হারাম",
            "ফতোয়া", "ফতওয়া", "করা যাবে", "করা কি ঠিক", "বিধান কী", "বিধান কি", "হুকুম কী", "হুকুম কি",
            "গুনাহ হবে", "মাকরূহ", "মাকরুহ", "বিদআত কি", "বিদআত কী",
            // Arabic
            "يجوز", "جائز", "حلال أم حرام", "حلال ام حرام", "هل هو حرام", "هل حرام", "هل هو حلال", "فتوى", "فتوي",
            "ما حكم", "حكم ", "مكروه", "هل يحل", "هل يحرم",
            // Hindi
            "जायज़", "जायज", "जाइज़", "हलाल है", "हराम है", "हलाल या हराम", "फ़तवा", "फतवा", "हुक्म", "क्या मैं ",
            // Indonesian
            "apakah halal", "apakah haram", "halal atau haram", "hukum ", "hukumnya", "bolehkah", "apakah boleh", "fatwa",
            // Malayalam
            "ഹലാലാണോ", "ഹറാമാണോ", "അനുവദനീയമാണോ", "ഫത്‌വ", "ഫത്വ", "വിധി എന്ത്",
            // Tamil
            "ஹலாலா", "ஹராமா", "ஆகுமா", "கூடுமா", "ஃபத்வா", "பத்வா", "தீர்ப்பு என்ன",
            // Telugu
            "హలాలా", "హరామా", "అనుమతి ఉందా", "ఫత్వా", "తీర్పు ఏమిటి",
        };

        public static bool IsRulingQuestion(string question)
        {
            if (string.IsNullOrWhiteSpace(question)) return false;
            string q = " " + question.Normalize(System.Text.NormalizationForm.FormKC).ToLowerInvariant().Replace('?', ' ').Replace('؟', ' ') + " ";
            return Patterns.Any(p => q.Contains(p, StringComparison.Ordinal));
        }
    }
}
