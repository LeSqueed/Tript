// SPDX-License-Identifier: GPL-2.0-or-later
// Copyright (c) 2026 LeSqueed and the Tript contributors

using System.Text.Json.Nodes;
using Tript.Desktop.Settings;
using Tript.Desktop.Toasts;
using Tript.Desktop.ViewModels.Settings;
using Xunit;

namespace Tript.Desktop.Tests.Settings;

// GamePage.test.tsx, GameOverrideFields.test.ts and the custom-game scenarios of SettingsView.test.tsx.
public sealed class GamePageTests
{
    private const string GameId = "5JWDDE307Z5127JK7KM4YCB1XW";

    private const string TwoGames = """
        {
          "gameCaptureTimeout": 10,
          "ignoredApplications": [],
          "gameList": [
            { "id": "5JWDDE307Z5127JK7KM4YCB1XW", "name": "Overwatch",
              "executablePath": "C:\\Program Files\\Overwatch\\Overwatch.exe", "captureMethodOverride": { "method": "Game" } },
            { "id": "custom-existing", "name": "Existing game", "executablePath": "D:\\Games\\Existing\\game.exe" }
          ]
        }
        """;

    private const string NoGames = """{ "gameCaptureTimeout": 10, "gameList": [], "ignoredApplications": [] }""";

    private static string OneGame(string? overrideJson = null, string extra = "") =>
        $$"""
        { "gameCaptureTimeout": 10, "ignoredApplications": [],
          "gameList": [ { "id": "{{GameId}}", "name": "Overwatch"{{(overrideJson is null ? string.Empty : $", \"automaticClipOverride\": {overrideJson}")}}{{extra}} } ] }
        """;

    private static SettingsHarness Open(string game = TwoGames, double before = 5, double after = 8,
        string mode = "SessionWithReplayBuffer", bool automaticClips = true)
    {
        var harness = SettingsHarness.Open("game", SettingsHarness.Settings(settings =>
        {
            settings["game"] = JsonNode.Parse(game);
            var recording = settings["recording"]!.AsObject();
            recording["automaticClipBeforeSeconds"] = before;
            recording["automaticClipAfterSeconds"] = after;
            recording["mode"] = mode;
            recording["automaticClipsEnabled"] = automaticClips;
        }));
        return harness;
    }

    private static GamePageViewModel Page(SettingsHarness harness) => harness.Page<GamePageViewModel>();

    private static JsonArray GameList(SettingsHarness harness) => Assert.IsType<JsonArray>(harness.LastUpdate()["game"]!["gameList"]);

    private static CustomGameDraftViewModel Draft(SettingsHarness harness) => Assert.IsType<CustomGameDraftViewModel>(Page(harness).Draft);

    private static string LastId(SettingsHarness harness, string method) => harness.Parameters(method)["requestId"]!.GetValue<string>();

    // selectResolvedGame: search, take the one result, pick it.
    private static void SelectResolvedGame(SettingsHarness harness, string name)
    {
        var draft = Draft(harness);
        draft.SearchQuery = name;
        draft.SearchCommand.Execute(null);
        harness.Push("gameSearchResults", new JsonObject
        {
            ["requestId"] = LastId(harness, "SearchGames"),
            ["results"] = new JsonArray(new JsonObject { ["gameId"] = "01HRESOLVEDGAME000000000000", ["name"] = name, ["source"] = "igdb" }),
        });
        Assert.Single(draft.SearchResults).SelectCommand.Execute(null);
    }

    // ---- custom games ----

    [Fact]
    public void AddsASearchedGameWithItsCanonicalIdentityInOneGameListUpdate()
    {
        var harness = Open(NoGames);
        Page(harness).StartAddCommand.Execute(null);
        SelectResolvedGame(harness, "My Game");
        Draft(harness).ExecutablePath = @"C:\Games\My Game\game.exe";
        Draft(harness).SaveCommand.Execute(null);

        JsonAssert.Equal("""
            { "game": { "gameList": [ { "id": "01HRESOLVEDGAME000000000000", "name": "My Game", "executablePath": "C:\\Games\\My Game\\game.exe" } ] } }
            """, harness.OnlyUpdate());
        Assert.StartsWith("tript:game:", harness.LastRequestId, StringComparison.Ordinal);
        Assert.NotNull(Page(harness).Draft);
    }

    [Fact]
    public void SearchesWithTheTrimmedQueryAndALimit()
    {
        var harness = Open(NoGames);
        Page(harness).StartAddCommand.Execute(null);
        var draft = Draft(harness);
        draft.SearchQuery = "  My Game ";
        draft.SearchCommand.Execute(null);

        JsonAssert.Equal("""{ "requestId": "id-1", "query": "My Game", "limit": 20 }""", harness.Parameters("SearchGames"));
        Assert.True(draft.Searching);
        Assert.Equal("Searching…", draft.SearchButtonText);
    }

    [Fact]
    public void AsksForAQueryBeforeSearching()
    {
        var harness = Open(NoGames);
        Page(harness).StartAddCommand.Execute(null);
        Draft(harness).SearchCommand.Execute(null);

        Assert.Equal("Enter a game name to search.", Draft(harness).SearchError);
        Assert.DoesNotContain("SearchGames", harness.Methods);
    }

