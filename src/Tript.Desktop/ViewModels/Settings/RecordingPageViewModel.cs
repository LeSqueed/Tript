// SPDX-License-Identifier: GPL-2.0-or-later
// Copyright (c) 2026 LeSqueed and the Tript contributors

using System.Text.Json.Nodes;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Tript.Desktop.Settings;

namespace Tript.Desktop.ViewModels.Settings;

// settings/pages/RecordingPage.tsx.
internal sealed partial class RecordingPageViewModel : SettingsPageViewModel
{
    private const double Mib = 1024 * 1024;

    [ObservableProperty]
    private string _bitrate = string.Empty;

    [ObservableProperty]
    private string _maxBitrate = string.Empty;

    [ObservableProperty]
    private string _bufferSizeMiB = string.Empty;

    [ObservableProperty]
    private bool _advancedOpen;

    public RecordingPageViewModel(SettingsController controller) : base(controller, "recording")
    {
        Mode = new SelectField(ChangeMode);
        Resolution = new SelectField(CommitResolution);
        Fps = new SelectField(value => Update(new JsonObject { ["fps"] = SettingsJson.Number(SettingsJson.ParseNumber(value)) }));
        Quality = new SelectField(value => Update(new JsonObject { ["quality"] = SettingsJson.Number(SettingsJson.ParseNumber(value)) }));
        Hdr = new SelectField(value => Update(new JsonObject { ["enableHdr"] = value == "on" }));
        Encoder = new SelectField(value => Update(new JsonObject { ["encoder"] = value }));
        RateControl = new SelectField(value => Update(new JsonObject { ["rateControl"] = value }));
        Refresh(true);
    }

    private JsonObject Recording => Page("recording");

    private JsonObject Buffer => Page("buffer");

    public SelectField Mode { get; }

    public SelectField Resolution { get; }

    public SelectField Fps { get; }

    public SelectField Quality { get; }

    public SelectField Hdr { get; }

    public SelectField Encoder { get; }

    public SelectField RateControl { get; }

    public string ResolutionHint => Controller.DisplayResolution is not null
        ? "The size of the recorded video. Your display's own size is marked. A stored size outside this list is kept and marked custom."
        : "The size of the recorded video.";

    private string EncoderId => Recording.Str("encoder") ?? string.Empty;

    public string EffectiveRateControl => RecordingOptions.EffectiveRateControl(Recording.Str("rateControl"), EncoderId);

    public bool UsesQuantiser => RecordingOptions.QuantiserModes.Contains(EffectiveRateControl);

    public bool ShowBitrate => !UsesQuantiser;

    public bool ShowMaxBitrate => EffectiveRateControl == "Vbr";

    public string RateControlHint
    {
        get
        {
            var stored = Recording.Str("rateControl");
            var effective = EffectiveRateControl;
            return !string.IsNullOrEmpty(stored) && stored != effective && RecordingOptions.RateControlLabels.TryGetValue(stored, out var label)
                ? $"{label} is stored, but this encoder does not support it. Recordings use {RecordingOptions.RateControlLabels[effective]}."
                : "How the encoder spends its bits. Only the modes this encoder supports are listed.";
        }
    }

    public string BitrateHint => EffectiveRateControl == "Cbr"
        ? "Kilobits per second, held constant whatever the picture costs. Around 15000 suits 1080p60."
        : "Target kilobits per second. Around 15000 suits 1080p60.";

    [RelayCommand]
    private void ToggleAdvanced() => AdvancedOpen = !AdvancedOpen;

    public void ChangeMode(string mode)
    {
        if (mode == "Session" && Recording.IsTrue("automaticClipsEnabled"))
        {
            Confirmation = new ConfirmDialogViewModel(
                "Turn off the replay buffer?",
                "Automatic highlights are on, and they need the buffer to capture the seconds before a moment. Turning off the buffer turns them off too. You can turn them back on from the Highlights tab.",
                "Turn buffer off",
                () =>
                {
                    Update(new JsonObject { ["mode"] = "Session", ["automaticClipsEnabled"] = false });
                    Confirmation = null;
                },
                () =>
                {
                    Confirmation = null;
                    Mode.Set(RecordingOptions.Modes, Recording.Str("mode") ?? string.Empty);
                },
                cancelLabel: "Keep buffer on");
            return;
        }
        Update(new JsonObject { ["mode"] = mode });
    }

