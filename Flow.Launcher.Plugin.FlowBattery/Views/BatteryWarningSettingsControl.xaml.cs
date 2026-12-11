using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;

namespace Flow.Launcher.Plugin.FlowBattery.Views;

public partial class BatteryWarningSettingsControl : UserControl
{
    private readonly BatteryWarningSettings _settings;
    private readonly Action _apply;
    private readonly Action _save;
    private (bool LowEnabled, int LowThreshold, bool HighEnabled, int HighThreshold) _savedSettings;

    private (bool, int, bool, int) CurrentSettings =>
        (_settings.LowEnabled, _settings.LowThreshold, _settings.HighEnabled, _settings.HighThreshold);

    internal BatteryWarningSettingsControl(BatteryWarningSettings settings, Action apply, Action save)
    {
        InitializeComponent();
        _settings = settings;
        _apply = apply;
        _save = save;
        _savedSettings = CurrentSettings;

        LowToggle.IsChecked = settings.LowEnabled;
        HighToggle.IsChecked = settings.HighEnabled;
        LowSlider.Value = settings.LowThreshold;
        HighSlider.Value = settings.HighThreshold;

        LowToggle.Checked += OnToggleChanged;
        LowToggle.Unchecked += OnToggleChanged;
        HighToggle.Checked += OnToggleChanged;
        HighToggle.Unchecked += OnToggleChanged;

        foreach (Slider slider in new[] { LowSlider, HighSlider })
        {
            slider.ValueChanged += OnSliderChanged;
            slider.PreviewKeyUp += OnSliderKeyUp;
            slider.LostKeyboardFocus += OnInputCompleted;
            slider.AddHandler(MouseLeftButtonUpEvent, new MouseButtonEventHandler(OnInputCompleted), true);
        }

        AddHandler(Thumb.DragCompletedEvent, new DragCompletedEventHandler(OnInputCompleted), true);
        Unloaded += OnInputCompleted;
    }

    private void OnToggleChanged(object sender, RoutedEventArgs args)
    {
        _settings.LowEnabled = LowToggle.IsChecked == true;
        _settings.HighEnabled = HighToggle.IsChecked == true;
        _apply();
        SaveIfChanged();
    }

    private void OnSliderChanged(object sender, RoutedPropertyChangedEventArgs<double> args)
    {
        _settings.LowThreshold = (int)LowSlider.Value;
        _settings.HighThreshold = (int)HighSlider.Value;
        _apply();
    }

    private void OnSliderKeyUp(object sender, KeyEventArgs args)
    {
        if (args.Key is Key.Left or Key.Right or Key.Up or Key.Down or Key.PageUp or Key.PageDown or Key.Home or Key.End)
            SaveIfChanged();
    }

    private void OnInputCompleted(object sender, RoutedEventArgs args) => SaveIfChanged();

    private void SaveIfChanged()
    {
        var current = CurrentSettings;
        if (_savedSettings == current)
            return;

        _save();
        _savedSettings = current;
    }
}
