// SPDX-License-Identifier: GPL-2.0-or-later
// Copyright (c) 2026 LeSqueed and the Tript contributors

using Tript.App;
using Tript.Desktop.Library;
using Tript.Desktop.ViewModels;
using Xunit;
using static Tript.Desktop.Tests.Fixtures;
using static Tript.Desktop.Tests.TestData;

namespace Tript.Desktop.Tests.ViewModels;

// TrashList.test.tsx and useTrash.test.ts. The empty-state wording lives in the view and is not
// ported. Nice shot was deleted an hour before Ranked win here, so the parsed (sorted) order matches
// the web test's row order.
public sealed class TrashViewModelTests
{
    private readonly List<(string Method, object? Parameters)> _sent = [];
    private readonly TrashViewModel _trash;

    public TrashViewModelTests() => _trash = new TrashViewModel((method, parameters) => _sent.Add((method, parameters)), () => Now);

    private static TrashEntry Entry(string id, Action<TrashEntry>? edit = null)
    {
        var entry = new TrashEntry
        {
            Id = id,
            ContentType = "recording",
            FileName = $"{id}.mp4",
            DeletedAt = (long)(Now - 2 * Hour),
            PurgeAt = (long)(Now + 22 * Hour),
        };
        edit?.Invoke(entry);
        return entry;
    }

    private static readonly TrashEntry Ranked = Entry("e1", entry =>
    {
        entry.Title = "Ranked win";
        entry.Game = "Counter-Strike 2";
        entry.FileSizeBytes = 1_500_000_000;
    });

    private static readonly TrashEntry Shot = Entry("e2", entry =>
    {
        entry.ContentType = "clip";
        entry.Title = "Nice shot";
        entry.DurationSeconds = 3;
        entry.DeletedAt = (long)(Now - 3 * Hour);
    });

    private void Show(TrashEntry[] entries, double retentionHours = 24)
    {
        _trash.Apply(Json(new { entries, retentionHours }));
        _trash.SetVisible(_trash.Entries, filtered: false);
    }

    private TrashRowViewModel Row(string label) => _trash.Rows.Single(row => row.Label == label);

    private List<string> Ids(string method) =>
        _sent.Where(entry => entry.Method == method)
            .SelectMany(entry => entry.Parameters switch
            {
                RestoreTrashParameters restore => restore.EntryIds,
                PurgeTrashParameters purge => purge.EntryIds ?? [],
                _ => [],
            })
            .ToList();

    // ---- Listing ----

    [Fact]
    public void SaysWhatEachEntryWasWhenItWentAndWhenItStopsBeingRecoverable()
    {
        Show([Ranked, Shot]);
        Assert.Equal(2, _trash.Rows.Count);
        var first = _trash.Rows[0];
        Assert.Equal("Ranked win", first.Label);
        Assert.Contains("Recording", first.Chips.Select(chip => chip.Text));
        Assert.Contains("Counter-Strike 2", first.Chips.Select(chip => chip.Text));
        Assert.Contains("Deleted 2 hours ago", first.Times, StringComparison.Ordinal);
        Assert.Contains("Deleted for good in 22 hours", first.Times, StringComparison.Ordinal);
    }

    [Fact]
    public void StatesTheRetentionRuleFromThePushNotFromAConstant()
    {
        Show([Ranked], 72);
        Assert.Equal("Items are kept for 3 days, then deleted for good.", _trash.RetentionText);
    }

    [Fact]
    public void ShowsNoListWhenTheTrashIsEmpty()
    {
        Show([]);
        Assert.True(_trash.ShowEmpty);
        Assert.False(_trash.ShowList);
        Assert.False(_trash.ShowEmptyFiltered);
    }

    // ---- Restore ----

    [Fact]
    public void RestoresOneEntryWithoutAConfirmation()
    {
        Show([Ranked, Shot]);
        Row("Ranked win").RestoreCommand.Execute(null);
        Assert.Null(_trash.Confirmation);
        Assert.Equal(["e1"], Ids("RestoreTrash"));
    }

    [Fact]
    public void RestoresTheWholeSelection()
    {
        Show([Ranked, Shot]);
        _trash.ToggleAllCommand.Execute(null);
        Assert.Equal("2 selected", _trash.SelectionCountText);
        _trash.RestoreSelectedCommand.Execute(null);
        Assert.Equal(["e1", "e2"], Ids("RestoreTrash"));
        Assert.Equal("0 selected", _trash.SelectionCountText);
    }

