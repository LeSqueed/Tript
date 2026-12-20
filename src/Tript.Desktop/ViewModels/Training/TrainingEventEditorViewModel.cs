// SPDX-License-Identifier: GPL-2.0-or-later
// Copyright (c) 2026 LeSqueed and the Tript contributors

#if TRIPT_TRAINING
using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Tript.Desktop.Library;
using Tript.Desktop.Training;
using Tript.Desktop.ViewModels.Settings;

namespace Tript.Desktop.ViewModels.Training;

// A <select> whose value lives in the view model itself (useState), not in the host.
internal static class LocalSelect
{
    public static SelectField Create(IReadOnlyList<SelectOption> options, string value, Action<string> changed)
    {
        SelectField? field = null;
        field = new SelectField(picked =>
        {
            field!.Set(field.Options, picked);
            changed(picked);
        });
        field.Set(options, value);
        return field;
    }
}

// TrainingEventEditor.tsx.
internal sealed partial class TrainingEventEditorViewModel : ViewModelBase
{
    private static readonly SelectOption[] BookmarkChoices =
    [
        new("Kill", "Kill"),
        new("Goal", "Goal"),
        new("Assist", "Assist"),
        new("Death", "Death"),
        new("Play", "Play (named after this event)"),
    ];

    private static readonly SelectOption[] DetectionOptions = [new("Object", "Object"), new("Ocr", "OCR")];

    private static readonly SelectOption[] TypeOptions =
        [new("Trigger", "Trigger"), new("Exclusion", "Exclusion"), new("Subtractor", "Subtractor")];

