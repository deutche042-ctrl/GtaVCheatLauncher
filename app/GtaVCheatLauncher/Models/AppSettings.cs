using System.Text.Json.Serialization;

namespace GtaVCheatLauncher.Models
{
    public sealed class AppSettings
    {
        [JsonPropertyName("isMuted")]
        public bool IsMuted { get; set; } = false;

        [JsonPropertyName("inputDelayMs")]
        public int InputDelayMs { get; set; } = 180;

        [JsonPropertyName("hudLocked")]
        public bool HudLocked { get; set; } = true;

        [JsonPropertyName("hudLeft")]
        public double? HudLeft { get; set; }

        [JsonPropertyName("hudTop")]
        public double? HudTop { get; set; }

        [JsonPropertyName("renewGraceSeconds")]
        public int RenewGraceSeconds { get; set; } = 5;

        [JsonPropertyName("autoRenewPainkiller")]
        public bool AutoRenewPainkiller { get; set; } = false;

        [JsonPropertyName("forceEnglishKeyboardLayout")]
        public bool ForceEnglishKeyboardLayout { get; set; } = true;
    }
}