    // ---- Permanent removal ----

    [Fact]
    public void ConfirmsBeforePurgingOneEntryAndCancelsWithoutSendingAnything()
    {
        Show([Ranked, Shot]);
        Row("Ranked win").DeleteCommand.Execute(null);
        var dialog = Assert.IsType<DeleteConfirmationViewModel>(_trash.Confirmation);
        Assert.False(dialog.ShowSkipTrash);
        Assert.False(dialog.HasCascade);
        Assert.Contains("cannot be undone", dialog.Notice, StringComparison.Ordinal);
        dialog.CancelCommand.Execute(null);
        Assert.Empty(_sent);
        Assert.Null(_trash.Confirmation);

        Row("Ranked win").DeleteCommand.Execute(null);
        _trash.Confirmation!.ConfirmCommand.Execute(null);
        Assert.Equal(["e1"], Ids("PurgeTrash"));
    }

    [Fact]
    public void PurgesASelectionInOneCommand()
    {
        Show([Ranked, Shot]);
        Row("Nice shot").Selected = true;
        _trash.DeleteSelectedCommand.Execute(null);
        Assert.Equal("Delete \"Nice shot\" for good?", _trash.Confirmation?.Title);
        _trash.Confirmation!.ConfirmCommand.Execute(null);
        Assert.Equal(["e2"], Ids("PurgeTrash"));
    }

    [Fact]
    public void EmptiesTheWholeTrashBehindTheSameConfirmationNamingWhatGoes()
    {
        Show([Ranked, Shot]);
        _trash.EmptyTrashCommand.Execute(null);
        var dialog = _trash.Confirmation!;
        Assert.Equal("Empty the trash?", dialog.Title);
        Assert.Contains("Ranked win", dialog.Names);
        Assert.Contains("2 items", dialog.Notice, StringComparison.Ordinal);
        Assert.Equal("Empty trash", dialog.ConfirmLabel);
        dialog.ConfirmCommand.Execute(null);
        var (method, parameters) = Assert.Single(_sent);
        Assert.Equal("PurgeTrash", method);
        Assert.Null(parameters);
    }

    // ---- Selection ----

    [Fact]
    public void SelectionSurvivesARefreshButDropsEntriesThePushNoLongerCarries()
    {
        Show([Ranked, Shot]);
        _trash.ToggleAllCommand.Execute(null);
        Assert.Equal("2 selected", _trash.SelectionCountText);
        Show([Ranked]);
        Assert.Equal("1 selected", _trash.SelectionCountText);
        Assert.True(Row("Ranked win").Selected);
    }

    [Fact]
    public void HasNothingSelectedUntilARowIsPicked()
    {
        Show([Ranked]);
        Assert.False(_trash.HasSelection);
        Assert.Equal("Select all", _trash.SelectAllLabel);
        _trash.ToggleAllCommand.Execute(null);
        Assert.Equal("Deselect all", _trash.SelectAllLabel);
    }

    // ---- useTrash ----

    [Fact]
    public void HoldsThePushedEntriesAndRetentionAndOnlyThenCountsAsLoaded()
    {
        Assert.False(_trash.Loaded);
        Assert.True(_trash.ShowLoading);
        _trash.Apply(Json(new { entries = new[] { new { id = "a", contentType = "clip", fileName = "a.mp4", deletedAt = 1, purgeAt = 2 } }, retentionHours = 48 }));
        Assert.True(_trash.Loaded);
        Assert.Equal(48, _trash.RetentionHours);
        Assert.Equal(["a"], _trash.Entries.Select(entry => entry.Id));
    }

    [Fact]
    public void IgnoresAFrameThatIsNotATrashMessageRatherThanBlankingTheList()
    {
        _trash.Apply(Json(new { entries = new[] { new { id = "a", contentType = "clip", fileName = "a.mp4", deletedAt = 1, purgeAt = 2 } } }));
        _trash.Apply(Json(new { nonsense = true }));
        Assert.Equal(["a"], _trash.Entries.Select(entry => entry.Id));
    }

    [Fact]
    public void SendsTheEntryIdsForRestoreAndNothingWhenTheListIsEmpty()
    {
        _trash.Restore(["a", "b"]);
        AssertWire(new { entryIds = new[] { "a", "b" } }, Assert.Single(_sent).Parameters);
        _sent.Clear();
        _trash.Restore([]);
        Assert.Empty(_sent);
    }
}
