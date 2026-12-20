// SPDX-License-Identifier: GPL-2.0-or-later
// Copyright (c) 2026 LeSqueed and the Tript contributors

using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Tript.App;
using Tript.Desktop.Library;
using Tript.Desktop.Player;
using Tript.Desktop.Player.Model;
#if TRIPT_TRAINING
using Tript.Desktop.Toasts;
using Tript.Desktop.ViewModels.Training;
#endif

namespace Tript.Desktop.ViewModels;

// What the player needs from the rest of the app.
internal interface IPlayerHost
{
    HostPreferences Preferences { get; }

    ThumbnailLoader Thumbnails { get; }

    void Send(string method, object? parameters = null);

    string? ResolveRecording(string wirePath);

    void EnqueueClip(CreateClipParameters parameters);

    // The player was left (Back, Escape, or its item disappeared).
    void LeavePlayer();

    void ItemShown(ContentItem item);

    void SetFullscreen(bool fullscreen);

    // Opened from a session review: Delete trashes at once and offers Restore (useDeleteFlow).
    bool QuickDelete => false;

    void ItemTrashed(ContentItem item)
    {
    }

    // PlayerHeader's "Review highlights (N)".
    void ReviewSession(ContentItem recording)
    {
    }
#if TRIPT_TRAINING

    IToastTimers TrainingTimers => new DispatcherToastTimers();
#endif
}

// The player screen: a port of PlayerView.tsx and its hooks. Messages and their payloads match the
// web player's one for one.
internal sealed partial class PlayerViewModel : ViewModelBase, IDisposable
{
    public const double DefaultSessionSeconds = 120;

    public static readonly IReadOnlyList<double> PlaybackRates = [0.25, 0.5, 0.75, 1, 1.25, 1.5, 2];

    private readonly IPlayerHost _host;
    private readonly TimelineWindowState _window = new();
    private readonly HashSet<string> _hiddenKinds = new(StringComparer.Ordinal);
    private IPlaybackEngine? _engine;
    private List<ContentItem> _navigation;
    private IReadOnlyList<ContentItem> _allItems;
    private Func<IReadOnlyList<ContentItem>, List<ContentItem>>? _rebuild;
    private bool _nextItemShouldPlay = true;
    private bool _awaitingAddedBookmark;
    private double _lastAudibleVolume = 1;
    private TimelineRegion? _loopBounds;
    private double _loopDuration;
    private bool _loopReconciling;
    private IReadOnlyList<AudioTrack> _audioTracks = [];
    private AudioPreference? _audioPreference;
    private bool _audioPending = true;

    [ObservableProperty]
    private ContentItem _item;

    [ObservableProperty]
    private int _itemIndex;

    [ObservableProperty]
    private double _currentTime;

    [ObservableProperty]
    private double _duration;

    [ObservableProperty]
    private bool _durationKnown;

    [ObservableProperty]
    private bool _playing;

    [ObservableProperty]
    private bool _hasStartedPlayback;

    [ObservableProperty]
    private double _volume = 1;

    [ObservableProperty]
    private bool _muted;

    [ObservableProperty]
    private double _playbackRate = 1;

    [ObservableProperty]
    private PlayerPanelTab _panelTab = PlayerPanelTab.Playlist;

    [ObservableProperty]
    private double? _markInTime;

    [ObservableProperty]
    private bool _isFullscreen;

    [ObservableProperty]
    private string? _sdrJobId;

    [ObservableProperty]
    private string? _sdrError;

    [ObservableProperty]
    private bool _editingTitle;

    [ObservableProperty]
    private string _titleDraft = string.Empty;

    [ObservableProperty]
    private DeleteConfirmationViewModel? _deleteConfirmation;

    [ObservableProperty]
    private string? _status;

    [ObservableProperty]
    private IReadOnlyList<AudioChoice> _audioChoices = [];

    [ObservableProperty]
    private string? _selectedAudioKey;

    public PlayerViewModel(IPlayerHost host, ContentItem item, IReadOnlyList<ContentItem> navigation,
        IReadOnlyList<ContentItem>? allItems = null, Func<IReadOnlyList<ContentItem>, List<ContentItem>>? rebuild = null)
    {
        _host = host;
        _rebuild = rebuild;
        _navigation = navigation.Count > 0 ? [.. navigation] : [item];
        _allItems = allItems ?? navigation;
        var index = _navigation.FindIndex(candidate => candidate.FilePath == item.FilePath);
        if (index < 0)
        {
            _navigation = [item];
            index = 0;
        }
        _itemIndex = index;
        _item = _navigation[index];

        Dialog = new ClipDialogState { PreferenceChanged = StoreClipMode };
        Dialog.SetPreferredMode(host.Preferences.ClipOutputMode);
        Dialog.Changed += OnDialogChanged;
        Dialog.Import += host.EnqueueClip;
        host.Preferences.PropertyChanged += OnPreferencesChanged;

        RebuildPlaylist();
        ResetForItem();
        TitleDraft = Title;
#if TRIPT_TRAINING
        Training = new PlayerTraining(host.Send, host.TrainingTimers);
        Training.SetGame(TrainingGameId);
#endif
    }

#if TRIPT_TRAINING
    public PlayerTraining Training { get; }

