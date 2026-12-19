// SPDX-License-Identifier: GPL-2.0-or-later
// Copyright (c) 2026 LeSqueed and the Tript contributors

using System.Text.Json;
using CommunityToolkit.Mvvm.ComponentModel;
using Tript.Desktop.Player.Model;

namespace Tript.Desktop.ViewModels;

internal sealed record AutomaticClipJob(bool Active, bool Paused, string SourceSessionPath, int? Completed = null, int? Total = null);

// The host state the player reads, kept app-wide so a player opened later starts with it (the
// web's useHostPreferences, useHostRecordingState and the trash retention).
internal sealed partial class HostPreferences : ObservableObject
{
    [ObservableProperty]
    private bool _recording;

    [ObservableProperty]
    private AutomaticClipJob? _automaticClips;

    [ObservableProperty]
    private IReadOnlyList<ClipAudioTrack> _stateAudioTracks = [];

    [ObservableProperty]
    private bool _convertHdrClipsToSdr;

    [ObservableProperty]
    private bool _deleteLinkedHighlightsByDefault;

    [ObservableProperty]
    private ClipMode _clipOutputMode = ClipMode.Combine;

    [ObservableProperty]
    private double _retentionHours;

    [ObservableProperty]
    private bool _windowVisible = true;

    public void ApplyState(JsonElement content)
    {
        if (!content.TryGetProperty("state", out var state) || state.ValueKind != JsonValueKind.Object)
            return;
        Recording = state.TryGetProperty("recording", out var recording) && recording.ValueKind == JsonValueKind.True;
        AutomaticClips = state.TryGetProperty("automaticClips", out var job) && job.ValueKind == JsonValueKind.Object
            ? new AutomaticClipJob(
                job.TryGetProperty("active", out var active) && active.ValueKind == JsonValueKind.True,
                job.TryGetProperty("paused", out var paused) && paused.ValueKind == JsonValueKind.True,
                job.TryGetProperty("sourceSessionPath", out var path) ? path.GetString() ?? string.Empty : string.Empty,
                Count(job, "completed"),
                Count(job, "total"))
            : null;
        if (state.TryGetProperty("audioTracks", out var tracks) && tracks.ValueKind == JsonValueKind.Array)
        {
            StateAudioTracks = tracks.EnumerateArray()
                .Where(track => track.ValueKind == JsonValueKind.Object)
                .Select(track => new ClipAudioTrack(
                    Text(track, "id"),
                    Text(track, "device"),
                    track.TryGetProperty("muted", out var muted) && muted.ValueKind == JsonValueKind.True,
                    track.TryGetProperty("volume", out var volume) && volume.ValueKind == JsonValueKind.Number ? volume.GetDouble() : 1))
                .ToList();
        }
    }

    public void ApplySettings(JsonElement content)
    {
        if (!content.TryGetProperty("settings", out var settings) || settings.ValueKind != JsonValueKind.Object)
            return;
        if (settings.TryGetProperty("general", out var general) && general.ValueKind == JsonValueKind.Object)
        {
            ConvertHdrClipsToSdr = general.TryGetProperty("convertHdrClipsToSdr", out var sdr) && sdr.ValueKind == JsonValueKind.True;
            ClipOutputMode = general.TryGetProperty("clipOutputMode", out var mode)
                && ((mode.ValueKind == JsonValueKind.String && string.Equals(mode.GetString(), "Separate", StringComparison.OrdinalIgnoreCase))
                    || (mode.ValueKind == JsonValueKind.Number && mode.GetInt32() == 1))
                ? ClipMode.Separate
                : ClipMode.Combine;
        }
        if (settings.TryGetProperty("recording", out var recording) && recording.ValueKind == JsonValueKind.Object)
        {
            DeleteLinkedHighlightsByDefault = recording.TryGetProperty("deleteLinkedHighlightsByDefault", out var linked)
                && linked.ValueKind == JsonValueKind.True;
        }
    }

    public void ApplyTrash(JsonElement content)
    {
        if (content.TryGetProperty("retentionHours", out var hours) && hours.ValueKind == JsonValueKind.Number)
            RetentionHours = hours.GetDouble();
    }

    public void ApplyWindowVisibility(JsonElement content)
    {
        if (content.TryGetProperty("visible", out var visible) && visible.ValueKind is JsonValueKind.True or JsonValueKind.False)
            WindowVisible = visible.GetBoolean();
    }

    private static int? Count(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out var count)
            ? count
            : null;

    private static string Text(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() ?? string.Empty : string.Empty;
}