    [Fact]
    public void SaysSoWhenASearchFindsNothing()
    {
        var harness = Open(NoGames);
        Page(harness).StartAddCommand.Execute(null);
        var draft = Draft(harness);
        draft.SearchQuery = "Nothing";
        draft.SearchCommand.Execute(null);
        harness.Push("gameSearchResults", new JsonObject { ["requestId"] = LastId(harness, "SearchGames"), ["results"] = new JsonArray() });

        Assert.Equal("No games matched that search.", draft.SearchError);
        Assert.False(draft.Searching);
    }

    [Fact]
    public void MarksASearchResultThatIsAlreadyConfigured()
    {
        var harness = Open();
        Page(harness).StartAddCommand.Execute(null);
        var draft = Draft(harness);
        draft.SearchQuery = "Overwatch";
        draft.SearchCommand.Execute(null);
        harness.Push("gameSearchResults", new JsonObject
        {
            ["requestId"] = LastId(harness, "SearchGames"),
            ["results"] = new JsonArray(new JsonObject { ["gameId"] = GameId.ToLowerInvariant(), ["name"] = "Overwatch", ["source"] = "local", ["year"] = 2016 }),
        });

        var result = Assert.Single(draft.SearchResults);
        Assert.Equal("Overwatch (2016)", result.Title);
        Assert.Contains("Already configured", result.Detail);
        Assert.False(result.Enabled);
    }

    [Fact]
    public void RequiresANameAndAnAbsoluteExecutablePathBeforeSaving()
    {
        var harness = Open(NoGames);
        Page(harness).StartAddCommand.Execute(null);
        var draft = Draft(harness);
        Assert.False(draft.NameMissing);
        draft.ExecutablePath = "game.exe";
        draft.SaveCommand.Execute(null);

        Assert.True(draft.NameMissing);
        Assert.True(draft.ExecutableInvalid);
        Assert.True(draft.SelectionMissing);
        harness.AssertNoUpdates();
    }

    [Fact]
    public void EditsTheCustomNameAndPathAtomicallyWithoutChangingItsIdOrOverrides()
    {
        var harness = Open();
        var page = Page(harness);
        page.Rows[1].EditCommand.Execute(null);
        var draft = Draft(harness);
        Assert.Equal("Existing game", draft.Name);
        Assert.Equal("Edit custom game", draft.Title);
        draft.Name = "Renamed game";
        draft.ExecutablePath = @"E:\Renamed\renamed.exe";
        draft.SaveCommand.Execute(null);

        Assert.Single(harness.Updates);
        JsonAssert.Equal("""{ "id": "custom-existing", "name": "Renamed game", "executablePath": "E:\\Renamed\\renamed.exe" }""",
            GameList(harness)[1]);
        JsonAssert.Equal(JsonNode.Parse(TwoGames)!["gameList"]![0]!.ToJsonString(), GameList(harness)[0]);
    }

    [Fact]
    public void HidesEveryRowsEditWhileADraftIsOpen()
    {
        var harness = Open();
        var page = Page(harness);
        Assert.All(page.Rows, row => Assert.True(row.CanEdit));

        page.StartAddCommand.Execute(null);
        Assert.False(page.CanAdd);
        Assert.All(page.Rows, row => Assert.False(row.CanEdit));

        Draft(harness).CancelCommand.Execute(null);
        Assert.Null(page.Draft);
        Assert.All(page.Rows, row => Assert.True(row.CanEdit));
    }

    [Fact]
    public void RemovesOnlyTheSelectedCustomEntry()
    {
        var harness = Open();
        Page(harness).Rows[1].RemoveCommand.Execute(null);

        JsonAssert.Equal($"[{JsonNode.Parse(TwoGames)!["gameList"]![0]!.ToJsonString()}]", GameList(harness));
    }

    [Fact]
    public void AppliesOnlyTheExecutablePickerResultCorrelatedToTheActiveRequest()
    {
        var harness = Open(NoGames);
        Page(harness).StartAddCommand.Execute(null);
        Draft(harness).BrowseCommand.Execute(null);
        var frame = harness.Sent[^1];
        Assert.Equal("SelectGameExecutable", frame.Method);
        var requestId = LastId(harness, "SelectGameExecutable");
        JsonAssert.Equal($$"""{ "requestId": "{{requestId}}" }""", Assert.IsType<JsonObject>(frame.Parameters));

        harness.Push("selectedGameExecutable", """{ "requestId": "stale-request", "filePath": "C:\\Wrong\\wrong.exe" }""");
        Assert.Equal(string.Empty, Draft(harness).ExecutablePath);

        harness.Push("selectedGameExecutable", new JsonObject { ["requestId"] = requestId, ["filePath"] = @"C:\Games\Picked\game.exe" });
        Assert.Equal(@"C:\Games\Picked\game.exe", Draft(harness).ExecutablePath);
    }

    [Fact]
    public void TreatsPickerCancellationAsTheCorrelatedCompletionAndIgnoresALaterStaleResult()
    {
        var harness = Open(NoGames);
        Page(harness).StartAddCommand.Execute(null);
        Draft(harness).BrowseCommand.Execute(null);
        var requestId = LastId(harness, "SelectGameExecutable");

        harness.Push("selectedGameExecutable", new JsonObject { ["requestId"] = requestId, ["filePath"] = null });
        harness.Push("selectedGameExecutable", new JsonObject { ["requestId"] = requestId, ["filePath"] = @"C:\Late\late.exe" });

        Assert.Equal(string.Empty, Draft(harness).ExecutablePath);
        Assert.NotNull(Page(harness).Draft);
    }

