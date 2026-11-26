using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;

namespace VoicemeeterMuteWidget
{
    internal enum VisualState
    {
        Live,        // green mic
        Muted,       // red mic with slash
        NotRunning,  // grey: Voicemeeter not running (retrying)
        NotInstalled,// grey: Voicemeeter Remote DLL not found (retrying)
        Invalid,     // grey: strip / button not available in this Voicemeeter edition
        Waiting      // grey: connected, first value not read yet
    }

    /// <summary>
    /// Draws the widget bitmap with GDI+. No Voicemeeter calls here.
    ///
    /// Color rules:
    ///  - Background, label text and fonts come from the <see cref="RenderTheme"/>
    ///    (the WigiDash global theme by default).
    ///  - The state accent (mic glyph, ring, status word, light background tint) is fixed:
    ///    green = live, red = muted. The WigiDash theme has no "accent" member, and a theme
    ///    color could be red or green itself, so fixed accents keep the state readable with
    ///    any theme.
    ///  - "Not running" uses a neutral grey made from the theme (50 % foreground over
    ///    background), so it always has contrast with the theme background.
    /// </summary>
    internal static class MuteRenderer
    {
        public static readonly Color LiveColor = Color.FromArgb(46, 204, 113);
        public static readonly Color MutedColor = Color.FromArgb(231, 60, 50);
        private const float StateTint = 0.16f; // how much of the accent goes into the background

        public static Bitmap Render(Size size, VisualState state, string label)
            => Render(size, state, label, RenderTheme.BuiltIn);

        public static Bitmap Render(Size size, VisualState state, string label, RenderTheme theme)
        {
            theme ??= RenderTheme.BuiltIn;
            int w = Math.Max(1, size.Width);
            int h = Math.Max(1, size.Height);
            var bmp = new Bitmap(w, h);

            using (Graphics g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
                g.Clear(theme.BackColor);

                Color accent = AccentColor(state, theme);
                Color back = (state == VisualState.Live || state == VisualState.Muted)
                    ? Blend(theme.BackColor, accent, StateTint)
                    : theme.BackColor;
                string status = StatusText(state);

                // Card with an accent ring. Corner radius from the theme.
                float border = Math.Max(3f, Math.Min(w, h) * 0.035f);
                RectangleF card = new RectangleF(border / 2f, border / 2f, w - border, h - border);
                float radius = Math.Min(theme.CornerRadius, Math.Min(w, h) / 2f);
                using (GraphicsPath path = RoundedRect(card, radius))
                using (var backBrush = new SolidBrush(back))
                using (var borderPen = new Pen(accent, border))
                {
                    g.FillPath(backBrush, path);
                    g.DrawPath(borderPen, path);
                }

                // Text area at the bottom: label line + status line.
                float textBlock = h * 0.34f;
                RectangleF iconArea = new RectangleF(0, h * 0.06f, w, h - textBlock - h * 0.06f);
                DrawMic(g, iconArea, accent, back, state);

                float labelSize = Math.Max(8f, Math.Min(h * 0.11f, w * 0.10f));
                float statusSize = Math.Max(7f, labelSize * 0.80f);
                if (state == VisualState.NotRunning || state == VisualState.NotInstalled || state == VisualState.Invalid)
                    statusSize = Math.Max(7f, Math.Min(statusSize, w / (float)Math.Max(1, status.Length) * 1.55f));

                using (var fmt = new StringFormat
                       {
                           Alignment = StringAlignment.Center,
                           LineAlignment = StringAlignment.Center,
                           Trimming = StringTrimming.EllipsisCharacter,
                           FormatFlags = StringFormatFlags.NoWrap
                       })
                using (Font labelFont = CreateFont(theme.LabelFontName, labelSize))
                using (Font statusFont = CreateFont(theme.StatusFontName, statusSize))
                using (var textBrush = new SolidBrush(theme.ForeColor))
                using (var statusBrush = new SolidBrush(accent))
                {
                    float top = h - textBlock;
                    float pad = border * 2f;
                    var labelRect = new RectangleF(pad, top, w - 2 * pad, textBlock * 0.48f);
                    var statusRect = new RectangleF(pad, top + textBlock * 0.42f, w - 2 * pad, textBlock * 0.48f);
                    g.DrawString(label ?? "", labelFont, textBrush, labelRect, fmt);
                    g.DrawString(status, statusFont, statusBrush, statusRect, fmt);
                }
            }

            return bmp;
        }

        public static string StatusText(VisualState state)
        {
            switch (state)
            {
                case VisualState.Live: return "LIVE";
                case VisualState.Muted: return "MUTED";
                case VisualState.NotRunning: return "Voicemeeter not running";
                case VisualState.NotInstalled: return "Voicemeeter not found";
                case VisualState.Invalid: return "Not available";
                default: return "Connecting...";
            }
        }

