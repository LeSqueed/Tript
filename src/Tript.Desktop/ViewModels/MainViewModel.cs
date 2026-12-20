// SPDX-License-Identifier: GPL-2.0-or-later
// Copyright (c) 2026 LeSqueed and the Tript contributors

using System.Text.Json;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using Tript.App;
using Tript.Desktop.Backend;
using Tript.Desktop.Library;
using Tript.Desktop.Player.Model;
using Tript.Desktop.Toasts;
using Tript.Desktop.ViewModels.Settings;
#if TRIPT_TRAINING
using Tript.Desktop.ViewModels.Training;
#endif

namespace Tript.Desktop.ViewModels;

// What the view models need from the in-process host.
internal interface IBackendClient
{
    event Action<string, JsonElement>? Received;

    void Send(string method, object? parameters = null);

    Task<Avalonia.Media.Imaging.Bitmap?> LoadThumbnailAsync(string wirePath, int decodeWidth, CancellationToken cancellationToken);

    string? ResolveRecording(string wirePath);
}

internal enum AppRoute
{
    Library,
    Sessions,
    Session,
    Streamer,
    Settings,
    Player,
#if TRIPT_TRAINING
    Training,
#endif
}

internal enum PlayerReturnRoute
{
    Library,
    Sessions,
    Session,
}

// App.tsx's shell and useAppNavigation: routes, the player's return route, the session review and the
// delete/restore flow (useDeleteFlow), plus the toast sources.
internal sealed partial class MainViewModel : ViewModelBase, IPlayerHost, ILibraryHost
{
    private readonly IBackendClient _backend;
    private readonly DispatcherTimer? _clock;
    private readonly Func<double> _now;
    private readonly NavItemViewModel _libraryNav;
    private readonly NavItemViewModel _sessionsNav;
    private readonly NavItemViewModel _streamerNav;
    private readonly NavItemViewModel _settingsNav;
#if TRIPT_TRAINING
    private readonly NavItemViewModel _trainingNav;
#endif
    private readonly AppToasts _appToasts;
    private SessionOrigin? _sessionOrigin;
    private bool _sessionFromPlayer;
    private ContentItem? _pendingRestore;
    private bool _restoreSent;

    private sealed record SessionOrigin(
        ContentItem Recording,
        ContentItem Item,
        IReadOnlyList<ContentItem> Navigation,
        Func<IReadOnlyList<ContentItem>, List<ContentItem>>? Source,
        PlayerReturnRoute ReturnRoute);

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CurrentPage), nameof(IsPlayer))]
    private AppRoute _route = AppRoute.Library;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CurrentPage))]
    private PlayerViewModel? _player;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CurrentPage))]
    private SessionClipsViewModel? _sessionReview;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CurrentPage))]
    private StreamerViewModel? _streamer;

#if TRIPT_TRAINING
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CurrentPage))]
    private TrainingViewModel? _trainingPage;

#endif
    [ObservableProperty]
    private PlayerReturnRoute _playerReturnRoute = PlayerReturnRoute.Library;

    [ObservableProperty]
    private string? _playerTitle;

    [ObservableProperty]
    private bool _isFullscreen;

    public MainViewModel(IBackendClient backend, IToastTimers? toastTimers = null, Func<double>? now = null,
        bool startClock = true)
    {
        _backend = backend;
        _now = now ?? (() => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() / 1000.0);
        Toasts = new ToastHostViewModel(toastTimers);
        _appToasts = new AppToasts(Toasts, Send, OpenGameSettings, OpenStorageSettings);
        Settings = new SettingsViewModel(Send, spec => Toasts.Push(spec), Toasts.Timers);
        RecorderBar = new RecorderBarViewModel((method, parameters) => _backend.Send(method, parameters));
        ClipJobs = new ClipJobQueue((method, parameters) => _backend.Send(method, parameters), OnClipFinished);
        ClipJobs.CountChanged += () => OnPropertyChanged(nameof(ClipJobLabel));
        Library = new LibraryViewModel(_backend.LoadThumbnailAsync, this);
        Sessions = new SessionsViewModel(_backend.LoadThumbnailAsync, this, () => Library.StorageStatus);
        Library.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(LibraryViewModel.StorageStatus))
                Sessions.StorageChanged();
        };
        Library.Trash.EntriesChanged += TryRestore;
        Settings.Controller.Changed += _ => ApplyCapabilities();

        _libraryNav = AddNav("Library", "IconLibrary", ShowLibrary);
        _sessionsNav = AddNav("Sessions", "IconSessions", ShowSessions);
        _streamerNav = AddNav("Streamer", "IconStreamer", ShowStreamer);
        _settingsNav = AddNav("Settings", "IconSettings", ShowSettings);