    [Fact]
    public void RetainsAValidDraftAndTheBackendValidationErrorWhenItsUpdateIsRejected()
    {
        var harness = Open(NoGames);
        Page(harness).StartAddCommand.Execute(null);
        SelectResolvedGame(harness, "Rejected game");
        var draft = Draft(harness);
        draft.ExecutablePath = @"C:\Games\Rejected\game.exe";
        draft.SaveCommand.Execute(null);
        Assert.True(draft.Saving);

        harness.Push("settingsUpdateResult", new JsonObject
        {
            ["requestId"] = harness.LastRequestId,
            ["success"] = false,
            ["error"] = "That executable is already configured.",
        });

        Assert.Same(draft, Page(harness).Draft);
        Assert.True(Assert.Single(draft.SearchResults).Selected);
        Assert.Equal("That executable is already configured.", draft.SubmissionError);
        Assert.True(draft.HasSubmissionError);
        Assert.False(draft.Saving);
    }

    [Fact]
    public void FallsBackToAGenericMessageWhenTheRejectionCarriesNoError()
    {
        var harness = Open(NoGames);
        Page(harness).StartAddCommand.Execute(null);
        SelectResolvedGame(harness, "Rejected game");
        Draft(harness).ExecutablePath = @"C:\Games\Rejected\game.exe";
        Draft(harness).SaveCommand.Execute(null);

        harness.Push("settingsUpdateResult", new JsonObject { ["requestId"] = harness.LastRequestId, ["success"] = false });

        Assert.Equal("The game could not be saved.", Draft(harness).SubmissionError);
    }

    [Fact]
    public void ClosesACustomDraftOnlyAfterItsCorrelatedUpdateSucceeds()
    {
        var harness = Open(NoGames);
        Page(harness).StartAddCommand.Execute(null);
        SelectResolvedGame(harness, "Accepted game");
        Draft(harness).ExecutablePath = @"C:\Games\Accepted\game.exe";
        Draft(harness).SaveCommand.Execute(null);

        harness.Push("settingsUpdateResult", """{ "requestId": "another-request", "success": true }""");
        Assert.NotNull(Page(harness).Draft);

        harness.Push("settingsUpdateResult", new JsonObject { ["requestId"] = harness.LastRequestId, ["success"] = true });
        Assert.Null(Page(harness).Draft);
    }

    [Fact]
    public void KeepsACustomGameDraftAndValidationResponseUntilItsUpdateIsAccepted()
    {
        var harness = Open("""{ "gameCaptureTimeout": 10, "gameList": [] }""");
        Page(harness).StartAddCommand.Execute(null);
        var draft = Draft(harness);
        draft.SearchQuery = "Pending game";
        draft.SearchCommand.Execute(null);
        harness.Push("gameSearchResults", new JsonObject
        {
            ["requestId"] = LastId(harness, "SearchGames"),
            ["results"] = new JsonArray(new JsonObject { ["gameId"] = "01HPENDINGGAME0000000000000", ["name"] = "Pending game", ["source"] = "local" }),
        });
        draft.SearchResults[0].SelectCommand.Execute(null);
        draft.ExecutablePath = @"C:\Games\Pending\game.exe";
        draft.SaveCommand.Execute(null);

        Assert.Equal("UpdateSettings", harness.Sent[^1].Method);
        Assert.NotNull(Page(harness).Draft);

        harness.Push("settingsUpdateResult", new JsonObject
        {
            ["requestId"] = harness.LastRequestId,
            ["success"] = false,
            ["error"] = "Executable already belongs to another game.",
        });

        Assert.True(draft.SearchResults[0].Selected);
        Assert.Equal("Executable already belongs to another game.", draft.SubmissionError);
    }

    [Fact]
    public void ResolvesASelectedExternalSearchResultBeforeSavingItsCanonicalIdentity()
    {
        var harness = Open(NoGames);
        Page(harness).StartAddCommand.Execute(null);
        var draft = Draft(harness);
        draft.SearchQuery = "External Game";
        draft.SearchCommand.Execute(null);
        harness.Push("gameSearchResults", new JsonObject
        {
            ["requestId"] = LastId(harness, "SearchGames"),
            ["results"] = new JsonArray(new JsonObject { ["name"] = "External Game", ["source"] = "igdb", ["igdbId"] = 456 }),
        });
        draft.SearchResults[0].SelectCommand.Execute(null);

        var resolve = harness.Parameters("ResolveGameSearch");
        Assert.Equal("igdb:456", resolve["input"]!.GetValue<string>());
        Assert.True(draft.Resolving);
        Assert.False(draft.SearchResults[0].Enabled);

        harness.Push("gameSearchResolved", new JsonObject
        {
            ["requestId"] = resolve["requestId"]!.DeepClone(),
            ["game"] = new JsonObject { ["gameId"] = "01HEXTERNALGAME0000000000000", ["name"] = "External Game" },
        });
        draft.ExecutablePath = @"C:\Games\External\game.exe";
        draft.SaveCommand.Execute(null);

        Assert.Equal("01HEXTERNALGAME0000000000000", GameList(harness)[0]!["id"]!.GetValue<string>());
    }

