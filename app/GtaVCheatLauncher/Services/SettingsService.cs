using System;
using System.IO;
using System.Text.Json;
using GtaVCheatLauncher.Models;

namespace GtaVCheatLauncher.Services
{
    public sealed class SettingsService
    {
        private static readonly JsonSerializerOptions JsonOptions = new()
        {
            WriteIndented = true,
            PropertyNameCaseInsensitive = true
        };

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
                    AppSettings? loaded = JsonSerializer.Deserialize<AppSettings>(json, JsonOptions);
                    if (loaded != null)
                    {
                        loaded.InputDelayMs = Math.Clamp(loaded.InputDelayMs, 150, 500);
                        loaded.RenewGraceSeconds = Math.Clamp(loaded.RenewGraceSeconds, 1, 30);
                        return loaded;
                    }
                }
            }
            catch
            {
                // Fall back to default settings if corrupted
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
                string json = JsonSerializer.Serialize(Current, JsonOptions);
                File.WriteAllText(SettingsPath, json);
            }
            catch
            {
                // Ignore transient I/O errors
            }
        }
    }
}
