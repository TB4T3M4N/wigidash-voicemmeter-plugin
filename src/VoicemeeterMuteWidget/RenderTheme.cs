using System;
using System.Drawing;
using WigiDashWidgetFramework;

namespace VoicemeeterMuteWidget
{
    /// <summary>
    /// Immutable snapshot of the colors and fonts used to draw the widget.
    /// Built from the WigiDash global theme (IWidgetManager.GlobalWidgetTheme) or from the
    /// user's custom colors. Only plain values are kept (colors and font family names), so the
    /// Voicemeeter worker thread can draw without touching Font objects owned by WigiDash Manager.
    /// </summary>
    internal sealed class RenderTheme
    {
        // Built-in look (used when "Use global theme" is off and nothing custom is set,
        // and as a fallback when the Manager theme is not available).
        public static readonly Color BuiltInBackColor = Color.FromArgb(40, 40, 40);
        public static readonly Color BuiltInForeColor = Color.FromArgb(235, 235, 235);
        public const string BuiltInFontName = "Segoe UI";
        public const int BuiltInCornerRadius = 15;  // same default as WidgetTheme.CornerRadius

        public Color BackColor { get; }
        public Color ForeColor { get; }
        public string LabelFontName { get; }   // theme PrimaryFont family
        public string StatusFontName { get; }  // theme SecondaryFont family
        public int CornerRadius { get; }

        public RenderTheme(Color backColor, Color foreColor, string labelFontName, string statusFontName, int cornerRadius)
        {
            BackColor = Color.FromArgb(255, backColor);
            ForeColor = Color.FromArgb(255, foreColor);
            LabelFontName = string.IsNullOrWhiteSpace(labelFontName) ? BuiltInFontName : labelFontName;
            StatusFontName = string.IsNullOrWhiteSpace(statusFontName) ? LabelFontName : statusFontName;
            CornerRadius = Math.Max(0, cornerRadius);
        }

        public static readonly RenderTheme BuiltIn =
            new RenderTheme(BuiltInBackColor, BuiltInForeColor, BuiltInFontName, BuiltInFontName, BuiltInCornerRadius);

        /// <summary>
        /// Read the Manager's global theme. Uses only the members the official samples use
        /// (PrimaryBgColor, PrimaryFgColor, PrimaryFont, SecondaryFont) plus CornerRadius.
        /// </summary>
        public static RenderTheme FromGlobal(IWidgetManager manager)
        {
            try
            {
                WidgetTheme t = manager?.GlobalWidgetTheme;
                if (t == null) return BuiltIn;
                return new RenderTheme(
                    t.PrimaryBgColor,
                    t.PrimaryFgColor,
                    FamilyName(t.PrimaryFont),
                    FamilyName(t.SecondaryFont),
                    t.CornerRadius);
            }
            catch
            {
                return BuiltIn;
            }
        }

        public static RenderTheme FromSettings(WidgetSettings s, IWidgetManager manager)
        {
            if (s == null || s.UseGlobalTheme) return FromGlobal(manager);
            int radius = BuiltInCornerRadius;
            try { if (manager?.GlobalWidgetTheme != null) radius = manager.GlobalWidgetTheme.CornerRadius; } catch { }
            return new RenderTheme(s.UserBackColor, s.UserForeColor, s.UserFontName, s.UserFontName, radius);
        }

        private static string FamilyName(Font f)
        {
            try { return f?.FontFamily?.Name; }
            catch { return null; }
        }
    }
}