    // PlayerView.tsx: item.gameId ?? item.game.
    public string? TrainingGameId => Item.GameId ?? Item.Game;

    public bool CanLabelFrame => !string.IsNullOrEmpty(TrainingGameId);

    public void LabelFrame() => Training.Capture(Item, CurrentTime);

#endif

    public ClipDialogState Dialog { get; }

    public IReadOnlyList<ContentItem> Navigation => _navigation;

    // useAppNavigation's playlist source: rebuilds the navigation from a new listing.
    public Func<IReadOnlyList<ContentItem>, List<ContentItem>>? Rebuild => _rebuild;

    // The session the item belongs to, and how many automated highlights it has.
    public ContentItem? ReviewRecording => LibraryModel.SourceSession(Item, _allItems);

    public int HighlightCount => ReviewRecording is { } recording
        ? _allItems.Count(candidate => candidate.Automated && candidate.SourceSessionPath == recording.FilePath)
        : 0;

    public bool ShowReview => ReviewRecording is not null && HighlightCount > 0;

    public string ReviewLabel => string.Create(CultureInfo.InvariantCulture, $"Review highlights ({HighlightCount})");

    public ObservableCollection<PlaylistEntryViewModel> Playlist { get; } = [];

    public ObservableCollection<BookmarkKindViewModel> BookmarkKinds { get; } = [];

    public ObservableCollection<BookmarkRowViewModel> BookmarkRows { get; } = [];

    public IReadOnlyList<BookmarkItem> Bookmarks => Item.Bookmarks ?? [];

    public IReadOnlyList<BookmarkItem> VisibleBookmarks => BookmarkModel.Filter(Bookmarks, _hiddenKinds);

    public IReadOnlySet<string> HiddenKinds => _hiddenKinds;

    public string Title => string.IsNullOrWhiteSpace(Item.Title) ? Item.FileName : Item.Title.Trim();

    public string? LocalPath { get; private set; }

    public TimelineWindow Window => TimelineModel.ClampWindow(_window.Window, Duration);

    public double ClipDuration => ClipModel.MarkableDuration(
        ClipModel.ResolveClipBounds(DurationKnown ? Duration : null, DeclaredDuration));

    public bool CanMark => ClipDuration >= ClipModel.MinRegionSeconds;

    public bool CanBookmark => Item.ContentType == "recording";

    public bool CanNavigatePrevious => ItemIndex > 0;

    public bool CanNavigateNext => ItemIndex < _navigation.Count - 1;

    public string? ItemPosition => _navigation.Count > 1
        ? string.Create(CultureInfo.InvariantCulture, $"{ItemIndex + 1} of {_navigation.Count}")
        : null;

    public bool Favorite => Item.Favorite;

    public bool ShowStartOverlay => !HasStartedPlayback && !Playing && LocalPath is not null;

    public bool HasPlaylistTab => _navigation.Count > 1;

    public bool HasBookmarksTab => Bookmarks.Count > 0;

    public bool HasSidePanel => !IsFullscreen && (HasPlaylistTab || HasBookmarksTab);

    // The tab shown: the chosen one when it exists, else the first that does (PlayerSidePanel).
    public PlayerPanelTab ActiveTab =>
        PanelTab == PlayerPanelTab.Bookmarks && HasBookmarksTab ? PlayerPanelTab.Bookmarks
        : HasPlaylistTab ? PlayerPanelTab.Playlist
        : PlayerPanelTab.Bookmarks;

    public string BookmarkEmptyText => Bookmarks.Count == 0
        ? "No bookmarks on this recording yet."
        : "Nothing matches the types you picked.";

    public bool CreatingHighlights => Item.ContentType == "recording"
        && (Item.AutomaticClipsProcessing || (AutomaticJobForItem?.Active ?? false));

    public bool HighlightsPaused => Item.AutomaticClipsPaused || (AutomaticJobForItem?.Paused ?? false);

    public bool ShowAutomaticClips => Item.ContentType == "recording";

    public string AutomaticClipsLabel => CreatingHighlights
        ? (HighlightsPaused ? "Resume highlights" : "Pause highlights")
        : "Create highlights";

    public bool AutomaticClipsEnabled =>
        !_host.Preferences.Recording && (CreatingHighlights || Item.HasAutomaticClipCandidates == true);

    public string? AutomaticClipsTooltip => !CreatingHighlights && Item.HasAutomaticClipCandidates != true
        ? "This recording has no detected events to cut highlights from"
        : null;

