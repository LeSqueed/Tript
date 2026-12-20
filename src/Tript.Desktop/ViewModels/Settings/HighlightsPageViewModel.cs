// SPDX-License-Identifier: GPL-2.0-or-later
// Copyright (c) 2026 LeSqueed and the Tript contributors

using System.Text.Json.Nodes;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Tript.Desktop.Settings;

namespace Tript.Desktop.ViewModels.Settings;

// settings/pages/HighlightsPage.tsx (the "buffer" page).
internal sealed partial class HighlightsPageViewModel : SettingsPageViewModel
{
    public const double DefaultClipBeforeSeconds = 5;
    public const double DefaultClipAfterSeconds = 8;

    [ObservableProperty]
    private string _durationSeconds = string.Empty;

    [ObservableProperty]
    private string _beforeSeconds = string.Empty;

    [ObservableProperty]
    private string _afterSeconds = string.Empty;

    public HighlightsPageViewModel(SettingsController controller) : base(controller, "buffer")
    {
        Refresh(true);
    }

    private JsonObject Recording => Page("recording");

    private JsonObject Buffer => Page("buffer");

    public bool BufferModeOff => Recording.Str("mode") is not ("SessionWithReplayBuffer" or "ReplayBufferOnly");

    public bool ClipFieldsEnabled => !BufferModeOff;

    public bool AutomaticClipsEnabled
    {
        get => Recording.IsTrue("automaticClipsEnabled");
        set
        {
            if (value != AutomaticClipsEnabled)
                Update("recording", new JsonObject { ["automaticClipsEnabled"] = value });
        }
    }

    public bool AutomaticClipsToggleEnabled => !(BufferModeOff && !AutomaticClipsEnabled);

    public string AutomaticClipsHint => BufferModeOff
        ? AutomaticClipsEnabled
            ? "Inactive without a replay buffer recording mode. Turn this off to clear the saved setting, or change mode on the Recording tab."
            : "Needs a replay buffer recording mode (see the Recording tab)."
        : "Saves a clip when Tript detects a positive moment in the game, using the seconds before and after below. You can always create them manually from a session in the player.";

    private static double? ParseSeconds(string draft)
    {
        var parsed = SettingsJson.ParseNumber(draft);
        return double.IsFinite(parsed) && parsed > 0 ? SettingsJson.Round(parsed) : null;
    }

    private double StoredBefore() => Recording.Num("automaticClipBeforeSeconds") ?? DefaultClipBeforeSeconds;

    private double StoredAfter() => Recording.Num("automaticClipAfterSeconds") ?? DefaultClipAfterSeconds;

    [RelayCommand]
    public void CommitDuration()
    {
        var parsed = SettingsJson.ParseNumber(DurationSeconds);
        if (double.IsFinite(parsed) && parsed > 0)
        {
            var duration = SettingsJson.Round(parsed);
            DurationSeconds = SettingsJson.Text(duration);
            Update(new JsonObject { ["duration"] = duration });
        }
        else
        {
            DurationSeconds = SettingsJson.Text(Buffer.Num("duration"));
        }
    }

    [RelayCommand]
    public void CommitBefore()
    {
        if (ParseSeconds(BeforeSeconds) is not { } before)
        {
            BeforeSeconds = SettingsJson.Text(StoredBefore());
            return;
        }
        var currentAfter = ParseSeconds(AfterSeconds) ?? StoredAfter();
        BeforeSeconds = SettingsJson.Text(before);
        if (before > currentAfter)
        {
            AfterSeconds = SettingsJson.Text(before);
            Update("recording", new JsonObject { ["automaticClipBeforeSeconds"] = before, ["automaticClipAfterSeconds"] = before });
        }
        else
        {
            Update("recording", new JsonObject { ["automaticClipBeforeSeconds"] = before });
        }
    }

    [RelayCommand]
    public void CommitAfter()
    {
        if (ParseSeconds(AfterSeconds) is not { } after)
        {
            AfterSeconds = SettingsJson.Text(StoredAfter());
            return;
        }
        var before = ParseSeconds(BeforeSeconds) ?? StoredBefore();
        var nextAfter = Math.Max(after, before);
        AfterSeconds = SettingsJson.Text(nextAfter);
        Update("recording", new JsonObject { ["automaticClipAfterSeconds"] = nextAfter });
    }

    [RelayCommand]
    private void ResetDefaults() =>
        Update(new JsonObject { ["duration"] = 30, ["maxSizeBytes"] = 4L * 1024 * 1024 * 1024 });

    protected override void Refresh(bool external)
    {
        if (external)
        {
            DurationSeconds = SettingsJson.Text(Buffer.Num("duration"));
            BeforeSeconds = SettingsJson.Text(StoredBefore());
            AfterSeconds = SettingsJson.Text(StoredAfter());
        }
        OnPropertyChanged(nameof(BufferModeOff));
        OnPropertyChanged(nameof(ClipFieldsEnabled));
        OnPropertyChanged(nameof(AutomaticClipsEnabled));
        OnPropertyChanged(nameof(AutomaticClipsToggleEnabled));
        OnPropertyChanged(nameof(AutomaticClipsHint));
    }
}