        private static Color AccentColor(VisualState state, RenderTheme theme)
        {
            switch (state)
            {
                case VisualState.Live: return LiveColor;
                case VisualState.Muted: return MutedColor;
                default: return Blend(theme.BackColor, theme.ForeColor, 0.5f); // neutral grey from the theme
            }
        }

        /// <summary>a + (b - a) * t, per channel.</summary>
        internal static Color Blend(Color a, Color b, float t)
        {
            t = Math.Max(0f, Math.Min(1f, t));
            return Color.FromArgb(
                (int)Math.Round(a.R + (b.R - a.R) * t),
                (int)Math.Round(a.G + (b.G - a.G) * t),
                (int)Math.Round(a.B + (b.B - a.B) * t));
        }

        /// <summary>
        /// Font from a family name, with our own pixel size (as ClockWidget does with the theme
        /// font family). Bold if the family has it. Falls back to Segoe UI, then to the default font.
        /// </summary>
        internal static Font CreateFont(string familyName, float pixelSize)
        {
            foreach (string name in new[] { familyName, RenderTheme.BuiltInFontName })
            {
                if (string.IsNullOrWhiteSpace(name)) continue;
                try
                {
                    FontStyle style;
                    using (var family = new FontFamily(name)) // throws ArgumentException if not installed
                    {
                        style = family.IsStyleAvailable(FontStyle.Bold) ? FontStyle.Bold
                            : family.IsStyleAvailable(FontStyle.Regular) ? FontStyle.Regular
                            : FontStyle.Italic;
                    }
                    return new Font(name, pixelSize, style, GraphicsUnit.Pixel);
                }
                catch (ArgumentException)
                {
                    // Font family not installed: try the next one.
                }
            }
            return new Font(FontFamily.GenericSansSerif, pixelSize, FontStyle.Regular, GraphicsUnit.Pixel);
        }

        /// <summary>Microphone glyph: capsule, holder arc, stem and base. Muted adds a slash.</summary>
        private static void DrawMic(Graphics g, RectangleF area, Color fg, Color back, VisualState state)
        {
            float s = Math.Min(area.Width, area.Height) * 0.92f; // glyph box size
            if (s < 8) return;
            float cx = area.X + area.Width / 2f;
            float top = area.Y + (area.Height - s) / 2f;
            float stroke = Math.Max(2f, s * 0.075f);

            // Capsule
            float capW = s * 0.34f;
            float capH = s * 0.52f;
            var capsule = new RectangleF(cx - capW / 2f, top + s * 0.04f, capW, capH);

            // Holder arc (lower half of an ellipse around the capsule)
            float arcW = s * 0.56f;
            float arcH = s * 0.50f;
            var arcRect = new RectangleF(cx - arcW / 2f, capsule.Bottom - arcH * 0.72f, arcW, arcH);
            float arcBottom = arcRect.Bottom;

            float stemBottom = top + s * 0.94f;
            float baseHalf = s * 0.18f;

            using (var brush = new SolidBrush(fg))
            using (var pen = new Pen(fg, stroke) { StartCap = LineCap.Round, EndCap = LineCap.Round })
            using (GraphicsPath capPath = RoundedRect(capsule, capW / 2f))
            {
                g.FillPath(brush, capPath);
                g.DrawArc(pen, arcRect, 0f, 180f);
                g.DrawLine(pen, cx, arcBottom, cx, stemBottom);
                g.DrawLine(pen, cx - baseHalf, stemBottom, cx + baseHalf, stemBottom);
            }

            if (state == VisualState.Muted || state == VisualState.NotRunning || state == VisualState.NotInstalled || state == VisualState.Invalid)
            {
                // Slash with a background-colored outline so it reads clearly over the mic.
                float x1 = cx - s * 0.36f, y1 = top + s * 0.06f;
                float x2 = cx + s * 0.36f, y2 = top + s * 0.90f;
                using (var outline = new Pen(back, stroke * 2.6f) { StartCap = LineCap.Round, EndCap = LineCap.Round })
                using (var slash = new Pen(fg, stroke * 1.1f) { StartCap = LineCap.Round, EndCap = LineCap.Round })
                {
                    g.DrawLine(outline, x1, y1, x2, y2);
                    g.DrawLine(slash, x1, y1, x2, y2);
                }
            }
        }

        private static GraphicsPath RoundedRect(RectangleF r, float radius)
        {
            var path = new GraphicsPath();
            float d = Math.Max(0.1f, Math.Min(radius * 2f, Math.Min(r.Width, r.Height)));
            path.AddArc(r.X, r.Y, d, d, 180, 90);
            path.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            path.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            path.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            path.CloseFigure();
            return path;
        }
    }
}