    public bool CanConvertToSdr => _host.Preferences.ConvertHdrClipsToSdr && Item.IsHdr == true
        && Item.ContentType is "clip" or "highlight";

    public bool SdrEnabled => !_host.Preferences.Recording && SdrJobId is null;

    public string SdrLabel => SdrJobId is not null ? "Creating SDR..." : "Create SDR version";

    public string SdrTooltip => _host.Preferences.Recording
        ? "SDR conversion is unavailable while recording"
        : "Create an SDR copy of this HDR clip";

    public bool HasRegions => Dialog.Regions.Count > 0;

    public bool ShowAudioPicker => AudioChoices.Count > 0;

    public bool ClipInFlight => Dialog.InFlight;

    public string CreateClipsLabel => ClipInFlight ? "Creating clips…" : "Create clips";

    public string ClipHint
    {
        get
        {
            if (!CanMark)
                return "Waiting for the video length. Clips can only be set once the media reports how long it is.";
            if (MarkInTime is { } markIn)
                return $"Start at {TimelineModel.FormatTime(markIn)}. Press O (or Set end) where you want the clip to end.";
            var count = Dialog.Regions.Count;
            return count == 0
                ? "Quick clip marks the moment, or press I to set a start, then O to set an end."
                : string.Create(CultureInfo.InvariantCulture,
                    $"{count} clip{(count == 1 ? string.Empty : "s")} ready. Drag one or its edges on the timeline to adjust.");
        }
    }

    private double? DeclaredDuration => Item.EndTime is > 0 ? Item.EndTime : null;

    private AutomaticClipJob? AutomaticJobForItem =>
        _host.Preferences.AutomaticClips is { } job && job.SourceSessionPath == Item.FilePath ? job : null;

    // The video surface is up: load the item and start following it.
    public void Attach(IPlaybackEngine engine)
    {
        _engine = engine;
        ApplyVolume();
        engine.SetSpeed(PlaybackRate);
        engine.SetLoop(Dialog.Regions, Dialog.SelectedRegionId);
        LoadCurrent();
    }

    public void Detach() => _engine = null;

    // ---- Engine callbacks (UI thread) ----

    public void OnPosition(double time)
    {
        if (double.IsFinite(time))
            CurrentTime = Math.Max(0, time);
    }

    public void OnDuration(double duration)
    {
        if (!double.IsFinite(duration) || duration <= 0)
            return;
        DurationKnown = true;
        Duration = duration;
        CurrentTime = Math.Min(CurrentTime, duration);
    }

    public void OnPaused(bool paused)
    {
        Playing = !paused;
        if (!paused)
            HasStartedPlayback = true;
    }

    // mpv's track list for path (UI thread). The first list for a newly loaded item carries the
    // viewer's earlier pick over when the item has a matching track; later lists only refresh labels.
    public void OnAudioTracks(string? path, IReadOnlyList<AudioTrack> tracks)
    {
        if (LocalPath is null || path is null || !string.Equals(path, LocalPath, StringComparison.OrdinalIgnoreCase))
            return;
        _audioTracks = tracks;
        var choices = AudioTrackModel.Choices(tracks, RecordedAudioLayout());
        if (!choices.SequenceEqual(AudioChoices))
            AudioChoices = choices;
        if (tracks.Count == 0)
            return;
        if (_audioPending)
        {
            _audioPending = false;
            if (AudioTrackModel.Carry(_audioPreference, choices) is { } carried)
            {
                ApplyAudio(carried);
                return;
            }
        }
        if (SelectedAudioKey is null || choices.All(choice => choice.Key != SelectedAudioKey))
            SelectedAudioKey = AudioTrackModel.DefaultKey(tracks);
    }

    public void SelectAudio(string? key)
    {
        if (key is null || key == SelectedAudioKey || AudioChoices.FirstOrDefault(choice => choice.Key == key) is not { } choice)
            return;
        _audioPreference = AudioTrackModel.PreferenceFor(choice);
        ApplyAudio(choice);
    }

    public void CycleAudio()
    {
        if (AudioTrackModel.Next(AudioChoices, SelectedAudioKey) is { } next)
            SelectAudio(next.Key);
    }

    // ---- Content updates ----

    // A new library listing: keep the playing item and the navigation fresh, and leave when the
    // item is gone (useAppNavigation's effect on items).
    public void ApplyContent(IReadOnlyList<ContentItem> items)
    {
        _allItems = items;
        var byPath = new Dictionary<string, ContentItem>(StringComparer.Ordinal);
        foreach (var entry in items)
            byPath.TryAdd(entry.FilePath, entry);

        if (!byPath.TryGetValue(Item.FilePath, out var current))
        {
            _host.LeavePlayer();
            return;
        }

        var previousBookmarks = Bookmarks.Count;
        _navigation = _rebuild is not null
            ? _rebuild(items)
            : _navigation.Select(candidate => byPath.GetValueOrDefault(candidate.FilePath)).OfType<ContentItem>().ToList();
        if (_navigation.Count == 0)
            _navigation = [current];
        ItemIndex = Math.Max(0, _navigation.FindIndex(candidate => candidate.FilePath == current.FilePath));
        Item = current;
        RebuildPlaylist();
        if (_awaitingAddedBookmark && Bookmarks.Count > 0 && Bookmarks.Count != previousBookmarks)
        {
            _awaitingAddedBookmark = false;
            PanelTab = PlayerPanelTab.Bookmarks;
        }
        NotifyNavigation();
    }

