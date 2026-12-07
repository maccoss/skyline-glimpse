#nullable enable

using System;
using System.IO;
using System.Runtime.InteropServices;

namespace Glimpse.Skyline;

/// <summary>
/// The Start Menu shortcut that opens Glimpse on its own, without Skyline. Ported from Skyline-PRISM
/// (dotnet/src/SkylinePrism.App/StandaloneShortcut.cs).
/// </summary>
/// <remarks>
/// <para>A Skyline tool zip has no install script (Skyline only extracts it), so nothing can create the
/// shortcut at install time: Glimpse creates it itself, when the user asks.</para>
/// <para>Skyline installs tools inside its own ClickOnce folder
/// (<c>%LOCALAPPDATA%\Apps\2.0\...\skyl..tion_&lt;hash&gt;\Tools\Glimpse\</c>), and every Skyline update moves
/// them to a new folder. <see cref="Refresh"/> therefore re-points an existing shortcut at the running
/// executable whenever Glimpse starts, which heals it after an update. The old folder is left behind, so
/// even a stale shortcut opens the previous build rather than nothing.</para>
/// </remarks>
public sealed class StandaloneShortcut
{
    public const string ShortcutName = "Skyline Glimpse.lnk";

    /// <param name="folder">The folder the shortcut goes in.</param>
    /// <param name="exePath">The executable it opens.</param>
    public StandaloneShortcut(string folder, string exePath)
    {
        Folder = folder;
        ExePath = exePath;
    }

    /// <summary>Start Menu > Programs > MacCoss Lab, UW (the folder Skyline itself uses), opening the running Glimpse.</summary>
    public static StandaloneShortcut ForThisBuild() => new(
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), "MacCoss Lab, UW"),
        Path.Combine(AppContext.BaseDirectory, "SkylineGlimpse.exe"));

    public string Folder { get; }

    public string ExePath { get; }

    public string ShortcutPath => Path.Combine(Folder, ShortcutName);

    public bool Exists => File.Exists(ShortcutPath);

    /// <summary>Create the shortcut, or point an existing one at <see cref="ExePath"/>. Returns its path.</summary>
    /// <exception cref="FileNotFoundException">The executable is not there.</exception>
    public string Create()
    {
        if (!File.Exists(ExePath))
            throw new FileNotFoundException($"Could not find {ExePath} to point the shortcut at.", ExePath);
        Directory.CreateDirectory(Folder);
        WithShell(shell =>
        {
            dynamic link = shell.CreateShortcut(ShortcutPath);
            link.TargetPath = ExePath;
            link.WorkingDirectory = Path.GetDirectoryName(ExePath);
            link.IconLocation = ExePath + ",0";
            link.Description = "Skyline Glimpse: browse raw data, with or without a Skyline document";
            link.Save();
            return 0;
        });
        return ShortcutPath;
    }

    /// <summary>
    /// Point an existing shortcut at <see cref="ExePath"/> when it points anywhere else (a previous Skyline
    /// folder). Does nothing when there is no shortcut: creating one is the user's choice. Never throws;
    /// returns true when it rewrote the shortcut.
    /// </summary>
    public bool Refresh(Action<string>? log = null)
    {
        try
        {
            if (!Exists || string.Equals(ReadTarget(), ExePath, StringComparison.OrdinalIgnoreCase))
                return false;
            Create();
            log?.Invoke($"Pointed the Start Menu shortcut at this build: {ExePath}");
            return true;
        }
        catch (Exception ex)
        {
            log?.Invoke("Could not update the Start Menu shortcut: " + ex.Message);
            return false;
        }
    }

    /// <summary>The executable the shortcut opens, or null when there is no shortcut.</summary>
    public string? ReadTarget() =>
        Exists ? WithShell(shell => (string?)shell.CreateShortcut(ShortcutPath).TargetPath) : null;

    public void Remove()
    {
        if (Exists)
            File.Delete(ShortcutPath);
    }

    /// <summary>
    /// Windows Script Host writes and reads .lnk files with no extra dependency; Glimpse is Windows-only,
    /// so the late-bound COM call is safe.
    /// </summary>
    private static T WithShell<T>(Func<dynamic, T> action)
    {
        var type = Type.GetTypeFromProgID("WScript.Shell")
            ?? throw new InvalidOperationException("Windows Script Host is not available on this computer.");
        dynamic shell = Activator.CreateInstance(type)
            ?? throw new InvalidOperationException("Could not start Windows Script Host.");
        try
        {
            return action(shell);
        }
        finally
        {
            if (Marshal.IsComObject(shell))
                Marshal.FinalReleaseComObject(shell);
        }
    }
}
