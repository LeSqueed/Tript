// SPDX-License-Identifier: GPL-2.0-or-later
// Copyright (c) 2026 LeSqueed and the Tript contributors

using System.Collections.ObjectModel;
using System.Text.Json;
using System.Text.Json.Nodes;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Tript.Desktop.Library;
using Tript.Desktop.Settings;
using Tript.Desktop.Toasts;

namespace Tript.Desktop.ViewModels.Settings;

internal sealed partial class AudioSourceViewModel : ViewModelBase
{
    private readonly AudioTrackViewModel _track;

    [ObservableProperty]
    private double _level;

    public AudioSourceViewModel(AudioTrackViewModel track, int index, JsonObject source, JsonArray devices)
    {
        _track = track;
        Index = index;
        Source = source;
        Apply(source, devices);
    }

    public int Index { get; private set; }

    public JsonObject Source { get; private set; }

    public string Identity => AudioModel.SourceIdentity(Source);

    public string Name { get; private set; } = string.Empty;

    public string KindLabel { get; private set; } = string.Empty;

    public string? KindTitle { get; private set; }

    public string? DeviceIdNote { get; private set; }

    public bool ShowDeviceIdNote => DeviceIdNote is not null;

    public string? DeviceId => Source.Str("deviceId") is { Length: > 0 } id ? id : null;

    public bool HasMeter => DeviceId is not null;

    public bool NoMeter => !HasMeter;

    public string MeterLabel => $"Audio level for {Name}";

    public double Volume
    {
        get => Source.Num("volume") ?? 0;
        set
        {
            if (Math.Abs(value - Volume) > 1e-9)
                _track.SetSourceVolume(Index, value);
        }
    }

    public string VolumeText => $"{SettingsJson.Text(SettingsJson.Round(Volume * 100))}%";

    public string VolumeLabel => $"Volume for {Source.Str("label") ?? Source.Str("name")}";

    public string RemoveTitle => $"Remove {Source.Str("label") ?? Source.Str("name")} from this track";

    [RelayCommand]
    private void Remove() => _track.RemoveSource(Index);

    public void Apply(JsonObject source, JsonArray devices)
    {
        Source = source;
        var deviceId = DeviceId;
        var device = deviceId is null
            ? null
            : devices.OfType<JsonObject>().FirstOrDefault(candidate => candidate.Str("id") == deviceId);
        var ownName = source.Str("label") ?? source.Str("name") ?? string.Empty;
        Name = device?.Str("name") ?? ownName;
        var kind = source.Str("kind") ?? string.Empty;
        KindLabel = AudioModel.KindLabel(kind);
        KindTitle = AudioModel.KindTitle(kind);
        DeviceIdNote = device is not null && device.Str("name") != ownName ? device.Str("id") : null;
        OnPropertyChanged(string.Empty);
    }

    public void Reindex(int index) => Index = index;

    public void ApplyLevel(IReadOnlyDictionary<string, double> levels) =>
        Level = DeviceId is { } id && levels.TryGetValue(id, out var peak) ? AudioModel.ClampLevel(peak) : 0;
}

internal sealed partial class AudioTrackViewModel : ViewModelBase
{
    private readonly AudioPageViewModel _page;

    public AudioTrackViewModel(AudioPageViewModel page, int index, JsonObject track)
    {
        _page = page;
        Index = index;
        Track = track;
        AddChoice = new SelectField(id =>
        {
            if (Addable.FirstOrDefault(option => option.Id == id) is { } option)
                _page.AddSource(Index, option);
        });
    }

    public int Index { get; private set; }

    public JsonObject Track { get; private set; }

    public string Id => Track.Str("id") ?? string.Empty;

    public string Name
    {
        get => Track.Str("name") ?? string.Empty;
        set
        {
            if (value != Name)
                _page.RenameTrack(Index, value);
        }
    }

    public ObservableCollection<AudioSourceViewModel> Sources { get; } = [];

    public bool NoSources => Sources.Count == 0;

    public bool CanRemove => _page.Tracks.Count > 1;

    public string RemoveTitle => CanRemove ? "Remove this track" : "A recording needs at least one track";

    public IReadOnlyList<AudioSourceOption> Addable { get; private set; } = [];

