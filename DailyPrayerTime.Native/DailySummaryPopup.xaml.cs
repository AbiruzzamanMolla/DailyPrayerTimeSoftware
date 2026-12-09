using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using DailyPrayerTime.Native.Models;

namespace DailyPrayerTime.Native
{
    public partial class DailySummaryPopup : Window
    {
        public DailySummaryPopup(DailyDeeds deeds)
        {
            InitializeComponent();
            FontSizeHelper.AutoScaleOnLoaded(this);
            var loc = LocalizationManager.Instance;
            string Name(string key)
            {
                if (key == "Adhkar")
                {
                    string a = loc.GetString("Lib_Adhkar");
                    return a == "Lib_Adhkar" ? key : a;
                }
                string v = loc.GetString("Prayer_" + key);
                return v.StartsWith("Prayer_") || v.StartsWith("i18n_") ? key : v;
            }
            string doneFmt = loc.GetString("Summary_DoneCount");
            var summary = deeds.Prayers
                // Jumu'ah replaces Dhuhr only on Fridays
                .Where(p => p.Value.Count > 0 && (p.Key != "Jumuah" || DateTime.Today.DayOfWeek == DayOfWeek.Friday))
                .Select(p => new SummaryItem
                {
                    Label = Name(p.Key),
                    StatusText = string.Format(doneFmt, p.Value.Count(d => d.IsChecked), p.Value.Count)
                }).ToList();

            summary.Add(new SummaryItem
            {
                Label = loc.GetString("Summary_Fasting"),
                StatusText = deeds.Sawm ? loc.GetString("Summary_Fasted") : loc.GetString("Summary_NotTracked")
            });

            SummaryList.ItemsSource = summary;
        }

        private void Finalize_Click(object sender, RoutedEventArgs e)
        {
            this.Close();
        }
    }

    public class SummaryItem
    {
        public string Label { get; set; } = "";
        public string StatusText { get; set; } = "";
    }
}
