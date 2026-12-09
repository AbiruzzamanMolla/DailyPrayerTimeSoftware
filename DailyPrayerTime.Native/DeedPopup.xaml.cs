using System;
using System.Collections.Generic;
using System.Windows;
using DailyPrayerTime.Native.Models;
using DailyPrayerTime.Native.Services;

namespace DailyPrayerTime.Native
{
    public partial class DeedPopup : Window
    {
        private DailyDeeds _deeds;
        private string _prayerName;

        public DeedPopup(string prayerName, List<DeedEntry> entries, DailyDeeds deeds)
        {
            InitializeComponent();
            FontSizeHelper.AutoScaleOnLoaded(this);
            _prayerName = prayerName;
            _deeds = deeds;
            string localName = LocalizationManager.Instance.GetString("Prayer_" + prayerName);
            if (localName.StartsWith("Prayer_") || localName.StartsWith("i18n_")) localName = prayerName;
            TitleText.Text = string.Format(LocalizationManager.Instance.GetString("Deed_Title"), localName);
            DeedCheckList.ItemsSource = entries;
        }

        // "Later" / Esc: close without writing anything.
        private void Later_Click(object sender, RoutedEventArgs e) => Close();

        private void Save_Click(object sender, RoutedEventArgs e)
        {
            TrackerService.Instance.SaveDay(_deeds);
            this.Close();
        }
    }
}