    private readonly TrainingEvent _event;
    private readonly IReadOnlyList<TrainingEvent> _events;
    private readonly Action<TrainingEvent> _onSave;
    private readonly Action _onCancel;
    private string _type;
    private string _detectionKind;
    private string _bookmarkType;
    private string _subtractsEventId;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SaveCommand))]
    private string _name;

    [ObservableProperty]
    private bool _includeInAutoClips;

    [ObservableProperty]
    private bool _fixedPosition;

    [ObservableProperty]
    private string? _validationError;

    public TrainingEventEditorViewModel(TrainingEvent trainingEvent, IReadOnlyList<TrainingEvent> events, bool isNew,
        Action<TrainingEvent> onSave, Action onCancel)
    {
        _event = trainingEvent;
        _events = events;
        _onSave = onSave;
        _onCancel = onCancel;
        IsNew = isNew;
        _name = trainingEvent.Name;
        _type = trainingEvent.Type;
        _detectionKind = trainingEvent.DetectionKind ?? "Object";
        _bookmarkType = trainingEvent.BookmarkType ?? string.Empty;
        _includeInAutoClips = trainingEvent.IncludeInAutoClips == true;
        _fixedPosition = trainingEvent.FixedPosition == true;
        _subtractsEventId = trainingEvent.SubtractsEventId?.ToString(CultureInfo.InvariantCulture) ?? string.Empty;

        KnownLanguages = events
            .Where(candidate => candidate.Id != trainingEvent.Id && candidate.IsOcr && candidate.Ocr is not null)
            .SelectMany(candidate => candidate.Ocr!.Patterns.Select(pattern => pattern.LanguageTag.Trim()))
            .Where(tag => tag.Length > 0)
            .Distinct(StringComparer.Ordinal)
            .Order(StringComparer.Ordinal)
            .ToList();
        var patterns = trainingEvent.Ocr?.Patterns is { Count: > 0 } existing
            ? existing
            : [new TrainingOcrPattern { LanguageTag = "en-US" }];
        foreach (var pattern in patterns)
            Patterns.Add(new OcrPatternRowViewModel(this, pattern));
        RenumberPatterns();

        DetectionKind = LocalSelect.Create(DetectionOptions, _detectionKind, value =>
        {
            _detectionKind = value;
            Refresh();
        });
        Type = LocalSelect.Create(TypeOptions, _type, value =>
        {
            _type = value;
            if (value != "Subtractor")
                _subtractsEventId = string.Empty;
            if (value != "Trigger")
                _bookmarkType = string.Empty;
            Refresh();
        });
        Bookmark = LocalSelect.Create(BookmarkOptions(_bookmarkType), _type == "Trigger" ? _bookmarkType : string.Empty, value =>
        {
            _bookmarkType = value;
            Refresh();
        });
        SubtractsEvent = LocalSelect.Create(SubtractOptions(), _subtractsEventId, value =>
        {
            _subtractsEventId = value;
            Refresh();
        });
    }

    public bool IsNew { get; }

    public string Heading => IsNew ? "New event" : "Edit event";

    public SelectField DetectionKind { get; }

    public SelectField Type { get; }

    public SelectField Bookmark { get; }

    public SelectField SubtractsEvent { get; }

    public ObservableCollection<OcrPatternRowViewModel> Patterns { get; } = [];

    public IReadOnlyList<string> KnownLanguages { get; }

    public bool IsOcr => _detectionKind == "Ocr";

    public bool IsObject => _detectionKind == "Object";

    public bool IsTrigger => _type == "Trigger";

    public bool IsSubtractor => _type == "Subtractor";

    public bool ShowCopyLanguage => KnownLanguages.Count > 0;

    public bool CanRemovePattern => Patterns.Count > 1;

    public static IReadOnlyList<SelectOption> BookmarkOptions(string current)
    {
        var options = new List<SelectOption> { new(string.Empty, "No bookmark") };
        options.AddRange(BookmarkChoices);
        if (current.Length > 0 && !BookmarkChoices.Any(option => option.Value == current))
            options.Add(new SelectOption(current, $"{current} (legacy)"));
        return options;
    }

    private List<SelectOption> SubtractOptions() =>
    [
        new(string.Empty, "Choose trigger event"),
        .. _events.Where(candidate => candidate.Type == "Trigger" && candidate.Id != _event.Id)
            .Select(candidate => new SelectOption(candidate.Id.ToString(CultureInfo.InvariantCulture), candidate.Name)),
    ];

    private void Refresh()
    {
        Bookmark.Set(BookmarkOptions(_bookmarkType), _type == "Trigger" ? _bookmarkType : string.Empty);
        SubtractsEvent.Set(SubtractOptions(), _subtractsEventId);
        OnPropertyChanged(nameof(IsOcr));
        OnPropertyChanged(nameof(IsObject));
        OnPropertyChanged(nameof(IsTrigger));
        OnPropertyChanged(nameof(IsSubtractor));
    }

    internal void RenumberPatterns()
    {
        for (var index = 0; index < Patterns.Count; index++)
            Patterns[index].Number = index + 1;
        OnPropertyChanged(nameof(CanRemovePattern));
        foreach (var row in Patterns)
            row.RemoveCommand.NotifyCanExecuteChanged();
    }

    [RelayCommand]
    private void AddPattern()
    {
        Patterns.Add(new OcrPatternRowViewModel(this, new TrainingOcrPattern()));
        RenumberPatterns();
    }

    internal void RemovePattern(OcrPatternRowViewModel row)
    {
        if (Patterns.Count == 1)
            return;
        Patterns.Remove(row);
        RenumberPatterns();
    }

    [RelayCommand]
    public void Cancel() => _onCancel();

    // Enter in a field saves once there is a name.
    [RelayCommand]
    public void SaveOnEnter()
    {
        if (Name.Trim().Length > 0)
            Save();
    }

    private bool CanSave() => Name.Trim().Length > 0;

    [RelayCommand(CanExecute = nameof(CanSave))]
    public void Save()
    {
        var trimmedName = Name.Trim();
        if (trimmedName.Length == 0)
        {
            ValidationError = "Event name is required.";
            return;
        }
        var patterns = Patterns.Select(row => row.ToPattern()).ToList();
        if (_detectionKind == "Ocr" && patterns.Any(pattern =>
                pattern.LanguageTag.Trim().Length == 0 || pattern.Template.Trim().Length == 0))
        {
            ValidationError = "Every OCR pattern requires a language and template.";
            return;
        }
        int? subtracts = int.TryParse(_subtractsEventId, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed)
            ? parsed
            : null;
        if (_type == "Subtractor" && subtracts is null)
        {
            ValidationError = "A subtractor must reference a trigger event.";
            return;
        }
        if (_type == "Subtractor" && !_events.Any(candidate =>
                candidate.Id == subtracts && candidate.Type == "Trigger" && candidate.Id != _event.Id))
        {
            ValidationError = "A subtractor must reference an existing trigger event.";
            return;
        }

        ValidationError = null;
        var objectClassId = _detectionKind == "Object" && _event.DetectionKind == "Ocr"
            ? _events.Where(candidate => candidate.Id != _event.Id && candidate.IsObject)
                .Select(candidate => candidate.ClassId).Append(-1).Max() + 1
            : _event.ClassId;
        var isOcr = _detectionKind == "Ocr";
        _onSave(_event with
        {
            Name = trimmedName,
            Type = _type,
            DetectionKind = _detectionKind != "Object" || _event.DetectionKind is not null ? _detectionKind : null,
            ClassId = isOcr ? -1 : objectClassId,
            Ocr = isOcr
                ? (_event.Ocr ?? new TrainingOcr()) with
                {
                    Patterns = patterns.Select(pattern => pattern with
                    {
                        LanguageTag = pattern.LanguageTag.Trim(),
                        Template = pattern.Template.Trim(),
                    }).ToList(),
                }
                : null,
            BookmarkType = _type == "Trigger" && _bookmarkType.Length > 0 ? _bookmarkType : null,
            IncludeInAutoClips = _type == "Trigger" && IncludeInAutoClips,
            FixedPosition = FixedPosition || _event.FixedPosition is not null
                ? _detectionKind == "Object" && FixedPosition
                : null,
            SubtractsEventId = _type == "Subtractor" ? subtracts : null,
        });
    }
}

