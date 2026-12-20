// SPDX-License-Identifier: GPL-2.0-or-later
// Copyright (c) 2026 LeSqueed and the Tript contributors

using Tript.Desktop.Toasts;
using Xunit;
using static Tript.Desktop.Tests.Fixtures;
using static Tript.Desktop.Tests.TestData;

namespace Tript.Desktop.Tests.Toasts;

// toasts/ErrorToasts, WarningToasts, GameAddedToasts, GameCandidateToasts, UpdateToasts and
// StorageToasts. ConnectionToasts has no native counterpart: the native shell has no socket to lose.
// DisplayFallbackToasts is in Settings/DisplayFallbackToastsTests.
public sealed class AppToastsTests
{
    private readonly ManualTimers _timers = new();
    private readonly ToastHostViewModel _host;
    private readonly AppToasts _toasts;
    private readonly List<(string Method, object? Parameters)> _sent = [];
    private readonly List<string> _gameSettings = [];
    private int _storageSettings;
    private int _requests;

    public AppToastsTests()
    {
        _host = new ToastHostViewModel(_timers);
        _toasts = new AppToasts(_host, (method, parameters) => _sent.Add((method, parameters)), _gameSettings.Add,
            () => _storageSettings++, () => $"request-{++_requests}");
    }

    private void Emit(string method, object? content) => _toasts.OnReceived(method, Json(content));

    private ToastViewModel Only() => Assert.Single(_host.Rendered);

    private ToastActionViewModel Action(string label) => _host.Rendered.SelectMany(toast => toast.Actions).Single(action => action.Label == label);

    private ToastViewModel? ByTestId(string testId) => _host.Rendered.SingleOrDefault(toast => toast.TestId == testId && !toast.Leaving);

    // ---- ErrorToasts ----

    [Fact]
    public void ShowsTheBackendErrorMessageAndClearsOnDismiss()
    {
        Emit("error", new { message = "The bookmark could not be saved. Check the recording folder is writable." });
        var toast = Only();
        Assert.True(toast.IsError);
        Assert.Equal("The bookmark could not be saved. Check the recording folder is writable.", toast.Message);
        toast.DismissCommand.Execute(null);
        _timers.Advance(200);
        Assert.Empty(_host.Rendered);
    }

    [Fact]
    public void TakesAnErrorDownOnItsReadingTimeWithoutAClick()
    {
        Emit("error", new { message = new string('x', 80) });
        _timers.Advance(4799);
        Assert.False(Only().Leaving);
        _timers.Advance(1);
        _timers.Advance(200);
        Assert.Empty(_host.Rendered);
    }

    [Fact]
    public void IgnoresAMalformedErrorPush()
    {
        Emit("error", new { });
        Emit("error", new { message = 42 });
        Emit("error", null);
        Assert.Empty(_host.Rendered);
    }

    // ---- WarningToasts ----

    [Fact]
    public void ShowsAWarningPushedByTheBackend()
    {
        Emit("warning", new { message = "The game window has not appeared yet." });
        Assert.True(Only().IsWarning);
        Assert.Equal("The game window has not appeared yet.", Only().Message);
    }

    [Fact]
    public void ReplacesTheLiveWarningWhenTheBackendPushesANewOne()
    {
        Emit("warning", new { message = "Waiting for the game window." });
        Emit("warning", new { message = "Still waiting, but the recorder is warm now." });
        Assert.Equal("Still waiting, but the recorder is warm now.", Only().Message);
    }

    [Fact]
    public void ClearsTheVisibleWarningWhenTheBackendSendsAnEmptyWarning()
    {
        Emit("warning", new { message = "Waiting for the game window." });
        Emit("warning", null);
        _timers.Advance(200);
        Assert.Empty(_host.Rendered);
    }

    [Fact]
    public void DoesNotShowMalformedWarningContent()
    {
        Emit("warning", new { });
        Emit("warning", new { message = 42 });
        Emit("warning", new { message = string.Empty });
        Assert.Empty(_host.Rendered);
    }