    public bool HasAddable => Addable.Count > 0;

    public bool AllRouted => Addable.Count == 0;

    public bool ShowAddChoice => Addable.Count > 1;

    public string AddTitle => Addable.Count > 0 ? $"Route {Addable[0].Label} into this track" : string.Empty;

    public SelectField AddChoice { get; }

    [RelayCommand]
    private void AddFirst()
    {
        if (Addable.Count > 0)
            _page.AddSource(Index, Addable[0]);
    }

    [RelayCommand]
    private void Remove() => _page.RemoveTrack(Index);

    public void SetSourceVolume(int sourceIndex, double volume) => _page.SetSourceVolume(Index, sourceIndex, volume);

    public void RemoveSource(int sourceIndex) => _page.RemoveSource(Index, sourceIndex);

    public void Apply(int index, JsonObject track, JsonArray devices, IReadOnlyList<AudioSourceOption> options,
        IReadOnlyDictionary<string, double> levels)
    {
        Index = index;
        Track = track;
        var sources = track.Arr("sources").OfType<JsonObject>().ToList();
        for (var i = 0; i < sources.Count; i++)
        {
            var identity = AudioModel.SourceIdentity(sources[i]);
            if (i < Sources.Count && Sources[i].Identity == identity)
            {
                Sources[i].Reindex(i);
                Sources[i].Apply(sources[i], devices);
            }
            else if (i < Sources.Count)
            {
                Sources[i] = new AudioSourceViewModel(this, i, sources[i], devices);
            }
            else
            {
                Sources.Add(new AudioSourceViewModel(this, i, sources[i], devices));
            }
            Sources[i].ApplyLevel(levels);
        }
        while (Sources.Count > sources.Count)
            Sources.RemoveAt(Sources.Count - 1);

        var taken = sources.Select(AudioModel.SourceIdentity).ToHashSet(StringComparer.Ordinal);
        Addable = options.Where(option => !taken.Contains(option.DeviceId ?? option.Id)).ToList();
        AddChoice.Set(Addable.Select(option => new SelectOption(option.Id, $"{option.Label} ({AudioModel.KindLabel(option.Kind)})")).ToList(),
            Addable.FirstOrDefault()?.Id ?? string.Empty);
        OnPropertyChanged(string.Empty);
    }
}

// settings/pages/AudioPage.tsx with useAudioLevels: meters are asked for while the page shows.
internal sealed partial class AudioPageViewModel : SettingsPageViewModel
{
    private readonly Action<string, object?> _send;
    private readonly IToastTimers _timers;
    private readonly Func<string> _newId;
    private IDisposable? _renew;
    private bool _visible;
    private IReadOnlyDictionary<string, double> _levels = new Dictionary<string, double>();

    [ObservableProperty]
    private bool _advancedOpen;

    public AudioPageViewModel(SettingsController controller, Action<string, object?> send, IToastTimers timers,
        Func<string> newId) : base(controller, "audio")
    {
        _send = send;
        _timers = timers;
        _newId = newId;
        OutputMode = new SelectField(value => Update(new JsonObject { ["outputMode"] = value }));
        Refresh(true);
    }

    private JsonObject Audio => Page("audio");

    private List<JsonObject> StoredTracks => Audio.Arr("tracks").OfType<JsonObject>().ToList();

    public ObservableCollection<AudioTrackViewModel> Tracks { get; } = [];

    public int TrackCount => Tracks.Count;

    public string TrackCountText => $"({Tracks.Count})";

    public bool NoTracks => Tracks.Count == 0;

    public SelectField OutputMode { get; }

    public IReadOnlyDictionary<string, double> Levels => _levels;

    [RelayCommand]
    private void ToggleAdvanced() => AdvancedOpen = !AdvancedOpen;

    [RelayCommand]
    public void AddTrack()
    {
        var tracks = StoredTracks.Select(track => track.DeepClone()).ToList();
        tracks.Add(AudioModel.MakeTrack(tracks.Count + 1, _newId()));
        SaveTracks(tracks);
    }

    public void RemoveTrack(int index)
    {
        var tracks = StoredTracks;
        if (tracks.Count <= 1)
            return;
        SaveTracks(tracks.Where((_, i) => i != index).Select(track => track.DeepClone()));
    }

