// SPDX-License-Identifier: GPL-2.0-or-later
// Copyright (c) 2026 LeSqueed and the Tript contributors

using System.Text.Json.Nodes;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Tript.Desktop.Settings;

namespace Tript.Desktop.ViewModels.Settings;

// One HotkeyCaptureField, or the trigger the desktop assigned where the desktop owns the shortcuts.
internal sealed partial class HotkeyBindingViewModel(HotkeysPageViewModel page, string name, string label, string hint, string ariaLabel)
    : ViewModelBase
{
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Text))]
    private bool _recording;

    public string Name { get; } = name;

    public string Label { get; } = label;

    public string Hint { get; } = hint;

    public string AriaLabel { get; } = ariaLabel;

    public bool DesktopManaged => page.Capabilities.GlobalHotkeysManagedByDesktop;

    public bool Capturable => !DesktopManaged;

    public string Text => Recording ? "Press a key…" : HotkeyFormat.Format(page.Binding(Name));

    public string DesktopTrigger => page.Capabilities.DesktopHotkeyTriggers.For(Name)
        ?? (page.Enabled ? "Not assigned by the desktop yet" : "Off");

    [RelayCommand]
    public void StartCapture() => Recording = true;

    // The keydown that follows a click: Escape cancels, Backspace/Delete clears, modifiers alone wait.
    public bool Capture(string code, bool control, bool shift, bool alt, bool meta)
    {
        if (!Recording)
            return false;
        if (code == "Escape")
        {
            Recording = false;
            return true;
        }
        if (code is "Backspace" or "Delete")
        {
            page.UpdateBinding(Name, [], null);
            Recording = false;
            return true;
        }
        if (HotkeyFormat.IsModifier(code))
            return true;
        var modifiers = new List<string>();
        if (control)
            modifiers.Add("Control");
        if (shift)
            modifiers.Add("Shift");
        if (alt)
            modifiers.Add("Alt");
        if (meta)
            modifiers.Add("Win");
        page.UpdateBinding(Name, modifiers, code);
        Recording = false;
        return true;
    }

    public void Refresh() => OnPropertyChanged(string.Empty);
}

// settings/pages/HotkeysPage.tsx.
internal sealed partial class HotkeysPageViewModel : SettingsPageViewModel
{
    private readonly Action<string, object?> _send;

    public HotkeysPageViewModel(SettingsController controller, Action<string, object?> send) : base(controller, "hotkeys")
    {
        _send = send;
        Bindings =
        [
            new HotkeyBindingViewModel(this, "toggleRecording", "Toggle recording",
                "Starts or stops recording, even while another app has focus.", "Toggle recording hotkey"),
            new HotkeyBindingViewModel(this, "manualBookmark", "Manual bookmark",
                "Tags the current moment in an active recording. Not available in Replay Buffer Only mode.", "Manual bookmark hotkey"),
            new HotkeyBindingViewModel(this, "quickClip", "Quick clip",
                "Saves the last few seconds from the replay buffer. Needs a replay buffer enabled.", "Quick clip hotkey"),
        ];
        Refresh(true);
    }

    private JsonObject Hotkeys => Page("hotkeys");

    public IReadOnlyList<HotkeyBindingViewModel> Bindings { get; }

    public bool Unavailable => !Capabilities.GlobalHotkeys;

    public bool Available => Capabilities.GlobalHotkeys;

    public string UnavailableNote =>
        "Global hotkeys are not available on this desktop. Tript needs the global shortcuts portal on Wayland, or an X11 session.";

    public string? HotkeysNote => Capabilities.GlobalHotkeysNote;

    public bool ShowHotkeysNote => !string.IsNullOrEmpty(HotkeysNote);

    public bool Enabled
    {
        get => Hotkeys.IsTrue("enabled");
        set
        {
            if (value != Enabled)
                Update(new JsonObject { ["enabled"] = value });
        }
    }

    public bool ShowChangeShortcuts => Capabilities.GlobalHotkeysManagedByDesktop && Enabled && Capabilities.GlobalHotkeysConfigurable;

    public bool ShowDesktopSettingsNote => Capabilities.GlobalHotkeysManagedByDesktop && Enabled && !Capabilities.GlobalHotkeysConfigurable;

    public string DesktopSettingsNote => "Change them in your desktop's keyboard shortcut settings, where Tript's shortcuts are listed.";

    public string QuickClipSeconds
    {
        get => SettingsJson.Text(Hotkeys.Num("quickClipSeconds"));
        set
        {
            if (value != QuickClipSeconds)
                Update(new JsonObject { ["quickClipSeconds"] = SettingsJson.Number(SettingsJson.ParseNumber(value)) });
        }
    }

    public string QuickClipHint => Page("buffer").Num("duration") is { } duration && duration != 0
        ? $"How many seconds before the hotkey press are included, capped at the replay buffer length ({SettingsJson.Text(duration)}s)."
        : "How many seconds before the hotkey press are included in the clip. Needs a replay buffer enabled.";

    public JsonObject Binding(string name) => Hotkeys.Obj(name);

    public void UpdateBinding(string name, IReadOnlyList<string> modifiers, string? key) =>
        Update(new JsonObject
        {
            [name] = new JsonObject { ["modifiers"] = new JsonArray([.. modifiers.Select(modifier => (JsonNode)modifier)]), ["key"] = key },
        });

    [RelayCommand]
    private void ChangeShortcuts() => _send("ConfigureGlobalHotkeys", null);

    protected override void Refresh(bool external)
    {
        foreach (var binding in Bindings)
            binding.Refresh();
        NotifyAll();
    }
}