    [Fact]
    public void ResolvesASteamResultByItsAppIdAndReportsAFailure()
    {
        var harness = Open(NoGames);
        Page(harness).StartAddCommand.Execute(null);
        var draft = Draft(harness);
        draft.SearchQuery = "Steam Game";
        draft.SearchCommand.Execute(null);
        harness.Push("gameSearchResults", new JsonObject
        {
            ["requestId"] = LastId(harness, "SearchGames"),
            ["results"] = new JsonArray(new JsonObject { ["name"] = "Steam Game", ["source"] = "steam", ["steamAppId"] = 730 }),
        });
        draft.SearchResults[0].SelectCommand.Execute(null);
        var resolve = harness.Parameters("ResolveGameSearch");
        Assert.Equal("steam:730", resolve["input"]!.GetValue<string>());

        harness.Push("gameSearchResolved", new JsonObject { ["requestId"] = resolve["requestId"]!.DeepClone() });

        Assert.Equal("The selected game could not be resolved.", draft.SearchError);
        Assert.False(draft.Resolving);
        Assert.Null(draft.SelectedGame);
    }

    // ---- resolved games ----

    [Fact]
    public void ResolvedGamesCanBeEditedAndRemovedLikeAnyOtherGame()
    {
        var harness = Open();
        var page = Page(harness);
        Assert.Equal(@"C:\Program Files\Overwatch\Overwatch.exe", page.Rows[0].Executable);
        Assert.Equal(2, page.Rows.Count);

        page.Rows[0].RemoveCommand.Execute(null);
        JsonAssert.Equal($"[{JsonNode.Parse(TwoGames)!["gameList"]![1]!.ToJsonString()}]", GameList(harness));
    }

    [Fact]
    public void OffersToResetOverridesOnlyOnGamesThatHaveThemRemovingOnlyTheOverrides()
    {
        var harness = Open("""
            {
              "gameCaptureTimeout": 10, "ignoredApplications": [],
              "gameList": [
                { "id": "5JWDDE307Z5127JK7KM4YCB1XW", "name": "Overwatch", "executablePath": "C:\\Program Files\\Overwatch\\Overwatch.exe",
                  "captureMethodOverride": { "method": "Game" }, "executable": "Overwatch.exe", "iconId": "icon-1", "integrations": { "enabled": false } },
                { "id": "custom-existing", "name": "Existing game", "executablePath": "D:\\Games\\Existing\\game.exe" }
              ]
            }
            """);
        var page = Page(harness);
        Assert.Equal([true, false], page.Rows.Select(row => row.HasOverrides));

        page.Rows[0].ResetOverridesCommand.Execute(null);

        JsonAssert.Equal("""
            [
              { "id": "5JWDDE307Z5127JK7KM4YCB1XW", "name": "Overwatch", "executablePath": "C:\\Program Files\\Overwatch\\Overwatch.exe",
                "executable": "Overwatch.exe", "iconId": "icon-1", "integrations": { "enabled": false } },
              { "id": "custom-existing", "name": "Existing game", "executablePath": "D:\\Games\\Existing\\game.exe" }
            ]
            """, GameList(harness));
    }

    [Fact]
    public void SaysTheExecutableIsDetectedOnFirstLaunchUntilAPathIsKnown() =>
        Assert.Equal("Detected on first launch", Assert.Single(Page(Open(OneGame())).Rows).Executable);

    // ---- automatic clip overrides ----

    [Fact]
    public void RendersTheBeforeAndAfterFieldsEmptySoTheyInheritTheGlobals()
    {
        var row = Assert.Single(Page(Open(OneGame())).Rows);
        Assert.Equal(string.Empty, row.BeforeSeconds);
        Assert.Equal(string.Empty, row.AfterSeconds);
    }

    [Fact]
    public void TypingABeforeOnlyOverrideLeavesTheAfterSideInheriting()
    {
        var harness = Open(OneGame());
        Page(harness).Rows[0].BeforeSeconds = "3";

        Assert.Single(harness.Updates);
        JsonAssert.Equal($$"""{ "id": "{{GameId}}", "name": "Overwatch", "automaticClipOverride": { "beforeSeconds": 3, "afterSeconds": null } }""",
            GameList(harness)[0]);
    }

    [Fact]
    public void TypingAnAfterOnlyOverrideLeavesTheBeforeSideInheriting()
    {
        var harness = Open(OneGame());
        Page(harness).Rows[0].AfterSeconds = "12";

        JsonAssert.Equal("""{ "beforeSeconds": null, "afterSeconds": 12 }""", GameList(harness)[0]!["automaticClipOverride"]);
    }

    [Fact]
    public void OverridingOneSideKeepsTheOtherSidesStoredOverride()
    {
        var harness = Open(OneGame("""{ "beforeSeconds": 2 }"""));
        Page(harness).Rows[0].AfterSeconds = "9";

        JsonAssert.Equal("""{ "beforeSeconds": 2, "afterSeconds": 9 }""", GameList(harness)[0]!["automaticClipOverride"]);
    }

    [Fact]
    public void ClearingBothSidesBackToInheritDropsTheOverrideEntirely()
    {
        var harness = Open(OneGame("""{ "beforeSeconds": 3 }"""));
        Page(harness).Rows[0].BeforeSeconds = string.Empty;

        JsonAssert.Equal($$"""{ "id": "{{GameId}}", "name": "Overwatch" }""", GameList(harness)[0]);
    }

