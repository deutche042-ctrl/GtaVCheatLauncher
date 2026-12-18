using System.Text.Json.Serialization;

namespace GtaVCheatLauncher.Models
{
    public sealed class CheatItem
    {
        [JsonPropertyName("name")]
        public string Name { get; set; } = string.Empty;

        [JsonPropertyName("code")]
        public string Code { get; set; } = string.Empty;

        [JsonPropertyName("category")]
        public string Category { get; set; } = "Player";

        [JsonPropertyName("description")]
        public string Description { get; set; } = string.Empty;

        [JsonPropertyName("durationSeconds")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public int? DurationSeconds { get; set; }

        [JsonIgnore]
        public bool HasTimer => DurationSeconds.HasValue && DurationSeconds.Value > 0;

        [JsonIgnore]
        public string CategoryInitial
        {
            get
            {
                string category = (Category ?? string.Empty).Trim();
                return category.Length > 0 ? category.Substring(0, 1).ToUpperInvariant() : "?";
            }
        }

        [JsonIgnore]
        public string DurationBadge => HasTimer
            ? $"{DurationSeconds!.Value / 60}:{DurationSeconds.Value % 60:D2}"
            : string.Empty;
    }
}