    // ---- GameAddedToasts ----

    private static readonly object Added = new
    {
        gameId = "01HRESOLVEDGAME000000000000",
        name = "Example Game",
        executablePath = "C:\\Games\\Example\\game.exe",
    };

    [Fact]
    public void IgnoresMalformedGameAddedMessages()
    {
        Emit("gameAdded", new { gameId = "only-a-game-id" });
        Assert.Empty(_host.Rendered);
    }

    [Fact]
    public void ShowsADismissibleNoticeNamingTheAddedGame()
    {
        Emit("gameAdded", Added);
        Assert.Equal("Example Game was added to your games.", Only().Message);
        Assert.True(Only().Dismissible);
        Assert.False(Only().HasTimer);
    }

    [Fact]
    public void OpensThatGamesSettingsWhenTheActionIsClicked()
    {
        Emit("gameAdded", Added);
        Action("Go to settings").Command.Execute(null);
        Assert.Equal(["01HRESOLVEDGAME000000000000"], _gameSettings);
    }

    // ---- GameCandidateToasts ----

    private static readonly object Candidate = new
    {
        pid = 4001,
        executable = "firefox",
        executablePath = "C:\\Program Files\\Firefox\\firefox.exe",
    };

    private const string CandidatePath = "C:\\Program Files\\Firefox\\firefox.exe";

    [Fact]
    public void ShowsASuggestionForAWellFormedCandidatePush()
    {
        Emit("gameCandidate", Candidate);
        Assert.Contains(CandidatePath, Only().Message, StringComparison.Ordinal);
    }

    [Fact]
    public void DoesNotShowMalformedCandidateContent()
    {
        Emit("gameCandidate", new { });
        Emit("gameCandidate", new { executable = "x" });
        Emit("gameCandidate", null);
        Assert.Empty(_host.Rendered);
    }

    [Fact]
    public void ClearsWhenTheBackendReportsTheCandidateLeftFullscreen()
    {
        Emit("gameCandidate", Candidate);
        Emit("gameCandidateCleared", new { executablePath = CandidatePath });
        _timers.Advance(200);
        Assert.Empty(_host.Rendered);
    }

    [Fact]
    public void KeepsTheFullPathConfirmationVisibleUntilCorrelatedAddSuccess()
    {
        Emit("gameCandidate", Candidate);
        Action("Add as custom game").Command.Execute(null);
        var (method, parameters) = _sent[^1];
        Assert.Equal("AddGameCandidate", method);
        AssertWire(new { requestId = "request-1", name = "firefox", executablePath = CandidatePath }, parameters);
        Assert.Contains(CandidatePath, Only().Message, StringComparison.Ordinal);
        Assert.False(Action("Add as custom game").Enabled);
        Assert.False(Action("Ignore").Enabled);

        Emit("gameCandidateActionResult", new { requestId = "request-1", executablePath = CandidatePath, action = "add", success = true });
        _timers.Advance(200);
        Assert.Empty(_host.Rendered);
    }

    [Fact]
    public void NamesACandidateAfterItsLibraryEntryAndAddsItUnderThatName()
    {
        Emit("gameCandidate", new { pid = 4001, executable = "Hades.exe", executablePath = "/games/Hades/x64/Hades.exe", name = "Hades" });
        Assert.Contains("Hades (/games/Hades/x64/Hades.exe) is running fullscreen", Only().Message, StringComparison.Ordinal);
        Action("Add as custom game").Command.Execute(null);
        AssertWire(new { requestId = "request-1", name = "Hades", executablePath = "/games/Hades/x64/Hades.exe" }, _sent[^1].Parameters);
    }

