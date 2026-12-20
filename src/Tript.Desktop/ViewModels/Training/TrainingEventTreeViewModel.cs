// SPDX-License-Identifier: GPL-2.0-or-later
// Copyright (c) 2026 LeSqueed and the Tript contributors

#if TRIPT_TRAINING
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Tript.Desktop.Training;

namespace Tript.Desktop.ViewModels.Training;

internal sealed record TrainingTreeActions(
    Action<TrainingEvent> Edit,
    Action<TrainingEvent> Region,
    Action<int, int?> Move,
    Action<TrainingEvent>? Select = null,
    Action<TrainingEvent>? Delete = null,
    Action<TrainingEvent>? AddFixedLabel = null,
    Func<TrainingEvent, bool>? CanAddFixedLabel = null,
    Func<TrainingEvent, string>? EventMeta = null,
    Action<TrainingRegionGroup>? RenameGroup = null,
    Action<TrainingRegionGroup>? RegionGroup = null,
    Action<TrainingRegionGroup>? DeleteGroup = null);

// TrainingEventTree.tsx: one folder per region group plus Ungrouped. Events are dragged between
// folders by their handle.
internal sealed partial class TrainingEventTreeViewModel(TrainingTreeActions actions, bool compact = false) : ViewModelBase
{
    private IReadOnlyList<TrainingEvent> _events = [];

    [ObservableProperty]
    private IReadOnlyList<TrainingFolderViewModel> _folders = [];

    public bool Compact { get; } = compact;

    public TrainingTreeActions Actions { get; } = actions;

    public int? DraggingEventId { get; private set; }

    public void Update(IReadOnlyList<TrainingEvent> events, IReadOnlyList<TrainingRegionGroup> groups, int? activeClassId = null)
    {
        _events = events;
        var folders = groups
            .Select(group => new TrainingFolderViewModel(this, group, events.Where(item => item.RegionGroupId == group.Id), activeClassId))
            .ToList();
        folders.Add(new TrainingFolderViewModel(this, null,
            events.Where(item => item.RegionGroupId is not { } groupId || !groups.Any(group => group.Id == groupId)),
            activeClassId));
        Folders = folders;
    }

    public void BeginDrag(int eventId)
    {
        DraggingEventId = eventId;
        foreach (var row in Folders.SelectMany(folder => folder.Members))
            row.IsDragging = row.Event.Id == eventId;
    }

    public void DragOver(TrainingFolderViewModel? folder)
    {
        foreach (var candidate in Folders)
            candidate.IsDropTarget = ReferenceEquals(candidate, folder);
    }

    public void Drop(TrainingFolderViewModel folder)
    {
        var eventId = DraggingEventId;
        EndDrag();
        if (eventId is { } id && _events.Any(item => item.Id == id))
            Actions.Move(id, folder.Group?.Id);
    }

    public void EndDrag()
    {
        DraggingEventId = null;
        foreach (var folder in Folders)
        {
            folder.IsDropTarget = false;
            foreach (var row in folder.Members)
                row.IsDragging = false;
        }
    }
}

internal sealed partial class TrainingFolderViewModel : ViewModelBase
{
    private readonly TrainingEventTreeViewModel _tree;

    [ObservableProperty]
    private bool _isDropTarget;

    public TrainingFolderViewModel(TrainingEventTreeViewModel tree, TrainingRegionGroup? group, IEnumerable<TrainingEvent> members,
        int? activeClassId)
    {
        _tree = tree;
        Group = group;
        Members = members.Select(item => new TrainingTreeEventViewModel(tree, item, activeClassId)).ToList();
    }

    public TrainingRegionGroup? Group { get; }

    public string Name => Group?.Name ?? "Ungrouped";

    public string CountText => $"{Members.Count} {TrainingMetrics.Plural(Members.Count, "event", "events")}";

    public string ListName => $"{Name} events";

    public IReadOnlyList<TrainingTreeEventViewModel> Members { get; }

    public bool IsEmpty => Members.Count == 0;

    public bool ShowRename => Group is not null && _tree.Actions.RenameGroup is not null;

    public bool ShowRegion => Group is not null && _tree.Actions.RegionGroup is not null;

    public bool ShowDelete => Group is not null && _tree.Actions.DeleteGroup is not null;

    [RelayCommand]
    private void Rename() => _tree.Actions.RenameGroup?.Invoke(Group!);

    [RelayCommand]
    private void Region() => _tree.Actions.RegionGroup?.Invoke(Group!);

    [RelayCommand]
    private void Delete() => _tree.Actions.DeleteGroup?.Invoke(Group!);
}

internal sealed partial class TrainingTreeEventViewModel(TrainingEventTreeViewModel tree, TrainingEvent trainingEvent, int? activeClassId)
    : ViewModelBase
{
    [ObservableProperty]
    private bool _isDragging;

    public TrainingEvent Event { get; } = trainingEvent;

    public string Name => Event.Name;

    public string Swatch => Event.IsOcr ? "OCR" : Event.ClassId.ToString(CultureInfo.InvariantCulture);

    public string Meta => tree.Actions.EventMeta?.Invoke(Event) ?? (Event.IsOcr ? $"OCR · {Event.Type}" : Event.Type);

    public bool IsActive => activeClassId == Event.ClassId;

    public bool Selectable => tree.Actions.Select is not null;

    public bool ShowAddFixedLabel => Event.FixedPosition == true && tree.Actions.AddFixedLabel is not null;

    public bool CanAddFixedLabel => tree.Actions.CanAddFixedLabel?.Invoke(Event) ?? true;

    public string AddFixedLabelName => $"Add fixed label for {Event.Name}";

    public bool ShowDelete => tree.Actions.Delete is not null;

    [RelayCommand]
    private void Select() => tree.Actions.Select?.Invoke(Event);

    [RelayCommand]
    private void Edit() => tree.Actions.Edit(Event);

    [RelayCommand]
    private void Region() => tree.Actions.Region(Event);

    [RelayCommand]
    private void Delete() => tree.Actions.Delete?.Invoke(Event);

    [RelayCommand]
    private void AddFixedLabel() => tree.Actions.AddFixedLabel?.Invoke(Event);
}
#endif