    [Fact]
    public void RaisingBeforeAboveTheEffectiveAfterRaisesAfterInTheSamePatch()
    {
        var harness = Open(OneGame("""{ "beforeSeconds": 3 }"""));
        Page(harness).Rows[0].BeforeSeconds = "10";

        Assert.Single(harness.Updates);
        JsonAssert.Equal("""{ "beforeSeconds": 10, "afterSeconds": 10 }""", GameList(harness)[0]!["automaticClipOverride"]);
    }

    [Fact]
    public void RaisesInheritedAfterWhenBeforeOutrunsTheGlobalWindow()
    {
        var harness = Open(OneGame());
        Page(harness).Rows[0].BeforeSeconds = "10";

        JsonAssert.Equal("""{ "beforeSeconds": 10, "afterSeconds": 10 }""", GameList(harness)[0]!["automaticClipOverride"]);
    }

    [Fact]
    public void ClampsATypedAfterBelowTheEffectiveBeforeUpToIt()
    {
        var harness = Open(OneGame("""{ "beforeSeconds": 4 }"""));
        Page(harness).Rows[0].AfterSeconds = "2";

        JsonAssert.Equal("""{ "beforeSeconds": 4, "afterSeconds": 4 }""", GameList(harness)[0]!["automaticClipOverride"]);
    }

    [Fact]
    public void ClampsAfterAgainstTheInheritedGlobalBeforeWhenNothingIsOverridden()
    {
        var harness = Open(OneGame());
        Page(harness).Rows[0].AfterSeconds = "3";

        JsonAssert.Equal("""{ "beforeSeconds": null, "afterSeconds": 5 }""", GameList(harness)[0]!["automaticClipOverride"]);
    }

    [Fact]
    public void ClearingAfterBelowTheEffectiveBeforeClampsItUpRatherThanSendingAnInvalidPair()
    {
        var harness = Open(OneGame("""{ "beforeSeconds": 10, "afterSeconds": 12 }"""));
        Page(harness).Rows[0].AfterSeconds = string.Empty;

        JsonAssert.Equal("""{ "beforeSeconds": 10, "afterSeconds": 10 }""", GameList(harness)[0]!["automaticClipOverride"]);
    }

    [Fact]
    public void IgnoresAnOverrideThatIsNotANumber()
    {
        var harness = Open(OneGame());
        Page(harness).Rows[0].BeforeSeconds = "soon";
        harness.AssertNoUpdates();
    }

    [Fact]
    public void DisablesOverridesWhenAutomaticHighlightsAreGloballyOff()
    {
        var row = Assert.Single(Page(Open(OneGame(), automaticClips: false)).Rows);
        Assert.False(row.ClipOverridesEnabled);
        Assert.Equal("Automatic highlights are off in global settings.", row.ClipOverridesTip);
    }

    [Fact]
    public void DisablesOverridesWhenTheGameResolvesToSessionMode()
    {
        var row = Assert.Single(Page(Open(OneGame(extra: """, "recordingModeOverride": { "mode": "Session" }"""))).Rows);
        Assert.False(row.ClipOverridesEnabled);
        Assert.Equal("Automatic highlights need a replay buffer recording mode.", row.ClipOverridesTip);
    }

    [Fact]
    public void EnablesOverridesWhenTheGameResolvesToReplayBufferOnlyMode()
    {
        var row = Assert.Single(Page(Open(OneGame(extra: """, "recordingModeOverride": { "mode": "ReplayBufferOnly" }"""), mode: "Session")).Rows);
        Assert.True(row.ClipOverridesEnabled);
    }

    // ---- ignored applications ----

    private const string Ignored = """
        { "gameCaptureTimeout": 10, "gameList": [], "ignoredApplications": [ "C:\\Tools\\overlay.exe", "D:\\Utilities\\metrics.exe" ] }
        """;

    [Fact]
    public void KeepsTheIgnoredListCollapsedAndReportsItsSize()
    {
        var ignored = Page(Open(Ignored)).Ignored;
        Assert.False(ignored.Open);
        Assert.Equal("2", ignored.CountText);
    }

    [Fact]
    public void FiltersALargeIgnoredListAndRemovesTheOriginalEntry()
    {
        var harness = Open(Ignored);
        var ignored = Page(harness).Ignored;
        ignored.ToggleOpenCommand.Execute(null);
        ignored.Filter = "metrics";

        var visible = Assert.Single(ignored.Visible);
        Assert.Equal("metrics.exe", visible.Name);
        Assert.Equal("Remove metrics.exe from ignored applications", visible.RemoveLabel);

        ignored.RemoveCommand.Execute(visible);
        JsonAssert.Equal("""{ "game": { "ignoredApplications": [ "C:\\Tools\\overlay.exe" ] } }""", harness.LastUpdate());
    }

    [Fact]
    public void SaysWhenTheFilterMatchesNothing()
    {
        var ignored = Page(Open(Ignored)).Ignored;
        ignored.Filter = "nothing-like-it";
        Assert.True(ignored.NoMatches);
        Assert.False(ignored.HasMatches);
    }

    // ---- per-game override disclosure ----

    [Fact]
    public void ShowsNoModifiedMarkerWhenTheGameHasNoOverrides()
    {
        var row = Assert.Single(Page(Open(OneGame())).Rows);
        Assert.False(row.HasOverrides);
        Assert.False(row.OverridesOpen);
        row.ToggleOverridesCommand.Execute(null);
        Assert.True(row.OverridesOpen);
    }

