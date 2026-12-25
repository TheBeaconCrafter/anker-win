using AnkerWin.Core;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Data;

namespace AnkerWin;

/// <summary>Controls for one headset. Always redrawn from <see cref="Headset.State"/>, never the other way round.</summary>
public sealed partial class HeadsetView : UserControl
{
    private const int GainStepsPerDecibel = 10;
    private const int LowestVolumeLimit = 75;
    private const int VolumeLimitStep = 5;
    private const string HeadphonesGlyph = "\uE7F6";
    private const string EarGlyph = "\uF270";
    private const char BatteryGlyph = '\uEBA0';
    private const char ChargingBatteryGlyph = '\uEBAB';

    private static readonly EqualizerPreset CustomPreset =
        new(Equalizer.CustomPresetId, "Custom", [0, 0, 0, 0, 0, 0, 0, 0]);

    private readonly Slider[] _bandSliders = new Slider[Equalizer.BandCount];
    private HeadsetEntry? _entry;
    private Headset? _headset;
    // Set while controls are filled from state, so their change events are not taken for user input.
    private bool _refreshing;

    public HeadsetView()
    {
        InitializeComponent();
        CreateBandSliders();
    }

    /// <summary>The content may need a different height.</summary>
    public event Action? LayoutChanged;

    public event Action<string>? HeadsetPicked;

    public static int BatteryPercent(HeadsetState state) => Math.Clamp(state.BatteryLevel, 0, 5) * 20;

    public void Show(HeadsetEntry? entry, IReadOnlyList<HeadsetEntry> all)
    {
        if (_headset is not null && _headset != entry?.Headset)
        {
            _headset.Changed -= OnHeadsetChanged;
            _headset.UpdateFailed -= OnUpdateFailed;
        }

        var isNew = entry?.Headset is not null && entry.Headset != _headset;
        _entry = entry;
        _headset = entry?.Headset;
        if (entry is null || _headset is null) return;

        _refreshing = true;
        NameText.Text = entry.Name;
        NameText.Visibility = Visible(all.Count == 1);
        HeadsetPicker.Visibility = Visible(all.Count > 1);
        HeadsetPicker.ItemsSource = all.Select(h => h.Name).ToList();
        HeadsetPicker.Tag = all.Select(h => h.Id).ToList();
        HeadsetPicker.SelectedIndex = all.ToList().FindIndex(h => h.Id == entry.Id);
        _refreshing = false;

        if (isNew)
        {
            _headset.Changed += OnHeadsetChanged;
            _headset.UpdateFailed += OnUpdateFailed;
            ErrorBar.IsOpen = false;
            _refreshing = true;
            OptionPicker.ItemsSource = _headset.Protocol.NoiseCancellingOptions.ToList();
            PresetPicker.ItemsSource = _headset.Protocol.Presets.Append(CustomPreset).ToList();
            _refreshing = false;
        }

        Refresh();
    }

    public void ShowMainPage() => ShowPage(more: false);

    private void OnHeadsetChanged() => DispatcherQueue.TryEnqueue(Refresh);

    private void OnUpdateFailed(Exception exception) => DispatcherQueue.TryEnqueue(() =>
    {
        ErrorBar.IsOpen = true;
        LayoutChanged?.Invoke();
    });

    private void Edit(Func<HeadsetState, HeadsetState> edit)
    {
        if (_refreshing || _headset is null) return;
        ErrorBar.IsOpen = false;
        _ = _headset.UpdateAsync(edit);
        Refresh();
    }

    private void Refresh()
    {
        if (_headset is not { } headset || _entry is null) return;
        var state = headset.State;
        _refreshing = true;

        var percent = BatteryPercent(state);
        BatteryText.Text = $"{percent}%";
        BatteryIcon.Glyph = ((char)((state.IsCharging == true ? ChargingBatteryGlyph : BatteryGlyph) + percent / 10)).ToString();
        AutomationProperties.SetName(BatteryText, $"Battery {percent}%");

        RefreshNoiseControl(headset, state);
        RefreshEqualizer(headset, state);
        RefreshMoreSettings(state);

        _refreshing = false;
        LayoutChanged?.Invoke();
    }

