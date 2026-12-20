// SPDX-License-Identifier: GPL-2.0-or-later
// Copyright (c) 2026 LeSqueed and the Tript contributors

using CommunityToolkit.Mvvm.ComponentModel;
using Tript.Desktop.Library;
using Tript.Desktop.Settings;

namespace Tript.Desktop.ViewModels.Settings;

// The web's controlled <select>: it shows the stored value. A pick shows at once and asks for the
// change; the next push (or Set, when a page refuses the pick) puts back what is stored.
internal sealed partial class SelectField : ObservableObject
{
    private readonly Action<string> _changed;
    private IReadOnlyList<SelectOption> _options = [];
    private string _value = string.Empty;

    public SelectField(Action<string> changed)
    {
        _changed = changed;
    }

    public IReadOnlyList<SelectOption> Options => _options;

    public string Value => _value;

    public SelectOption? Selected
    {
        get => _options.FirstOrDefault(option => option.Value == _value);
        set
        {
            if (value is null || value.Value == _value)
                return;
            _value = value.Value;
            Pick(value.Value);
        }
    }

    // A pick from the user, as the web's onChange.
    public void Pick(string value) => _changed(value);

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
