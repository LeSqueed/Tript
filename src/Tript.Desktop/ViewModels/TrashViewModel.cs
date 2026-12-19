// SPDX-License-Identifier: GPL-2.0-or-later
// Copyright (c) 2026 LeSqueed and the Tript contributors

using System.Collections.ObjectModel;
using System.Globalization;
using System.Text.Json;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Tript.App;
using Tript.Desktop.Library;

namespace Tript.Desktop.ViewModels;

internal sealed partial class TrashRowViewModel : ObservableObject
{
    private readonly TrashViewModel _owner;

    [ObservableProperty]
    private bool _selected;

    public TrashRowViewModel(TrashEntry entry, double nowSeconds, bool selected, TrashViewModel owner)
    {
        Entry = entry;
        _owner = owner;
        _selected = selected;
        Label = TrashModel.Label(entry);
        var chips = new List<Chip> { new(TrashModel.TypeLabel(entry), ChipKind.Type) };
        if (Catalogue.CleanGame(entry.Game) is { } game)
            chips.Add(new Chip(game));
        if (TrashModel.FormatDuration(entry) is { } duration)
            chips.Add(new Chip(duration));
        if (TrashModel.FormatSize(entry) is { } size)
            chips.Add(new Chip(size));
        Chips = chips;
        Times = $"{TrashModel.FormatDeletedAt(entry, nowSeconds)} · {TrashModel.FormatPurgeAt(entry, nowSeconds)}";
    }

    public TrashEntry Entry { get; }

    public string Label { get; }

    public IReadOnlyList<Chip> Chips { get; }

    public string Times { get; }

    public string SelectLabel => $"Select {Label}";

    public string RestoreLabel => $"Restore {Label}";

    public string DeleteLabel => $"Delete {Label} permanently";

    partial void OnSelectedChanged(bool value) => _owner.SetSelected(Entry.Id, value);

    [RelayCommand]
    private void Restore() => _owner.Restore([Entry.Id]);

    [RelayCommand]
    private void Delete() => _owner.RequestPurge([Entry], whole: false);
}

// trash/useTrash.ts (state + commands) and trash/TrashList.tsx (selection, purge confirmation).
internal sealed partial class TrashViewModel : ViewModelBase
{
    private readonly Action<string, object?> _send;
    private readonly Func<double> _now;
    private List<string> _selected = [];
    private IReadOnlyList<TrashEntry> _visible = [];
    private (IReadOnlyList<TrashEntry> Entries, bool Whole)? _pending;

    [ObservableProperty]
    private bool _loaded;

    [ObservableProperty]
    private DeleteConfirmationViewModel? _confirmation;

    public TrashViewModel(Action<string, object?> send, Func<double> now)
    {
        _send = send;
        _now = now;
    }

    public event Action? EntriesChanged;

    // The library's Clear filters, offered when its filters hide every entry.
    public Action? ClearFilters { get; set; }

    public TrashState State { get; private set; } = TrashModel.Empty;

    public IReadOnlyList<TrashEntry> Entries => State.Entries;

    public double RetentionHours => State.RetentionHours;

    public bool Filtered { get; private set; }

    public int SourceCount => Entries.Count;

    public ObservableCollection<TrashRowViewModel> Rows { get; } = [];

    public IReadOnlyList<string> Selection => _selected;

    public int SelectedCount => _selected.Count;

    public string SelectionCountText => string.Create(CultureInfo.InvariantCulture, $"{_selected.Count} selected");

    public bool HasSelection => _selected.Count > 0;

    public bool EverythingSelected => SelectionModel.AllSelected(_visible.Select(entry => entry.Id).ToList(), _selected);

    public string SelectAllLabel => EverythingSelected ? "Deselect all" : "Select all";

    public string CountText => string.Create(CultureInfo.InvariantCulture,
        $"{_visible.Count} item{(_visible.Count == 1 ? string.Empty : "s")}");

    public bool HasEntries => _visible.Count > 0;

    public string RetentionText => TrashModel.RetentionNotice(RetentionHours);

    public bool ShowLoading => !Loaded;

    public bool ShowEmptyFiltered => Loaded && _visible.Count == 0 && Filtered;

    public bool ShowEmpty => Loaded && _visible.Count == 0 && !Filtered;

    public bool ShowList => Loaded && _visible.Count > 0;

    public string EmptyFilteredText => FilterMismatchText(SourceCount, "deleted item");