    public void ApplyImportProgress(string? id, string? status, string? error)
    {
        Dialog.ApplyImportProgress(id, status, error);
        if (id is null || id != SdrJobId || status is not ("done" or "error"))
            return;
        SdrJobId = null;
        SdrError = status == "error" ? error ?? "SDR conversion failed." : null;
    }

    // ---- Transport ----

    [RelayCommand]
    private void Back() => _host.LeavePlayer();

    [RelayCommand]
    public void TogglePlay() => _engine?.SetPaused(Playing);

    // Pointer travel (in DIPs) past which a press and release on the video is a drag, not a click.
    internal const double VideoClickSlop = 4;

    // A plain left click released on the video plays or pauses, as a <video> element does. Not while
    // anything else is drawn over the video or owns the click (dialogs, the label editor, an open
    // menu or popup, the start button), nor after a drag. There is no double-click action.
    public bool VideoClickToggles(bool leftButton, double movedX, double movedY, bool overlayOpen)
    {
        if (!leftButton || overlayOpen || _engine is null || ShowStartOverlay)
            return false;
        if (movedX * movedX + movedY * movedY > VideoClickSlop * VideoClickSlop)
            return false;
#if TRIPT_TRAINING
        if (Training.Editor is not null)
            return false;
#endif
        return !Dialog.IsOpen && DeleteConfirmation is null && !EditingTitle;
    }

    public void OnVideoClick(bool leftButton, double movedX, double movedY, bool overlayOpen)
    {
        if (VideoClickToggles(leftButton, movedX, movedY, overlayOpen))
            TogglePlay();
    }

    public void Seek(double time, bool exact = true)
    {
        var target = Math.Max(0, Math.Min(time, Duration));
        _engine?.Seek(target, exact);
        CurrentTime = target;
    }

    public void SeekBy(double seconds) => Seek(CurrentTime + seconds);

    [RelayCommand]
    private void Previous() => Navigate(-1);

    [RelayCommand]
    private void Next() => Navigate(1);

    public void Navigate(int delta)
    {
        if (_navigation.Count == 0)
            return;
        var index = Math.Clamp(ItemIndex + delta, 0, _navigation.Count - 1);
        if (index == ItemIndex)
            return;
        _nextItemShouldPlay = Playing;
        ShowIndex(index);
    }

    // Play an item someone else picked (the clip-created toast's View). One that is not in the
    // playlist joins the end of it.
    public void Adopt(ContentItem item)
    {
        var index = _navigation.FindIndex(candidate => candidate.FilePath == item.FilePath);
        if (index < 0)
        {
            _navigation.Add(item);
            index = _navigation.Count - 1;
        }
        if (index == ItemIndex)
            return;
        _nextItemShouldPlay = true;
        ShowIndex(index);
    }

    public void SelectNavigationItem(int index)
    {
        if (index == ItemIndex || index < 0 || index >= _navigation.Count)
            return;
        _nextItemShouldPlay = Playing;
        ShowIndex(index);
    }

    [RelayCommand]
    public void ToggleFavorite()
    {
        if (Item.HighlightsOnly == true)
            return;
        _host.Send("ToggleFavorite", new ToggleFavoriteParameters
        {
            ContentType = Item.ContentType,
            FilePath = Item.FilePath,
            Favorite = !Item.Favorite,
        });
    }

    public void ChangeVolume(double next)
    {
        next = Math.Clamp(next, 0, 1);
        Volume = next;
        Muted = next == 0;
        if (next > 0)
            _lastAudibleVolume = next;
        ApplyVolume();
    }

    [RelayCommand]
    public void ToggleMute()
    {
        if (!Muted)
        {
            Muted = true;
        }
        else
        {
            if (Volume == 0)
                Volume = _lastAudibleVolume > 0 ? _lastAudibleVolume : 1;
            Muted = false;
        }
        ApplyVolume();
    }

    public void SetPlaybackRate(double rate)
    {
        PlaybackRate = rate;
        _engine?.SetSpeed(rate);
    }

    [RelayCommand]
    public void ToggleFullscreen()
    {
        IsFullscreen = !IsFullscreen;
        _host.SetFullscreen(IsFullscreen);
    }

    // ---- Delete (useDeleteFlow.requestPlayerDelete) ----

