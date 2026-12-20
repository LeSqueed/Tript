// SPDX-License-Identifier: GPL-2.0-or-later
// Copyright (c) 2026 LeSqueed and the Tript contributors

using Tript.App;
using Tript.Desktop.Toasts;
using Tript.Desktop.ViewModels;
using Xunit;
using static Tript.Desktop.Tests.Fixtures;
using static Tript.Desktop.Tests.TestData;

namespace Tript.Desktop.Tests.ViewModels;

// App.test.tsx: the trash undo toast on a highlight deleted from session review, the clip-created
// toast, and the handshake the library, trash and storage chip depend on.
public sealed class MainViewModelTests
{
    private readonly FakeBackend _backend = new();
    private readonly ManualTimers _timers = new();
    private readonly MainViewModel _main;

    private static readonly ContentItem Session1 = Item("session-1.mp4", filePath: "sessions/2026-08-01/session-1.mp4").With(item =>
    {
        item.Title = "Session 1";
        item.StartTime = 0;
        item.EndTime = 120;
    });

    private static readonly ContentItem Session2 = Item("session-2.mp4", filePath: "sessions/2026-08-02/session-2.mp4").With(item =>
    {
        item.Title = "Session 2";
        item.Game = "Counter-Strike 2";
        item.StartTime = 1786983000;
        item.EndTime = 90;
    });

    private static readonly ContentItem Clip1 = Item("clip-1.mp4", "clip", "clips/clip-1.mp4").With(item =>
    {
        item.Title = "Nice shot";
        item.Game = "Rocket League";
        item.StartTime = 1786983889;
        item.DurationSeconds = 3.083333;
        item.FileSizeBytes = 33338;
    });

    private static readonly ContentItem Highlight1 = Item("highlight-1.mp4", "clip", "clips/highlight-1.mp4").With(item =>
    {
        item.Title = "First highlight";
        item.Automated = true;
        item.SourceSessionPath = Session1.FilePath;
        item.ClipStartTime = 10;
    });

    private static readonly ContentItem Highlight2 = Highlight1.Copy(item =>
    {
        item.FileName = "highlight-2.mp4";
        item.FilePath = "clips/highlight-2.mp4";
        item.Title = "Second highlight";
        item.ClipStartTime = 20;
    });

    public MainViewModelTests() => _main = new MainViewModel(_backend, _timers, () => Now, startClock: false);

    private void Content(params ContentItem[] items) => _backend.Push("content", new { content = items });

    private void Trash(params TrashEntry[] entries) => _backend.Push("trash", new { entries, retentionHours = 72 });

    private ToastActionViewModel Action(string label) =>
        _main.Toasts.Rendered.SelectMany(toast => toast.Actions).Single(action => action.Label == label);

    [Fact]
    public void AsksForTheLibraryTheTrashTheStorageStatusAndTheSettingsOnConnect()
    {
        _main.Connect();
        // The settings view stays mounted in the web app, so its own loads run at connect too.
        Assert.Equal(
            ["NewConnection", "ListContent", "ListTrash", "GetStorageStatus", "ListSettings", "GetStorageStatus", "GetStorageReport",
                "ListGames"],
            _backend.Sent.Select(entry => entry.Method));
    }

    [Fact]
    public void OffersARestoreOnTheHighlightDeleteToastThatPutsTheItemBackAndOpensIt()
    {
        Content(Highlight2, Highlight1, Session1);
        _main.Library.Recent.Single(card => card.Title == "Session 1").OpenCommand.Execute(null);
        Assert.Equal("Review highlights (2)", _main.Player!.ReviewLabel);
        _main.Player.ReviewSessionCommand.Execute(null);
        _main.SessionReview!.Cards.Single(card => card.Title == "First highlight").OpenCommand.Execute(null);
        _main.Player!.RequestDelete();

        var toast = Assert.Single(_main.Toasts.Rendered);
        Assert.Contains("Moved \"First highlight\" to trash.", toast.Message, StringComparison.Ordinal);
        Assert.Null(_main.Player.DeleteConfirmation);
        Assert.Equal("Second highlight", _main.Player.Item.Title);

        Trash(new TrashEntry
        {
            Id = "trash-1",
            ContentType = "clip",
            FileName = Highlight1.FileName,
            DeletedAt = 1000,
            PurgeAt = 2000,
        });
        Content(Highlight2, Session1);

        Action("Restore").Command.Execute(null);
        var (method, parameters) = _backend.Sent[^1];
        Assert.Equal("RestoreTrash", method);
        AssertWire(new { entryIds = new[] { "trash-1" } }, parameters);

        Trash();
        Content(Highlight2, Highlight1, Session1);

        Assert.Equal(AppRoute.Player, _main.Route);
        Assert.Equal("First highlight", _main.Player!.Item.Title);
        _timers.Advance(300);
        Assert.Empty(_main.Toasts.Rendered);

        _main.LeavePlayer();
        Assert.Equal(AppRoute.Session, _main.Route);
        Assert.Equal("2 highlights", _main.SessionReview!.CountText);
        Assert.Equal("Back to session", _main.SessionReview.BackLabel);
    }