internal sealed partial class OcrPatternRowViewModel : ViewModelBase
{
    private readonly TrainingEventEditorViewModel _editor;
    private readonly TrainingOcrPattern _pattern;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(LanguageLabel), nameof(PatternLabel), nameof(CopyLanguageName), nameof(RemoveName))]
    private int _number;

    [ObservableProperty]
    private string _languageTag;

    [ObservableProperty]
    private string _template;

    public OcrPatternRowViewModel(TrainingEventEditorViewModel editor, TrainingOcrPattern pattern)
    {
        _editor = editor;
        _pattern = pattern;
        _languageTag = pattern.LanguageTag;
        _template = pattern.Template;
        CopyLanguage = LocalSelect.Create(
            [new SelectOption(string.Empty, "Copy language…"), .. editor.KnownLanguages.Select(language => new SelectOption(language, language))],
            string.Empty,
            value =>
            {
                if (value.Length > 0)
                    LanguageTag = value;
                CopyLanguage!.Set(CopyLanguage.Options, string.Empty);
            });
    }

    public SelectField CopyLanguage { get; }

    public string LanguageLabel => $"Language {Number}";

    public string PatternLabel => $"Pattern {Number}";

    public string CopyLanguageName => $"Copy a language for pattern {Number}";

    public string RemoveName => $"Remove pattern {Number}";

    public TrainingOcrPattern ToPattern() => _pattern with { LanguageTag = LanguageTag, Template = Template };

    private bool CanRemove() => _editor.CanRemovePattern;

    [RelayCommand(CanExecute = nameof(CanRemove))]
    private void Remove() => _editor.RemovePattern(this);
}
#endif
