// SPDX-License-Identifier: GPL-2.0-or-later
// Copyright (c) 2026 LeSqueed and the Tript contributors

using System.Diagnostics;
using System.Runtime.InteropServices;
using Tript.App;

namespace Tript.ShellServices;

internal static class StartupFailureDialog
{
    internal sealed record Command(string FileName, IReadOnlyList<string> Arguments);

    // The only visible feedback when startup fails: there is no console on either platform.
    internal static void Report(string summary, string? detail)
    {
        var text = BuildText(summary, detail, AppLog.CurrentFile ?? AppLog.LogDirectory);

        if (!OperatingSystem.IsWindows())
        {
            Show(text);
            return;
        }

        try
        {
            MessageBoxW(IntPtr.Zero, text, "Tript", MbOk | MbIconError | MbSetForeground);
        }
        catch (Exception exception) when (exception is DllNotFoundException or EntryPointNotFoundException)
        {
        }
    }

    internal static string BuildText(string summary, string? detail, string logLocation)
    {
        const int maxDetail = 400;
        if (detail is { Length: > maxDetail })
            detail = detail[..maxDetail] + "...";

        var paragraphs = string.IsNullOrWhiteSpace(detail)
            ? new[] { summary, "Details were written to:" + Environment.NewLine + logLocation }
            : new[] { summary, detail, "Details were written to:" + Environment.NewLine + logLocation };
        return string.Join(Environment.NewLine + Environment.NewLine, paragraphs);
    }

    internal static Command? Choose(string text, Func<string, bool> isInstalled)
    {
        if (isInstalled("zenity"))
            return new Command("zenity", ["--error", "--title=Tript", "--no-markup", $"--text={text}"]);
        if (isInstalled("kdialog"))
            return new Command("kdialog", ["--title", "Tript", "--error", text]);
        if (isInstalled("notify-send"))
            return new Command("notify-send", ["--app-name=Tript", "--urgency=critical", "Tript", text]);
        return null;
    }

    internal static void Show(string text)
    {
        Console.Error.WriteLine(text);

        if (Choose(text, IsOnPath) is not { } command)
            return;

        try
        {
            var start = new ProcessStartInfo(command.FileName) { UseShellExecute = false };
            foreach (var argument in command.Arguments)
                start.ArgumentList.Add(argument);

            using var process = Process.Start(start);
            process?.WaitForExit(TimeSpan.FromMinutes(10));
        }
        catch (Exception exception) when (exception is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
        }
    }

    private static bool IsOnPath(string tool) =>
        (Environment.GetEnvironmentVariable("PATH") ?? string.Empty)
            .Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries)
            .Any(directory => File.Exists(Path.Combine(directory, tool)));

    private const uint MbOk = 0x00000000;
    private const uint MbIconError = 0x00000010;
    private const uint MbSetForeground = 0x00010000;

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int MessageBoxW(IntPtr window, string text, string caption, uint type);
}
