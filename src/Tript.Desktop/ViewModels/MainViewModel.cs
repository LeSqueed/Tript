// SPDX-License-Identifier: GPL-2.0-or-later
// Copyright (c) 2026 LeSqueed and the Tript contributors

using System.Text.Json;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Tript.Desktop.Backend;

namespace Tript.Desktop.ViewModels;

// What the view models need from the in-process host.
internal interface IBackendClient
{
    event Action<string, JsonElement>? Received;

    void Send(string method, object? parameters = null);

    Task<Avalonia.Media.Imaging.Bitmap?> LoadThumbnailAsync(string wirePath, CancellationToken cancellationToken);

    string? ResolveRecording(string wirePath);
}

internal sealed partial class MainViewModel : ViewModelBase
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

    public MainViewModel(IBackendClient backend)
    {
        _backend = backend;
        RecorderBar = new RecorderBarViewModel((method, parameters) => _backend.Send(method, parameters));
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

    public string? PlayerTitle => (CurrentPage as PlayerViewModel)?.Title;

    public bool HasError => Error is not null;

    // The handshake a React client sends on connect, then the library listing it asks for.
    public void Connect()
    {
        _backend.Send("NewConnection");
        _backend.Send("ListContent");
    }

    public void OpenPlayer(ContentCardViewModel card) =>
        CurrentPage = new PlayerViewModel(card.Item, _backend.ResolveRecording(card.Item.FilePath), ShowLibrary);

    public void ShowLibrary() => Navigate(_libraryNav);

    public void ShowSettings() => Navigate(_settingsNav);

    [RelayCommand]
    private void DismissError() => Error = null;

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
                break;
            case "content" when Messages.Read<ContentMessage>(content) is { } message:
                Library.SetContent(message.Content ?? []);
                break;
            case "error" when Messages.Read<MessageText>(content)?.Message is { Length: > 0 } message:
                Error = message;
                RecorderBar.Pending = false;
                break;
        }
    }
}
