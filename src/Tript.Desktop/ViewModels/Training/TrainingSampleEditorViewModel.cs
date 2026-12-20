// SPDX-License-Identifier: GPL-2.0-or-later
// Copyright (c) 2026 LeSqueed and the Tript contributors

#if TRIPT_TRAINING
using System.Globalization;
using System.Text.Json;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Tript.Desktop.Backend;
using Tript.Desktop.Toasts;
using Tript.Desktop.Training;
using Tript.Desktop.ViewModels.Settings;

namespace Tript.Desktop.ViewModels.Training;

internal sealed record TrainingSampleEditorOptions(
    Action<IReadOnlyList<TrainingEvent>, string>? EventsChanged = null,
    Action<IReadOnlyList<TrainingRegionGroup>, string>? RegionGroupsChanged = null,
    Action<int>? Navigate = null,
    bool HasModel = false);

// TrainingSampleEditor.tsx with useTrainingGestures: the "Label frame" dialog. Object labels and OCR
// regions are drawn over the frame in normalised coordinates and saved with UpdateTrainingSample.
internal sealed partial class TrainingSampleEditorViewModel : ViewModelBase
{
    public const string UnsavedChanges = "You have unsaved changes. They will not be saved if you leave this sample. Continue?";

    private readonly Action<string, object?> _send;
    private readonly IToastTimers _timers;
    private readonly Func<double> _nowMs;
    private readonly TrainingSampleEditorOptions _options;
    private readonly Action _onClose;
    private IReadOnlyList<TrainingLabel> _savedLabels;
    private IReadOnlyList<TrainingOcrRegion> _savedOcrRegions;
    private string? _suggestionRequest;
    private PendingSave? _pendingSave;
    private int _requestCounter;
    private IDisposable? _noticeTimer;
    private Gesture? _gesture;

    private sealed record PendingSave(string RequestId, List<TrainingLabel> Labels, List<TrainingOcrRegion> OcrRegions);

    private abstract record Gesture(int Index);

    private sealed record DrawGesture(int Index, TrainingPoint Start, int ClassId) : Gesture(Index);

    private sealed record MoveGesture(int Index, TrainingPoint Start, TrainingLabel Original) : Gesture(Index);

    private sealed record ResizeGesture(int Index, TrainingLabel Original) : Gesture(Index);

    private sealed record DrawOcrGesture(int Index, TrainingPoint Start) : Gesture(Index);

    private sealed record MoveOcrGesture(int Index, TrainingPoint Start, TrainingRegion Original) : Gesture(Index);

    private sealed record ResizeOcrGesture(int Index, TrainingRegion Original) : Gesture(Index);

    [ObservableProperty]
    private IReadOnlyList<TrainingLabel> _labels;

    [ObservableProperty]
    private IReadOnlyList<TrainingOcrRegion> _ocrRegions;

    [ObservableProperty]
    private IReadOnlyDictionary<int, double> _suggestionConfidence = new Dictionary<int, double>();

    [ObservableProperty]
    private int? _selectedIndex;

    [ObservableProperty]
    private int _classId;

    [ObservableProperty]
    private bool _ocrDrawMode;

    [ObservableProperty]
    private bool _showSaveNotice;

    [ObservableProperty]
    private string? _saveError;

    [ObservableProperty]
    private bool _isSaving;

    [ObservableProperty]
    private string? _suggestionNotice;

    [ObservableProperty]
    private bool _isSuggesting;

    [ObservableProperty]
    private bool _canNavigatePrevious;

