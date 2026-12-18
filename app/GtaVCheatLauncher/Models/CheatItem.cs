using System.Runtime.Serialization;

namespace GtaVCheatLauncher.Models
{
    [DataContract]
    public sealed class CheatItem
    {
        [DataMember(Name = "name")]
        public string Name { get; set; } = string.Empty;

        [DataMember(Name = "code")]
        public string Code { get; set; } = string.Empty;

        [DataMember(Name = "category")]
        public string Category { get; set; } = "Player";

        [DataMember(Name = "description")]
        public string Description { get; set; } = string.Empty;

        [DataMember(Name = "durationSeconds", EmitDefaultValue = false)]
        public int? DurationSeconds { get; set; }

        public bool HasTimer => DurationSeconds.HasValue && DurationSeconds.Value > 0;

        public string DurationBadge => HasTimer
            ? $"{DurationSeconds!.Value / 60}:{DurationSeconds.Value % 60:D2}"
            : string.Empty;
    }
}