    [Fact]
    public void IgnoresABlankLibraryNameAndFallsBackToTheExecutable()
    {
        Emit("gameCandidate", new { pid = 4001, executable = "firefox", executablePath = CandidatePath, name = "  " });
        Assert.Contains($"{CandidatePath} is running fullscreen", Only().Message, StringComparison.Ordinal);
        Assert.DoesNotContain("(", Only().Message, StringComparison.Ordinal);
        Action("Add as custom game").Command.Execute(null);
        AssertWire(new { requestId = "request-1", name = "firefox", executablePath = CandidatePath }, _sent[^1].Parameters);
    }

    [Fact]
    public void SendsIgnoreGameCandidateWhenTheUserDismissesIt()
    {
        Emit("gameCandidate", Candidate);
        Action("Ignore").Command.Execute(null);
        var (method, parameters) = _sent[^1];
        Assert.Equal("IgnoreGameCandidate", method);
        AssertWire(new { requestId = "request-1", executablePath = CandidatePath }, parameters);
        Assert.Single(_host.Rendered);
    }

    [Fact]
    public void RetainsTheCandidateAndReportsACorrelatedActionFailureUnderTheMessage()
    {
        Emit("gameCandidate", Candidate);
        Action("Ignore").Command.Execute(null);
        Emit("gameCandidateActionResult", new
        {
            requestId = "request-1",
            executablePath = CandidatePath,
            action = "ignore",
            success = false,
            error = "Could not persist the ignored executable.",
        });
        Assert.Contains(CandidatePath, Only().Message, StringComparison.Ordinal);
        Assert.Equal("Could not persist the ignored executable.", Only().Note);
        Assert.True(Action("Add as custom game").Enabled);
    }

    [Fact]
    public void KeepsTheCandidateUpWithoutATimeoutSoItCanBeAnsweredLater()
    {
        Emit("gameCandidate", Candidate);
        _timers.Advance(10 * 60 * 1000);
        Assert.Contains(CandidatePath, Only().Message, StringComparison.Ordinal);
        Assert.False(Only().Leaving);

        Action("Add as custom game").Command.Execute(null);
        AssertWire(new { requestId = "request-1", name = "firefox", executablePath = CandidatePath }, _sent[^1].Parameters);
    }

    [Fact]
    public void KeepsADifferentCandidateVisibleWhenAnotherExecutablesClearArrives()
    {
        Emit("gameCandidate", Candidate);
        Emit("gameCandidateCleared", new { executablePath = "C:\\Other\\thing.exe" });
        Assert.Contains(CandidatePath, Only().Message, StringComparison.Ordinal);
        Assert.False(Only().Leaving);
    }

    // ---- UpdateToasts ----

    [Fact]
    public void ShowsNothingForIdleCheckingOrDownloadingStages()
    {
        Emit("updateProgress", new { stage = "checking" });
        Emit("updateProgress", new { stage = "downloading", completedBytes = 10, totalBytes = 100 });
        Assert.Empty(_host.Rendered);
    }

    [Fact]
    public void ShowsAPersistentNoticeWithARestartActionOnceAnUpdateIsReady()
    {
        Emit("updateProgress", new { stage = "ready", version = "0.1.0-alpha.3" });
        Assert.Equal("Tript 0.1.0-alpha.3 is ready to install.", Only().Message);
        Assert.False(Only().HasTimer);
        Action("Restart & update").Command.Execute(null);
        Assert.Equal(("ApplyUpdate", (object?)null), _sent[^1]);
    }

    [Fact]
    public void ShowsAViewOnGitHubActionOnceAReleaseIsAvailableWithoutARestartAction()
    {
        Emit("updateProgress", new
        {
            stage = "available",
            version = "0.1.0-alpha.3",
            releaseUrl = "https://github.com/LeSqueed/Tript/releases/tag/v0.1.0-alpha.3",
        });
        Assert.Equal("Tript 0.1.0-alpha.3 is available.", Only().Message);
        Assert.DoesNotContain(Only().Actions, action => action.Label == "Restart & update");
        Action("View on GitHub").Command.Execute(null);
        Assert.Equal("OpenInBrowser", _sent[^1].Method);
        AssertWire(new { url = "https://github.com/LeSqueed/Tript/releases/tag/v0.1.0-alpha.3" }, _sent[^1].Parameters);
    }