    [RelayCommand]
    public void RequestDelete()
    {
        if (_host.QuickDelete)
        {
            var item = Item;
            _host.Send("DeleteContent", new DeleteContentParameters { ContentType = item.ContentType, FileName = item.FilePath });
            AdvanceAfterDelete(item);
            _host.ItemTrashed(item);
            return;
        }
        DeleteConfirmation = new DeleteConfirmationViewModel(Item, _allItems,
            _host.Preferences.RetentionHours, _host.Preferences.DeleteLinkedHighlightsByDefault);
    }

    [RelayCommand]
    private void ReviewSession()
    {
        if (ReviewRecording is { } recording)
            _host.ReviewSession(recording);
    }

    [RelayCommand]
    public void CancelDelete() => DeleteConfirmation = null;

    [RelayCommand]
    public void ConfirmDelete()
    {
        if (DeleteConfirmation is not { } confirmation)
            return;
        DeleteConfirmation = null;
        var item = confirmation.Item ?? Item;
        _host.Send("DeleteContent", new DeleteContentParameters
        {
            ContentType = item.ContentType,
            FileName = item.FilePath,
            Permanent = confirmation.SkipTrash,
            DeleteLinkedHighlights = item.ContentType == "recording" && confirmation.DeleteLinked,
        });
        AdvanceAfterDelete(item);
    }

    // ---- Bookmarks ----

    [RelayCommand]
    public void AddBookmark()
    {
        if (Item.ContentType != "recording")
            return;
        _awaitingAddedBookmark = true;
        _host.Send("AddBookmark", new AddBookmarkParameters
        {
            ContentType = "recording",
            FilePath = Item.FilePath,
            Id = string.Empty,
            Time = CurrentTime,
            Type = "manual",
        });
    }

    public void DeleteBookmark(BookmarkItem bookmark)
    {
        if (Item.ContentType != "recording")
            return;
        _host.Send("DeleteBookmark", new DeleteBookmarkParameters
        {
            ContentType = "recording",
            FilePath = Item.FilePath,
            Id = bookmark.Id,
        });
    }

    public void ToggleBookmarkKind(string type)
    {
        if (!_hiddenKinds.Remove(type))
            _hiddenKinds.Add(type);
        RebuildBookmarks();
    }

    public void SelectTab(PlayerPanelTab tab) => PanelTab = tab;

    // ---- Clip marks (useClipMarks) ----

    [RelayCommand]
    public void MarkIn()
    {
        if (CanMark)
            MarkInTime = ClipModel.ClampTime(CurrentTime, ClipDuration);
    }

    [RelayCommand]
    public void MarkOut()
    {
        if (MarkInTime is not { } markIn)
            return;
        var outPoint = ClipModel.ClampTime(CurrentTime, ClipDuration);
        if (outPoint <= markIn)
            return;
        Dialog.MarkRegion(markIn, outPoint);
        if (Math.Abs(outPoint - markIn) >= ClipModel.MinRegionSeconds)
            MarkInTime = null;
    }

    [RelayCommand]
    public void QuickClip()
    {
        var region = ClipModel.BuildDefaultRegion(CurrentTime, ClipDuration, ClipModel.NewRegionId());
        Dialog.MarkRegion(region.Start, region.End);
        MarkInTime = null;
    }

    [RelayCommand]
    public void ClearMarkIn() => MarkInTime = null;

    [RelayCommand]
    public void OpenClipDialog()
    {
        if (Dialog.Regions.Count > 0)
            Dialog.OpenDialog(Item, CurrentTime);
    }

    [RelayCommand]
    public void CreateClips() => Dialog.Create();

    public void SetClipMode(ClipMode mode) => Dialog.SetMode(mode);

    // Clicking a segment toggles it as the loop target; selecting it also moves the playhead there.
    public void SelectRegion(TimelineRegion region)
    {
        var deselecting = Dialog.SelectedRegionId == region.Id;
        Dialog.SelectRegion(deselecting ? null : region.Id);
        if (!deselecting)
            Seek(ClipModel.ClampTime(region.Start, Duration));
    }

    public void UpdateRegion(string id, double start, double end) => Dialog.UpdateRegion(id, start, end);

    public void AdjustWindow(TimelineWindow window)
    {
        _window.Adjust(window);
        OnPropertyChanged(nameof(Window));
    }

    // ---- Header ----

    [RelayCommand]
    public void AutomaticClips()
    {
        if (CreatingHighlights)
            _host.Send("PauseAutomaticClips");
        else
            _host.Send("CreateAutomaticClips", new CreateAutomaticClipsParameters { FilePath = Item.FilePath });
    }

