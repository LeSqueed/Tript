// SPDX-License-Identifier: GPL-2.0-or-later
// Copyright (c) 2026 LeSqueed and the Tript contributors

using System.Globalization;
using Tript.App;

namespace Tript.Desktop.Player.Model;

internal sealed record ClipAudioTrack(string Id, string Device, bool Muted, double Volume);

internal enum ClipProgressStatus
{
    Importing,
    Done,
    Error,
}

internal sealed record ClipProgress(ClipProgressStatus Status, string ClipId, string Label, string? Error = null);

// The marked segments of the playing recording and the clip dialog over them: a port of
// useClipDialog.ts. Durations are the measured media length (0 while unknown), so nothing can be
// marked against a placeholder.
internal sealed class ClipDialogState
{
    private readonly Dictionary<string, double> _volumes = new(StringComparer.Ordinal);
    private readonly List<string> _muted = [];
    private readonly Dictionary<string, ClipProgress> _progress = new(StringComparer.Ordinal);
    private string? _proposalId;
    private ClipMode? _chosenMode;
    private double _duration;

    public event Action? Changed;

    // CreateClip payloads, in the order they are built.
    public event Action<CreateClipParameters>? Import;

    // Raised when the user picks a mode that differs from the stored preference.
    public Action<ClipMode>? PreferenceChanged { get; set; }

    public bool IsOpen { get; private set; }

    public ContentItem? Session { get; private set; }

    public IReadOnlyList<TimelineRegion> Regions { get; private set; } = [];

    public string? SelectedRegionId { get; private set; }

    public ClipMode? PreferredMode { get; private set; }

    public ClipMode Mode => _chosenMode ?? PreferredMode ?? ClipMode.Combine;

    public string Title { get; private set; } = string.Empty;

    public IReadOnlyList<ClipAudioTrack> AudioTracks { get; private set; } = [];

    public IReadOnlyDictionary<string, double> AudioVolumes => _volumes;

    public double VolumeOf(string trackId) => _volumes.GetValueOrDefault(trackId, 1);

    public IReadOnlyList<string> MutedAudioTracks => _muted;

    public IReadOnlyDictionary<string, ClipProgress> Progress => _progress;

    public bool InFlight => _progress.Values.Any(entry => entry.Status == ClipProgressStatus.Importing);

    public double Duration
    {
        get => _duration;
        set
        {
            if (_duration.Equals(value))
                return;
            _duration = value;
            SetRegions(ClipModel.ReconcileRegions(Regions, value));
            Changed?.Invoke();
        }
    }

    public void SetPreferredMode(ClipMode? mode)
    {
        PreferredMode = mode;
        Changed?.Invoke();
    }

    public void AttachSession(ContentItem? next)
    {
        if (string.Equals(Session?.FilePath, next?.FilePath, StringComparison.Ordinal))
        {
            Session = next;
            return;
        }
        Session = next;
        _proposalId = null;
        Regions = [];
        SelectedRegionId = null;
        Changed?.Invoke();
    }

    public void OpenDialog(ContentItem session, double cursorTime)
    {
        var changed = !string.Equals(Session?.FilePath, session.FilePath, StringComparison.Ordinal);
        var marked = changed ? [] : Regions;
        Session = session;
        if (marked.Count > 0)
        {
            SetRegions(marked);
        }
        else
        {
            var region = ClipModel.BuildDefaultRegion(cursorTime, _duration, ClipModel.NewRegionId());
            if (region.End - region.Start >= ClipModel.MinRegionSeconds)
            {
                _proposalId = region.Id;
                SetRegions([region]);
                SelectedRegionId = region.Id;
            }
            else
            {
                _proposalId = null;
                SetRegions([]);
                SelectedRegionId = null;
            }
        }
        Title = session.Title ?? (session.FileName.Length > 0 ? session.FileName : "Clip");
        _progress.Clear();
        _volumes.Clear();
        _muted.Clear();
        IsOpen = true;
        Changed?.Invoke();
    }

    public void CloseDialog()
    {
        IsOpen = false;
        _progress.Clear();
        Changed?.Invoke();
    }

    public void AddRegion(double start, double end, string? id = null)
    {
        if (ClipModel.NormalizeRegionBounds(start, end, _duration) is not { } bounds)
            return;
        SetRegions(ClipModel.AddRegion(Regions, new TimelineRegion(id ?? ClipModel.NewRegionId(), bounds.Start, bounds.End)));
        Changed?.Invoke();
    }