    [Fact]
    public void ShowsTheModifiedMarkerWhenTheGameHasAnOverrideSet() =>
        Assert.True(Assert.Single(Page(Open(OneGame(extra: """, "qualityOverride": { "fps": 144 }"""))).Rows).HasOverrides);

    [Fact]
    public void DoesNotMarkEmptyLegacyOverrideObjectsAsModified() =>
        Assert.False(Assert.Single(Page(Open(OneGame(extra: """, "recordingModeOverride": {}, "captureMethodOverride": {}"""))).Rows).HasOverrides);

    [Fact]
    public void SendsTheGameListPatchWhenAnOverrideIsSetThroughTheSelect()
    {
        var harness = Open(OneGame());
        Page(harness).Rows[0].RecordingMode.Pick("SessionWithReplayBuffer");

        Assert.Single(harness.Updates);
        JsonAssert.Equal($$"""{ "id": "{{GameId}}", "name": "Overwatch", "recordingModeOverride": { "mode": "SessionWithReplayBuffer" } }""",
            GameList(harness)[0]);
    }

    [Fact]
    public void OffersAndSendsTheReplayBufferOnlyPerGameOverride()
    {
        var harness = Open(OneGame());
        var row = Page(harness).Rows[0];
        Assert.Contains("ReplayBufferOnly", row.RecordingMode.Options.Select(option => option.Value));

        row.RecordingMode.Pick("ReplayBufferOnly");
        JsonAssert.Equal("""{ "mode": "ReplayBufferOnly" }""", GameList(harness)[0]!["recordingModeOverride"]);
    }

    [Fact]
    public void ClearingTheRecordingModeOverrideDropsIt()
    {
        var harness = Open(OneGame(extra: """, "recordingModeOverride": { "mode": "Session" }"""));
        Page(harness).Rows[0].RecordingMode.Pick(string.Empty);

        JsonAssert.Equal($$"""{ "id": "{{GameId}}", "name": "Overwatch" }""", GameList(harness)[0]);
    }

    [Fact]
    public void SetsAndClearsTheCaptureMethodOverride()
    {
        var harness = Open();
        var row = Page(harness).Rows[0];
        Assert.Equal("Game", row.CaptureMethod.Value);

        row.CaptureMethod.Pick(string.Empty);
        Assert.Null(GameList(harness)[0]!.AsObject()["captureMethodOverride"]);
        Assert.False(GameList(harness)[0]!.AsObject().ContainsKey("captureMethodOverride"));

        row.CaptureMethod.Pick("Display");
        JsonAssert.Equal("""{ "method": "Display" }""", GameList(harness)[0]!["captureMethodOverride"]);
    }

    [Fact]
    public void PatchesTheQualityOverrideFieldByField()
    {
        var harness = Open(OneGame(extra: """, "qualityOverride": { "fps": 144 }"""));
        var row = Page(harness).Rows[0];
        Assert.Equal("144", row.Fps);

        row.Encoder = "obs_x264";
        JsonAssert.Equal("""{ "fps": 144, "encoder": "obs_x264" }""", GameList(harness)[0]!["qualityOverride"]);

        row.Fps = string.Empty;
        JsonAssert.Equal("""{ "fps": null }""", GameList(harness)[0]!["qualityOverride"]);
    }

    // ---- automatic capture ----

    [Fact]
    public void ShowsTheGlobalToggleCheckedByDefaultAndSendsAGamePagePatchOnChange()
    {
        var harness = Open();
        var page = Page(harness);
        Assert.True(page.AutoRecordDetectedGames);

        page.AutoRecordDetectedGames = false;
        JsonAssert.Equal("""{ "game": { "autoRecordDetectedGames": false } }""", harness.OnlyUpdate());
    }

    [Fact]
    public void ReflectsAnExplicitFalseGlobalSetting()
    {
        var game = JsonNode.Parse(TwoGames)!.AsObject();
        game["autoRecordDetectedGames"] = false;
        Assert.False(Page(Open(game.ToJsonString())).AutoRecordDetectedGames);
    }

    [Fact]
    public void DefaultsThePerGameOverrideToInherit()
    {
        var row = Assert.Single(Page(Open(OneGame())).Rows);
        Assert.Equal(string.Empty, row.AutoRecord.Value);
        Assert.False(row.HasOverrides);
    }

    [Fact]
    public void SendsTrueAndFalseOverridesDistinctlyFromClearingTheOverride()
    {
        var harness = Open(OneGame());
        var row = Page(harness).Rows[0];

        row.AutoRecord.Pick("true");
        Assert.Equal("true", GameList(harness)[0]!["autoRecordOverride"]!.ToJsonString());

        row.AutoRecord.Pick("false");
        Assert.Equal("false", GameList(harness)[0]!["autoRecordOverride"]!.ToJsonString());

        row.AutoRecord.Pick(string.Empty);
        Assert.True(GameList(harness)[0]!.AsObject().ContainsKey("autoRecordOverride"));
        Assert.Null(GameList(harness)[0]!["autoRecordOverride"]);
    }

    [Fact]
    public void ShowsTheModifiedMarkerOnceAnAutoRecordOverrideIsSet()
    {
        var row = Assert.Single(Page(Open(OneGame(extra: """, "autoRecordOverride": false"""))).Rows);
        Assert.True(row.HasOverrides);
        Assert.Equal("false", row.AutoRecord.Value);
    }

    // ---- focusing a game from a deep link ----

