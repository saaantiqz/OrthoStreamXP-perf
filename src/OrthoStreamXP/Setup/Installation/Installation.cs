using System.Diagnostics;
using System.Runtime.InteropServices;

namespace OrthoStreamXP.Setup;

/// <summary>
/// The installed program (Velopack): a per-user install in %LOCALAPPDATA%\OrthoStreamXP.App, with a Start menu entry and
/// an uninstaller, no administrator needed. The app's own files are apart from it (<see cref="AppPaths"/>), so an
/// update or a reinstall never touches the settings, and an uninstall removes them only when asked.
/// </summary>
internal static partial class Installation
{
    /// <summary>The package id: the install folder's name. Not "OrthoStreamXP", which is the app's data folder.</summary>
    public const string PackId = "OrthoStreamXP.App";

    /// <summary>
    /// Asks whether the settings, logs and flight history, and the pictures downloaded to the cache, go too. The answer
    /// is "keep" unless chosen otherwise: a later install then carries on where this one ended. The deletion runs apart
    /// from the uninstaller, as a big cache takes longer than it may wait.
    /// </summary>
    /// <remarks>Velopack's uninstall hook, set up first thing in Program.cs (Velopack wants its call there).</remarks>
    public static void BeforeUninstall()
    {
        // Installing a newer version over this one removes this one first: nothing to ask, everything stays.
        if (InstallerRunning()) return;
        string? cache = SettingsDocument.Load(AppPaths.Settings).Get("cache");
        bool hasCache = cache is not null && Directory.Exists(cache);
        string question = "OrthoStreamXP is being removed.\n\nAlso delete your settings, logs and flight history" +
                          (hasCache ? $", and the pictures downloaded to {cache}" : "") +
                          "?\n\nChoose No to keep them for a later install.";
        if (MessageBox(IntPtr.Zero, question, "Remove OrthoStreamXP", YesNo | Question | TopMost) != Yes) return;

        var folders = new List<string> { AppPaths.Root };
        // Only what OrthoStreamXP made in the cache folder: the person chose that folder, and it may hold other things.
        if (hasCache) folders.AddRange(CacheInventory.OwnFolders(cache!));
        foreach (string folder in folders.Where(Directory.Exists))
        {
            try
            {
                Process.Start(new ProcessStartInfo("cmd.exe", $"/c rmdir /s /q \"{folder}\"") { CreateNoWindow = true, UseShellExecute = false })?.Dispose();
            }
            catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
            {
                // Left for the person to delete.
            }
        }
    }

    /// <summary>
    /// Whether an installer package is being installed now (a Windows Installer run with <c>/i</c> and an .msi file): an
    /// update over this version, not a removal. A removal from Windows' settings runs <c>msiexec /x {product}</c>.
    /// </summary>
    private static bool InstallerRunning()
    {
        foreach (Process msiexec in Process.GetProcessesByName("msiexec"))
        {
            using (msiexec)
            {
                if (CommandLineOf(msiexec.Id) is { } line && InstallsPackage(line)) return true;
            }
        }
        return false;
    }

    /// <summary>Whether a Windows Installer command line installs a package file (<c>/i x.msi</c>, <c>/package x.msi</c>).</summary>
    internal static bool InstallsPackage(string commandLine)
    {
        string line = commandLine.ToLowerInvariant();
        if (!line.Contains(".msi", StringComparison.Ordinal)) return false;
        foreach (string option in new[] { "/i", "-i", "/package", "-package" })
        {
            int at = line.IndexOf(option, StringComparison.Ordinal);
            while (at >= 0)
            {
                int after = at + option.Length;
                bool startsToken = at == 0 || char.IsWhiteSpace(line[at - 1]) || line[at - 1] == '"';
                if (startsToken && (after == line.Length || char.IsWhiteSpace(line[after]) || line[after] == '"')) return true;
                at = line.IndexOf(option, after, StringComparison.Ordinal);
            }
        }
        return false;
    }

    /// <summary>A process's command line (null when it cannot be read).</summary>
    internal static unsafe string? CommandLineOf(int processId)
    {
        IntPtr process = OpenProcess(QueryLimitedInformation, false, (uint)processId);
        if (process == IntPtr.Zero) return null;
        try
        {
            byte[] buffer = new byte[8192];
            fixed (byte* data = buffer)
            {
                if (NtQueryInformationProcess(process, ProcessCommandLineInformation, (IntPtr)data, (uint)buffer.Length, out _) != 0) return null;
                // A UNICODE_STRING: its length in bytes, then (pointer-aligned) the address of the text, here in the buffer.
                ushort length = *(ushort*)data;
                char* text = *(char**)(data + IntPtr.Size);
                return new string(text, 0, length / 2);
            }
        }
        finally
        {
            CloseHandle(process);
        }
    }

    private const uint QueryLimitedInformation = 0x1000;
    private const int ProcessCommandLineInformation = 60;

    [LibraryImport("kernel32.dll", SetLastError = true)]
    private static partial IntPtr OpenProcess(uint access, [MarshalAs(UnmanagedType.Bool)] bool inherit, uint processId);

    [LibraryImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool CloseHandle(IntPtr handle);

    [LibraryImport("ntdll.dll")]
    private static partial int NtQueryInformationProcess(IntPtr process, int informationClass, IntPtr information, uint length, out uint returned);

    private const uint YesNo = 0x4, Question = 0x20, TopMost = 0x40000;
    private const int Yes = 6;

    [LibraryImport("user32.dll", EntryPoint = "MessageBoxW", StringMarshalling = StringMarshalling.Utf16)]
    private static partial int MessageBox(IntPtr owner, string text, string caption, uint type);
}