    [Fact]
    public void DismissesTheNoticeOnceACheckReportsUpToDate()
    {
        Emit("updateProgress", new { stage = "ready", version = "0.1.0-alpha.3" });
        Assert.NotEmpty(_host.Rendered);
        Emit("updateProgress", new { stage = "upToDate" });
        _timers.Advance(200);
        Assert.Empty(_host.Rendered);
    }

    // ---- StorageToasts ----

    private static object Status(string pressure = "ok", long freeBytes = 400 * Gigabyte, bool policyConfirmed = true,
        bool recordingBlocked = false, string whenFull = "PauseRecording") => new
        {
            pressure,
            freeBytes,
            totalBytes = 500 * Gigabyte,
            minimumFreeBytes = 20 * Gigabyte,
            warnFreeBytes = 60 * Gigabyte,
            recordingBlocked,
            policyConfirmed,
            whenFull,
            keepSharingWhenFull = true,
            volumeRoot = "T:\\",
            root = "T:\\Tript",
        };

    [Fact]
    public void SaysNothingWhileThereIsRoom()
    {
        Emit("storageStatus", Status());
        Assert.Empty(_host.Rendered);
    }

    [Fact]
    public void AsksTheUserToChooseAPolicyBeforeTheLimitIsReached()
    {
        Emit("storageStatus", Status("warning", 50 * Gigabyte, policyConfirmed: false));
        Assert.NotNull(ByTestId("storage-policy-banner"));
        Assert.Null(ByTestId("storage-warning-banner"));
    }

    [Fact]
    public void WarnsWithoutNaggingOnceThePolicyHasBeenChosen()
    {
        Emit("storageStatus", Status("warning", 50 * Gigabyte));
        Assert.Null(ByTestId("storage-policy-banner"));
        Assert.Contains("pause recording", ByTestId("storage-warning-banner")!.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void SaysWhatTheReclaimPolicyWillDoInstead()
    {
        Emit("storageStatus", Status("warning", 50 * Gigabyte, whenFull: "ReclaimOldest"));
        Assert.Contains("oldest", ByTestId("storage-warning-banner")!.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void ReportsTheHoldWhenRecordingIsBlocked()
    {
        Emit("storageStatus", Status("critical", 2 * Gigabyte, recordingBlocked: true));
        var banner = ByTestId("storage-critical-banner")!;
        Assert.Equal("Recording is on hold", banner.Title);
        Assert.Contains("T:\\", banner.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void ReplacesTheWarningWithTheCriticalBannerRatherThanStackingThem()
    {
        Emit("storageStatus", Status("warning", 50 * Gigabyte, policyConfirmed: false));
        Emit("storageStatus", Status("critical", 2 * Gigabyte, recordingBlocked: true));
        _timers.Advance(400);
        Assert.Null(ByTestId("storage-policy-banner"));
        Assert.NotNull(ByTestId("storage-critical-banner"));
        Assert.Single(_host.Rendered);
    }

    [Fact]
    public void ClearsEverythingOnceThereIsRoomAgain()
    {
        Emit("storageStatus", Status("critical", 2 * Gigabyte, recordingBlocked: true));
        Emit("storageStatus", Status());
        _timers.Advance(400);
        Assert.Empty(_host.Rendered);
    }

    [Fact]
    public void OpensTheStorageSettingsFromTheBanner()
    {
        Emit("storageStatus", Status("warning", 50 * Gigabyte, policyConfirmed: false));
        Action("Choose now").Command.Execute(null);
        Assert.Equal(1, _storageSettings);
    }

    [Fact]
    public void IgnoresAStoragePayloadItCannotRead()
    {
        Emit("storageStatus", new { pressure = "from-the-future" });
        Assert.Empty(_host.Rendered);
    }
}
