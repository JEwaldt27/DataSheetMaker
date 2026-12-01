using System.Diagnostics;
using System.IO;
using System.Windows;

namespace DataSheetMaker
{
    public partial class SettingsWindow : Window
    {
        public SettingsWindow()
        {
            InitializeComponent();
            CbLogging.IsChecked = AppSettings.Current.LoggingEnabled;
            TbLogFolder.Text = Logger.LogFolder;
        }

        private void BtnOk_Click(object sender, RoutedEventArgs e)
        {
            bool wasEnabled = AppSettings.Current.LoggingEnabled;
            bool nowEnabled = CbLogging.IsChecked == true;

            if (wasEnabled && !nowEnabled)
                Logger.Info("Logging turned off in Settings.");

            AppSettings.Current.LoggingEnabled = nowEnabled;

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
