using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;

namespace DataSheetMaker
{
    public partial class SettingsWindow : Window
    {
        public SettingsWindow()
        {
            InitializeComponent();
            CbLogging.IsChecked = AppSettings.Current.LoggingEnabled;
            TbLogFolder.Text = Logger.LogFolder;

            CbTheme.SelectedIndex = 0;
            foreach (ComboBoxItem item in CbTheme.Items)
                if ((string)item.Tag == AppSettings.Current.Theme)
                    CbTheme.SelectedItem = item;
        }

        private void BtnOk_Click(object sender, RoutedEventArgs e)
        {
            bool wasEnabled = AppSettings.Current.LoggingEnabled;
            bool nowEnabled = CbLogging.IsChecked == true;
            string oldTheme = AppSettings.Current.Theme;
            string newTheme = (string)((ComboBoxItem)CbTheme.SelectedItem).Tag;

            if (wasEnabled && !nowEnabled)
                Logger.Info("Logging turned off in Settings.");

            AppSettings.Current.LoggingEnabled = nowEnabled;
            AppSettings.Current.Theme = newTheme;

            try
            {
                AppSettings.Save();
            }
            catch (Exception ex)
            {
                MessageBox.Show($"Could not save settings:\n{ex.Message}", "Settings",
                    MessageBoxButton.OK, MessageBoxImage.Error);
                return;
            }

            if (!wasEnabled && nowEnabled)
            {
                Logger.LogEnvironment();
                Logger.Info("Logging turned on in Settings.");
            }

            if (oldTheme != newTheme)
            {
                Logger.Info($"Theme changed from {oldTheme} to {newTheme}.");
                App.ApplyTheme(newTheme);
            }

            DialogResult = true;
        }

        private void BtnOpenLogFolder_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                Directory.CreateDirectory(Logger.LogFolder);
                Process.Start(new ProcessStartInfo("explorer.exe", $"\"{Logger.LogFolder}\"") { UseShellExecute = true });
            }
            catch (Exception ex)
            {
                MessageBox.Show($"Could not open the log folder:\n{ex.Message}", "Settings",
                    MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }
    }
}
