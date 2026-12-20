// SPDX-License-Identifier: GPL-2.0-or-later
// Copyright (c) 2026 LeSqueed and the Tript contributors

using System.Text.Json;
using System.Text.Json.Nodes;
using Tript.Desktop.Library;
using Tript.Desktop.Settings;

namespace Tript.Desktop.Toasts;

// The host messages that become toasts: ErrorToasts, WarningToasts, GameAddedToasts,
// GameCandidateToasts, UpdateToasts, StorageToasts and DisplayFallbackToasts, with their keys, wording and actions.
internal sealed class AppToasts(
    ToastHostViewModel toasts,
    Action<string, object?> send,
    Action<string> openGameSettings,
    Action openStorageSettings,
    Func<string>? newRequestId = null)
{
    public const string PolicyKey = "storage-policy";
    public const string WarningKey = "storage-warning";
    public const string CriticalKey = "storage-critical";
    public const string DisplayFallbackKey = "display-fallback";

    private readonly Func<string> _newRequestId = newRequestId ?? (() => Guid.NewGuid().ToString());
    private Candidate? _candidate;
    private PendingAction? _pending;
    private string? _candidateError;
    private string? _dismissedDisplay;

    private sealed record Candidate(string Executable, string ExecutablePath, string? Name);

    private sealed record PendingAction(string RequestId, string ExecutablePath, string Action);

    public void OnReceived(string method, JsonElement content)
    {
        switch (method)
        {
            case "error":
                if (Text(content, "message") is { Length: > 0 } error)
                    toasts.Push(new ToastSpec { Kind = ToastKind.Error, Message = error });
                break;
            case "warning":
                if (Text(content, "message") is { Length: > 0 } warning)
                    toasts.Push(new ToastSpec { Key = "warning", Kind = ToastKind.Warning, Message = warning });
                else
                    toasts.Dismiss("warning");
                break;
            case "gameAdded":
                OnGameAdded(content);
                break;
            case "gameCandidate":
                OnGameCandidate(content);
                break;
            case "gameCandidateCleared":
                OnGameCandidateCleared(content);
                break;
            case "gameCandidateActionResult":
                OnGameCandidateResult(content);
                break;
            case "updateProgress":
                OnUpdateProgress(content);
                break;
            case "storageStatus":
                if (StorageModel.ParseStatus(content) is { } status)
                    OnStorageStatus(status);
                break;
            case "settings":
                OnDisplayFallback(content);
                break;
        }
    }

    // DisplayFallbackToasts: a pinned warning while the chosen monitor is missing, until dismissed for it.
    private void OnDisplayFallback(JsonElement content)
    {
        var warning = content.ValueKind == JsonValueKind.Object && content.TryGetProperty("displayFallbackWarning", out var value)
            ? DisplayModel.ReadFallbackWarning(JsonNode.Parse(value.GetRawText()))
            : null;
        if (warning is not null && DisplayModel.ShouldShowFallbackWarning(warning, _dismissedDisplay))
        {
            toasts.Push(new ToastSpec
            {
                Key = DisplayFallbackKey,
                Kind = ToastKind.Warning,
                Message = DisplayModel.FormatFallbackWarning(warning),
                Duration = 0,
                OnDismiss = () => _dismissedDisplay = warning.RequestedId,
                TestId = "display-fallback-banner",
            });
        }
        else
        {
            toasts.Dismiss(DisplayFallbackKey);
        }
    }

    private void OnGameAdded(JsonElement content)
    {
        if (Text(content, "gameId") is not { } gameId || Text(content, "name") is not { } name
            || Text(content, "executablePath") is null)
            return;
        toasts.Push(new ToastSpec
        {
            Key = $"game-added-{gameId}",
            Kind = ToastKind.Info,
            Duration = 0,
            Message = $"{name} was added to your games.",
            Actions = [new ToastAction("Go to settings", () => openGameSettings(gameId))],
        });
    }

    private void OnGameCandidate(JsonElement content)
    {
        if (Text(content, "executablePath") is not { } path || Text(content, "executable") is not { } executable)
            return;
        _pending = null;
        _candidateError = null;
        var name = Text(content, "name")?.Trim();
        _candidate = new Candidate(executable, path, string.IsNullOrEmpty(name) ? null : name);
        RenderCandidate();
    }

    private void OnGameCandidateCleared(JsonElement content)
    {
        var cleared = Text(content, "executablePath");
        if (_candidate is not null && (cleared is null || cleared == _candidate.ExecutablePath))
        {
            _candidate = null;
            RenderCandidate();
        }
    }

    private void OnGameCandidateResult(JsonElement content)
    {
        if (Text(content, "requestId") is not { } requestId || Text(content, "executablePath") is not { } path
            || Text(content, "action") is not ("add" or "ignore") || !content.TryGetProperty("success", out var success)
            || success.ValueKind is not (JsonValueKind.True or JsonValueKind.False))
            return;
        var action = Text(content, "action");
        if (_pending is null || _pending.RequestId != requestId || _pending.ExecutablePath != path || _pending.Action != action)
            return;
        if (success.GetBoolean())
        {
            if (_candidate?.ExecutablePath == _pending.ExecutablePath)
                _candidate = null;
            _candidateError = null;
        }
        else
        {
            _candidateError = Text(content, "error") is { Length: > 0 } error ? error : "The action was rejected.";
        }
        _pending = null;
        RenderCandidate();
    }

    private void AddCandidate()
    {
        if (_candidate is null)
            return;
        var requestId = _newRequestId();
        _pending = new PendingAction(requestId, _candidate.ExecutablePath, "add");
        _candidateError = null;
        send("AddGameCandidate", new
        {
            requestId,
            name = _candidate.Name ?? _candidate.Executable,
            executablePath = _candidate.ExecutablePath,
        });
        RenderCandidate();
    }

    private void IgnoreCandidate()
    {
        if (_candidate is null)
            return;
        var requestId = _newRequestId();
        _pending = new PendingAction(requestId, _candidate.ExecutablePath, "ignore");
        _candidateError = null;
        send("IgnoreGameCandidate", new { requestId, executablePath = _candidate.ExecutablePath });
        RenderCandidate();
    }

    private void RenderCandidate()
    {
        if (_candidate is not { } candidate)
        {
            toasts.Dismiss("game-candidate");
            return;
        }
        var who = candidate.Name is not null ? $"{candidate.Name} ({candidate.ExecutablePath})" : candidate.ExecutablePath;
        toasts.Push(new ToastSpec
        {
            Key = "game-candidate",
            Kind = ToastKind.Info,
            Duration = 0,
            Message = $"{who} is running fullscreen but is not a known game. Add it as a custom game?",
            Note = _candidateError,
            Actions =
            [
                new ToastAction("Add as custom game", AddCandidate, Disabled: _pending is not null),
                new ToastAction("Ignore", IgnoreCandidate, "ghost", _pending is not null),
            ],
        });
    }

    private void OnUpdateProgress(JsonElement content)
    {
        var stage = Text(content, "stage");
        if (content.ValueKind != JsonValueKind.Object || stage is "idle" or "checking" or "downloading")
            return;
        var version = Text(content, "version");
        var releaseUrl = Text(content, "releaseUrl");
        var viewOnGitHub = !string.IsNullOrEmpty(releaseUrl)
            ? new List<ToastAction> { new("View on GitHub", () => send("OpenInBrowser", new { url = releaseUrl })) }
            : [];

        if (stage == "ready")
        {
            toasts.Push(new ToastSpec
            {
                Key = "update",
                Kind = ToastKind.Info,
                Duration = 0,
                Message = ReplaceFirstDoubleSpace($"Tript {version ?? string.Empty} is ready to install."),
                Actions = [new ToastAction("Restart & update", () => send("ApplyUpdate", null)), .. viewOnGitHub],
            });
        }
        else if (stage == "available")
        {
            toasts.Push(new ToastSpec
            {
                Key = "update",
                Kind = ToastKind.Info,
                Duration = 0,
                Message = ReplaceFirstDoubleSpace($"Tript {version ?? string.Empty} is available."),
                Actions = viewOnGitHub,
            });
        }
        else
        {
            toasts.Dismiss("update");
        }
    }

    // String.prototype.replace with a string pattern replaces the first match only.
    private static string ReplaceFirstDoubleSpace(string text)
    {
        var at = text.IndexOf("  ", StringComparison.Ordinal);
        return at < 0 ? text : string.Concat(text.AsSpan(0, at), " ", text.AsSpan(at + 2));
    }

    private void OnStorageStatus(StorageStatus status)
    {
        var free = StorageModel.FormatSize(status.FreeBytes);
        var where = status.VolumeRoot ?? status.Root;

        if (status.Pressure == "critical")
        {
            toasts.Dismiss(PolicyKey);
            toasts.Dismiss(WarningKey);
            toasts.Push(new ToastSpec
            {
                Key = CriticalKey,
                Kind = ToastKind.Error,
                Duration = 0,
                Title = status.RecordingBlocked ? "Recording is on hold" : "The recording drive is full",
                Message = $"Only {free} is left on {where}. Free up space to start recording again.",
                TestId = "storage-critical-banner",
                Actions = [new ToastAction("Manage storage", openStorageSettings)],
            });
            return;
        }

        toasts.Dismiss(CriticalKey);

        if (status.Pressure != "warning")
        {
            toasts.Dismiss(PolicyKey);
            toasts.Dismiss(WarningKey);
            return;
        }

        if (!status.PolicyConfirmed)
        {
            toasts.Dismiss(WarningKey);
            toasts.Push(new ToastSpec
            {
                Key = PolicyKey,
                Kind = ToastKind.Warning,
                Duration = 0,
                Title = "Decide what Tript should do when space runs out",
                Message = $"{where} is down to {free}. Choose whether Tript pauses recording or removes the "
                    + "oldest items, before it matters. Favourites are never removed.",
                TestId = "storage-policy-banner",
                Actions = [new ToastAction("Choose now", openStorageSettings)],
            });
            return;
        }

        toasts.Dismiss(PolicyKey);
        toasts.Push(new ToastSpec
        {
            Key = WarningKey,
            Kind = ToastKind.Warning,
            Duration = 0,
            Title = "Space is running low",
            Message = $"{where} is down to {free}. "
                + (status.WhenFull == "ReclaimOldest"
                    ? "Tript will start removing the oldest items when it gets tight."
                    : "Tript will pause recording when it gets tight."),
            TestId = "storage-warning-banner",
            Actions = [new ToastAction("Manage storage", openStorageSettings)],
        });
    }

    private static string? Text(JsonElement element, string name) =>
        element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out var value)
            && value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;
}