    public static string FilterMismatchText(int total, string noun) => string.Create(CultureInfo.InvariantCulture,
        $"None of your {total} {noun}{(total == 1 ? string.Empty : "s")} matches these filters.");

    public void Apply(JsonElement content)
    {
        if (TrashModel.Parse(content) is not { } state)
            return;
        State = state;
        Loaded = true;
        OnPropertyChanged(nameof(Entries));
        OnPropertyChanged(nameof(RetentionHours));
        OnPropertyChanged(nameof(RetentionText));
        EntriesChanged?.Invoke();
    }

    // The entries the library's filters leave.
    public void SetVisible(IReadOnlyList<TrashEntry> entries, bool filtered)
    {
        _visible = entries;
        Filtered = filtered;
        var live = entries.Select(entry => entry.Id).ToHashSet(StringComparer.Ordinal);
        _selected = SelectionModel.Prune(_selected, live);
        Rebuild();
    }

    public void Restore(IReadOnlyList<string> ids)
    {
        if (ids.Count > 0)
            _send("RestoreTrash", new RestoreTrashParameters { EntryIds = [.. ids] });
    }

    public void SetSelected(string id, bool selected)
    {
        if (_selected.Contains(id) == selected)
            return;
        _selected = SelectionModel.Toggle(_selected, id);
        NotifySelection();
    }

    public void RequestPurge(IReadOnlyList<TrashEntry> entries, bool whole)
    {
        _pending = (entries, whole);
        var names = entries.Select(TrashModel.Label).ToList();
        var spec = whole
            ? DeleteConfirmation.Make(names, RetentionHours, permanentOnly: true, title: "Empty the trash?", confirmLabel: "Empty trash")
            : DeleteConfirmation.Make(names, RetentionHours, permanentOnly: true);
        Confirmation = new DeleteConfirmationViewModel(spec, (_, _) => ConfirmPurge(), CancelPurge);
    }

    public void CancelPurge()
    {
        _pending = null;
        Confirmation = null;
    }

    public void ConfirmPurge()
    {
        if (_pending is not { } pending)
            return;
        if (pending.Whole)
        {
            _send("PurgeTrash", null);
            _selected = [];
        }
        else
        {
            var ids = pending.Entries.Select(entry => entry.Id).ToList();
            if (ids.Count > 0)
                _send("PurgeTrash", new PurgeTrashParameters { EntryIds = ids });
            _selected = SelectionModel.Remove(_selected, ids);
        }
        _pending = null;
        Confirmation = null;
        Rebuild();
    }

    [RelayCommand]
    private void ClearFiltersRequested() => ClearFilters?.Invoke();

    [RelayCommand]
    private void ToggleAll()
    {
        var ids = _visible.Select(entry => entry.Id).ToList();
        _selected = EverythingSelected ? SelectionModel.Remove(_selected, ids) : SelectionModel.Add(_selected, ids);
        Rebuild();
    }

    [RelayCommand]
    private void RestoreSelected()
    {
        Restore(_selected);
        _selected = [];
        Rebuild();
    }

    [RelayCommand]
    private void DeleteSelected() =>
        RequestPurge(_visible.Where(entry => _selected.Contains(entry.Id)).ToList(), whole: false);

    [RelayCommand]
    private void EmptyTrash() => RequestPurge(Entries, whole: true);

    private void Rebuild()
    {
        var now = _now();
        Rows.Clear();
        foreach (var entry in _visible)
            Rows.Add(new TrashRowViewModel(entry, now, _selected.Contains(entry.Id), this));
        OnPropertyChanged(nameof(CountText));
        OnPropertyChanged(nameof(HasEntries));
        OnPropertyChanged(nameof(ShowLoading));
        OnPropertyChanged(nameof(ShowEmpty));
        OnPropertyChanged(nameof(ShowEmptyFiltered));
        OnPropertyChanged(nameof(ShowList));
        OnPropertyChanged(nameof(EmptyFilteredText));
        NotifySelection();
    }

    private void NotifySelection()
    {
        OnPropertyChanged(nameof(Selection));
        OnPropertyChanged(nameof(SelectedCount));
        OnPropertyChanged(nameof(SelectionCountText));
        OnPropertyChanged(nameof(HasSelection));
        OnPropertyChanged(nameof(EverythingSelected));
        OnPropertyChanged(nameof(SelectAllLabel));
    }

    partial void OnLoadedChanged(bool value) => Rebuild();
}