    private void RefreshNoiseControl(Headset headset, HeadsetState state)
    {
        NoiseTile.IsChecked = state.Mode == AmbientMode.NoiseCancelling;
        NormalTile.IsChecked = state.Mode == AmbientMode.Normal;
        TransparencyTile.IsChecked = state.Mode == AmbientMode.Transparency;

        var option = headset.Protocol.NoiseCancellingOptions.FirstOrDefault(o => o.Id == state.NoiseCancellingOption);
        OptionRow.Visibility = Visible(state.Mode == AmbientMode.NoiseCancelling);
        OptionPicker.SelectedItem = option;

        var level = state.Mode switch
        {
            AmbientMode.NoiseCancelling when option?.HasLevel == true => state.NoiseCancellingLevel,
            AmbientMode.Transparency => state.TransparencyLevel,
            _ => null,
        };
        LevelRow.Visibility = Visible(level is not null);
        LevelIcon.Glyph = state.Mode == AmbientMode.Transparency ? EarGlyph : HeadphonesGlyph;
        AutomationProperties.SetName(LevelSlider, state.Mode == AmbientMode.Transparency ? "Transparency level" : "Noise cancelling level");
        if (level is { } value)
        {
            LevelSlider.Value = value;
            LevelText.Text = value.ToString();
        }

        WindRow.Visibility = Visible(state.WindNoiseReduction is not null && state.Mode != AmbientMode.Normal);
        WindSwitch.IsOn = state.WindNoiseReduction == true;
    }

    private void RefreshEqualizer(Headset headset, HeadsetState state)
    {
        // The headset ignores EQ changes while HearID is on.
        var hearIdOn = state.HearId?.Enabled == true;
        PresetPicker.IsEnabled = !hearIdOn;
        PresetPicker.SelectedItem = state.Equalizer.IsCustom
            ? CustomPreset
            : headset.Protocol.Presets.FirstOrDefault(p => p.Id == state.Equalizer.PresetId);
        for (var i = 0; i < _bandSliders.Length; i++)
        {
            _bandSliders[i].IsEnabled = !hearIdOn;
            _bandSliders[i].Value = state.Equalizer.Bands[i] / (double)GainStepsPerDecibel;
        }

        HearIdRow.Visibility = Visible(state.HearId?.HasMeasurement == true || hearIdOn);
        HearIdSwitch.IsOn = hearIdOn;
        HearIdText.Text = hearIdOn ? "Turn off to change the equalizer" : "Your personal hearing profile";
    }

    private void RefreshMoreSettings(HeadsetState state)
    {
        WearingRow.Visibility = Visible(state.AutoPlayPause is not null);
        WearingSwitch.IsOn = state.AutoPlayPause == true;
        PowerRow.Visibility = Visible(state.AutoPowerOff is not null);
        PowerPicker.SelectedIndex = state.AutoPowerOff is { Enabled: true } off ? off.DurationIndex + 1 : 0;
        LimitRow.Visibility = Visible(state.VolumeLimit is not null);
        LimitPicker.SelectedIndex = state.VolumeLimit is { Enabled: true } limit
            ? (limit.Decibels - LowestVolumeLimit) / VolumeLimitStep + 1
            : 0;
        VoiceRow.Visibility = Visible(state.VoicePrompt is not null);
        VoiceSwitch.IsOn = state.VoicePrompt == true;
        AlertRow.Visibility = Visible(state.BatteryAlert is not null);
        AlertSwitch.IsOn = state.BatteryAlert == true;
        AboutText.Text = $"Model {state.Model}, firmware {state.Firmware}";
    }

