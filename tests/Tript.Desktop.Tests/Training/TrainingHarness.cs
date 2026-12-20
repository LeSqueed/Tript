// SPDX-License-Identifier: GPL-2.0-or-later
// Copyright (c) 2026 LeSqueed and the Tript contributors

#if TRIPT_TRAINING
using System.Text.Json;
using Tript.Desktop.ViewModels.Training;

namespace Tript.Desktop.Tests.Training;

// The web tests' createClient: records sends as JSON and lets a test push messages.
internal sealed class TrainingSends
{
    public List<(string Method, JsonElement Params)> Sent { get; } = [];

    public void Send(string method, object? parameters) => Sent.Add((method, Fixtures.Json(parameters)));

    public IEnumerable<JsonElement> All(string method) => Sent.Where(entry => entry.Method == method).Select(entry => entry.Params);

    public JsonElement Last(string method) => All(method).Last();

    public (string Method, JsonElement Params) LastSent => Sent[^1];

    public bool Has(string method) => Sent.Any(entry => entry.Method == method);
}

internal sealed class TrainingHarness
{
    private const double Now = 1_000_000;

    public TrainingHarness(Func<double>? nowMs = null)
    {
        View = new TrainingViewModel(Sends.Send, Timers, "C:/Training", nowMs ?? (() => Now), () => "publish-1");
        View.Connect();
    }

    public TrainingSends Sends { get; } = new();

    public ManualTimers Timers { get; } = new();

    public TrainingViewModel View { get; }

    public void Push(string method, object? content) => View.OnReceived(method, Fixtures.Json(content));

    public void Games(params (string Id, string Name)[] games) =>
        Push("gameList", games.Select(game => new { id = game.Id, name = game.Name }).ToArray());

    public void Training(object training) => Push("training", new { training });

    public static object Sample(int index, object[]? labels = null) => new
    {
        id = $"sample-{index}",
        imageFile = $"sample-{index}.png",
        sourcePath = $"C:/capture-{index}.mp4",
        timestampSeconds = index,
        imageWidth = 2000,
        imageHeight = 1125,
        labels = labels ?? [],
    };

    public static object Label(int classId, double x = 0.5, double y = 0.5, double w = 0.1, double h = 0.1) =>
        new { classId, centerX = x, centerY = y, width = w, height = h };

    public static object Event(int id, int classId, string name, string type = "Trigger") => new { id, classId, name, type };

    public TrainingTreeEventViewModel Row(string name) =>
        View.Tree.Folders.SelectMany(folder => folder.Members).Single(row => row.Name == name);

    public TrainingFolderViewModel Folder(string name) => View.Tree.Folders.Single(folder => folder.Name == name);

    public string FolderOf(string eventName) =>
        View.Tree.Folders.Single(folder => folder.Members.Any(row => row.Name == eventName)).ListName;

    public void Drag(string eventName, string folderName)
    {
        View.Tree.BeginDrag(Row(eventName).Event.Id);
        View.Tree.Drop(Folder(folderName));
    }
}
#endif
