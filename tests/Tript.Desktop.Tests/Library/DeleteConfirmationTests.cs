// SPDX-License-Identifier: GPL-2.0-or-later
// Copyright (c) 2026 LeSqueed and the Tript contributors

using Tript.Desktop.Library;
using Xunit;

namespace Tript.Desktop.Tests.Library;

// ConfirmDeleteDialog.test.tsx: makeDeleteConfirmation and the dialog's state. The focus and keyboard
// cases are view behaviour and are not ported.
public sealed class DeleteConfirmationTests
{
    private readonly List<(bool Permanent, bool Linked)> _confirmed = [];
    private int _cancelled;

    private DeleteConfirmationViewModel Dialog(DeleteConfirmation spec) =>
        new(spec, (permanent, linked) => _confirmed.Add((permanent, linked)), () => _cancelled++);

    private static DeleteConfirmation Base(double retentionHours = 24) => DeleteConfirmation.Make(["Ranked win"], retentionHours);

    // ---- makeDeleteConfirmation ----

    [Fact]
    public void NamesASingleItemWithQuotesAndOffersTheTrashPathByDefault()
    {
        var confirmation = DeleteConfirmation.Make(["Ranked win"], 24);
        Assert.Equal("Delete \"Ranked win\"?", confirmation.Title);
        Assert.Equal("Move to trash", confirmation.ConfirmLabel);
        Assert.Equal(1, confirmation.AffectedCount);
        Assert.False(confirmation.PermanentOnly);
        Assert.Null(confirmation.CheckboxLabel);
    }

    [Fact]
    public void PluralisesTheHeadingAndTheButtonLabelForABulkDelete()
    {
        var confirmation = DeleteConfirmation.Make(["a", "b", "c"], 24);
        Assert.Equal("Delete 3 items?", confirmation.Title);
        Assert.Equal("Move 3 to trash", confirmation.ConfirmLabel);
        Assert.Equal(3, confirmation.AffectedCount);
    }

    [Fact]
    public void QuotesWhatActuallyMovesWhenThatDiffersFromTheNames() =>
        Assert.Equal(1, DeleteConfirmation.Make(["a", "b"], 24, affectedCount: 1).AffectedCount);

    [Fact]
    public void OffersTheCascadeCheckboxOnlyWhenAskedAndDefaultsItFromTheCaller()
    {
        var plain = DeleteConfirmation.Make(["a"], 24);
        Assert.Null(plain.CheckboxLabel);
        Assert.Equal(0, plain.CascadeCount);

        var cascaded = DeleteConfirmation.Make(["a"], 24, hasCascade: true, cascadeCount: 4, deleteLinkedHighlightsDefault: true);
        Assert.Equal(4, cascaded.CascadeCount);
        Assert.Equal("Delete linked highlights (favourited highlights are kept)", cascaded.CheckboxLabel);
        Assert.True(cascaded.CheckboxDefault);
    }

    [Fact]
    public void FramesAnAlreadyDeletedItemAsPermanentWithNoTrashPathLeft()
    {
        var confirmation = DeleteConfirmation.Make(["a", "b"], 24, permanentOnly: true);
        Assert.Equal("Delete 2 items for good?", confirmation.Title);
        Assert.Equal("Delete permanently", confirmation.ConfirmLabel);
        Assert.True(confirmation.PermanentOnly);
        Assert.Null(confirmation.CheckboxLabel);
    }

    [Fact]
    public void LetsACallerOverrideTheHeadingAndLabelForTheEmptyTheTrashCase()
    {
        var confirmation = DeleteConfirmation.Make(["a", "b"], 24, permanentOnly: true, title: "Empty the trash?", confirmLabel: "Empty trash");
        Assert.Equal("Empty the trash?", confirmation.Title);
        Assert.Equal("Empty trash", confirmation.ConfirmLabel);
        Assert.True(confirmation.PermanentOnly);
    }

    // ---- The dialog's content ----

    [Fact]
    public void NamesWhatItIsAboutToDeleteAndSaysWhereItGoes()
    {
        var dialog = Dialog(Base());
        Assert.Equal("Delete \"Ranked win\"?", dialog.Title);
        Assert.Equal("1 item will be moved to the trash, where it can be restored for the next 1 day.", dialog.Notice);
        Assert.True(dialog.ShowNames);
        Assert.Equal(["Ranked win"], dialog.Names);
    }

    [Fact]
    public void ListsASmallBulkDeleteInFull()
    {
        var dialog = Dialog(DeleteConfirmation.Make(["a", "b", "c"], 24));
        Assert.True(dialog.ShowNames);
        Assert.Equal(["a", "b", "c"], dialog.Names);
        Assert.Contains("3 items", dialog.Notice, StringComparison.Ordinal);
    }

