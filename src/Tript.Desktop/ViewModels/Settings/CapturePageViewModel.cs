// SPDX-License-Identifier: GPL-2.0-or-later
// Copyright (c) 2026 LeSqueed and the Tript contributors

using System.Text.Json.Nodes;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Tript.Desktop.Library;
using Tript.Desktop.Settings;

namespace Tript.Desktop.ViewModels.Settings;

// settings/pages/CapturePage.tsx.
internal sealed partial class CapturePageViewModel : SettingsPageViewModel
{
    private const string MethodHint =
        "How Tript gets the picture. Automatic uses the game's own window when it can and the monitor otherwise; Game window attaches OBS game capture to the detected game; A specific monitor records that monitor.";

    private const string LinuxMethodHint =
        "How Tript gets the picture. Game window captures the game directly through obs-vkcapture when it is installed, and records the screen otherwise; Automatic does the same; A specific monitor always records the screen.";

    private const string DisplayHintText =
        "The monitor the display capture records. Under Automatic it is what shows until game capture takes over.";

    private static readonly SelectOption[] Methods =
    [
        new("Auto", "Automatic"),
        new("Game", "Game window"),
        new("Display", "A specific monitor"),
    ];

    private readonly Action<string, object?> _send;

    [ObservableProperty]
    private string _timeoutSeconds = string.Empty;

    [ObservableProperty]
    private bool _advancedOpen;

    public CapturePageViewModel(SettingsController controller, Action<string, object?> send) : base(controller, "capture")
    {
        _send = send;
        Method = new SelectField(value => Update(new JsonObject { ["method"] = value }));
        Display = new SelectField(value =>
        {
            var (display, label) = DisplayModel.SelectionPatch(value, Controller.AvailableDisplays ?? [], SavedLabel);
            Update(new JsonObject { ["display"] = display, ["displayLabel"] = label });
        });
        Refresh(true);
    }

    private JsonObject Capture => Page("capture");

    private string? SavedLabel => Capture.Str("displayLabel");

    public SelectField Method { get; }

    public SelectField Display { get; }

    public string MethodHintText => Capabilities.Platform == "linux" ? LinuxMethodHint : MethodHint;

    private bool ShowDisplay => Capture.Str("method") is "Auto" or "Display";

    private DisplayFieldMode Mode => DisplayModel.FieldMode(Controller.AvailableDisplays);

    public bool ShowDesktopScreen => ShowDisplay && Capabilities.ScreenChosenByDesktop;

    public string DesktopScreenText => Capabilities.ScreenChoiceRemembered
        ? "Your desktop asked which screen to share, and Tript remembers your choice for every recording."
        : "Your desktop asks which screen to share the first time you record. Tript remembers your choice after that.";

    public bool ShowForgetScreen => Capabilities.ScreenChoiceRemembered;

    public bool ShowDisplayPicker => ShowDisplay && !Capabilities.ScreenChosenByDesktop && Mode == DisplayFieldMode.Picker;

    public bool ShowDisplayText => ShowDisplay && !Capabilities.ScreenChosenByDesktop && Mode == DisplayFieldMode.Text;

    public bool ShowNoDisplays => ShowDisplay && !Capabilities.ScreenChosenByDesktop && Mode == DisplayFieldMode.None;

    public string DisplayHint => DisplayHintText;

    public string DisplayTextHint => $"{DisplayHintText} This machine's monitors could not be listed, so the identifier is typed.";

    public string DisplayText
    {
        get => Capture.Str("display") ?? string.Empty;
        set
        {
            if (value != DisplayText)
                Update(new JsonObject { ["display"] = value.Length == 0 ? null : value, ["displayLabel"] = null });
        }
    }

    public string NoDisplaysText
    {
        get
        {
            var display = Capture.Str("display");
            var saved = !string.IsNullOrEmpty(display)
                ? $" Your saved choice, {SavedLabel ?? display}{DisplayModel.NotConnectedSuffix}, is kept and used again when it is back."
                : string.Empty;
            return $"No monitors were detected on this machine. Recording uses whichever monitor the system reports as primary.{saved}";
        }
    }

    [RelayCommand]
    private void ToggleAdvanced() => AdvancedOpen = !AdvancedOpen;

    [RelayCommand]
    private void ForgetScreenChoice() => _send("ForgetScreenShareChoice", null);

    [RelayCommand]
    public void CommitTimeout()
    {
        var parsed = SettingsJson.ParseNumber(TimeoutSeconds);
        if (double.IsFinite(parsed) && parsed > 0)
        {
            var timeout = SettingsJson.Round(parsed);
            TimeoutSeconds = SettingsJson.Text(timeout);
            Update("game", new JsonObject { ["gameCaptureTimeout"] = timeout });
        }
        else
        {
            TimeoutSeconds = SettingsJson.Text(Page("game").Num("gameCaptureTimeout"));
        }
    }

    protected override void Refresh(bool external)
    {
        if (external)
            TimeoutSeconds = SettingsJson.Text(Page("game").Num("gameCaptureTimeout"));
        Method.Set(Methods, Capture.Str("method") ?? string.Empty);
        var display = Capture.Str("display");
        Display.Set(DisplayModel.BuildOptions(Controller.AvailableDisplays ?? [], display, SavedLabel), DisplayModel.SelectValue(display));
        NotifyAll();
    }
}