#if TRIPT_TRAINING
        _trainingNav = AddNav("Training", "IconClip", ShowTraining);
        ModelPicker = new RecordingModelPickerViewModel(Send);
#endif
        UpdateNav();

        _backend.Received += OnReceived;
        if (startClock)
        {
            _clock = new DispatcherTimer(TimeSpan.FromSeconds(1), DispatcherPriority.Background,
                (_, _) => RecorderBar.Tick(DateTimeOffset.Now));
            _clock.Start();
        }
    }

    public RecorderBarViewModel RecorderBar { get; }

    public LibraryViewModel Library { get; }

    public SessionsViewModel Sessions { get; }

    public ToastHostViewModel Toasts { get; }

    public SettingsViewModel Settings { get; }

    public List<NavItemViewModel> Navigation { get; } = [];

#if TRIPT_TRAINING
    public RecordingModelPickerViewModel ModelPicker { get; }
#endif

    public ViewModelBase CurrentPage => Route switch
    {
        AppRoute.Player when Player is not null => Player,
        AppRoute.Session when SessionReview is not null => SessionReview,
        AppRoute.Sessions => Sessions,
        AppRoute.Streamer when Streamer is not null => Streamer,
        AppRoute.Settings => Settings,
#if TRIPT_TRAINING
        AppRoute.Training when TrainingPage is not null => TrainingPage,
#endif
        _ => Library,
    };

    public bool IsPlayer => Route == AppRoute.Player;

    public HostPreferences Preferences { get; } = new();

    public ClipJobQueue ClipJobs { get; }

    public double NowSeconds => _now();

    // RecorderBar.tsx's clip-job chip.
    public string? ClipJobLabel => ClipJobs.Count switch
    {
        0 => null,
        1 => "Creating clip",
        var count => $"Creating {count} clips",
    };

    public ThumbnailLoader Thumbnails => _backend.LoadThumbnailAsync;

    public bool QuickDelete => PlayerReturnRoute == PlayerReturnRoute.Session;

    // The handshake a React client sends on connect, then what the library, trash and storage chip ask for.
    public void Connect()
    {
        _backend.Send("NewConnection");
        _backend.Send("ListContent");
        _backend.Send("ListTrash");
        _backend.Send("GetStorageStatus");
        Settings.Connect();
    }

    public void Send(string method, object? parameters = null) => _backend.Send(method, parameters);

    public string? ResolveRecording(string wirePath) => _backend.ResolveRecording(wirePath);

    public void EnqueueClip(CreateClipParameters parameters) => ClipJobs.Enqueue(parameters);

    // ---- Navigation (useAppNavigation) ----

    public void OpenInPlayer(ContentItem item, IReadOnlyList<ContentItem> results, bool sessionOrigin, bool fromSessions,
        Func<IReadOnlyList<ContentItem>, List<ContentItem>>? rebuild)
    {
        var items = Library.Items;
        var isSession = item.ContentType is "recording" or "buffer";
        var recording = isSession && (sessionOrigin || LibraryModel.LacksMainVideo(item)) ? item : null;
        IReadOnlyList<ContentItem> navigation = recording is not null ? LibraryModel.SessionPlaylist(recording, items) : results;
        var source = recording is not null ? SessionPlaylistSource(recording.FilePath) : rebuild;
        var requested = navigation.FirstOrDefault(candidate => candidate.FilePath == item.FilePath) ?? navigation.FirstOrDefault();
        if (requested is null)
        {
            if (recording is not null)
                OpenSessionReview(recording, fromPlayer: false);
            return;
        }
        ShowPlayer(new PlayerViewModel(this, requested, navigation, items, source),
            fromSessions ? PlayerReturnRoute.Sessions : PlayerReturnRoute.Library);
    }

    public void OpenSessionReview(ContentItem recording, bool fromPlayer)
    {
        var items = Library.Items;
        var clips = items.Where(item => item.Automated && item.SourceSessionPath == recording.FilePath).ToList();
        _sessionFromPlayer = fromPlayer;
        _sessionOrigin = fromPlayer
            ? new SessionOrigin(recording, Player?.Item ?? recording, Player?.Navigation ?? [], Player?.Rebuild, PlayerReturnRoute)
            : null;
        SessionReview?.Dispose();
        SessionReview = new SessionClipsViewModel(recording, clips,
            fromPlayer ? "Back to session" : "Back to library",
            Preferences, _backend.LoadThumbnailAsync, BackFromSession,
            (clip, navigation) => OpenSessionClip(clip, navigation,
                next => LibraryModel.OrderedHighlights(recording.FilePath, next)),
            ToggleFavorite, RequestSessionDelete);
        ClearPlayer();
        Route = AppRoute.Session;
        UpdateNav();
    }

    public void ReviewSession(ContentItem recording) => OpenSessionReview(recording, fromPlayer: true);

    public void OpenSessionClip(ContentItem item, IReadOnlyList<ContentItem> navigation,
        Func<IReadOnlyList<ContentItem>, List<ContentItem>>? rebuild = null) =>
        ShowPlayer(new PlayerViewModel(this, item, navigation, Library.Items, rebuild), PlayerReturnRoute.Session);

    // Back, Escape, or the playing item went away: to where the player was opened from.
    public void LeavePlayer()
    {
        if (Route != AppRoute.Player)
            return;
        switch (PlayerReturnRoute)
        {
            case PlayerReturnRoute.Session when SessionReview is not null:
                ClearPlayer();
                Route = AppRoute.Session;
                UpdateNav();
                break;
            case PlayerReturnRoute.Sessions:
                ShowSessions();
                break;
            default:
                ShowLibrary();
                break;
        }
    }

    public void BackFromSession()
    {
        if (_sessionFromPlayer && _sessionOrigin is { } origin)
        {
            var items = Library.Items;
            var navigation = origin.Source?.Invoke(items) ?? origin.Navigation;
            var item = items.FirstOrDefault(candidate => candidate.FilePath == origin.Item.FilePath) ?? origin.Item;
            CloseSessionReview();
            ShowPlayer(new PlayerViewModel(this, item, navigation, items, origin.Source), origin.ReturnRoute);
            return;
        }
        ShowLibrary();
    }

    public void ItemShown(ContentItem item) => PlayerTitle = LibraryModel.ItemLabel(item);

    public void SetFullscreen(bool fullscreen) => IsFullscreen = fullscreen;

    public void ShowLibrary() => LeaveFor(AppRoute.Library);

    public void ShowSessions() => LeaveFor(AppRoute.Sessions);

    public void ShowSettings() => LeaveFor(AppRoute.Settings);

    // The Streamer page mounts fresh each time, as the web's StreamerView does.
    public void ShowStreamer()
    {
        if (!ObsSharing)
            return;
        if (Route != AppRoute.Streamer || Streamer is null)
        {
            Streamer = new StreamerViewModel(Send);
            Streamer.Connect();
        }
        LeaveFor(AppRoute.Streamer);
    }

