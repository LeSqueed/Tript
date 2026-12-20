// SPDX-License-Identifier: GPL-2.0-or-later
// Copyright (c) 2026 LeSqueed and the Tript contributors

using System.Text.Json;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Tript.Desktop.Settings;
using Tript.Desktop.Toasts;

namespace Tript.Desktop.ViewModels.Settings;

internal sealed partial class SettingsTabViewModel(SettingsViewModel owner, string id, string label) : ViewModelBase
{
    [ObservableProperty]
    private bool _isActive;

    public string Id { get; } = id;

    public string Label { get; } = label;

    [RelayCommand]
    private void Select() => owner.ShowPage(Id);
}

// SettingsView.tsx: the eight tabs over one page at a time. Settings stays alive for the whole app
// (the web keeps it mounted and hidden), so the last tab, the storage report and model states survive
// leaving it; the page itself starts fresh whenever its tab opens.
internal sealed partial class SettingsViewModel : ViewModelBase
{
    private static readonly (string Id, string Label)[] PageList =
    [
        ("general", "General"),
        ("recording", "Recording"),
        ("buffer", "Highlights"),
        ("storage", "Storage"),
        ("audio", "Audio"),
        ("capture", "Capture"),
        ("game", "Games"),
        ("hotkeys", "Hotkeys"),
    ];

    private readonly Action<string, object?> _send;
    private readonly Action<ToastSpec> _toast;
    private readonly IToastTimers _timers;
    private readonly Func<string> _newId;
    private List<GameModelStatus> _modelStatuses = [];
    private bool _active;
    private string? _pendingFocus;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CurrentPage), nameof(ShowLoading))]
    private string _page = "general";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowLoading))]
    private SettingsPageViewModel? _currentPage;

    public SettingsViewModel(Action<string, object?> send, Action<ToastSpec> toast, IToastTimers timers,
        Func<string>? newId = null)
    {
        _send = send;
        _toast = toast;
        _timers = timers;
        _newId = newId ?? (() => Guid.NewGuid().ToString());
        Controller = new SettingsController(send, _newId);
        Storage = new StorageState(send);
        Tabs = PageList.Select(page => new SettingsTabViewModel(this, page.Id, page.Label)).ToList();
        Controller.Changed += _ =>
        {
            if (CurrentPage is null && Controller.HasSettings)
                OpenPage();
            OnPropertyChanged(nameof(ShowLoading));
        };
        Controller.UpdateResultChanged += result => (CurrentPage as GamePageViewModel)?.OnUpdateResult(result);
        UpdateTabs();
    }

    public SettingsController Controller { get; }

    public StorageState Storage { get; }

    public IReadOnlyList<SettingsTabViewModel> Tabs { get; }

    public bool ShowLoading => !Controller.HasSettings;

    public IReadOnlyList<GameModelStatus> ModelStatuses => _modelStatuses;

    // What useSettings, useStorage and SettingsView ask for when the connection opens.
    public void Connect()
    {
        _send("ListSettings", null);
        _send("GetStorageStatus", null);
        _send("GetStorageReport", null);
        _send("ListGames", null);
    }

    public void ShowPage(string page)
    {
        if (page == Page && CurrentPage is not null)
            return;
        Page = page;
        UpdateTabs();
        OpenPage();
    }

    // The tab list's arrow keys: the next or previous tab, wrapping round.
    public void MoveTab(int direction)
    {
        var index = Array.FindIndex(PageList, page => page.Id == Page);
        ShowPage(PageList[(index + direction + PageList.Length) % PageList.Length].Id);
    }

    // focusGameId: open the Games tab and ring the game's row.
    public void FocusGame(string gameId)
    {
        _pendingFocus = gameId;
        ShowPage("game");
        ApplyFocus();
    }

    // route === 'settings' && windowVisible: only then are audio meters asked for.
    public void SetActive(bool active)
    {
        _active = active;
        (CurrentPage as AudioPageViewModel)?.SetVisible(active);
    }

    public void OnReceived(string method, JsonElement content)
    {
        switch (method)
        {
            case "settings":
                Controller.ApplySettings(content);
                return;
            case "settingsUpdateResult":
                Controller.ApplyUpdateResult(content);
                return;
            case "storageStatus":
            case "storageReport":
                Storage.OnMessage(method, content);
                return;
            case "modelStatus":
                if (GameModelStatus.ReadAll(content) is { } statuses)
                {
                    _modelStatuses = statuses;
                    (CurrentPage as GamePageViewModel)?.ModelStatusChanged();
                }
                return;
        }
        CurrentPage?.OnMessage(method, content);
    }

    private void OpenPage()
    {
        var previous = CurrentPage;
        CurrentPage = Controller.HasSettings ? CreatePage(Page) : null;
        previous?.Dispose();
        if (CurrentPage is AudioPageViewModel audio)
            audio.SetVisible(_active);
        ApplyFocus();
    }

    private void ApplyFocus()
    {
        if (_pendingFocus is not { } gameId || CurrentPage is not GamePageViewModel games)
            return;
        _pendingFocus = null;
        games.Focus(gameId);
    }

    private SettingsPageViewModel CreatePage(string page) => page switch
    {
        "recording" => new RecordingPageViewModel(Controller),
        "buffer" => new HighlightsPageViewModel(Controller),
        "storage" => new StoragePageViewModel(Controller, Storage, _send),
        "audio" => new AudioPageViewModel(Controller, _send, _timers, _newId),
        "capture" => new CapturePageViewModel(Controller, _send),
        "game" => new GamePageViewModel(Controller, _send, _newId, () => _modelStatuses, _toast, _timers),
        "hotkeys" => new HotkeysPageViewModel(Controller, _send),
        _ => new GeneralPageViewModel(Controller, _send),
    };

    private void UpdateTabs()
    {
        foreach (var tab in Tabs)
            tab.IsActive = tab.Id == Page;
    }
}
