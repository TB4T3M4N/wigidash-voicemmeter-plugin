using System;
using System.Windows;
using System.Windows.Controls;

namespace VoicemeeterMuteWidget
{
    /// <summary>
    /// Settings panel shown by WigiDash Manager (IWidgetInstance.GetSettingsControl).
    /// Built in code (no XAML) to keep the project small. Changes apply at once.
    /// </summary>
    public class SettingsControl : UserControl
    {
        private static readonly string[] PotatoStripNames =
        {
            "Hardware input 1", "Hardware input 2", "Hardware input 3", "Hardware input 4", "Hardware input 5",
            "Virtual input 1 (VAIO)", "Virtual input 2 (AUX)", "Virtual input 3 (VAIO3)"
        };

        private readonly MuteWidgetInstance _instance;
        private readonly RadioButton _stripMode;
        private readonly RadioButton _buttonMode;
        private readonly ComboBox _stripCombo;
        private readonly ComboBox _buttonCombo;
        private readonly CheckBox _onMeansMuted;
        private readonly TextBox _labelBox;
        private readonly TextBlock _statusText;
        private readonly StackPanel _stripPanel;
        private readonly StackPanel _buttonPanel;
        private bool _loading;

        public SettingsControl(MuteWidgetInstance instance)
        {
            _instance = instance;
            _loading = true;

            // No hard-coded colors: the panel inherits the WigiDash Manager theme (as the official samples do).
            var root = new StackPanel { Margin = new Thickness(10, 25, 10, 10) };

            root.Children.Add(Header("Voicemeeter Mute"));

            // Mode
            root.Children.Add(SubHeader("Follow"));
            _stripMode = new RadioButton { Content = "Strip mute (Strip[n].Mute)", GroupName = "vmMode", Margin = new Thickness(0, 2, 0, 2) };
            _buttonMode = new RadioButton { Content = "Macro Button status", GroupName = "vmMode", Margin = new Thickness(0, 2, 0, 8) };
            root.Children.Add(_stripMode);
            root.Children.Add(_buttonMode);

            // Strip
            _stripPanel = new StackPanel();
            _stripPanel.Children.Add(SubHeader("Strip (0-7)"));
            _stripCombo = new ComboBox { HorizontalAlignment = HorizontalAlignment.Stretch, Margin = new Thickness(0, 0, 0, 8) };
            for (int i = 0; i <= WidgetSettings.MaxStripIndex; i++)
                _stripCombo.Items.Add(i + "  -  " + PotatoStripNames[i]);
            _stripPanel.Children.Add(_stripCombo);
            root.Children.Add(_stripPanel);

            // Macro Button
            _buttonPanel = new StackPanel();
            _buttonPanel.Children.Add(SubHeader("Macro Button (0-79)"));
            _buttonCombo = new ComboBox { HorizontalAlignment = HorizontalAlignment.Stretch, Margin = new Thickness(0, 0, 0, 4) };
            for (int i = 0; i <= WidgetSettings.MaxMacroButtonIndex; i++)
                _buttonCombo.Items.Add("Button " + i);
            _buttonPanel.Children.Add(_buttonCombo);
            _onMeansMuted = new CheckBox { Content = "Button ON means muted (red)", Margin = new Thickness(0, 4, 0, 4) };
            _buttonPanel.Children.Add(_onMeansMuted);
            _buttonPanel.Children.Add(new TextBlock
            {
                Text = "Use a \"2 Position\" Macro Button. A tap sets the button ON or OFF and runs its ON or OFF request.",
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 0, 0, 8),
                Opacity = 0.7,
                FontSize = 10
            });
            root.Children.Add(_buttonPanel);

            // Label
            root.Children.Add(SubHeader("Label (optional)"));
            _labelBox = new TextBox { HorizontalAlignment = HorizontalAlignment.Stretch, Margin = new Thickness(0, 0, 0, 12) };
            root.Children.Add(_labelBox);

            // Status
            root.Children.Add(SubHeader("Status"));
            _statusText = new TextBlock { TextWrapping = TextWrapping.Wrap };
            root.Children.Add(_statusText);

            Content = new ScrollViewer { Content = root, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };

            // Load current values
            WidgetSettings s = _instance.GetSettingsCopy();
            _stripMode.IsChecked = s.Mode == TargetKind.Strip;
            _buttonMode.IsChecked = s.Mode == TargetKind.MacroButton;
            _stripCombo.SelectedIndex = s.StripIndex;
            _buttonCombo.SelectedIndex = s.MacroButtonIndex;
            _onMeansMuted.IsChecked = s.ButtonOnMeansMuted;
            _labelBox.Text = s.Label ?? "";
            UpdateModeVisibility();
            UpdateStatus();
            _loading = false;

            // Events
            _stripMode.Checked += (o, e) => OnChanged();
            _buttonMode.Checked += (o, e) => OnChanged();
            _stripCombo.SelectionChanged += (o, e) => OnChanged();
            _buttonCombo.SelectionChanged += (o, e) => OnChanged();
            _onMeansMuted.Click += (o, e) => OnChanged();
            _labelBox.TextChanged += (o, e) => OnChanged();

            _instance.ConnectionChanged += OnConnectionChanged;
            Unloaded += (o, e) => _instance.ConnectionChanged -= OnConnectionChanged;
        }

        private void OnChanged()
        {
            if (_loading) return;
            var s = new WidgetSettings
            {
                Mode = _buttonMode.IsChecked == true ? TargetKind.MacroButton : TargetKind.Strip,
                StripIndex = Math.Max(0, _stripCombo.SelectedIndex),
                MacroButtonIndex = Math.Max(0, _buttonCombo.SelectedIndex),
                ButtonOnMeansMuted = _onMeansMuted.IsChecked == true,
                Label = _labelBox.Text ?? ""
            };
            UpdateModeVisibility();
            _instance.ApplySettings(s);
        }

        private void UpdateModeVisibility()
        {
            bool button = _buttonMode.IsChecked == true;
            _stripPanel.Visibility = button ? Visibility.Collapsed : Visibility.Visible;
            _buttonPanel.Visibility = button ? Visibility.Visible : Visibility.Collapsed;
        }

        private void OnConnectionChanged()
        {
            // Raised on the Voicemeeter worker thread. Do not block it.
            Dispatcher.BeginInvoke(new Action(UpdateStatus));
        }

        private void UpdateStatus() => _statusText.Text = _instance.ConnectionDescription();

        private static TextBlock Header(string text) => new TextBlock
        {
            Text = text,
            FontSize = 16,
            FontWeight = FontWeights.Bold,
            Margin = new Thickness(0, 0, 0, 10)
        };

        private static TextBlock SubHeader(string text) => new TextBlock
        {
            Text = text,
            FontWeight = FontWeights.SemiBold,
            Margin = new Thickness(0, 4, 0, 4)
        };
    }
}