    public void MarkRegion(double start, double end)
    {
        if (ClipModel.NormalizeRegionBounds(start, end, _duration) is not { } bounds)
            return;
        var id = ClipModel.NewRegionId();
        var proposalId = _proposalId;
        _proposalId = null;
        var current = proposalId is not null && Regions.Any(region => region.Id == proposalId)
            ? ClipModel.RemoveRegion(Regions, proposalId)
            : Regions;
        SelectedRegionId = id;
        SetRegions(ClipModel.AddRegion(current, new TimelineRegion(id, bounds.Start, bounds.End)));
        Changed?.Invoke();
    }

    public void UpdateRegion(string id, double start, double end)
    {
        if (ClipModel.NormalizeRegionBounds(start, end, _duration) is not { } bounds)
            return;
        SetRegions(Regions.Select(region => region.Id == id ? region with { Start = bounds.Start, End = bounds.End } : region).ToList());
        if (_proposalId == id)
            _proposalId = null;
        Changed?.Invoke();
    }

    public void RemoveRegion(string id)
    {
        if (SelectedRegionId == id)
            SelectedRegionId = null;
        if (_proposalId == id)
            _proposalId = null;
        SetRegions(ClipModel.RemoveRegion(Regions, id));
        Changed?.Invoke();
    }

    public void ClearRegions()
    {
        SelectedRegionId = null;
        _proposalId = null;
        SetRegions([]);
        Changed?.Invoke();
    }

    public void SetMode(ClipMode mode)
    {
        _chosenMode = mode;
        if ((PreferredMode ?? ClipMode.Combine) != mode)
            PreferenceChanged?.Invoke(mode);
        Changed?.Invoke();
    }

    public void SetTitle(string title)
    {
        Title = title;
        Changed?.Invoke();
    }

    public void SelectRegion(string? id)
    {
        SelectedRegionId = id is not null && Regions.Any(region => region.Id == id) ? id : null;
        Changed?.Invoke();
    }

    public void SetAudioTracks(IReadOnlyList<ClipAudioTrack> tracks)
    {
        foreach (var track in tracks)
            ApplyTrackDefaults(track);
        AudioTracks = tracks;
        Changed?.Invoke();
    }

    public void SetAudioVolume(string trackId, double volume)
    {
        _volumes[trackId] = ClipModel.ClampTime(volume, 1);
        Changed?.Invoke();
    }

    public void ToggleAudioMuted(string trackId)
    {
        if (!_muted.Remove(trackId))
            _muted.Add(trackId);
        Changed?.Invoke();
    }

    public void Create()
    {
        if (Session is not { } session || Regions.Count == 0)
            return;
        var title = Title.Trim().Length > 0 ? Title.Trim()
            : !string.IsNullOrEmpty(session.Title) ? session.Title
            : session.FileName.Length > 0 ? session.FileName : "Clip";
        Dictionary<string, double>? volumes = AudioTracks.Count > 0 ? new(_volumes, StringComparer.Ordinal) : null;
        List<string>? muted = AudioTracks.Count > 0 ? [.. _muted] : null;

        var built = Mode == ClipMode.Separate
            ? Regions.Select((region, index) => ClipModel.BuildRegionClipPayload(region, session, _duration,
                ClipModel.NewClipId(), string.Create(CultureInfo.InvariantCulture, $"{title} - {index + 1:00}"),
                ClipMode.Separate, volumes, muted)).ToList()
            : [ClipModel.BuildCombineClipPayload(Regions, session, _duration, ClipModel.NewClipId(), title, volumes, muted)];

        foreach (var payload in built.OfType<CreateClipParameters>())
        {
            _progress[payload.Id] = new ClipProgress(ClipProgressStatus.Importing, payload.Id, payload.Title);
            Import?.Invoke(payload);
        }
        Changed?.Invoke();
    }

    public void ApplyImportProgress(string? id, string? status, string? error)
    {
        if (string.IsNullOrEmpty(id) || status is not ("importing" or "done" or "error")
            || !_progress.TryGetValue(id, out var previous) || status == "importing")
            return;
        _progress[id] = status == "done"
            ? new ClipProgress(ClipProgressStatus.Done, id, previous.Label)
            : new ClipProgress(ClipProgressStatus.Error, id, previous.Label, error ?? "Clip failed");
        Changed?.Invoke();
    }

    private void ApplyTrackDefaults(ClipAudioTrack track)
    {
        _volumes.TryAdd(track.Id, track.Volume);
        if (track.Muted && !_muted.Contains(track.Id))
            _muted.Add(track.Id);
        else if (!track.Muted)
            _muted.Remove(track.Id);
    }

    private void SetRegions(IReadOnlyList<TimelineRegion> regions)
    {
        Regions = regions;
        if (_proposalId is not null && !regions.Any(region => region.Id == _proposalId))
            _proposalId = null;
        if (SelectedRegionId is not null && !regions.Any(region => region.Id == SelectedRegionId))
            SelectedRegionId = null;
    }
}
