// SPDX-License-Identifier: GPL-2.0-or-later
// Copyright (c) 2026 LeSqueed and the Tript contributors

using System.Runtime.InteropServices;
using System.Text;

namespace Tript.ShellServices;

internal static class WindowsAppIdentity
{
    internal const string AppUserModelId = "Tript";

    private static PropertyKey _appUserModelIdKey = new()
    {
        FormatId = new Guid("9F4C2855-9F79-4B39-A8D0-E1D42DE1D5F3"),
        PropertyId = 5,
    };

    // The installed layout is <root>/Tript.exe (the launcher) with the shell under <root>/App/; the
    // shortcut must start the launcher so updates apply.
    internal static string ResolveLauncherExecutablePath()
    {
        var shellPath = Environment.ProcessPath;
        if (string.IsNullOrEmpty(shellPath))
            return string.Empty;

        var appDirectory = Path.GetDirectoryName(shellPath);
        var installRoot = appDirectory is null ? null : Path.GetDirectoryName(appDirectory);
        if (installRoot is null)
            return shellPath;

        var launcherPath = Path.Combine(installRoot, "Tript.exe");
        return File.Exists(launcherPath) ? launcherPath : shellPath;
    }

    // Before any window exists: taskbar grouping and toasts then belong to the Start Menu shortcut's
    // AppUserModelID, as they did when the Photino shell set it.
    internal static void ApplyToCurrentProcess()
    {
        if (!OperatingSystem.IsWindows())
            return;

        var result = SetCurrentProcessExplicitAppUserModelID(AppUserModelId);
        if (result != 0)
            Console.Error.WriteLine($"Tript: could not set the AppUserModelID (0x{result:X8})");
    }

    internal static void EnsureStartMenuShortcut(string targetExecutablePath, string? iconPath)
    {
        if (!OperatingSystem.IsWindows() || string.IsNullOrWhiteSpace(targetExecutablePath))
            return;

        try
        {
            var programsDirectory = Environment.GetFolderPath(Environment.SpecialFolder.Programs);
            if (string.IsNullOrEmpty(programsDirectory))
                return;

            Directory.CreateDirectory(programsDirectory);
            var shortcutPath = Path.Combine(programsDirectory, "Tript.lnk");

            var link = (IShellLinkW)new ShellLink();
            link.SetPath(targetExecutablePath);
            link.SetWorkingDirectory(Path.GetDirectoryName(targetExecutablePath) ?? string.Empty);
            link.SetIconLocation(
                string.IsNullOrWhiteSpace(iconPath) ? targetExecutablePath : iconPath, 0);

            var propertyStore = (IPropertyStore)link;
            var value = PropVariant.FromString(AppUserModelId);
            try
            {
                propertyStore.SetValue(ref _appUserModelIdKey, ref value);
                propertyStore.Commit();
            }
            finally
            {
                value.Clear();
            }

            ((IPersistFile)link).Save(shortcutPath, true);
        }
        catch (Exception exception) when (exception is COMException or UnauthorizedAccessException
            or IOException or InvalidCastException)
        {
            Console.Error.WriteLine(
                $"Tript.Shell: could not update the Start Menu shortcut: {exception.Message}");
        }
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SetCurrentProcessExplicitAppUserModelID(string appId);

    [ComImport]
    [Guid("00021401-0000-0000-C000-000000000046")]
    private class ShellLink
    {
    }

    // COM dispatches by vtable slot: keep every method, in this order, even unused ones.
    [ComImport]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    [Guid("000214F9-0000-0000-C000-000000000046")]
    private interface IShellLinkW
    {
        void GetPath([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszFile, int cchMaxPath,
            IntPtr pfd, uint fFlags);
        void GetIDList(out IntPtr ppidl);
        void SetIDList(IntPtr pidl);
        void GetDescription([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszName, int cchMaxName);
        void SetDescription([MarshalAs(UnmanagedType.LPWStr)] string pszName);
        void GetWorkingDirectory([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszDir, int cchMaxPath);
        void SetWorkingDirectory([MarshalAs(UnmanagedType.LPWStr)] string pszDir);
        void GetArguments([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszArgs, int cchMaxPath);
        void SetArguments([MarshalAs(UnmanagedType.LPWStr)] string pszArgs);
        void GetHotkey(out short pwHotkey);
        void SetHotkey(short wHotkey);
        void GetShowCmd(out int piShowCmd);
        void SetShowCmd(int iShowCmd);
        void GetIconLocation([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszIconPath,
            int cchIconPath, out int piIcon);
        void SetIconLocation([MarshalAs(UnmanagedType.LPWStr)] string pszIconPath, int iIcon);
        void SetRelativePath([MarshalAs(UnmanagedType.LPWStr)] string pszPathRel, uint dwReserved);
        void Resolve(IntPtr hwnd, uint fFlags);
        void SetPath([MarshalAs(UnmanagedType.LPWStr)] string pszFile);
    }

    [ComImport]
    [Guid("0000010b-0000-0000-C000-000000000046")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IPersistFile
    {
        void GetClassID(out Guid pClassID);
        [PreserveSig] int IsDirty();
        void Load([MarshalAs(UnmanagedType.LPWStr)] string pszFileName, uint dwMode);
        void Save([MarshalAs(UnmanagedType.LPWStr)] string pszFileName,
            [MarshalAs(UnmanagedType.Bool)] bool fRemember);
        void SaveCompleted([MarshalAs(UnmanagedType.LPWStr)] string pszFileName);
        void GetCurFile([MarshalAs(UnmanagedType.LPWStr)] out string ppszFileName);
    }

    [ComImport]
    [Guid("886d8eeb-8cf2-4446-8d02-cdba1dbdcf99")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IPropertyStore
    {
        void GetCount(out uint propertyCount);
        void GetAt(uint propertyIndex, out PropertyKey key);
        void GetValue(ref PropertyKey key, out PropVariant value);
        void SetValue(ref PropertyKey key, ref PropVariant value);
        void Commit();
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct PropertyKey
    {
        public Guid FormatId;
        public int PropertyId;
    }

    // Native PROPVARIANT is 24 bytes on x64 and SetValue/PropVariantClear write all of it; a shorter
    // struct corrupts the adjacent stack.
    [StructLayout(LayoutKind.Explicit, Size = 24)]
    private struct PropVariant
    {
        [FieldOffset(0)] private ushort _valueType;
        [FieldOffset(8)] private IntPtr _pointerValue;

        internal static PropVariant FromString(string value) => new()
        {
            _valueType = 31, // VT_LPWSTR
            _pointerValue = Marshal.StringToCoTaskMemUni(value),
        };

        internal void Clear() => PropVariantClear(ref this);

        [DllImport("ole32.dll")]
        private static extern int PropVariantClear(ref PropVariant propertyVariant);
    }
}
