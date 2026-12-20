// SPDX-License-Identifier: GPL-2.0-or-later
// Copyright (c) 2026 LeSqueed and the Tript contributors

using CommunityToolkit.Mvvm.ComponentModel;
using Tript.Desktop.Library;
using Tript.Desktop.Settings;

namespace Tript.Desktop.ViewModels.Settings;

// The web's controlled <select>: it only ever shows the stored value. A pick asks for the change and
// the box snaps back to what is stored; the host's push (sent after a rejection too) brings the rest.
internal sealed partial class SelectField : ObservableObject
{
    private readonly Action<string> _changed;
    private IReadOnlyList<SelectOption> _options = [];
    private string _value = string.Empty;
    private bool _snappingBack;

    // Set by App: runs an action after the current UI work. Unset in view-model tests, which must not
    // touch Dispatcher.UIThread (the first thread to read it owns it, which breaks the headless tests).
    internal static Action<Action>? Defer { get; set; }

    public SelectField(Action<string> changed)
    {
        _changed = changed;
    }

    public IReadOnlyList<SelectOption> Options => _options;

    public string Value => _value;

    public SelectOption? Selected
    {
        get => _snappingBack ? null : _options.FirstOrDefault(option => option.Value == _value);
        set
        {
            if (value is null || value.Value == _value)
                return;
            Pick(value.Value);
            OnPropertyChanged(nameof(Selected));
            Defer?.Invoke(SnapBack);
        }
    }

    // A pick from the user, as the web's onChange.
    public void Pick(string value) => _changed(value);

    // A plain notification after the ComboBox wrote its pick leaves the pick on screen (checked in
    // HeadlessViewTests); passing through null makes the binding put the stored option back.
    private void SnapBack()
    {
        _snappingBack = true;
        OnPropertyChanged(nameof(Selected));
        _snappingBack = false;
        OnPropertyChanged(nameof(Selected));
    }

    public void Set(IReadOnlyList<SelectOption> options, string value)
    {
        var optionsChanged = !options.SequenceEqual(_options);
        var valueChanged = value != _value;
        _options = options;
        _value = value;
        if (optionsChanged)
            OnPropertyChanged(nameof(Options));
        if (optionsChanged || valueChanged)
        {
            OnPropertyChanged(nameof(Value));
            OnPropertyChanged(nameof(Selected));
        }
    }
}
