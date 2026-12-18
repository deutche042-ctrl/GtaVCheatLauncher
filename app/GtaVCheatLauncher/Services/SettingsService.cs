using System;
using System.IO;
using GtaVCheatLauncher.Models;

namespace GtaVCheatLauncher.Services
{
    public sealed class SettingsService
    {
        public string SettingsPath { get; }
        public AppSettings Current { get; private set; }

        public SettingsService()
        {
            SettingsPath = Path.Combine(AppContext.BaseDirectory, "settings.json");
            Current = Load();
        }

        private AppSettings Load()
        {
            try
            {
                if (File.Exists(SettingsPath))
                {
                    string json = File.ReadAllText(SettingsPath);
                    AppSettings? loaded = JsonStore.Deserialize<AppSettings>(json);
                    if (loaded != null)
                    {
                        loaded.InputDelayMs = SettingsService.Clamp(loaded.InputDelayMs, 15, 400);
                        loaded.RenewGraceSeconds = SettingsService.Clamp(loaded.RenewGraceSeconds, 1, 30);
                        return loaded;
                    }
                }
            }
            catch
            {
                // Corrupted settings fall back to defaults.
            }

            var defaults = new AppSettings();
            Save(defaults);
            return defaults;
        }

        public void Save(AppSettings? settings = null)
        {
            if (settings != null)
            {
                Current = settings;
            }

            try
            {
                File.WriteAllText(SettingsPath, JsonStore.Serialize(Current));
            }
            catch
            {
                // Ignore transient I/O errors.
            }
        }

        internal static int Clamp(int value, int min, int max)
        {
            return value < min ? min : value > max ? max : value;
        }
    }
}