    [RelayCommand]
    public void ConvertToSdr()
    {
        if (_host.Preferences.Recording || !CanConvertToSdr || SdrJobId is not null)
            return;
        var id = string.Create(CultureInfo.InvariantCulture,
            $"sdr-{DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()}-{Guid.NewGuid().ToString("N")[..10]}");
        SdrError = null;
        SdrJobId = id;
        _host.Send("ConvertToSdr", new ConvertToSdrParameters { Id = id, ContentType = Item.ContentType, FilePath = Item.FilePath });
    }

    [RelayCommand]
    public void BeginRename()
    {
        TitleDraft = Title;
        EditingTitle = true;
    }

    public void CommitRename()
    {
        if (!EditingTitle)
            return;
        EditingTitle = false;
        var next = TitleDraft.Trim();
        if (next != Title)
            _host.Send("RenameContent", new RenameContentParameters { ContentType = Item.ContentType, FileName = Item.FilePath, Title = next });
    }

    public void CancelRename()
    {
        TitleDraft = Title;
        EditingTitle = false;
    }

    [RelayCommand]
    public void OpenFileLocation() =>
        _host.Send("OpenFileLocation", new OpenFileLocationParameters { FilePath = Item.FilePath });

    // ---- Shortcuts ----

    public void Handle(PlayerShortcut shortcut)
    {
        switch (shortcut)
        {
            // The browser spends Escape on leaving fullscreen before the page sees it.
            case PlayerShortcut.Escape when IsFullscreen:
                ToggleFullscreen();
                break;
            case PlayerShortcut.Escape when MarkInTime is not null:
                MarkInTime = null;
                break;
            case PlayerShortcut.Escape:
                _host.LeavePlayer();
                break;
            case PlayerShortcut.Delete:
                RequestDelete();
                break;
            case PlayerShortcut.Favorite:
                ToggleFavorite();
                break;
            case PlayerShortcut.MarkIn:
                MarkIn();
                break;
            case PlayerShortcut.MarkOut:
                MarkOut();
                break;
            case PlayerShortcut.QuickClip:
                QuickClip();
                break;
            case PlayerShortcut.Bookmark:
                AddBookmark();
                break;
            case PlayerShortcut.TogglePlay:
                TogglePlay();
                break;
            case PlayerShortcut.Previous:
                Navigate(-1);
                break;
            case PlayerShortcut.Next:
                Navigate(1);
                break;
            case PlayerShortcut.SeekBack:
                SeekBy(-PlayerShortcuts.SeekStepSeconds);
                break;
            case PlayerShortcut.SeekForward:
                SeekBy(PlayerShortcuts.SeekStepSeconds);
                break;
            case PlayerShortcut.CycleAudio:
                CycleAudio();
                break;
        }
    }

    public void Dispose()
    {
        _host.Preferences.PropertyChanged -= OnPreferencesChanged;
        Dialog.Changed -= OnDialogChanged;
        Dialog.Import -= _host.EnqueueClip;
        if (IsFullscreen)
            _host.SetFullscreen(false);
        _engine = null;
    }

    // ---- Internals ----

    partial void OnCurrentTimeChanged(double value)
    {
        FollowWindow();
        var active = BookmarkModel.ActiveBookmarkId(VisibleBookmarks, value);
        foreach (var row in BookmarkRows)
            row.IsActive = row.Bookmark.Id == active;
        EditSeekCheck();
    }

    partial void OnDurationChanged(double value)
    {
        FollowWindow();
        DurationsChanged();
    }

    partial void OnDurationKnownChanged(bool value) => DurationsChanged();

    partial void OnPlayingChanged(bool value) => OnPropertyChanged(nameof(ShowStartOverlay));

    partial void OnHasStartedPlaybackChanged(bool value) => OnPropertyChanged(nameof(ShowStartOverlay));

    partial void OnMarkInTimeChanged(double? value) => OnPropertyChanged(nameof(ClipHint));

    partial void OnPanelTabChanged(PlayerPanelTab value) => OnPropertyChanged(nameof(ActiveTab));

    partial void OnIsFullscreenChanged(bool value) => OnPropertyChanged(nameof(HasSidePanel));

    partial void OnAudioChoicesChanged(IReadOnlyList<AudioChoice> value) => OnPropertyChanged(nameof(ShowAudioPicker));

    partial void OnSdrJobIdChanged(string? value)
    {
        OnPropertyChanged(nameof(SdrEnabled));
        OnPropertyChanged(nameof(SdrLabel));
    }

    partial void OnItemChanged(ContentItem value)
    {
        OnPropertyChanged(nameof(Title));
        OnPropertyChanged(nameof(Favorite));
        OnPropertyChanged(nameof(Bookmarks));
        OnPropertyChanged(nameof(CanBookmark));
        OnPropertyChanged(nameof(ShowAutomaticClips));
        OnPropertyChanged(nameof(CanConvertToSdr));
        NotifyHostState();
        if (!EditingTitle)
            TitleDraft = Title;
        Dialog.AttachSession(value);
        if (value.AudioTracks is { Count: > 0 })
            ApplyItemAudioTracks();
        _host.ItemShown(value);
        RebuildBookmarks();
#if TRIPT_TRAINING
        // The constructor sets Item before Training exists.
        Training?.SetGame(TrainingGameId);
        OnPropertyChanged(nameof(CanLabelFrame));
#endif
    }