    private void CreateBandSliders()
    {
        const int maximumDecibels = Equalizer.MaximumGain / GainStepsPerDecibel;
        BandGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(120) });
        BandGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        for (var i = 0; i < _bandSliders.Length; i++)
        {
            var band = i;
            BandGrid.ColumnDefinitions.Add(new ColumnDefinition());
            var slider = new Slider
            {
                Orientation = Orientation.Vertical,
                Minimum = -maximumDecibels,
                Maximum = maximumDecibels,
                StepFrequency = 0.5,
                SmallChange = 0.5,
                LargeChange = 1,
                HorizontalAlignment = HorizontalAlignment.Center,
                ThumbToolTipValueConverter = new DecibelConverter(),
            };
            AutomationProperties.SetName(slider, $"{Equalizer.BandLabels[i]} hertz");
            slider.ValueChanged += (_, e) =>
                Edit(s => s with { Equalizer = s.Equalizer.WithBand(band, (int)Math.Round(e.NewValue * GainStepsPerDecibel)) });
            Grid.SetColumn(slider, i);
            BandGrid.Children.Add(slider);
            _bandSliders[i] = slider;

            var label = new TextBlock
            {
                Text = Equalizer.BandLabels[i],
                Style = (Style)Resources["Caption"],
                HorizontalAlignment = HorizontalAlignment.Center,
            };
            Grid.SetColumn(label, i);
            Grid.SetRow(label, 1);
            BandGrid.Children.Add(label);
        }
    }

    private void ShowPage(bool more)
    {
        if (more)
        {
            // Read each time, since the tray menu and Task Manager can change it too.
            _refreshing = true;
            StartupSwitch.IsOn = StartupRegistration.IsEnabled;
            _refreshing = false;
        }

        MainPage.Visibility = Visible(!more);
        MorePage.Visibility = Visible(more);
        LayoutChanged?.Invoke();
    }

    private void OnMoreSettings(object sender, RoutedEventArgs e)
    {
        ShowPage(more: true);
        BackButton.Focus(FocusState.Programmatic);
    }

    private void OnBack(object sender, RoutedEventArgs e) => ShowPage(more: false);

    private void OnHeadsetPicked(object sender, SelectionChangedEventArgs e)
    {
        if (!_refreshing && HeadsetPicker.SelectedIndex >= 0)
            HeadsetPicked?.Invoke(((List<string>)HeadsetPicker.Tag)[HeadsetPicker.SelectedIndex]);
    }

    private void OnModeTile(object sender, RoutedEventArgs e)
    {
        var mode = ReferenceEquals(sender, NoiseTile) ? AmbientMode.NoiseCancelling
            : ReferenceEquals(sender, TransparencyTile) ? AmbientMode.Transparency
            : AmbientMode.Normal;
        Edit(s => s with { Mode = mode });
    }

    private void OnOptionPicked(object sender, SelectionChangedEventArgs e)
    {
        if (OptionPicker.SelectedItem is NoiseCancellingOption option)
            Edit(s => s with { NoiseCancellingOption = option.Id });
    }

    private void OnLevelChanged(object sender, RangeBaseValueChangedEventArgs e)
    {
        var level = (int)e.NewValue;
        Edit(s => s.Mode == AmbientMode.Transparency
            ? s with { TransparencyLevel = level }
            : s with { NoiseCancellingLevel = level });
    }

    private void OnWindToggled(object sender, RoutedEventArgs e) =>
        Edit(s => s with { WindNoiseReduction = WindSwitch.IsOn });

    private void OnPresetPicked(object sender, SelectionChangedEventArgs e)
    {
        // Custom starts from the curve that is already showing.
        if (PresetPicker.SelectedItem is EqualizerPreset preset)
            Edit(s => s with
            {
                Equalizer = preset == CustomPreset
                    ? s.Equalizer with { PresetId = Equalizer.CustomPresetId }
                    : Equalizer.FromPreset(preset),
            });
    }

    private void OnHearIdToggled(object sender, RoutedEventArgs e) =>
        Edit(s => s with { HearId = s.HearId! with { Enabled = HearIdSwitch.IsOn } });

    private void OnWearingToggled(object sender, RoutedEventArgs e) =>
        Edit(s => s with { AutoPlayPause = WearingSwitch.IsOn });

    private void OnVoiceToggled(object sender, RoutedEventArgs e) =>
        Edit(s => s with { VoicePrompt = VoiceSwitch.IsOn });

    private void OnAlertToggled(object sender, RoutedEventArgs e) =>
        Edit(s => s with { BatteryAlert = AlertSwitch.IsOn });

    private void OnStartupToggled(object sender, RoutedEventArgs e)
    {
        if (!_refreshing) StartupRegistration.IsEnabled = StartupSwitch.IsOn;
    }

    private void OnPowerPicked(object sender, SelectionChangedEventArgs e)
    {
        var index = PowerPicker.SelectedIndex;
        if (index < 0) return;
        Edit(s => s with
        {
            AutoPowerOff = index == 0 ? s.AutoPowerOff!.Value with { Enabled = false } : new AutoPowerOff(true, (byte)(index - 1)),
        });
    }

    private void OnLimitPicked(object sender, SelectionChangedEventArgs e)
    {
        var index = LimitPicker.SelectedIndex;
        if (index < 0) return;
        Edit(s => s with
        {
            VolumeLimit = index == 0
                ? s.VolumeLimit!.Value with { Enabled = false }
                : new VolumeLimit(true, (byte)(LowestVolumeLimit + (index - 1) * VolumeLimitStep)),
        });
    }

    private static Visibility Visible(bool visible) => visible ? Visibility.Visible : Visibility.Collapsed;

    private sealed partial class DecibelConverter : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, string language) => $"{(double)value:+0.0;-0.0;0} dB";

        public object ConvertBack(object value, Type targetType, object parameter, string language) => throw new NotSupportedException();
    }
}