    public void RenameTrack(int index, string name) =>
        SaveTracks(StoredTracks.Select((track, i) => i == index ? WithName(track, name) : track.DeepClone()));

    public void AddSource(int trackIndex, AudioSourceOption option) =>
        SaveTracks(StoredTracks.Select((track, i) => i == trackIndex
            ? WithSources(track, track.Arr("sources").Select(source => source?.DeepClone()).Append(AudioModel.MakeSource(option)))
            : track.DeepClone()));

    public void RemoveSource(int trackIndex, int sourceIndex) =>
        SaveTracks(StoredTracks.Select((track, i) => i == trackIndex
            ? WithSources(track, track.Arr("sources").Where((_, si) => si != sourceIndex).Select(source => source?.DeepClone()))
            : track.DeepClone()));

    public void SetSourceVolume(int trackIndex, int sourceIndex, double volume) =>
        SaveTracks(StoredTracks.Select((track, i) => i == trackIndex
            ? WithSources(track, track.Arr("sources").Select((source, si) =>
            {
                var copy = source?.DeepClone();
                if (si == sourceIndex && copy is JsonObject edited)
                    edited["volume"] = AudioModel.ClampVolume(volume);
                return copy;
            }))
            : track.DeepClone()));

    // useAudioLevels: WatchAudioLevels now and every two seconds while visible; levels clear when hidden.
    public void SetVisible(bool visible)
    {
        if (visible == _visible)
            return;
        _visible = visible;
        if (visible)
        {
            Watch();
            return;
        }
        _renew?.Dispose();
        _renew = null;
        ApplyLevels(new Dictionary<string, double>());
    }

    private void Watch()
    {
        _send("WatchAudioLevels", null);
        _renew = _timers.After(AudioModel.LevelRenewMilliseconds, () =>
        {
            if (_visible)
                Watch();
        });
    }

    public override void OnMessage(string method, JsonElement content)
    {
        if (method == "audioLevels" && _visible && AudioModel.ParseLevels(content) is { } levels)
            ApplyLevels(levels);
    }

    private void ApplyLevels(IReadOnlyDictionary<string, double> levels)
    {
        _levels = levels;
        foreach (var track in Tracks)
        {
            foreach (var source in track.Sources)
                source.ApplyLevel(levels);
        }
    }

    private void SaveTracks(IEnumerable<JsonNode?> tracks) => Update(new JsonObject { ["tracks"] = new JsonArray([.. tracks]) });

    private static JsonObject WithName(JsonObject track, string name)
    {
        var copy = track.Clone();
        copy["name"] = name;
        return copy;
    }

    private static JsonObject WithSources(JsonObject track, IEnumerable<JsonNode?> sources)
    {
        var copy = track.Clone();
        copy["sources"] = new JsonArray([.. sources]);
        return copy;
    }

    protected override void Refresh(bool external)
    {
        var audio = Audio;
        var devices = audio.Arr("devices");
        var options = AudioModel.BuildSourceOptions(devices);
        var tracks = StoredTracks;
        for (var i = 0; i < tracks.Count; i++)
        {
            var id = tracks[i].Str("id") ?? string.Empty;
            if (i < Tracks.Count && Tracks[i].Id == id)
                continue;
            if (i < Tracks.Count)
                Tracks[i] = new AudioTrackViewModel(this, i, tracks[i]);
            else
                Tracks.Add(new AudioTrackViewModel(this, i, tracks[i]));
        }
        while (Tracks.Count > tracks.Count)
            Tracks.RemoveAt(Tracks.Count - 1);
        for (var i = 0; i < tracks.Count; i++)
            Tracks[i].Apply(i, tracks[i], devices, options, _levels);

        OutputMode.Set(AudioModel.OutputModes, audio.Str("outputMode") ?? string.Empty);
        OnPropertyChanged(nameof(TrackCount));
        OnPropertyChanged(nameof(TrackCountText));
        OnPropertyChanged(nameof(NoTracks));
    }

    public override void Dispose()
    {
        _visible = false;
        _renew?.Dispose();
        _renew = null;
        base.Dispose();
    }
}