    private void DurationsChanged()
    {
        Dialog.Duration = ClipDuration;
        OnPropertyChanged(nameof(ClipDuration));
        OnPropertyChanged(nameof(CanMark));
        OnPropertyChanged(nameof(ClipHint));
    }

    private void ShowIndex(int index)
    {
        ItemIndex = index;
        Item = _navigation[index];
        ResetForItem();
        LoadCurrent();
        RebuildPlaylist();
        NotifyNavigation();
    }

    private void ResetForItem()
    {
        LocalPath = _host.ResolveRecording(Item.FilePath);
        Status = LocalPath is null ? "This item is not inside the recording folder, so it was not opened." : null;
        _hiddenKinds.Clear();
        _awaitingAddedBookmark = false;
        MarkInTime = null;
        EditingTitle = false;
        HasStartedPlayback = false;
        DurationKnown = false;
        Duration = DeclaredDuration ?? DefaultSessionSeconds;
        CurrentTime = 0;
        _window.Reset(Item.FilePath, Duration);
        OnPropertyChanged(nameof(Window));
        Dialog.AttachSession(Item);
        Dialog.Duration = ClipDuration;
        ApplyItemAudioTracks();
        _audioTracks = [];
        _audioPending = true;
        AudioChoices = [];
        SelectedAudioKey = null;
        RebuildBookmarks();
        OnPropertyChanged(nameof(LocalPath));
        OnPropertyChanged(nameof(ShowStartOverlay));
    }

    private void LoadCurrent()
    {
        var play = _nextItemShouldPlay;
        _nextItemShouldPlay = true;
        Playing = false;
        if (_engine is null || LocalPath is null)
            return;
        _engine.Load(LocalPath, play);
        // mpv reports pause only when it changes, and a load that keeps it unchanged reports nothing.
        OnPaused(!play);
        ApplyVolume();
    }

    private void ApplyAudio(AudioChoice choice)
    {
        SelectedAudioKey = choice.Key;
        _engine?.SelectAudio(choice.TrackId, choice.IsMixed ? AudioTrackModel.MixGraph(_audioTracks) : null);
    }

    // What went on each track when the recording was made (recording metadata), if Tript kept it.
    private List<AudioTrackLayout>? RecordedAudioLayout() =>
        Item.AudioTracks is { Count: > 0 } tracks && tracks.All(track => track.Sources is not null)
            ? [.. tracks.OrderBy(track => track.Index).Select(track => new AudioTrackLayout(track.Name, track.Sources!))]
            : null;

    private void ApplyItemAudioTracks()
    {
        if (Item.AudioTracks is { Count: > 0 } tracks)
        {
            Dialog.SetAudioTracks(tracks.Select(track => new ClipAudioTrack(
                track.Index.ToString(CultureInfo.InvariantCulture),
                track.Name.Trim().Length == 0 ? string.Create(CultureInfo.InvariantCulture, $"Track {track.Index + 1}") : track.Name,
                false, 1)).ToList());
        }
        else if (_host.Preferences.StateAudioTracks.Count > 0)
        {
            Dialog.SetAudioTracks(_host.Preferences.StateAudioTracks);
        }
    }

    // useAppNavigation.advanceAfterPlayerDelete: the next item takes the deleted one's place, else the
    // one before it, else the player closes.
    private void AdvanceAfterDelete(ContentItem item)
    {
        var deletedIndex = _navigation.FindIndex(candidate => candidate.FilePath == item.FilePath);
        var remaining = _navigation.Where(candidate => candidate.FilePath != item.FilePath).ToList();
        if (_rebuild is { } source)
            _rebuild = next => source(next).Where(candidate => candidate.FilePath != item.FilePath).ToList();
        var replacement = deletedIndex >= 0 && deletedIndex < remaining.Count ? remaining[deletedIndex]
            : deletedIndex - 1 >= 0 && deletedIndex - 1 < remaining.Count ? remaining[deletedIndex - 1]
            : null;
        _navigation = remaining;
        if (replacement is null)
        {
            _host.LeavePlayer();
            return;
        }
        _nextItemShouldPlay = Playing;
        ShowIndex(_navigation.IndexOf(replacement));
    }

    private void ApplyVolume()
    {
        _engine?.SetVolume(Volume);
        _engine?.SetMuted(Muted);
    }

    private void StoreClipMode(ClipMode mode) => _host.Send("UpdateSettings", new
    {
        requestId = $"tript:general:{Guid.NewGuid()}",
        settings = new { general = new { clipOutputMode = mode == ClipMode.Separate ? "Separate" : "Combine" } },
    });