    [ObservableProperty]
    private bool _canNavigateNext;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(CreateRegionGroupCommand))]
    private string _newGroupName = string.Empty;

    [ObservableProperty]
    private TrainingEventEditorViewModel? _eventDraft;

    [ObservableProperty]
    private TrainingRegionEditorViewModel? _regionDraft;

    [ObservableProperty]
    private OcrTextDraftViewModel? _ocrTextDraft;

    [ObservableProperty]
    private ConfirmDialogViewModel? _confirmation;

    public TrainingSampleEditorViewModel(Action<string, object?> send, IToastTimers timers, string gameId,
        TrainingSampleMessage sample, IReadOnlyList<TrainingEvent> events, IReadOnlyList<TrainingRegionGroup> regionGroups,
        TrainingSampleEditorOptions options, Action onClose, Func<double>? nowMs = null)
    {
        _send = send;
        _timers = timers;
        _nowMs = nowMs ?? (() => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
        _options = options;
        _onClose = onClose;
        GameId = gameId;
        Sample = sample;
        _labels = _savedLabels = sample.Sample.Labels.ToList();
        _ocrRegions = _savedOcrRegions = (sample.Sample.OcrRegions ?? []).ToList();
        EventDefinitions = events;
        GroupDefinitions = regionGroups;
        var firstObject = events.FirstOrDefault(item => item.IsObject);
        _classId = sample.Sample.Labels.FirstOrDefault()?.ClassId ?? firstObject?.ClassId ?? 0;
        Tree = new TrainingEventTreeViewModel(new TrainingTreeActions(
            Edit: item => EventDraft = NewEventEditor(item, false),
            Region: OpenRegion,
            Move: (eventId, groupId) => UpdateEventGroup(eventId, groupId),
            Select: item => UpdateSelectedClass(item.ClassId),
            AddFixedLabel: AddFixedLabel,
            CanAddFixedLabel: item => FixedLabelFor(item) is not null && !Labels.Any(label => label.ClassId == item.ClassId),
            RegionGroup: group => RegionDraft = NewRegionEditor(group)), compact: true);
        UpdateTree();
    }

    public string GameId { get; }

    public TrainingSampleMessage Sample { get; }

    public string SampleId => Sample.Sample.Id;

    public string ImageData => Sample.ImageData;

    public int ImageWidth => Sample.Sample.ImageWidth;

    public int ImageHeight => Sample.Sample.ImageHeight;

    public bool HasModel => _options.HasModel;

    public IReadOnlyList<TrainingEvent> EventDefinitions { get; private set; }

    public IReadOnlyList<TrainingRegionGroup> GroupDefinitions { get; private set; }

    public TrainingEventTreeViewModel Tree { get; }

    public bool LabelsAreDirty => !TrainingJson.SameJson(Labels, _savedLabels)
        || !TrainingJson.SameJson(OcrRegions, _savedOcrRegions);

    public IReadOnlySet<int> InvalidLabelIndexes => Labels
        .Select((label, index) => (label, index))
        .Where(entry => !TrainingRegions.IsLabelInsideEffective(entry.label, EventDefinitions, GroupDefinitions))
        .Select(entry => entry.index)
        .ToHashSet();

    public TrainingEvent? ActiveEvent
    {
        get
        {
            var classId = SelectedIndex is { } index ? (index < Labels.Count ? Labels[index].ClassId : (int?)null) : ClassId;
            return EventDefinitions.FirstOrDefault(item => item.IsObject && item.ClassId == classId);
        }
    }

    public TrainingRegion? ActiveRegion => ActiveEvent is { } active ? TrainingRegions.Effective(active, GroupDefinitions) : null;

    public string LabelCountText => $"{Labels.Count} {TrainingMetrics.Plural(Labels.Count, "label", "labels")} on this frame";

    public string? InvalidWarning => InvalidLabelIndexes.Count is var count and > 0
        ? $"{count} {TrainingMetrics.Plural(count, "label", "labels")} outside the effective event region and will be skipped when training."
        : null;

    public string OcrToolText => OcrDrawMode ? "Drawing: drag on the frame" : "Add OCR region";

    public string OcrCountText => $"{OcrRegions.Count} {TrainingMetrics.Plural(OcrRegions.Count, "region", "regions")}";

    public string SuggestLabel => IsSuggesting ? "Suggesting..." : "Suggest labels";

    public string SaveLabel => IsSaving ? "Saving..." : "Save labels";

    public bool CanSuggest => HasModel && !IsSuggesting;

    public bool HasSelection => SelectedIndex is not null;

    public string EventName(int classId) =>
        EventDefinitions.FirstOrDefault(item => item.ClassId == classId)?.Name ?? classId.ToString(CultureInfo.InvariantCulture);

    public static TrainingLabel? FixedLabelFor(TrainingEvent trainingEvent)
    {
        if (trainingEvent.FixedPosition != true || trainingEvent.FixedLabelCenterX is not { } x || trainingEvent.FixedLabelCenterY is not { } y
            || trainingEvent.FixedLabelWidth is not { } width || trainingEvent.FixedLabelHeight is not { } height
            || !double.IsFinite(x) || !double.IsFinite(y) || !double.IsFinite(width) || !double.IsFinite(height))
            return null;
        return new TrainingLabel(trainingEvent.ClassId, x, y, width, height);
    }

    public static bool BoxesOverlap(TrainingLabel left, TrainingLabel right)
    {
        var leftArea = left.Width * left.Height;
        var rightArea = right.Width * right.Height;
        if (leftArea <= 0 || rightArea <= 0)
            return true;
        var intersectionWidth = Math.Min(left.CenterX + left.Width / 2, right.CenterX + right.Width / 2)
            - Math.Max(left.CenterX - left.Width / 2, right.CenterX - right.Width / 2);
        var intersectionHeight = Math.Min(left.CenterY + left.Height / 2, right.CenterY + right.Height / 2)
            - Math.Max(left.CenterY - left.Height / 2, right.CenterY - right.Height / 2);
        if (intersectionWidth <= 0 || intersectionHeight <= 0)
            return false;
        var intersection = intersectionWidth * intersectionHeight;
        return intersection / (leftArea + rightArea - intersection) >= 0.3;
    }

    // ---- Props from the owner (the web's prop-driven effects) ----

    public void ApplyEvents(IReadOnlyList<TrainingEvent> events)
    {
        EventDefinitions = events;
        var objectEvents = events.Where(item => item.IsObject).ToList();
        var valid = objectEvents.Select(item => item.ClassId).ToHashSet();
        Labels = Labels.Where(label => valid.Contains(label.ClassId)).ToList();
        _savedLabels = _savedLabels.Where(label => valid.Contains(label.ClassId)).ToList();
        if (!objectEvents.Any(item => item.ClassId == ClassId))
            ClassId = objectEvents.FirstOrDefault()?.ClassId ?? 0;
        Changed();
    }

    public void ApplyRegionGroups(IReadOnlyList<TrainingRegionGroup> groups)
    {
        GroupDefinitions = groups;
        Changed();
    }

    public void SetNavigation(bool previous, bool next)
    {
        CanNavigatePrevious = previous;
        CanNavigateNext = next;
    }

    // ---- Host messages ----

    public void OnReceived(string method, JsonElement content)
    {
        switch (method)
        {
            case "trainingLabelSuggestions":
                OnSuggestions(content);
                break;
            case "trainingSampleUpdateResult":
                OnSaveResult(content);
                break;
            case "error" when _suggestionRequest is not null:
                _suggestionRequest = null;
                IsSuggesting = false;
                SuggestionNotice = Messages.Read<MessageText>(content)?.Message ?? "Could not suggest labels";
                break;
        }
    }

    private void OnSuggestions(JsonElement content)
    {
        if (TrainingJson.Read<TrainingLabelSuggestions>(content) is not { } message || message.GameId != GameId
            || message.SampleId != SampleId || message.RequestId != _suggestionRequest)
            return;
        _suggestionRequest = null;
        IsSuggesting = false;
        var current = Labels;
        var additions = new List<TrainingLabelSuggestion>();
        foreach (var suggestion in message.Suggestions ?? [])
        {
            if (current.Any(label => BoxesOverlap(label, suggestion.Label))
                || additions.Any(item => BoxesOverlap(item.Label, suggestion.Label)))
                continue;
            additions.Add(suggestion);
        }
        if (additions.Count == 0)
        {
            SuggestionNotice = "No new labels suggested";
            return;
        }
        var firstIndex = current.Count;
        SuggestionConfidence = additions.Select((suggestion, index) => (index, suggestion.Confidence))
            .ToDictionary(entry => firstIndex + entry.index, entry => entry.Confidence);
        SuggestionNotice = $"Added {additions.Count} suggested {TrainingMetrics.Plural(additions.Count, "label", "labels")}";
        Labels = [.. current, .. additions.Select(suggestion => suggestion.Label)];
    }

    private void OnSaveResult(JsonElement content)
    {
        var result = TrainingJson.Read<TrainingUpdateResult>(content);
        if (_pendingSave is not { } pending || result is null || result.RequestId != pending.RequestId)
            return;
        _pendingSave = null;
        IsSaving = false;
        if (result.Success)
        {
            _savedLabels = pending.Labels;
            _savedOcrRegions = pending.OcrRegions;
            SaveError = null;
            ShowNotice();
        }
        else
        {
            SaveError = result.Error ?? "Could not save labels";
        }
        Changed();
    }

    private void ShowNotice()
    {
        ShowSaveNotice = true;
        _noticeTimer?.Dispose();
        _noticeTimer = _timers.After(2200, () => ShowSaveNotice = false);
    }

    // ---- Actions ----

    // Escape: the innermost open layer closes first, as each web dialog's own key handler does.
    public void Escape()
    {
        if (Confirmation is { } confirmation)
            confirmation.Cancel();
        else if (EventDraft is { } draft)
            draft.Cancel();
        else if (RegionDraft is { } region)
            region.Cancel();
        else if (OcrTextDraft is not null)
            CloseOcrTextDraft();
        else
            RequestClose();
    }

    [RelayCommand]
    public void RequestClose() => Guard(_onClose);

    private void Guard(Action proceed)
    {
        if (!LabelsAreDirty)
        {
            proceed();
            return;
        }
        Confirmation = new ConfirmDialogViewModel("Unsaved changes", UnsavedChanges, "Continue", () =>
        {
            Confirmation = null;
            proceed();
        }, () => Confirmation = null);
    }

    [RelayCommand]
    public void Previous() => Navigate(-1);

    [RelayCommand]
    public void Next() => Navigate(1);

    private void Navigate(int direction) => Guard(() => _options.Navigate?.Invoke(direction));

    [RelayCommand]
    public void ToggleOcrDrawMode() => OcrDrawMode = !OcrDrawMode;

    public void UpdateSelectedClass(int classId)
    {
        var target = EventDefinitions.FirstOrDefault(item => item.ClassId == classId);
        if (target is null || !target.IsObject)
            return;
        ClassId = classId;
        if (SelectedIndex is { } selected)
        {
            var fixedLabel = FixedLabelFor(target);
            Labels = Labels.Select((label, index) => index == selected ? fixedLabel ?? label with { ClassId = classId } : label).ToList();
        }
        Changed();
    }

    public void AddFixedLabel(TrainingEvent trainingEvent)
    {
        var existing = Labels.ToList().FindIndex(label => label.ClassId == trainingEvent.ClassId);
        if (existing >= 0)
        {
            SelectedIndex = existing;
            ClassId = trainingEvent.ClassId;
            Changed();
            return;
        }
        if (FixedLabelFor(trainingEvent) is not { } fixedLabel)
            return;
        var index = Labels.Count;
        Labels = [.. Labels, fixedLabel];
        SelectedIndex = index;
        ClassId = trainingEvent.ClassId;
        Changed();
    }

    [RelayCommand]
    public void DeleteSelected()
    {
        if (SelectedIndex is not { } selected)
            return;
        Labels = Labels.Where((_, index) => index != selected).ToList();
        SuggestionConfidence = SuggestionConfidence
            .Where(entry => entry.Key != selected)
            .ToDictionary(entry => entry.Key > selected ? entry.Key - 1 : entry.Key, entry => entry.Value);
        SelectedIndex = null;
        Changed();
    }

    [RelayCommand]
    public void Suggest()
    {
        if (!HasModel || IsSuggesting)
            return;
        var requestId = $"{SampleId}-{(long)_nowMs()}";
        _suggestionRequest = requestId;
        SuggestionNotice = null;
        IsSuggesting = true;
        _send("SuggestTrainingLabels", new { gameId = GameId, sampleId = SampleId, requestId });
    }

    [RelayCommand]
    public void Save()
    {
        if (IsSaving)
            return;
        var valid = EventDefinitions.Where(item => item.IsObject).Select(item => item.ClassId).ToHashSet();
        var labels = Labels.Where(label => valid.Contains(label.ClassId)).ToList();
        var ocrRegions = OcrRegions.Where(region => region.Text.Trim().Length > 0)
            .Select(region => region with { Text = region.Text.Trim() }).ToList();
        var requestId = $"sample-{SampleId}-{++_requestCounter}";
        _pendingSave = new PendingSave(requestId, labels, ocrRegions);
        IsSaving = true;
        SaveError = null;
        ShowSaveNotice = false;
        _send("UpdateTrainingSample", new { gameId = GameId, sampleId = SampleId, requestId, labels, ocrRegions });
    }

    [RelayCommand]
    public void DeleteFrame()
    {
        _send("DeleteTrainingSample", new { gameId = GameId, sampleId = SampleId });
        _onClose();
    }

    [RelayCommand]
    public void OpenNewEvent()
    {
        var nextId = EventDefinitions.Select(item => item.Id).Append(0).Max() + 1;
        var nextClassId = EventDefinitions.Where(item => item.IsObject).Select(item => item.ClassId).Append(-1).Max() + 1;
        EventDraft = NewEventEditor(new TrainingEvent
        {
            Id = nextId,
            ClassId = nextClassId,
            Name = "New event",
            Type = "Trigger",
            DetectionKind = "Object",
            BookmarkType = "Manual",
        }, true);
    }

    private TrainingEventEditorViewModel NewEventEditor(TrainingEvent trainingEvent, bool isNew) =>
        new(trainingEvent, EventDefinitions, isNew, SaveEvent, () => EventDraft = null);

    private void SaveEvent(TrainingEvent next)
    {
        var events = EventDefinitions.Any(item => item.Id == next.Id)
            ? EventDefinitions.Select(item => item.Id == next.Id ? next : item).ToList()
            : [.. EventDefinitions, next];
        EventDefinitions = events;
        ClassId = next.ClassId;
        PublishEvents(events);
        EventDraft = null;
        Changed();
    }

    private void UpdateEventGroup(int eventId, int? groupId)
    {
        var events = EventDefinitions.Select(item => item.Id == eventId ? item with { RegionGroupId = groupId } : item).ToList();
        EventDefinitions = events;
        PublishEvents(events);
        Changed();
    }

    private void PublishEvents(IReadOnlyList<TrainingEvent> events)
    {
        var requestId = $"events-editor-{++_requestCounter}";
        if (_options.EventsChanged is { } changed)
            changed(events, requestId);
        else
            _send("UpdateTrainingEvents", new { gameId = GameId, requestId, events });
    }

    private void OpenRegion(TrainingEvent trainingEvent)
    {
        var group = trainingEvent.RegionGroupId is { } groupId ? GroupDefinitions.FirstOrDefault(item => item.Id == groupId) : null;
        RegionDraft = group is not null ? NewRegionEditor(group) : NewRegionEditor(trainingEvent);
    }

    private TrainingRegionEditorViewModel NewRegionEditor(TrainingEvent target) =>
        new(target.Name, false, TrainingRegions.FromTarget(target), ImageData, ImageWidth, ImageHeight, region =>
        {
            var events = EventDefinitions.Select(item => item.Id == target.Id ? TrainingRegionEditorViewModel.WithRegion(target, region) : item).ToList();
            EventDefinitions = events;
            PublishEvents(events);
            RegionDraft = null;
            Changed();
        }, () => RegionDraft = null);

    private TrainingRegionEditorViewModel NewRegionEditor(TrainingRegionGroup target) =>
        new(target.Name, true, TrainingRegions.FromTarget(target), ImageData, ImageWidth, ImageHeight, region =>
        {
            SaveRegionGroups(GroupDefinitions.Select(item => item.Id == target.Id ? TrainingRegionEditorViewModel.WithRegion(target, region) : item).ToList());
            RegionDraft = null;
        }, () => RegionDraft = null);

    private void SaveRegionGroups(IReadOnlyList<TrainingRegionGroup> groups)
    {
        GroupDefinitions = groups;
        var requestId = $"region-groups-editor-{++_requestCounter}";
        if (_options.RegionGroupsChanged is { } changed)
            changed(groups, requestId);
        else
            _send("UpdateTrainingRegionGroups", new { gameId = GameId, requestId, regionGroups = groups });
        Changed();
    }

    private bool CanCreateRegionGroup() => NewGroupName.Trim().Length > 0;

    [RelayCommand(CanExecute = nameof(CanCreateRegionGroup))]
    public void CreateRegionGroup()
    {
        var name = NewGroupName.Trim();
        if (name.Length == 0)
            return;
        SaveRegionGroups([.. GroupDefinitions, TrainingRegions.NewGroup(GroupDefinitions, name)]);
        NewGroupName = string.Empty;
    }

    // ---- OCR region text ----

    public void OpenOcrRegionText(int index) =>
        OcrTextDraft = new OcrTextDraftViewModel(this, index, index < OcrRegions.Count ? OcrRegions[index].Text : string.Empty);

    internal void CloseOcrTextDraft()
    {
        if (OcrTextDraft is { } draft && (draft.Index >= OcrRegions.Count || OcrRegions[draft.Index].Text.Trim().Length == 0))
            OcrRegions = OcrRegions.Where((_, index) => index != draft.Index).ToList();
        OcrTextDraft = null;
        Changed();
    }

    internal void SaveOcrText()
    {
        if (OcrTextDraft is not { } draft)
            return;
        var text = draft.Text.Trim();
        OcrRegions = text.Length > 0
            ? OcrRegions.Select((region, index) => index == draft.Index ? region with { Text = text } : region).ToList()
            : OcrRegions.Where((_, index) => index != draft.Index).ToList();
        OcrTextDraft = null;
        Changed();
    }

    internal void RemoveOcrRegion()
    {
        if (OcrTextDraft is not { } draft)
            return;
        OcrRegions = OcrRegions.Where((_, index) => index != draft.Index).ToList();
        OcrTextDraft = null;
        Changed();
    }

    // ---- Gestures (useTrainingGestures) ----

    public bool CanDrawLabel => ActiveEvent is not null;

    public void BeginDraw(TrainingPoint point)
    {
        if (OcrDrawMode)
        {
            SelectedIndex = null;
            var ocrIndex = OcrRegions.Count;
            OcrRegions = [.. OcrRegions, Region(TrainingCoordinates.RegionFromPoints(point, point), string.Empty)];
            _gesture = new DrawOcrGesture(ocrIndex, point);
            Changed();
            return;
        }
        if (!CanDrawLabel)
            return;
        SelectedIndex = null;
        var index = Labels.Count;
        Labels = [.. Labels, TrainingCoordinates.BoxFromPoints(point, point, ClassId)];
        _gesture = new DrawGesture(index, point, ClassId);
        Changed();
    }

    public void BeginMove(int index, TrainingPoint point)
    {
        SelectedIndex = index;
        ClassId = Labels[index].ClassId;
        _gesture = new MoveGesture(index, point, Labels[index]);
        Changed();
    }

    public void BeginResize(int index)
    {
        SelectedIndex = index;
        _gesture = new ResizeGesture(index, Labels[index]);
        Changed();
    }

    public void BeginMoveOcr(int index, TrainingPoint point)
    {
        var region = OcrRegions[index];
        _gesture = new MoveOcrGesture(index, point, new TrainingRegion(region.X, region.Y, region.Width, region.Height));
    }

    public void BeginResizeOcr(int index)
    {
        var region = OcrRegions[index];
        _gesture = new ResizeOcrGesture(index, new TrainingRegion(region.X, region.Y, region.Width, region.Height));
    }

    public void UpdateGesture(TrainingPoint point)
    {
        switch (_gesture)
        {
            case DrawGesture draw:
                Labels = ReplaceAt(Labels, draw.Index, _ => TrainingCoordinates.BoxFromPoints(draw.Start, point, draw.ClassId));
                break;
            case MoveGesture move:
                Labels = ReplaceAt(Labels, move.Index, _ => TrainingCoordinates.MoveBox(move.Original, Offset(move.Start, point)));
                break;
            case ResizeGesture resize:
                Labels = ReplaceAt(Labels, resize.Index, _ => TrainingCoordinates.ResizeBottomRight(resize.Original, point));
                break;
            case DrawOcrGesture drawOcr:
                OcrRegions = ReplaceAt(OcrRegions, drawOcr.Index,
                    region => Region(TrainingCoordinates.RegionFromPoints(drawOcr.Start, point), region.Text));
                break;
            case MoveOcrGesture moveOcr:
                OcrRegions = ReplaceAt(OcrRegions, moveOcr.Index,
                    region => Region(TrainingCoordinates.MoveRegion(moveOcr.Original, Offset(moveOcr.Start, point)), region.Text));
                break;
            case ResizeOcrGesture resizeOcr:
                OcrRegions = ReplaceAt(OcrRegions, resizeOcr.Index,
                    region => Region(TrainingCoordinates.ResizeRegionBottomRight(resizeOcr.Original, point), region.Text));
                break;
            default:
                return;
        }
        Changed();
    }

    public void FinishGesture()
    {
        switch (_gesture)
        {
            case DrawGesture draw:
                var label = draw.Index < Labels.Count ? Labels[draw.Index] : null;
                if (label is not null && label.Width > 0.001 && label.Height > 0.001)
                    SelectedIndex = draw.Index;
                else
                    Labels = Labels.Where((_, index) => index != draw.Index).ToList();
                break;
            case DrawOcrGesture drawOcr:
                var region = drawOcr.Index < OcrRegions.Count ? OcrRegions[drawOcr.Index] : null;
                if (region is not null && region.Width > 0.002 && region.Height > 0.002)
                    OcrTextDraft = new OcrTextDraftViewModel(this, drawOcr.Index, region.Text);
                else
                    OcrRegions = OcrRegions.Where((_, index) => index != drawOcr.Index).ToList();
                break;
        }
        _gesture = null;
        Changed();
    }

    public void CancelGesture()
    {
        switch (_gesture)
        {
            case DrawGesture draw:
                Labels = Labels.Where((_, index) => index != draw.Index).ToList();
                break;
            case MoveGesture move:
                Labels = ReplaceAt(Labels, move.Index, _ => move.Original);
                break;
            case ResizeGesture resize:
                Labels = ReplaceAt(Labels, resize.Index, _ => resize.Original);
                break;
            case DrawOcrGesture drawOcr:
                OcrRegions = OcrRegions.Where((_, index) => index != drawOcr.Index).ToList();
                break;
            case MoveOcrGesture moveOcr:
                OcrRegions = ReplaceAt(OcrRegions, moveOcr.Index, region => Region(moveOcr.Original, region.Text));
                break;
            case ResizeOcrGesture resizeOcr:
                OcrRegions = ReplaceAt(OcrRegions, resizeOcr.Index, region => Region(resizeOcr.Original, region.Text));
                break;
        }
        _gesture = null;
        Changed();
    }

    private static TrainingPoint Offset(TrainingPoint start, TrainingPoint point) => new(point.X - start.X, point.Y - start.Y);

    private static TrainingOcrRegion Region(TrainingRegion region, string text) => new(region.X, region.Y, region.Width, region.Height, text);

    private static List<T> ReplaceAt<T>(IReadOnlyList<T> items, int at, Func<T, T> next) =>
        items.Select((item, index) => index == at ? next(item) : item).ToList();

    // ---- Derived state ----

    partial void OnSelectedIndexChanged(int? value) => DeleteSelectedCommand.NotifyCanExecuteChanged();

    partial void OnIsSuggestingChanged(bool value)
    {
        OnPropertyChanged(nameof(SuggestLabel));
        OnPropertyChanged(nameof(CanSuggest));
    }

    partial void OnIsSavingChanged(bool value) => OnPropertyChanged(nameof(SaveLabel));

    partial void OnOcrDrawModeChanged(bool value) => OnPropertyChanged(nameof(OcrToolText));

    private void UpdateTree() => Tree.Update(EventDefinitions, GroupDefinitions, ClassId);

    private void Changed()
    {
        UpdateTree();
        OnPropertyChanged(nameof(LabelsAreDirty));
        OnPropertyChanged(nameof(InvalidLabelIndexes));
        OnPropertyChanged(nameof(ActiveEvent));
        OnPropertyChanged(nameof(ActiveRegion));
        OnPropertyChanged(nameof(LabelCountText));
        OnPropertyChanged(nameof(InvalidWarning));
        OnPropertyChanged(nameof(OcrCountText));
        OnPropertyChanged(nameof(CanDrawLabel));
        OnPropertyChanged(nameof(HasSelection));
    }
}

// The "Text in this box" dialog for one OCR region.
internal sealed partial class OcrTextDraftViewModel(TrainingSampleEditorViewModel editor, int index, string text) : ViewModelBase
{
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SaveCommand))]
    private string _text = text;

    public int Index { get; } = index;

    public bool CanRemove => Index < editor.OcrRegions.Count && editor.OcrRegions[Index].Text.Trim().Length > 0;

    private bool CanSave() => Text.Trim().Length > 0;

    [RelayCommand(CanExecute = nameof(CanSave))]
    public void Save() => editor.SaveOcrText();

    [RelayCommand]
    public void SaveOnEnter()
    {
        if (CanSave())
            Save();
    }

    [RelayCommand]
    public void Cancel() => editor.CloseOcrTextDraft();

    [RelayCommand]
    public void Remove() => editor.RemoveOcrRegion();
}
#endif
