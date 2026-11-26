using System;
using System.Drawing;
using System.Windows.Controls;
using WigiDashWidgetFramework;
using WigiDashWidgetFramework.WidgetUtility;

namespace VoicemeeterMuteWidget
{
    /// <summary>
    /// One widget on a WigiDash page. It never calls the Voicemeeter API itself: it reads the
    /// shared <see cref="VoicemeeterClient"/> state and queues toggles to it.
    /// </summary>
    public class MuteWidgetInstance : IWidgetInstance
    {
        private readonly MuteWidgetServer _parent;
        private readonly object _drawGate = new object();
        private readonly object _settingsGate = new object();
        private VoicemeeterClient _client;
        private WidgetSettings _settings;
        private TargetKey _watchedKey;
        private volatile bool _sleeping;
        private bool _disposed;
        private VisualState? _lastDrawnState;
        private string _lastDrawnLabel;
        private volatile RenderTheme _theme = RenderTheme.BuiltIn;
        private bool _themeSubscribed;

        public MuteWidgetInstance(MuteWidgetServer parent, WidgetSize widgetSize, Guid instanceGuid)
        {
            _parent = parent;
            WidgetSize = widgetSize;
            Guid = instanceGuid;

            _settings = LoadSettings();
            _theme = RenderTheme.FromSettings(_settings, _parent.WidgetManager);

            // Same pattern as ClockWidget / PictureWidget: redraw when the Manager's global theme changes.
            if (_parent.WidgetManager != null)
            {
                _parent.WidgetManager.GlobalThemeUpdated += OnGlobalThemeUpdated;
                _themeSubscribed = true;
            }

            _client = VoicemeeterClient.Acquire();
            _watchedKey = _settings.Target;
            _client.Watch(_watchedKey);
            _client.StateChanged += OnClientStateChanged;

            Redraw(force: true);
        }

        // ---- IWidgetInstance ----
        public IWidgetObject WidgetObject => _parent;
        public Guid Guid { get; }
        public WidgetSize WidgetSize { get; }

        public event WidgetUpdatedEventHandler WidgetUpdated;

        public void RequestUpdate() => Redraw(force: true);

        public void ClickEvent(ClickType click_type, int x, int y)
        {
            if (click_type != ClickType.Single) return;
            VoicemeeterClient client = _client;
            if (client == null || client.Connection != ConnectionState.Connected) return;

            TargetKey key;
            lock (_settingsGate) key = _settings.Target;
            client.RequestToggle(key);
        }

        public UserControl GetSettingsControl() => new SettingsControl(this);

        public void EnterSleep() => _sleeping = true;

        public void ExitSleep()
        {
            _sleeping = false;
            Redraw(force: true);
        }

        public void Dispose()
        {
            VoicemeeterClient client;
            lock (_settingsGate)
            {
                if (_disposed) return;
                _disposed = true;
                client = _client;
                _client = null;
            }

            if (_themeSubscribed && _parent.WidgetManager != null)
            {
                try { _parent.WidgetManager.GlobalThemeUpdated -= OnGlobalThemeUpdated; } catch { }
                _themeSubscribed = false;
            }

            if (client != null)
            {
                client.StateChanged -= OnClientStateChanged;
                client.Unwatch(_watchedKey);
                VoicemeeterClient.Release(client); // last instance: worker logs out and stops
            }
        }

        // ---- Settings (used by SettingsControl) ----
        internal WidgetSettings GetSettingsCopy()
        {
            lock (_settingsGate) return _settings.Clone();
        }

        internal void ApplySettings(WidgetSettings newSettings)
        {
            if (newSettings == null) return;
            newSettings.StripIndex = WidgetSettings.Clamp(newSettings.StripIndex, WidgetSettings.MaxStripIndex);
            newSettings.MacroButtonIndex = WidgetSettings.Clamp(newSettings.MacroButtonIndex, WidgetSettings.MaxMacroButtonIndex);

            VoicemeeterClient client;
            TargetKey oldKey, newKey;
            lock (_settingsGate)
            {
                if (_disposed) return;
                oldKey = _watchedKey;
                newKey = newSettings.Target;
                _settings = newSettings.Clone();
                _watchedKey = newKey;
                client = _client;
            }
            _theme = RenderTheme.FromSettings(newSettings, _parent.WidgetManager);

            if (client != null && !oldKey.Equals(newKey))
            {
                client.Watch(newKey);
                client.Unwatch(oldKey);
            }

            SaveSettings(newSettings);
            Redraw(force: true);
        }

        internal string ConnectionDescription()
        {
            VoicemeeterClient client = _client;
            if (client == null) return "Stopped";
            string error = client.LastError;
            switch (client.Connection)
            {
                case ConnectionState.Connected: return "Connected to Voicemeeter.";
                case ConnectionState.NotRunning: return "Voicemeeter is not running. The widget tries again automatically." + (error != null ? " (" + error + ")" : "");
                case ConnectionState.NotInstalled: return "Voicemeeter Remote DLL not found. " + (error ?? "");
                default: return "Connecting...";
            }
        }

        internal event Action ConnectionChanged;