#if TRIPT_TRAINING
    // The training page mounts fresh each time, as the web's TrainingView does.
    public void ShowTraining()
    {
        if (Route != AppRoute.Training || TrainingPage is null)
        {
            TrainingPage = new TrainingViewModel(Send, Toasts.Timers, Settings.Controller.Capabilities.Paths.TrainingFolder);
            TrainingPage.Connect();
        }
        LeaveFor(AppRoute.Training);
    }

#endif
    // App.tsx: the Streamer tab exists only where OBS sharing does, and an open Streamer page goes
    // back to the library once the host says it does not.
    private bool ObsSharing => Settings.Controller.Capabilities.ObsSharing;

    private void ApplyCapabilities()
    {
        _streamerNav.IsVisible = ObsSharing;
        if (Route == AppRoute.Streamer && !ObsSharing)
            ShowLibrary();
    }

    // App.tsx's openStorageSettings and openGameSettings: Settings, on the section asked for.
    public void OpenStorageSettings()
    {
        Settings.ShowPage("storage");
        ShowSettings();
    }

    public void OpenGameSettings(string gameId)
    {
        ShowSettings();
        Settings.FocusGame(gameId);
    }

    private void LeaveFor(AppRoute route)
    {
        ClearPlayer();
        if (route != AppRoute.Session)
            CloseSessionReview();
        if (route != AppRoute.Streamer)
            Streamer = null;
#if TRIPT_TRAINING
        if (route != AppRoute.Training)
            TrainingPage = null;
#endif
        Route = route;
        UpdateNav();
    }

    partial void OnRouteChanged(AppRoute value) => UpdateSettingsActive();

    private void UpdateSettingsActive() => Settings.SetActive(Route == AppRoute.Settings && Preferences.WindowVisible);

    private void ShowPlayer(PlayerViewModel player, PlayerReturnRoute returnRoute)
    {
        var previous = Player;
        PlayerReturnRoute = returnRoute;
        Player = player;
        Route = AppRoute.Player;
        PlayerTitle = player.Title;
        previous?.Dispose();
        UpdateNav();
    }

    private void ClearPlayer()
    {
        var previous = Player;
        Player = null;
        PlayerTitle = null;
        IsFullscreen = false;
        previous?.Dispose();
    }

    private void CloseSessionReview()
    {
        SessionReview?.Dispose();
        SessionReview = null;
        _sessionOrigin = null;
    }

    private void UpdateNav()
    {
        _libraryNav.IsActive = Route is AppRoute.Library or AppRoute.Session
            || (Route == AppRoute.Player && PlayerReturnRoute != PlayerReturnRoute.Sessions);
        _sessionsNav.IsActive = Route == AppRoute.Sessions
            || (Route == AppRoute.Player && PlayerReturnRoute == PlayerReturnRoute.Sessions);
        _streamerNav.IsActive = Route == AppRoute.Streamer;
        _settingsNav.IsActive = Route == AppRoute.Settings;
#if TRIPT_TRAINING
        _trainingNav.IsActive = Route == AppRoute.Training;
#endif
    }

    private static Func<IReadOnlyList<ContentItem>, List<ContentItem>> SessionPlaylistSource(string recordingPath) =>
        items => items.FirstOrDefault(candidate => candidate.FilePath == recordingPath) is { } recording
            ? LibraryModel.SessionPlaylist(recording, items)
            : [];

    private NavItemViewModel AddNav(string title, string glyph, Action show)
    {
        var item = new NavItemViewModel(title, glyph, _ => show());
        Navigation.Add(item);
        return item;
    }

    // ---- Favourites, deletes and restores (App.tsx, useDeleteFlow) ----

    public void ToggleFavorite(ContentItem item)
    {
        if (item.HighlightsOnly == true)
            return;
        Send("ToggleFavorite", new ToggleFavoriteParameters
        {
            ContentType = item.ContentType,
            FilePath = item.FilePath,
            Favorite = !item.Favorite,
        });
    }

    public void RequestSessionDelete(ContentItem item)
    {
        if (SessionReview is not { } review)
            return;
        var spec = DeleteConfirmation.ForItem(item, Library.Items, Preferences.RetentionHours, Preferences.DeleteLinkedHighlightsByDefault);
        review.Confirmation = new DeleteConfirmationViewModel(spec, (permanent, linked) =>
        {
            review.Confirmation = null;
            Send("DeleteContent", new DeleteContentParameters
            {
                ContentType = item.ContentType,
                FileName = item.FilePath,
                Permanent = permanent,
                DeleteLinkedHighlights = item.ContentType == "recording" && linked,
            });
        }, () => review.Confirmation = null, item);
    }

    public void ItemTrashed(ContentItem item) => Toasts.Push(new ToastSpec
    {
        Key = $"trashed-{item.FilePath}",
        Kind = ToastKind.Success,
        Message = $"Moved \"{LibraryModel.ItemLabel(item)}\" to trash.",
        Duration = 10_000,
        Actions = [new ToastAction("Restore", () => BeginRestore(item))],
    });

    private void BeginRestore(ContentItem item)
    {
        _restoreSent = false;
        _pendingRestore = item;
        TryRestore();
    }

    private void TryRestore()
    {
        if (_pendingRestore is not { } pending)
            return;
        if (!_restoreSent)
        {
            var entry = Library.Trash.Entries.FirstOrDefault(candidate =>
                candidate.ContentType == pending.ContentType && candidate.FileName == pending.FileName);
            if (entry is not null)
            {
                _restoreSent = true;
                Library.Trash.Restore([entry.Id]);
            }
            return;
        }
        var items = Library.Items;
        if (items.FirstOrDefault(candidate => candidate.FilePath == pending.FilePath) is not { } restored)
            return;
        _pendingRestore = null;
        Toasts.Dismiss($"trashed-{restored.FilePath}");
        if (SessionReview is { } review && restored.Automated && restored.SourceSessionPath == review.Recording.FilePath)
            OpenSessionClip(restored, LibraryModel.OrderedHighlights(review.Recording.FilePath, items));
        else
            OpenInPlayer(restored, items, false, false, null);
    }

    // ---- Clip results (App.tsx notifyClipCreated) ----

    private void OnClipFinished(ClipJobResult result)
    {
        if (result.Item is { } clip)
        {
            var key = $"clip-created-{clip.FilePath}";
            Toasts.Push(new ToastSpec
            {
                Key = key,
                Kind = ToastKind.Success,
                Message = $"Created \"{result.Title}\".",
                Actions = [new ToastAction("View", () =>
                {
                    Toasts.Dismiss(key);
                    var items = Library.Items;
                    var target = items.FirstOrDefault(candidate => candidate.FilePath == clip.FilePath) ?? clip;
                    if (Route == AppRoute.Player && Player is not null)
                        Player.Adopt(target);
                    else
                        OpenInPlayer(target, items, false, false, null);
                })],
            });
            return;
        }
        Toasts.Push(new ToastSpec { Kind = ToastKind.Error, Message = $"Creating \"{result.Title}\" failed.", Note = result.Error });
    }

    // ---- Host messages ----

    private void ApplyContent(List<ContentItem> items)
    {
        Library.SetContent(items);
        Sessions.SetContent(items);
        Player?.ApplyContent(Library.Items);

        if (SessionReview is { } review)
        {
            var recording = items.FirstOrDefault(item => item.FilePath == review.Recording.FilePath);
            if (recording is null)
            {
                var wasSession = Route == AppRoute.Session;
                CloseSessionReview();
                if (wasSession)
                    ShowLibrary();
            }
            else
            {
                review.Apply(recording, items.Where(item => item.Automated && item.SourceSessionPath == recording.FilePath).ToList());
            }
        }

        if (_sessionOrigin is { } origin)
        {
            var recording = items.FirstOrDefault(item => item.FilePath == origin.Recording.FilePath);
            if (recording is null)
            {
                var leave = Route is AppRoute.Player or AppRoute.Session;
                CloseSessionReview();
                ClearPlayer();
                if (leave)
                    ShowLibrary();
            }
            else
            {
                _sessionOrigin = origin with { Recording = recording };
            }
        }
        TryRestore();
    }

    private void OnReceived(string method, JsonElement content)
    {
        _appToasts.OnReceived(method, content);
        Settings.OnReceived(method, content);
        Streamer?.OnReceived(method, content);
#if TRIPT_TRAINING
        TrainingPage?.OnReceived(method, content);
        ModelPicker.OnReceived(method, content);
        Player?.Training?.OnReceived(method, content);
#endif
        switch (method)
        {
            case "state" when Messages.Read<StateMessage>(content)?.State is { } state:
                RecorderBar.Apply(state);
                Preferences.ApplyState(content);
                break;
            case "content" when Messages.Read<ContentMessage>(content) is { } message:
                ApplyContent(message.Content ?? []);
                break;
            case "settings":
                Preferences.ApplySettings(content);
                break;
            case "trash":
                Preferences.ApplyTrash(content);
                Library.ApplyTrash(content);
                break;
            case "storageStatus":
                Library.ApplyStorageStatus(content);
                break;
            case "windowVisibility":
                Preferences.ApplyWindowVisibility(content);
                UpdateSettingsActive();
                break;
            case "importProgress" when Messages.Read<ImportProgressMessage>(content) is { } progress:
                Player?.ApplyImportProgress(progress.Id, progress.Status, progress.Error);
                ClipJobs.ApplyImportProgress(progress.Id, progress.Status, progress.Content, progress.Error);
                break;
            case "error":
                RecorderBar.Pending = false;
                break;
        }
    }
}