    private void CommitResolution(string value)
    {
        if (RecordingOptions.ParseResolution(value) is { } parsed)
            Update(new JsonObject { ["resolutionWidth"] = parsed.Width, ["resolutionHeight"] = parsed.Height });
    }

    [RelayCommand]
    public void CommitBitrate()
    {
        if (RecordingOptions.ParseKbps(Bitrate) is { } kbps)
        {
            Bitrate = SettingsJson.Text(kbps);
            Update(new JsonObject { ["bitrateKbps"] = kbps });
        }
        else
        {
            Bitrate = SettingsJson.Text(Recording.Num("bitrateKbps"));
        }
    }

    [RelayCommand]
    public void CommitMaxBitrate()
    {
        if (RecordingOptions.ParseKbps(MaxBitrate) is { } kbps)
        {
            MaxBitrate = SettingsJson.Text(kbps);
            Update(new JsonObject { ["maxBitrateKbps"] = kbps });
        }
        else
        {
            MaxBitrate = SettingsJson.Text(Recording.Num("maxBitrateKbps"));
        }
    }

    [RelayCommand]
    public void CommitBufferSize()
    {
        var parsed = SettingsJson.ParseNumber(BufferSizeMiB);
        if (double.IsFinite(parsed) && parsed > 0)
        {
            var bytes = SettingsJson.Round(parsed * Mib);
            BufferSizeMiB = SettingsJson.Text(SettingsJson.Round(bytes / Mib));
            Update("buffer", new JsonObject { ["maxSizeBytes"] = bytes });
        }
        else
        {
            BufferSizeMiB = StoredBufferMiB();
        }
    }

    private string StoredBufferMiB() => SettingsJson.Text(SettingsJson.Round((Buffer.Num("maxSizeBytes") ?? 0) / Mib));

    protected override void Refresh(bool external)
    {
        var recording = Recording;
        if (external)
        {
            Bitrate = SettingsJson.Text(recording.Num("bitrateKbps"));
            MaxBitrate = SettingsJson.Text(recording.Num("maxBitrateKbps"));
            BufferSizeMiB = StoredBufferMiB();
        }
        Mode.Set(RecordingOptions.Modes, recording.Str("mode") ?? string.Empty);
        var width = recording.Num("resolutionWidth") ?? double.NaN;
        var height = recording.Num("resolutionHeight") ?? double.NaN;
        Resolution.Set(RecordingOptions.ResolutionOptions(width, height, Controller.DisplayResolution),
            RecordingOptions.ResolutionValue(width, height));
        var fps = recording.Num("fps") ?? double.NaN;
        Fps.Set(RecordingOptions.FpsOptions(fps), SettingsJson.Text(fps));
        var quality = SettingsJson.Text(recording.Num("quality"));
        Quality.Set(RecordingOptions.WithStoredValue(RecordingOptions.Quality, quality), quality);
        Hdr.Set(RecordingOptions.Hdr, recording.Bool("enableHdr") == false ? "off" : "on");
        Encoder.Set(RecordingOptions.EncoderOptions(EncoderId, Controller.AvailableEncoders), EncoderId);
        RateControl.Set(RecordingOptions.RateControlOptions(EncoderId), EffectiveRateControl);
        OnPropertyChanged(nameof(ResolutionHint));
        OnPropertyChanged(nameof(EffectiveRateControl));
        OnPropertyChanged(nameof(UsesQuantiser));
        OnPropertyChanged(nameof(ShowBitrate));
        OnPropertyChanged(nameof(ShowMaxBitrate));
        OnPropertyChanged(nameof(RateControlHint));
        OnPropertyChanged(nameof(BitrateHint));
    }
}
