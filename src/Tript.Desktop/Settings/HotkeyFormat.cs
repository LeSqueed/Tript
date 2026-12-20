// SPDX-License-Identifier: GPL-2.0-or-later
// Copyright (c) 2026 LeSqueed and the Tript contributors

using System.Text.Json.Nodes;
using Avalonia.Input;

namespace Tript.Desktop.Settings;

// settings/pages/HotkeyCaptureField.tsx: bindings name keys by their KeyboardEvent.code, the form
// Tript.ShellServices' HotkeyBindingFormat parses.
internal static class HotkeyFormat
{
    private static readonly HashSet<string> ModifierCodes =
    [
        "ControlLeft", "ControlRight", "ShiftLeft", "ShiftRight", "AltLeft", "AltRight", "MetaLeft", "MetaRight",
    ];

    public static bool IsModifier(string code) => ModifierCodes.Contains(code);

    public static string DescribeKey(string code)
    {
        if (code.StartsWith("Key", StringComparison.Ordinal))
            return code[3..];
        if (code.StartsWith("Digit", StringComparison.Ordinal))
            return code[5..];
        if (code.StartsWith("Numpad", StringComparison.Ordinal))
            return $"Num {code[6..]}";
        return code;
    }

    public static string Format(JsonObject binding)
    {
        if (binding.Str("key") is not { Length: > 0 } key)
            return "Unbound";
        var modifiers = binding.Arr("modifiers").Select(modifier => modifier?.GetValue<string>() ?? string.Empty);
        return string.Join(" + ", modifiers.Append(DescribeKey(key)));
    }

    // Avalonia's PhysicalKey follows the W3C code names except for letters and the number pad.
    public static string? Code(PhysicalKey key)
    {
        if (key == PhysicalKey.None)
            return null;
        var name = key.ToString();
        if (name.Length == 1 && name[0] is >= 'A' and <= 'Z')
            return $"Key{name}";
        if (name.StartsWith("NumPad", StringComparison.Ordinal))
            return $"Numpad{name[6..]}";
        return name;
    }
}