    [Fact]
    public void SummarisesInsteadOfListingOnceNamingThemStopsHelping()
    {
        var dialog = Dialog(DeleteConfirmation.Make(["a", "b", "c", "d", "e", "f", "g", "h"], 24));
        Assert.False(dialog.ShowNames);
        Assert.True(dialog.ShowSummary);
        Assert.Equal("a, b, c and 5 more", dialog.Summary);
        Assert.Contains("8 items", dialog.Notice, StringComparison.Ordinal);
    }

    [Fact]
    public void QuotesTheRetentionItWasGivenRatherThanAHardcoded24Hours() =>
        Assert.Contains("for the next 3 days", Dialog(Base(72)).Notice, StringComparison.Ordinal);

    [Fact]
    public void PromisesNoWindowAtAllWhenTheHostNeverAutoPurges() =>
        Assert.Contains("until you empty it", Dialog(Base(0)).Notice, StringComparison.Ordinal);

    // ---- Skip trash ----

    [Fact]
    public void ConfirmsToTheTrashByDefault()
    {
        var dialog = Dialog(Base());
        Assert.False(dialog.SkipTrash);
        Assert.Equal("Move to trash", dialog.ConfirmLabel);
        dialog.ConfirmCommand.Execute(null);
        Assert.Equal([(false, false)], _confirmed);
    }

    [Fact]
    public void RewritesTheNoticeAndTheButtonWhenSkipTrashIsTickedAndConfirmsPermanently()
    {
        var dialog = Dialog(Base());
        dialog.SkipTrash = true;
        Assert.Equal("1 item will be deleted from disk immediately. This cannot be undone.", dialog.Notice);
        Assert.Equal("Delete permanently", dialog.ConfirmLabel);
        dialog.ConfirmCommand.Execute(null);
        Assert.Equal([(true, false)], _confirmed);
    }

    [Fact]
    public void OffersNoCheckboxForSomethingAlreadyInTheTrashAndAlwaysConfirmsPermanently()
    {
        var dialog = Dialog(DeleteConfirmation.Make(["Ranked win"], 24, permanentOnly: true));
        Assert.False(dialog.ShowSkipTrash);
        Assert.False(dialog.HasCascade);
        Assert.Contains("cannot be undone", dialog.Notice, StringComparison.Ordinal);
        dialog.ConfirmCommand.Execute(null);
        Assert.Equal([(true, false)], _confirmed);
    }

    // ---- The optional checkbox ----

    [Fact]
    public void DefaultsOffAndReturnsAUserSelectedValueIndependentlyOfSkipTrash()
    {
        var dialog = Dialog(DeleteConfirmation.Make(["Ranked win"], 24, hasCascade: true));
        Assert.Equal("Delete linked highlights (favourited highlights are kept)", dialog.CascadeLabel);
        Assert.False(dialog.DeleteLinked);
        dialog.DeleteLinked = true;
        dialog.SkipTrash = true;
        dialog.ConfirmCommand.Execute(null);
        Assert.Equal([(true, true)], _confirmed);
    }

    [Fact]
    public void UsesTheSpecifiedDefaultForEachNewDialog()
    {
        var dialog = Dialog(DeleteConfirmation.Make(["Ranked win"], 24, hasCascade: true, deleteLinkedHighlightsDefault: true));
        Assert.True(dialog.DeleteLinked);
        dialog.ConfirmCommand.Execute(null);
        Assert.Equal([(false, true)], _confirmed);
    }

    // ---- The affected count ----

    [Fact]
    public void CountsOnlyPhysicallyDeletedTargets() =>
        Assert.Equal("0 items will be moved to the trash, where they can be restored for the next 1 day.",
            Dialog(DeleteConfirmation.Make(["Ranked win"], 24, affectedCount: 0, hasCascade: true)).Notice);

    [Fact]
    public void AddsTheCascadedHighlightsOnceTheCheckboxIsTicked()
    {
        var dialog = Dialog(DeleteConfirmation.Make(["Ranked win"], 24, affectedCount: 1, hasCascade: true, cascadeCount: 3));
        dialog.DeleteLinked = true;
        Assert.Equal("4 items will be moved to the trash, where they can be restored for the next 1 day.", dialog.Notice);
        dialog.ConfirmCommand.Execute(null);
        Assert.Equal([(false, true)], _confirmed);
    }

    [Fact]
    public void CancelsWithoutConfirming()
    {
        var dialog = Dialog(Base());
        dialog.CancelCommand.Execute(null);
        Assert.Equal(1, _cancelled);
        Assert.Empty(_confirmed);
    }
}
