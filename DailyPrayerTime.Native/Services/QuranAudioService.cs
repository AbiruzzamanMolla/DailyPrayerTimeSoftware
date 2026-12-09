using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;

namespace DailyPrayerTime.Native.Services
{
    public record QuranReciter(string Id, string Name, string ArabicName);

    /// <summary>
    /// Verse-by-verse Quran recitation from EveryAyah.com. Audio is streamed by default;
    /// a surah is stored on disk only when the user chooses to download it.
    /// </summary>
    public static class QuranAudioService
    {
        private const string BaseUrl = "https://everyayah.com/data/";
        public const string SourceUrl = "https://everyayah.com";

        public static readonly IReadOnlyList<QuranReciter> Reciters = new[]
        {
            new QuranReciter("Alafasy_128kbps", "Mishary Alafasy", "مشاري العفاسي"),
            new QuranReciter("Abdul_Basit_Murattal_192kbps", "Abdul Basit (Murattal)", "عبد الباسط عبد الصمد"),
            new QuranReciter("Husary_128kbps", "Mahmoud Khalil Al-Husary", "محمود خليل الحصري"),
            new QuranReciter("Minshawy_Murattal_128kbps", "Al-Minshawi (Murattal)", "محمد صديق المنشاوي"),
            new QuranReciter("Abdurrahmaan_As-Sudais_192kbps", "Abdurrahman As-Sudais", "عبد الرحمن السديس"),
            new QuranReciter("Saood_ash-Shuraym_128kbps", "Saud Ash-Shuraim", "سعود الشريم"),
            new QuranReciter("MaherAlMuaiqly128kbps", "Maher Al-Muaiqly", "ماهر المعيقلي"),
            new QuranReciter("Yasser_Ad-Dussary_128kbps", "Yasser Ad-Dossari", "ياسر الدوسري"),
        };

        private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(60) };

        public static QuranReciter Get(string? id) =>
            Reciters.FirstOrDefault(r => r.Id == id) ?? Reciters[0];

        private static string FileName(int sura, int ayah) => $"{sura:000}{ayah:000}.mp3";

        private static string Folder(string reciterId, int sura) =>
            Path.Combine(StorageService.GetAppDataPath(), "QuranAudio", reciterId, sura.ToString("000"));

        private static string LocalPath(string reciterId, int sura, int ayah) =>
            Path.Combine(Folder(reciterId, sura), FileName(sura, ayah));

        /// <summary>Downloaded file if present, otherwise the streaming URL.</summary>
        public static Uri GetSource(string reciterId, int sura, int ayah)
        {
            string local = LocalPath(reciterId, sura, ayah);
            return File.Exists(local) ? new Uri(local) : new Uri($"{BaseUrl}{reciterId}/{FileName(sura, ayah)}");
        }

        public static bool IsSuraDownloaded(string reciterId, int sura, int ayahCount)
        {
            string dir = Folder(reciterId, sura);
            if (!Directory.Exists(dir)) return false;
            for (int a = 1; a <= ayahCount; a++)
                if (!File.Exists(Path.Combine(dir, FileName(sura, a)))) return false;
            return true;
        }

        /// <summary>
        /// Downloads every verse of a surah (plus 1:1 for the opening basmala).
        /// Reports progress as the number of finished files out of ayahCount.
        /// </summary>
        public static async Task DownloadSuraAsync(string reciterId, int sura, int ayahCount,
            IProgress<int>? progress, CancellationToken ct)
        {
            var targets = Enumerable.Range(1, ayahCount).Select(a => (sura, a)).ToList();
            if (sura != 1 && sura != 9) targets.Add((1, 1)); // basmala played before verse 1

            int done = 0;
            foreach (var (s, a) in targets)
            {
                ct.ThrowIfCancellationRequested();
                string path = LocalPath(reciterId, s, a);
                if (!File.Exists(path))
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                    string tmp = path + ".part";
                    using (var resp = await Http.GetAsync($"{BaseUrl}{reciterId}/{FileName(s, a)}", HttpCompletionOption.ResponseHeadersRead, ct))
                    {
                        resp.EnsureSuccessStatusCode();
                        await using var fs = File.Create(tmp);
                        await resp.Content.CopyToAsync(fs, ct);
                    }
                    File.Move(tmp, path, overwrite: true);
                }
                if (s == sura) progress?.Report(++done);
            }
        }

        public static void DeleteSura(string reciterId, int sura)
        {
            string dir = Folder(reciterId, sura);
            if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true);
        }
    }
}