        private WidgetSettings LoadSettings()
        {
            var s = new WidgetSettings();
            IWidgetManager mgr = _parent.WidgetManager;
            if (mgr == null) return s;

            if (mgr.LoadSetting(this, WidgetSettings.KeyMode, out string mode))
                s.Mode = string.Equals(mode, nameof(TargetKind.MacroButton), StringComparison.OrdinalIgnoreCase) ? TargetKind.MacroButton : TargetKind.Strip;
            if (mgr.LoadSetting(this, WidgetSettings.KeyStripIndex, out string strip))
                s.StripIndex = WidgetSettings.ParseInt(strip, 0, WidgetSettings.MaxStripIndex);
            if (mgr.LoadSetting(this, WidgetSettings.KeyButtonIndex, out string button))
                s.MacroButtonIndex = WidgetSettings.ParseInt(button, 0, WidgetSettings.MaxMacroButtonIndex);
            if (mgr.LoadSetting(this, WidgetSettings.KeyLabel, out string label))
                s.Label = label ?? "";
            if (mgr.LoadSetting(this, WidgetSettings.KeyButtonOnMeansMuted, out string onMuted) && bool.TryParse(onMuted, out bool b))
                s.ButtonOnMeansMuted = b;

            // "Use global theme" is on by default (the user asked for it). Note: the official samples
            // use IWidgetManager.PreferGlobalTheme as the default instead.
            if (mgr.LoadSetting(this, WidgetSettings.KeyUseGlobalTheme, out string useGlobal) && bool.TryParse(useGlobal, out bool g))
                s.UseGlobalTheme = g;
            if (mgr.LoadSetting(this, WidgetSettings.KeyUserBackColor, out string back) && TryParseColor(back, out Color bc))
                s.UserBackColor = bc;
            if (mgr.LoadSetting(this, WidgetSettings.KeyUserForeColor, out string fore) && TryParseColor(fore, out Color fc))
                s.UserForeColor = fc;
            if (mgr.LoadSetting(this, WidgetSettings.KeyUserFontName, out string font) && !string.IsNullOrWhiteSpace(font))
                s.UserFontName = font;
            return s;
        }

        private void SaveSettings(WidgetSettings s)
        {
            IWidgetManager mgr = _parent.WidgetManager;
            if (mgr == null) return;
            mgr.StoreSetting(this, WidgetSettings.KeyMode, s.Mode.ToString());
            mgr.StoreSetting(this, WidgetSettings.KeyStripIndex, s.StripIndex.ToString(System.Globalization.CultureInfo.InvariantCulture));
            mgr.StoreSetting(this, WidgetSettings.KeyButtonIndex, s.MacroButtonIndex.ToString(System.Globalization.CultureInfo.InvariantCulture));
            mgr.StoreSetting(this, WidgetSettings.KeyLabel, s.Label ?? "");
            mgr.StoreSetting(this, WidgetSettings.KeyButtonOnMeansMuted, s.ButtonOnMeansMuted.ToString());
            mgr.StoreSetting(this, WidgetSettings.KeyUseGlobalTheme, s.UseGlobalTheme.ToString());
            mgr.StoreSetting(this, WidgetSettings.KeyUserBackColor, ColorTranslator.ToHtml(s.UserBackColor));
            mgr.StoreSetting(this, WidgetSettings.KeyUserForeColor, ColorTranslator.ToHtml(s.UserForeColor));
            mgr.StoreSetting(this, WidgetSettings.KeyUserFontName, s.UserFontName ?? "");
        }

        private static bool TryParseColor(string html, out Color color)
        {
            color = Color.Empty;
            if (string.IsNullOrWhiteSpace(html)) return false;
            try
            {
                color = ColorTranslator.FromHtml(html);
                return true;
            }
            catch
            {
                return false;
            }
        }

        private void OnGlobalThemeUpdated()
        {
            WidgetSettings s;
            lock (_settingsGate)
            {
                if (_disposed) return;
                s = _settings;
            }
            _theme = RenderTheme.FromSettings(s, _parent.WidgetManager);
            Redraw(force: true);
        }

        // ---- Drawing ----
        private void OnClientStateChanged()
        {
            ConnectionChanged?.Invoke();
            Redraw(force: false);
        }

        private VisualState CurrentVisualState(out string label)
        {
            WidgetSettings s;
            lock (_settingsGate) s = _settings;
            label = s.DisplayLabel;

            VoicemeeterClient client = _client;
            if (client == null) return VisualState.NotRunning;

            switch (client.Connection)
            {
                case ConnectionState.NotInstalled: return VisualState.NotInstalled;
                case ConnectionState.NotRunning: return VisualState.NotRunning;
                case ConnectionState.Starting: return VisualState.Waiting;
            }

            TargetStatus status = client.GetStatus(s.Target);
            if (!status.Known) return VisualState.Waiting;
            if (!status.Valid) return VisualState.Invalid;

            bool muted = s.Mode == TargetKind.Strip
                ? status.On
                : (s.ButtonOnMeansMuted ? status.On : !status.On);
            return muted ? VisualState.Muted : VisualState.Live;
        }

        private void Redraw(bool force)
        {
            if (_sleeping && !force) return;

            // Same idea as the ClockWidget sample (mutex with a 1 s timeout): never block forever,
            // because the WidgetUpdated handler can wait for the UI thread.
            if (!System.Threading.Monitor.TryEnter(_drawGate, 1000)) return;
            try
            {
                VisualState state = CurrentVisualState(out string label);
                if (!force && _lastDrawnState == state && _lastDrawnLabel == label) return;

                Size size = WidgetSize.ToSize();
                using (Bitmap bmp = MuteRenderer.Render(size, state, label, _theme))
                {
                    var e = new WidgetUpdatedEventArgs
                    {
                        WidgetBitmap = bmp, // the setter makes its own copy
                        WaitMax = 1000
                    };
                    WidgetUpdated?.Invoke(this, e);
                }

                _lastDrawnState = state;
                _lastDrawnLabel = label;
            }
            finally
            {
                System.Threading.Monitor.Exit(_drawGate);
            }
        }
    }
}