    [Fact]
    public void ToastsACreatedClipWithAViewThatOpensTheNewClipInThePlayer()
    {
        Content(Clip1, Session2, Session1);
        _main.EnqueueClip(new CreateClipParameters
        {
            Id = "job-1",
            FileName = Session1.FileName,
            FilePath = Session1.FilePath,
            Title = "Nice save",
            StartTime = 0,
            EndTime = 10,
        });
        Assert.Equal("CreateClip", _backend.Sent[^1].Method);

        var clip = Item("nice-save.mp4", "clip", "clips/nice-save.mp4").With(item => item.Title = "Nice save");
        _main.ShowSettings();
        _backend.Push("importProgress", new { id = "job-1", status = "done", content = clip });
        Content(Clip1, Session2, Session1, clip);

        var toast = Assert.Single(_main.Toasts.Rendered);
        Assert.Contains("Created \"Nice save\".", toast.Message, StringComparison.Ordinal);
        Action("View").Command.Execute(null);
        Assert.Equal(AppRoute.Player, _main.Route);
        Assert.Equal("Nice save", _main.Player!.Item.Title);
        _timers.Advance(300);
        Assert.Empty(_main.Toasts.Rendered);
    }

    [Fact]
    public void ToastsAFailedClipWithTheReason()
    {
        _main.EnqueueClip(new CreateClipParameters { Id = "job-1", Title = "Nice save" });
        _backend.Push("importProgress", new { id = "job-1", status = "error", error = "disk full" });
        var toast = Assert.Single(_main.Toasts.Rendered);
        Assert.True(toast.IsError);
        Assert.Equal("Creating \"Nice save\" failed.", toast.Message);
        Assert.Equal("disk full", toast.Note);
    }

    [Fact]
    public void ShowsAnErrorToastForAnErrorPushAndDismissesIt()
    {
        _backend.Push("error", new { message = "Recording failed to start." });
        var toast = Assert.Single(_main.Toasts.Rendered);
        Assert.Equal(ToastKind.Error, toast.Kind);
        toast.DismissCommand.Execute(null);
        _timers.Advance(200);
        Assert.Empty(_main.Toasts.Rendered);
    }

    [Fact]
    public void QuotesThePushedRetentionInTheLibrarysDeleteConfirmation()
    {
        Content(Clip1, Session2, Session1);
        Trash();
        _main.Library.RequestDelete(Clip1);
        Assert.Contains("for the next 3 days", _main.Library.Confirmation!.Notice, StringComparison.Ordinal);
    }
    // App.test.tsx: the training feature is wired into navigation, its route and the player only in
    // training builds.
#if TRIPT_TRAINING
    [Fact]
    public void WiresTheEnabledTrainingFeatureIntoNavigationItsRouteAndThePlayer()
    {
        _main.Connect();
        Content(Clip1, Session2, Session1);
        _main.Library.Recent.Single(card => card.Title == "Session 2").OpenCommand.Execute(null);
        Assert.True(_main.Player!.CanLabelFrame);

        _main.Navigation.Single(item => item.Title == "Training").SelectCommand.Execute(null);
        Assert.IsType<Tript.Desktop.ViewModels.Training.TrainingViewModel>(_main.CurrentPage);
    }

    // RecorderBar.test.tsx: the detection-model picker while recording.
    [Fact]
    public void LoadsAnAvailableModelDuringARecording()
    {
        _main.Connect();
        _backend.Push("state", new { state = new { recording = true, activeModelGameId = "overwatch" } });
        _backend.Push("availableRecordingModels", new
        {
            models = new[] { new { gameId = "Overwatch", name = "Overwatch" }, new { gameId = "Apex", name = "Apex Legends" } },
        });

        Assert.True(_main.ModelPicker.Visible);
        Assert.Equal("Overwatch", _main.ModelPicker.Model.Value);
        _main.ModelPicker.Model.Pick("Apex");
        var (method, parameters) = _backend.Sent[^1];
        Assert.Equal("ActivateRecordingModel", method);
        Assert.Equal("Apex", Json(parameters).GetProperty("gameId").GetString());
    }

    [Fact]
    public void ShowsTheModelPlaceholderWhenNoModelIsActive()
    {
        _main.Connect();
        _backend.Push("state", new { state = new { recording = true, activeModelGameId = (string?)null } });
        _backend.Push("availableRecordingModels", new { models = new[] { new { gameId = "Overwatch", name = "Overwatch" } } });

        Assert.Equal(string.Empty, _main.ModelPicker.Model.Value);
        Assert.Equal("Load model…", _main.ModelPicker.Model.Selected!.Label);
    }
#else
    [Fact]
    public void OmitsTheTrainingRouteWhenTheBuildFeatureIsDisabled()
    {
        _main.Connect();
        Assert.DoesNotContain(_main.Navigation, item => item.Title == "Training");
    }
#endif
}
