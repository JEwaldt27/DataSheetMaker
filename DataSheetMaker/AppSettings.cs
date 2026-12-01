using System.IO;
using Newtonsoft.Json;

namespace DataSheetMaker
{
    /// <summary>
    /// User settings, saved as JSON in %AppData%\DataSheetMaker\settings.json.
    /// </summary>
    public class AppSettings
    {
        public bool LoggingEnabled { get; set; }

        /// <summary>"System" (follow Windows), "Light" or "Dark".</summary>
        public string Theme { get; set; } = "System";

        /// <summary>Last model picked for each provider (restored when the app starts).</summary>
        public string ClaudeModel { get; set; } = ModelCatalog.DefaultClaudeModel;
        public string OpenAiModel { get; set; } = ModelCatalog.DefaultOpenAiModel;

        public static AppSettings Current { get; private set; } = new AppSettings();

        public static string AppDataFolder { get; } = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "DataSheetMaker");

        private static string SettingsPath => Path.Combine(AppDataFolder, "settings.json");

        public static void Load()
        {
            try
            {
                if (File.Exists(SettingsPath))
                {
                    Current = JsonConvert.DeserializeObject<AppSettings>(File.ReadAllText(SettingsPath))
                              ?? new AppSettings();
                }
            }
            catch
            {
                // A corrupt settings file should never stop the app from starting.
                Current = new AppSettings();
            }
        }

        public static void Save()
        {
            Directory.CreateDirectory(AppDataFolder);
            File.WriteAllText(SettingsPath, JsonConvert.SerializeObject(Current, Formatting.Indented));
        }
    }
}
