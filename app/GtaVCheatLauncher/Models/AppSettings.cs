using System.Runtime.Serialization;

namespace GtaVCheatLauncher.Models
{
    [DataContract]
    public sealed class AppSettings
    {
        [DataMember(Name = "isMuted")]
        public bool IsMuted { get; set; } = false;

        [DataMember(Name = "inputDelayMs")]
        public int InputDelayMs { get; set; } = 110;

        [DataMember(Name = "hudLocked")]
        public bool HudLocked { get; set; } = true;

        [DataMember(Name = "hudLeft", EmitDefaultValue = false)]
        public double? HudLeft { get; set; }

        [DataMember(Name = "hudTop", EmitDefaultValue = false)]
        public double? HudTop { get; set; }

        [DataMember(Name = "renewGraceSeconds")]
        public int RenewGraceSeconds { get; set; } = 5;

        [DataMember(Name = "autoRenewPainkiller")]
        public bool AutoRenewPainkiller { get; set; } = false;

        [DataMember(Name = "autoSwitchKeyboardLayout")]
        public bool AutoSwitchKeyboardLayout { get; set; } = true;
    }
}
