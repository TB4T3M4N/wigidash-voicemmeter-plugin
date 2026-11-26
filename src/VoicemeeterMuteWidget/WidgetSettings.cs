using System;
using System.Globalization;

namespace VoicemeeterMuteWidget
{
    /// <summary>User settings of one widget instance. Stored with IWidgetManager.StoreSetting.</summary>
    internal sealed class WidgetSettings
    {
        public const int MaxStripIndex = 7;         // Voicemeeter Potato: 8 input strips (0-4 hardware, 5-7 virtual)
        public const int MaxMacroButtonIndex = 79;  // Macro Buttons: 0-79

        public const string KeyMode = "Mode";
        public const string KeyStripIndex = "StripIndex";
        public const string KeyButtonIndex = "MacroButtonIndex";
        public const string KeyLabel = "Label";
        public const string KeyButtonOnMeansMuted = "ButtonOnMeansMuted";

        public TargetKind Mode { get; set; } = TargetKind.Strip;
        public int StripIndex { get; set; } = 0;
        public int MacroButtonIndex { get; set; } = 0;
        public string Label { get; set; } = "";

        /// <summary>Macro Button mode only: true = button ON shows "muted" (red).</summary>
        public bool ButtonOnMeansMuted { get; set; } = true;

        public TargetKey Target => Mode == TargetKind.Strip
            ? new TargetKey(TargetKind.Strip, StripIndex)
            : new TargetKey(TargetKind.MacroButton, MacroButtonIndex);

        public string DisplayLabel
        {
            get
            {
                if (!string.IsNullOrWhiteSpace(Label)) return Label.Trim();
                return Mode == TargetKind.Strip ? "Strip " + StripIndex : "Button " + MacroButtonIndex;
            }
        }

        public WidgetSettings Clone() => (WidgetSettings)MemberwiseClone();

        public static int Clamp(int value, int max) => Math.Max(0, Math.Min(max, value));

        public static int ParseInt(string s, int fallback, int max)
            => int.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out int v) ? Clamp(v, max) : fallback;
    }
}