    [Fact]
    public void DoesNothingWhenNoGameIsFocused()
    {
        var harness = Open();
        var page = Page(harness);
        Assert.All(page.Rows, row => Assert.False(row.Highlighted));
        Assert.Equal(0, harness.Timers.Count);
    }

    [Fact]
    public void FocusingAGameThatIsNotListedHighlightsNothing()
    {
        var harness = Open();
        var page = Page(harness);
        var scrolled = 0;
        page.FocusRequested += _ => scrolled++;

        page.Focus("missing-game");

        Assert.Equal(0, scrolled);
        Assert.All(page.Rows, row => Assert.False(row.Highlighted));
    }

    // ---- model support ----

    private static void PushModels(SettingsHarness harness, string models) =>
        harness.Push("modelStatus", $$"""{ "models": {{models}} }""");

    private static GameRowViewModel Existing(SettingsHarness harness) => Page(harness).Rows.Single(row => row.Id == "custom-existing");

    [Fact]
    public void TagsAGameThatHasAModelAsSupportedInTheGamesListItself()
    {
        var harness = Open();
        PushModels(harness, """[{ "gameId": "custom-existing", "stage": "ready", "revision": 4 }]""");
        var row = Existing(harness);

        Assert.Equal("Supported", row.SupportTag);
        Assert.True(row.SupportReady);
        Assert.False(row.ShowRequest);
    }

    [Fact]
    public void ShowsDownloadProgressWhileAModelIsInstalling()
    {
        var harness = Open();
        PushModels(harness, """[{ "gameId": "custom-existing", "stage": "downloading", "completedBytes": 50, "totalBytes": 200 }]""");
        Assert.Equal("Downloading model 25%", Existing(harness).SupportTag);
    }

    [Fact]
    public void OffersToDownloadTheModelWhenInstallingItFailed()
    {
        var harness = Open();
        PushModels(harness, """[{ "gameId": "custom-existing", "stage": "error", "message": "network down" }]""");
        var row = Existing(harness);

        Assert.True(row.ShowDownloadModel);
        Assert.Equal("network down", row.SupportTitle);
        row.DownloadModelCommand.Execute(null);
        JsonAssert.Equal("""{ "gameId": "custom-existing" }""", harness.Parameters("DownloadGameModel"));
    }

    [Fact]
    public void ShowsNothingForAGameWhoseModelStateIsNotKnownYet()
    {
        var row = Existing(Open());
        Assert.Null(row.SupportTag);
        Assert.False(row.ShowRequest);
    }

    [Fact]
    public void MatchesModelStatesToGamesWhateverTheCase()
    {
        var harness = Open();
        PushModels(harness, $$"""[{ "gameId": "{{GameId.ToLowerInvariant()}}", "stage": "ready" }]""");
        Assert.Equal("Supported", Page(harness).Rows[0].SupportTag);
    }

    [Fact]
    public void KeepsModelStatesForTheNextTimeTheGamesTabOpens()
    {
        var harness = Open();
        PushModels(harness, """[{ "gameId": "custom-existing", "stage": "ready" }]""");
        harness.View.ShowPage("general");
        harness.View.ShowPage("game");

        Assert.Equal("Supported", Existing(harness).SupportTag);
    }

    [Fact]
    public void SendsRequestGameAddForAnUnsupportedGame()
    {
        var harness = Open();
        PushModels(harness, """[{ "gameId": "custom-existing", "stage": "unsupported" }]""");
        var row = Existing(harness);
        Assert.True(row.ShowRequest);

        row.RequestCommand.Execute(null);

        Assert.Equal(1, harness.Count("RequestGameAdd"));
        Assert.Equal("custom-existing", harness.Parameters("RequestGameAdd")["gameId"]!.GetValue<string>());
        Assert.Equal("Requesting…", row.RequestText);
        Assert.False(row.CanRequest);
    }

    [Fact]
    public void ShowsTheButtonAsRequestedAndAQuietToastForAnAlreadyRequestedResponse()
    {
        var harness = Open();
        PushModels(harness, """[{ "gameId": "custom-existing", "stage": "unsupported" }]""");
        Existing(harness).RequestCommand.Execute(null);

        harness.Push("gameAddRequested", new JsonObject
        {
            ["requestId"] = LastId(harness, "RequestGameAdd"),
            ["gameId"] = "custom-existing",
            ["status"] = "alreadyRequested",
        });

        Assert.Equal("Requested", Existing(harness).RequestText);
        var toast = Assert.Single(harness.Toasts);
        Assert.Equal(ToastKind.Info, toast.Kind);
        Assert.Contains("already requested", toast.Message);
    }

    [Fact]
    public void ThanksTheUserWhenARequestIsAccepted()
    {
        var harness = Open();
        PushModels(harness, """[{ "gameId": "custom-existing", "stage": "unsupported" }]""");
        Existing(harness).RequestCommand.Execute(null);

        harness.Push("gameAddRequested", new JsonObject { ["requestId"] = LastId(harness, "RequestGameAdd"), ["status"] = "accepted" });

        Assert.Equal("Requested", Existing(harness).RequestText);
        Assert.Equal(ToastKind.Success, Assert.Single(harness.Toasts).Kind);
    }

