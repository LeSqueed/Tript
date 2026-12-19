// SPDX-License-Identifier: GPL-2.0-or-later
// Copyright (c) 2026 LeSqueed and the Tript contributors

using System.Text.Json;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Tript.App;
using Tript.Desktop.Backend;
using Tript.Desktop.Player.Model;

namespace Tript.Desktop.ViewModels;

// What the view models need from the in-process host.
internal interface IBackendClient
{
    event Action<string, JsonElement>? Received;

    void Send(string method, object? parameters = null);

    Task<Avalonia.Media.Imaging.Bitmap?> LoadThumbnailAsync(string wirePath, CancellationToken cancellationToken);

    string? ResolveRecording(string wirePath);
}

internal sealed partial class MainViewModel : ViewModelBase, IPlayerHost
{
    private readonly IBackendClient _backend;
    private readonly DispatcherTimer _clock;
    private readonly Dictionary<NavItemViewModel, ViewModelBase> _pages = [];
    private readonly NavItemViewModel _libraryNav;
    private readonly NavItemViewModel _settingsNav;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsPlayer), nameof(PlayerTitle))]
    private ViewModelBase _currentPage;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasError))]
    private string? _error;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasNotice))]
    private ClipJobResult? _notice;

    [ObservableProperty]
    private string? _playerTitle;

    [ObservableProperty]
    private bool _isFullscreen;

    public MainViewModel(IBackendClient backend)
    {
        _backend = backend;
        RecorderBar = new RecorderBarViewModel((method, parameters) => _backend.Send(method, parameters));
        ClipJobs = new ClipJobQueue((method, parameters) => _backend.Send(method, parameters), OnClipFinished);
        ClipJobs.CountChanged += () => OnPropertyChanged(nameof(ClipJobLabel));
        Library = new LibraryViewModel(_backend.LoadThumbnailAsync, OpenPlayer);

        _libraryNav = AddPage("Library", "IconLibrary", Library);
        AddPage("Sessions", "IconSessions", new PlaceholderViewModel("Sessions", "M4"));
        AddPage("Streamer", "IconStreamer", new PlaceholderViewModel("Streamer", "M6"));
        _settingsNav = AddPage("Settings", "IconSettings", new PlaceholderViewModel("Settings", "M5"));
        _currentPage = Library;
        _libraryNav.IsActive = true;

        _backend.Received += OnReceived;
        _clock = new DispatcherTimer(TimeSpan.FromSeconds(1), DispatcherPriority.Background,
            (_, _) => RecorderBar.Tick(DateTimeOffset.Now));
        _clock.Start();
    }

    public RecorderBarViewModel RecorderBar { get; }

    public LibraryViewModel Library { get; }

    public List<NavItemViewModel> Navigation { get; } = [];

    public bool IsPlayer => CurrentPage is PlayerViewModel;

    public bool HasError => Error is not null;

    public HostPreferences Preferences { get; } = new();

    public ClipJobQueue ClipJobs { get; }

    // RecorderBar.tsx's clip-job chip.
    public string? ClipJobLabel => ClipJobs.Count switch
    {
        0 => null,
        1 => "Creating clip",
        var count => $"Creating {count} clips",
    };

    public bool HasNotice => Notice is not null;

    public string? NoticeText => Notice is { } notice
        ? notice.Item is not null ? $"Created \"{notice.Title}\"." : $"Creating \"{notice.Title}\" failed."
        : null;

    public string? NoticeNote => Notice?.Error;

    public bool NoticeHasView => Notice?.Item is not null;

    public bool NoticeIsError => Notice is { Item: null };

    public ThumbnailLoader Thumbnails => _backend.LoadThumbnailAsync;

    // The handshake a React client sends on connect, then the library listing it asks for.
    public void Connect()
    {
        _backend.Send("NewConnection");
        _backend.Send("ListContent");
        _backend.Send("ListTrash");
    }

    // useAppNavigation.openInPlayer from the library: a recording without its own video plays as its
    // session's playlist; anything else steps through the library's current results.
    public void OpenPlayer(ContentCardViewModel card)
    {
        var item = card.Item;
        var navigation = LibraryViewModel.LacksMainVideoOf(item)
            ? LibraryViewModel.SessionPlaylist(item, Library.Items)
            : Library.Results;
        var requested = navigation.FirstOrDefault(candidate => candidate.FilePath == item.FilePath) ?? navigation.FirstOrDefault();
        if (requested is null)
            return;
        ShowPlayer(new PlayerViewModel(this, requested, navigation, Library.Items));
    }

    public void Send(string method, object? parameters = null) => _backend.Send(method, parameters);

    public string? ResolveRecording(string wirePath) => _backend.ResolveRecording(wirePath);

    public void EnqueueClip(CreateClipParameters parameters) => ClipJobs.Enqueue(parameters);

    public void LeavePlayer()
    {
        if (CurrentPage is PlayerViewModel)
            ShowLibrary();
    }

    public void ItemShown(ContentItem item) => PlayerTitle = ContentPresentation.Label(item);

    public void SetFullscreen(bool fullscreen) => IsFullscreen = fullscreen;

    public void ShowLibrary() => Navigate(_libraryNav);

    public void ShowSettings() => Navigate(_settingsNav);

    [RelayCommand]
    private void DismissError() => Error = null;

    [RelayCommand]
    private void DismissNotice() => Notice = null;

    // The clip-created toast's View: open the new clip, in the playing player when there is one.
    [RelayCommand]
    private void ViewNotice()
    {
        if (Notice?.Item is not { } clip)
            return;
        Notice = null;
        var fresh = Library.Items.FirstOrDefault(candidate => candidate.FilePath == clip.FilePath) ?? clip;
        if (CurrentPage is PlayerViewModel player)
            player.Adopt(fresh);
        else
            ShowPlayer(new PlayerViewModel(this, fresh, Library.Results, Library.Items));
    }

    partial void OnNoticeChanged(ClipJobResult? value)
    {
        OnPropertyChanged(nameof(NoticeText));
        OnPropertyChanged(nameof(NoticeNote));
        OnPropertyChanged(nameof(NoticeHasView));
        OnPropertyChanged(nameof(NoticeIsError));
    }

    partial void OnCurrentPageChanged(ViewModelBase? oldValue, ViewModelBase newValue)
    {
        if (oldValue is PlayerViewModel player && !ReferenceEquals(oldValue, newValue))
            player.Dispose();
        if (newValue is not PlayerViewModel)
        {
            PlayerTitle = null;
            IsFullscreen = false;
        }
    }

    private void ShowPlayer(PlayerViewModel player)
    {
        foreach (var nav in Navigation)
            nav.IsActive = nav == _libraryNav;
        CurrentPage = player;
        PlayerTitle = player.Title;
    }

    private void OnClipFinished(ClipJobResult result) => Notice = result;

    private NavItemViewModel AddPage(string title, string glyph, ViewModelBase page)
    {
        var item = new NavItemViewModel(title, glyph, Navigate);
        _pages[item] = page;
        Navigation.Add(item);
        return item;
    }

    private void Navigate(NavItemViewModel item)
    {
        foreach (var nav in Navigation)
            nav.IsActive = nav == item;
        CurrentPage = _pages[item];
    }

    private void OnReceived(string method, JsonElement content)
    {
        switch (method)
        {
            case "state" when Messages.Read<StateMessage>(content)?.State is { } state:
                RecorderBar.Apply(state);
                Preferences.ApplyState(content);
                break;
            case "content" when Messages.Read<ContentMessage>(content) is { } message:
                Library.SetContent(message.Content ?? []);
                (CurrentPage as PlayerViewModel)?.ApplyContent(Library.Items);
                break;
            case "settings":
                Preferences.ApplySettings(content);
                break;
            case "trash":
                Preferences.ApplyTrash(content);
                break;
            case "windowVisibility":
                Preferences.ApplyWindowVisibility(content);
                break;
            case "importProgress" when Messages.Read<ImportProgressMessage>(content) is { } progress:
                (CurrentPage as PlayerViewModel)?.ApplyImportProgress(progress.Id, progress.Status, progress.Error);
                ClipJobs.ApplyImportProgress(progress.Id, progress.Status, progress.Content, progress.Error);
                break;
            case "error" when Messages.Read<MessageText>(content)?.Message is { Length: > 0 } message:
                Error = message;
                RecorderBar.Pending = false;
                break;
        }
    }
}