    private void FollowWindow()
    {
        _window.Follow(Item.FilePath, CurrentTime, Duration);
        OnPropertyChanged(nameof(Window));
    }

    private void OnDialogChanged()
    {
        _engine?.SetLoop(Dialog.Regions, Dialog.SelectedRegionId);
        OnPropertyChanged(nameof(Dialog));
        OnPropertyChanged(nameof(HasRegions));
        OnPropertyChanged(nameof(ClipInFlight));
        OnPropertyChanged(nameof(CreateClipsLabel));
        OnPropertyChanged(nameof(ClipHint));
        EditSeekCheck();
    }

    // useRegionLooping's second half: an edit to the looping segment that leaves the playhead
    // outside it moves the playhead with it. The first evaluation after the media length changes
    // only baselines, because that change reconciles the segments rather than editing them.
    private void EditSeekCheck()
    {
        var selected = Dialog.Regions.FirstOrDefault(region => region.Id == Dialog.SelectedRegionId);
        var previous = _loopBounds;
        _loopBounds = selected;
        var grace = _loopReconciling;
        if (!_loopDuration.Equals(ClipDuration))
        {
            _loopDuration = ClipDuration;
            _loopReconciling = true;
            return;
        }
        _loopReconciling = false;
        if (grace || Equals(previous, selected))
            return;
        if (ClipLoop.EditSeek(previous, selected, CurrentTime) is { } target)
            Seek(ClipModel.ClampTime(target, Duration));
    }

    private void OnPreferencesChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(HostPreferences.ClipOutputMode):
                Dialog.SetPreferredMode(_host.Preferences.ClipOutputMode);
                break;
            case nameof(HostPreferences.WindowVisible) when !_host.Preferences.WindowVisible:
                _engine?.SetPaused(true);
                break;
            case nameof(HostPreferences.StateAudioTracks) when Item.AudioTracks is not { Count: > 0 }:
                ApplyItemAudioTracks();
                break;
        }
        NotifyHostState();
    }

    private void NotifyHostState()
    {
        OnPropertyChanged(nameof(CreatingHighlights));
        OnPropertyChanged(nameof(HighlightsPaused));
        OnPropertyChanged(nameof(AutomaticClipsLabel));
        OnPropertyChanged(nameof(AutomaticClipsEnabled));
        OnPropertyChanged(nameof(AutomaticClipsTooltip));
        OnPropertyChanged(nameof(CanConvertToSdr));
        OnPropertyChanged(nameof(SdrEnabled));
        OnPropertyChanged(nameof(SdrTooltip));
    }

    private void RebuildPlaylist()
    {
        var reuse = Playlist.Count == _navigation.Count
            && Playlist.Select(entry => entry.Item.FilePath).SequenceEqual(_navigation.Select(item => item.FilePath));
        if (!reuse)
        {
            Playlist.Clear();
            for (var i = 0; i < _navigation.Count; i++)
                Playlist.Add(new PlaylistEntryViewModel(_navigation[i], i, _host.Thumbnails));
        }
        foreach (var entry in Playlist)
            entry.IsCurrent = entry.Index == ItemIndex;
    }

    private void RebuildBookmarks()
    {
        BookmarkKinds.Clear();
        foreach (var kind in BookmarkModel.Summarize(Bookmarks))
            BookmarkKinds.Add(new BookmarkKindViewModel(kind, !_hiddenKinds.Contains(kind.Type), ToggleBookmarkKind));

        BookmarkRows.Clear();
        var active = BookmarkModel.ActiveBookmarkId(VisibleBookmarks, CurrentTime);
        foreach (var bookmark in VisibleBookmarks.OrderBy(bookmark => bookmark.Time))
            BookmarkRows.Add(new BookmarkRowViewModel(bookmark, CanBookmark) { IsActive = bookmark.Id == active });

        OnPropertyChanged(nameof(VisibleBookmarks));
        OnPropertyChanged(nameof(BookmarkEmptyText));
        OnPropertyChanged(nameof(HasBookmarksTab));
        OnPropertyChanged(nameof(HasSidePanel));
        OnPropertyChanged(nameof(ActiveTab));
    }

    private void NotifyNavigation()
    {
        OnPropertyChanged(nameof(Navigation));
        OnPropertyChanged(nameof(ReviewRecording));
        OnPropertyChanged(nameof(HighlightCount));
        OnPropertyChanged(nameof(ShowReview));
        OnPropertyChanged(nameof(ReviewLabel));
        OnPropertyChanged(nameof(CanNavigatePrevious));
        OnPropertyChanged(nameof(CanNavigateNext));
        OnPropertyChanged(nameof(ItemPosition));
        OnPropertyChanged(nameof(HasPlaylistTab));
        OnPropertyChanged(nameof(HasSidePanel));
        OnPropertyChanged(nameof(ActiveTab));
    }
}
