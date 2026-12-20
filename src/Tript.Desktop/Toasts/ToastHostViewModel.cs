// SPDX-License-Identifier: GPL-2.0-or-later
// Copyright (c) 2026 LeSqueed and the Tript contributors

using System.Collections.ObjectModel;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Tript.Desktop.Toasts;

// One-shot timers; the dispatcher in the app, a manual clock in tests.
internal interface IToastTimers
{
    IDisposable After(int milliseconds, Action callback);
}

internal sealed class DispatcherToastTimers : IToastTimers
{
    public IDisposable After(int milliseconds, Action callback) =>
        DispatcherTimer.RunOnce(callback, TimeSpan.FromMilliseconds(milliseconds), DispatcherPriority.Normal);
}

// Port of ToastProvider.tsx: lifetimes, hover hold with a grace period, and the exit delay.
internal sealed class ToastHostViewModel
{
    public const int ExitMs = 180;
    public const int ReleaseGraceMs = 400;

    private readonly IToastTimers _timers;
    private readonly Dictionary<int, bool> _hover = [];
    private readonly Dictionary<int, (int Duration, IDisposable Handle)> _lifetimes = [];
    private readonly Dictionary<int, IDisposable> _exits = [];
    private readonly Dictionary<int, IDisposable> _graces = [];
    private List<ToastItem> _items = [];
    private int _nextId;

    public ToastHostViewModel(IToastTimers? timers = null)
    {
        _timers = timers ?? new DispatcherToastTimers();
    }

    public IToastTimers Timers => _timers;

    public IReadOnlyList<ToastItem> Items => _items;

    // What is on screen (waiting toasts are not), oldest first.
    public ObservableCollection<ToastViewModel> Rendered { get; } = [];

    public int Push(ToastSpec spec)
    {
        var id = ++_nextId;
        _hover[id] = false;
        SetItems(ToastModel.Push(_items, spec, id));
        return id;
    }

    public void Dismiss(string key) => SetItems(ToastModel.DismissKey(_items, key));

    public void DismissSelf(int id)
    {
        var item = _items.FirstOrDefault(toast => toast.Id == id);
        if (item is null)
            return;
        SetItems(ToastModel.DismissItem(_items, id));
        item.OnDismiss?.Invoke();
    }

    public void NoteHover(int id, bool hovered)
    {
        _hover[id] = hovered;
        if (hovered)
        {
            if (_graces.Remove(id, out var grace))
                grace.Dispose();
            return;
        }
        var item = _items.FirstOrDefault(toast => toast.Id == id);
        if (item is null || item.State != ToastState.Visible || !item.Held)
            return;
        _graces[id] = _timers.After(ReleaseGraceMs, () =>
        {
            _graces.Remove(id);
            SetItems(ToastModel.Release(_items, id));
        });
    }

    public ToastItem? Find(string key) => _items.FirstOrDefault(toast => toast.Key == key && toast.State != ToastState.Leaving);

    private void SetItems(List<ToastItem> items)
    {
        _items = items;
        SyncLifetimes();
        SyncExits();
        SyncRendered();
    }

    private void SyncLifetimes()
    {
        foreach (var (id, entry) in _lifetimes.ToList())
        {
            var item = _items.FirstOrDefault(toast => toast.Id == id);
            if (item is null || item.State != ToastState.Visible || item.Duration == 0 || item.Duration != entry.Duration)
            {
                entry.Handle.Dispose();
                _lifetimes.Remove(id);
            }
        }
        foreach (var item in _items)
        {
            if (item.State != ToastState.Visible || item.Duration <= 0 || _lifetimes.ContainsKey(item.Id))
                continue;
            var id = item.Id;
            var handle = _timers.After(item.Duration, () =>
            {
                _lifetimes.Remove(id);
                SetItems(ToastModel.Expire(_items, id, _hover.GetValueOrDefault(id)));
            });
            _lifetimes[id] = (item.Duration, handle);
        }
    }

    private void SyncExits()
    {
        var leaving = _items.Where(toast => toast.State == ToastState.Leaving).Select(toast => toast.Id).ToHashSet();
        foreach (var (id, handle) in _exits.ToList())
        {
            if (!leaving.Contains(id))
            {
                handle.Dispose();
                _exits.Remove(id);
            }
        }
        foreach (var id in leaving)
        {
            if (_exits.ContainsKey(id))
                continue;
            _exits[id] = _timers.After(ExitMs, () =>
            {
                _exits.Remove(id);
                SetItems(ToastModel.Remove(_items, id));
            });
        }
    }

    private void SyncRendered()
    {
        var shown = _items.Where(toast => toast.State != ToastState.Waiting).ToList();
        var existing = Rendered.ToDictionary(toast => toast.Id);
        for (var i = Rendered.Count - 1; i >= 0; i--)
        {
            if (shown.All(toast => toast.Id != Rendered[i].Id))
                Rendered.RemoveAt(i);
        }
        for (var i = 0; i < shown.Count; i++)
        {
            var item = shown[i];
            if (existing.TryGetValue(item.Id, out var view))
            {
                view.Update(item);
                var at = Rendered.IndexOf(view);
                if (at != i)
                    Rendered.Move(at, i);
            }
            else
            {
                Rendered.Insert(i, new ToastViewModel(item, this));
            }
        }
    }
}

internal sealed partial class ToastViewModel : ObservableObject
{
    private readonly ToastHostViewModel _host;

    [ObservableProperty]
    private bool _leaving;

    [ObservableProperty]
    private IReadOnlyList<ToastActionViewModel> _actions = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasNote))]
    private string? _note;

    public ToastViewModel(ToastItem item, ToastHostViewModel host)
    {
        _host = host;
        Item = item;
        Update(item);
    }

    public ToastItem Item { get; private set; }

    public int Id => Item.Id;

    public ToastKind Kind => Item.Kind;

    public bool IsSuccess => Item.Kind == ToastKind.Success;

    public bool IsError => Item.Kind == ToastKind.Error;

    public bool IsWarning => Item.Kind == ToastKind.Warning;

    public string IconKey => Item.Kind switch
    {
        ToastKind.Success => "IconCheckCircle",
        ToastKind.Error => "IconErrorCircle",
        ToastKind.Warning => "IconAlertTriangle",
        _ => "IconInfoCircle",
    };

    public string? Title => Item.Title;

    public bool HasTitle => Item.Title is not null;

    public string Message => Item.Message;

    public bool HasNote => Note is not null;

    public bool HasActions => Actions.Count > 0;

    public bool Dismissible => Item.Dismissible;

    public int Duration => Item.Duration;

    public bool HasTimer => Item.Duration > 0;

    public string? TestId => Item.TestId;

    public void Update(ToastItem item)
    {
        Item = item;
        Leaving = item.State == ToastState.Leaving;
        Note = item.Note;
        Actions = (item.Actions ?? []).Select(action => new ToastActionViewModel(action)).ToList();
        OnPropertyChanged(nameof(HasActions));
    }

    public void Hover(bool hovered) => _host.NoteHover(Id, hovered);

    [RelayCommand]
    private void Dismiss() => _host.DismissSelf(Id);
}

internal sealed class ToastActionViewModel(ToastAction action)
{
    public string Label => action.Label;

    public bool IsPrimary => action.Variant == "primary";

    public bool IsGhost => action.Variant == "ghost";

    public bool IsDanger => action.Variant == "danger";

    public bool Enabled => !action.Disabled;

    public IRelayCommand Command { get; } = new RelayCommand(action.OnClick);
}
