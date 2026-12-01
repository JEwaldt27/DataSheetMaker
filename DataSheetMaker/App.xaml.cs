using System.Text;
using System.Threading.Tasks;
using System.Windows;

namespace DataSheetMaker   // <-- your namespace
{
    public partial class App : Application
    {
        public App()
        {
            // Enable legacy encodings like Windows-1252 for PdfSharp
            Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);

            AppSettings.Load();
            Logger.LogEnvironment();
            Logger.Info("App started.");

            // Record crashes and errors that nothing else catches.
            DispatcherUnhandledException += (s, e) =>
            {
                Logger.Error("Unhandled UI error.", e.Exception);
                MessageBox.Show(e.Exception.Message, "Unexpected Error",
                    MessageBoxButton.OK, MessageBoxImage.Error);
                e.Handled = true;
            };
            AppDomain.CurrentDomain.UnhandledException += (s, e) =>
                Logger.Error($"Unhandled error (app terminating: {e.IsTerminating}).", e.ExceptionObject as Exception);
            TaskScheduler.UnobservedTaskException += (s, e) =>
            {
                Logger.Error("Unobserved background task error.", e.Exception);
                e.SetObserved();
            };
        }

        protected override void OnExit(ExitEventArgs e)
        {
            Logger.Info($"App exiting (exit code {e.ApplicationExitCode}).");
            base.OnExit(e);
        }
    }
}