    [Fact]
    public void ShowsAWaitMessageWithHoursForARateLimitedResponse()
    {
        var harness = Open();
        PushModels(harness, """[{ "gameId": "custom-existing", "stage": "unsupported" }]""");
        Existing(harness).RequestCommand.Execute(null);

        harness.Push("gameAddRequested", new JsonObject
        {
            ["requestId"] = LastId(harness, "RequestGameAdd"),
            ["gameId"] = "custom-existing",
            ["status"] = "rateLimited",
            ["retryAfterSeconds"] = 21600,
        });

        var toast = Assert.Single(harness.Toasts);
        Assert.Equal(ToastKind.Warning, toast.Kind);
        Assert.Contains("6 hours", toast.Message);
        Assert.Equal("Request this game", Existing(harness).RequestText);
        Assert.True(Existing(harness).CanRequest);
    }

    [Fact]
    public void ShowsTheRejectionAsAnErrorAndLetsTheUserTryAgain()
    {
        var harness = Open();
        PushModels(harness, """[{ "gameId": "custom-existing", "stage": "unsupported" }]""");
        Existing(harness).RequestCommand.Execute(null);

        harness.Push("gameAddRequested", new JsonObject
        {
            ["requestId"] = LastId(harness, "RequestGameAdd"),
            ["status"] = "rejected",
            ["error"] = "Requests are closed.",
        });

        var toast = Assert.Single(harness.Toasts);
        Assert.Equal(ToastKind.Error, toast.Kind);
        Assert.Equal("Requests are closed.", toast.Message);
        Assert.True(Existing(harness).CanRequest);
    }

    [Fact]
    public void IgnoresAResponseToARequestItDidNotMake()
    {
        var harness = Open();
        harness.Push("gameAddRequested", """{ "requestId": "someone-else", "status": "accepted" }""");
        Assert.Empty(harness.Toasts);
    }

    // ---- GameOverrideFields.test.ts: hasOverrides ----

    [Fact]
    public void HasNoOverridesWithOnlyItsIdentity()
    {
        Assert.False(GameOverrides.HasOverrides(new JsonObject { ["id"] = "game", ["name"] = "Game" }));
        Assert.False(GameOverrides.HasOverrides(JsonNode.Parse("""
            { "id": "game", "name": "Game", "autoRecordOverride": null, "qualityOverride": { "fps": null, "encoder": null },
              "automaticClipOverride": { "beforeSeconds": null, "afterSeconds": null } }
            """)!.AsObject()));
    }

    [Theory]
    [InlineData("""{ "autoRecordOverride": false }""")]
    [InlineData("""{ "recordingModeOverride": { "mode": "Session" } }""")]
    [InlineData("""{ "captureMethodOverride": { "method": "Game" } }""")]
    [InlineData("""{ "qualityOverride": { "fps": 60 } }""")]
    [InlineData("""{ "qualityOverride": { "encoder": "obs_x264" } }""")]
    [InlineData("""{ "automaticClipOverride": { "beforeSeconds": null, "afterSeconds": 4 } }""")]
    public void HasOverridesWhenOneIsSet(string overrideJson)
    {
        var game = JsonNode.Parse(overrideJson)!.AsObject();
        game["id"] = "game";
        game["name"] = "Game";
        Assert.True(GameOverrides.HasOverrides(game));
    }

    [Theory]
    [InlineData(@"C:\Games\game.exe", true)]
    [InlineData("C:/Games/game.exe", true)]
    [InlineData(@"\\server\share\game.exe", true)]
    [InlineData("/home/you/Games/game", true)]
    [InlineData("game.exe", false)]
    [InlineData(@"C:\Games\", false)]
    [InlineData("", false)]
    public void AcceptsOnlyAnAbsoluteExecutablePath(string path, bool absolute) =>
        Assert.Equal(absolute, GameOverrides.IsAbsoluteExecutablePath(path));

    private static string GameListWith(params (string Id, string Name, string? Path)[] games) =>
        new JsonObject
        {
            ["gameCaptureTimeout"] = 10,
            ["ignoredApplications"] = new JsonArray(),
            ["gameList"] = new JsonArray([.. games.Select(game =>
            {
                var entry = new JsonObject { ["id"] = game.Id, ["name"] = game.Name };
                if (game.Path is not null)
                    entry["executablePath"] = game.Path;
                return (JsonNode)entry;
            })]),
        }.ToJsonString();

    [Fact]
    public void MarksOnlyGamesWhoseExecutableIsGone()
    {
        var present = Path.Combine(Path.GetTempPath(), $"tript-present-{Guid.NewGuid():N}.exe");
        var missing = Path.Combine(Path.GetTempPath(), $"tript-missing-{Guid.NewGuid():N}.exe");
        File.WriteAllText(present, "exe");
        try
        {
            var page = Page(Open(GameListWith(
                ("custom-present", "Present", present),
                ("custom-missing", "Missing", missing),
                (GameId, "Overwatch", null))));

            Assert.Equal([false, true, false], page.Rows.Select(row => row.ExecutableMissing));
        }
        finally
        {
            File.Delete(present);
        }
    }

    [Fact]
    public void RemovesAGameWhoseExecutableIsGone()
    {
        var missing = Path.Combine(Path.GetTempPath(), $"tript-missing-{Guid.NewGuid():N}.exe");
        var harness = Open(GameListWith(("custom-missing", "Missing", missing), (GameId, "Overwatch", null)));
        Assert.True(Page(harness).Rows[0].ExecutableMissing);

        Page(harness).Rows[0].RemoveCommand.Execute(null);

        Assert.Equal([GameId], GameList(harness).Select(game => game!["id"]!.GetValue<string>()));
    }
}
