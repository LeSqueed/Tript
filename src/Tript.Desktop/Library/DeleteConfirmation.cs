// SPDX-License-Identifier: GPL-2.0-or-later
// Copyright (c) 2026 LeSqueed and the Tript contributors

using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Tript.App;
using Tript.Desktop.Player.Model;

namespace Tript.Desktop.Library;

// ConfirmDeleteDialog.tsx's DeleteConfirmation and makeDeleteConfirmation.
internal sealed record DeleteConfirmation(
    string Title,
    IReadOnlyList<string> Names,
    string ConfirmLabel,
    double RetentionHours,
    int AffectedCount,
    bool PermanentOnly = false,
    string? CheckboxLabel = null,
    bool CheckboxDefault = false,
    int CascadeCount = 0)
{
    public static DeleteConfirmation Make(
        IReadOnlyList<string> names,
        double retentionHours,
        int? affectedCount = null,
        bool hasCascade = false,
        int cascadeCount = 0,
        bool deleteLinkedHighlightsDefault = false,
        bool permanentOnly = false,
        string? title = null,
        string? confirmLabel = null)
    {
        var single = names.Count == 1;
        var suffix = permanentOnly ? " for good" : string.Empty;
        return new DeleteConfirmation(
            title ?? (single ? $"Delete \"{names[0]}\"{suffix}?" : $"Delete {names.Count} items{suffix}?"),
            names,
            confirmLabel ?? (permanentOnly ? "Delete permanently" : single ? "Move to trash" : $"Move {names.Count} to trash"),
            retentionHours,
            affectedCount ?? names.Count,
            permanentOnly,
            hasCascade ? DeleteText.CascadeLabel : null,
            hasCascade && deleteLinkedHighlightsDefault,
            hasCascade ? cascadeCount : 0);
    }

    // useDeleteFlow.describeDelete: one item from the player or the session review.
    public static DeleteConfirmation ForItem(ContentItem item, IEnumerable<ContentItem> items, double retentionHours,
        bool deleteLinkedHighlightsByDefault)
    {
        var isRecording = item.ContentType == "recording";
        var placeholder = isRecording && (item.VideoMissing == true || item.HighlightsOnly == true);
        var name = LibraryModel.ItemLabel(item);
        return Make([name], retentionHours,
            affectedCount: placeholder ? 0 : 1,
            hasCascade: isRecording,
            cascadeCount: isRecording ? LibraryModel.CascadableLinkedHighlights(item, items).Count : 0,
            deleteLinkedHighlightsDefault: deleteLinkedHighlightsByDefault,
            title: $"Delete {name}?");
    }
}

// The open dialog: its two checkboxes and what confirming would do.
internal sealed partial class DeleteConfirmationViewModel : ObservableObject
{
    private const int NameLimit = 5;

    private readonly Action<bool, bool>? _confirm;
    private readonly Action? _cancel;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Notice), nameof(ConfirmLabel), nameof(Permanent))]
    private bool _skipTrash;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Notice))]
    private bool _deleteLinked;

    public DeleteConfirmationViewModel(DeleteConfirmation spec, Action<bool, bool>? confirm = null, Action? cancel = null,
        ContentItem? item = null)
    {
        Spec = spec;
        Item = item;
        _confirm = confirm;
        _cancel = cancel;
        _deleteLinked = spec.CheckboxDefault;
    }

    // The player's dialog for its current item.
    public DeleteConfirmationViewModel(ContentItem item, IReadOnlyList<ContentItem> items, double retentionHours,
        bool deleteLinkedByDefault)
        : this(DeleteConfirmation.ForItem(item, items, retentionHours, deleteLinkedByDefault), item: item)
    {
    }

    public DeleteConfirmation Spec { get; }

    public ContentItem? Item { get; }

    public string Title => Spec.Title;

    public string Name => Spec.Names.Count > 0 ? Spec.Names[0] : string.Empty;

    public IReadOnlyList<string> Names => Spec.Names;

    public bool ShowNames => Spec.Names.Count <= NameLimit;

    public bool ShowSummary => !ShowNames;

    public string Summary => SelectionModel.SummarizeNames(Spec.Names, 3);

    public bool ShowSkipTrash => !Spec.PermanentOnly;

    public bool HasCascade => Spec.CheckboxLabel is not null;

    public string CascadeLabel => Spec.CheckboxLabel ?? DeleteText.CascadeLabel;

    public bool Permanent => Spec.PermanentOnly || SkipTrash;

    public string Notice => TrashModel.DeletionNotice(
        Spec.AffectedCount + (HasCascade && DeleteLinked ? Spec.CascadeCount : 0), Permanent, Spec.RetentionHours);

    public string ConfirmLabel => SkipTrash && !Spec.PermanentOnly ? "Delete permanently" : Spec.ConfirmLabel;

    [RelayCommand]
    private void Confirm() => _confirm?.Invoke(Permanent, DeleteLinked);

    [RelayCommand]
    private void Cancel() => _cancel?.Invoke();
}
