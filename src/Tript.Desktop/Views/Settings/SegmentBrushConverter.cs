// SPDX-License-Identifier: GPL-2.0-or-later
// Copyright (c) 2026 LeSqueed and the Tript contributors

using System.Globalization;
using Avalonia.Data.Converters;

namespace Tript.Desktop.Views.Settings;

// A storage segment kind to its swatch colour (storage.css .storage-seg-*).
internal sealed class SegmentBrushConverter : IValueConverter
{
    public static readonly SegmentBrushConverter Instance = new();

    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        StorageBar.BrushFor(value as string ?? string.Empty);

    public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}
