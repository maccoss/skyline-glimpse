#nullable enable

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;
using System.Threading;

namespace Glimpse.Skyline;

/// <summary>Runs Skyline command-line arguments against a document that is not open in a Skyline window.</summary>
public interface ISkylineCommandRunner
{
    /// <summary>Which Skyline this runs, for the log and messages.</summary>
    string Description { get; }

    /// <summary>
    /// Run <paramref name="args"/>, passing each line Skyline prints to <paramref name="log"/>.
    /// </summary>
    /// <exception cref="InvalidOperationException">Skyline reported an error, or could not be started.</exception>
    /// <exception cref="OperationCanceledException">Cancelled; the Skyline started for the command is stopped.</exception>
    void Run(IReadOnlyList<string> args, Action<string> log, CancellationToken cancellationToken);
}

/// <summary>
/// Drives the installed Skyline (or Skyline-daily) with no window, the way <c>SkylineRunner.exe</c> does.
/// Ported from Skyline-PRISM (dotnet/src/SkylinePrism.Skyline/SkylineAppRunner.cs), which reimplemented
/// <c>pwiz_tools/Skyline/Executables/SkylineRunner/Program.cs</c>.
/// </summary>
/// <remarks>
/// <para>Why the application and not <c>SkylineCmd.exe</c>: the application runs under
/// <c>Skyline.exe.config</c>, which carries the Parquet.Net bindings that <c>SkylineCmd.exe.config</c>
/// lacks, so reports can be exported as Parquet (CLAUDE.md, Reports).</para>
/// <para>The protocol: start the ClickOnce <c>.appref-ms</c> shortcut with the single argument
/// <c>CMD-&lt;guid&gt;</c>. Skyline connects back on the pipe <c>SkylineInputPipe-&lt;guid&gt;</c> to read its
/// arguments, one per line, and writes its console output to <c>SkylineOutputPipe-&lt;guid&gt;</c>, closing
/// it when done. The launcher exits at once, so there is no exit code: an "Error:" line is the only sign
/// of failure.</para>
/// </remarks>
public sealed class SkylineAppRunner : ISkylineCommandRunner
{
    /// <summary>An installed Skyline that can be driven: its application name and ClickOnce shortcut.</summary>
    public sealed record Installation(string AppName, string ShortcutPath);

    /// <summary>ClickOnce application names, Skyline-daily first: Glimpse's tool requires it, and it is the newer.</summary>
    internal static readonly string[] AppNames = { "Skyline-daily", "Skyline" };

    private readonly Installation _installation;
    private readonly TimeSpan _startupTimeout;

    public SkylineAppRunner(Installation installation, TimeSpan? startupTimeout = null)
    {
        _installation = installation;
        // A cold ClickOnce start, with Skyline's update check, can take a while on a first run of the day.
        _startupTimeout = startupTimeout ?? TimeSpan.FromSeconds(90);
    }

    public string Description => _installation.AppName;

    /// <summary>Every installed Skyline found in the user's Start Menu, Skyline-daily first.</summary>
    public static IReadOnlyList<Installation> FindInstallations() =>
        FindInstallations(Environment.GetFolderPath(Environment.SpecialFolder.Programs));

    /// <summary>
    /// Every installed Skyline under <paramref name="programsFolder"/>: the two layouts SkylineRunner looks
    /// in, the publisher's folder and the application's own.
    /// </summary>
    internal static IReadOnlyList<Installation> FindInstallations(string programsFolder)
    {
        var found = new List<Installation>();
        if (string.IsNullOrEmpty(programsFolder))
            return found;
        foreach (var app in AppNames)
        {
            var path = new[]
            {
                Path.Combine(programsFolder, "MacCoss Lab, UW", app + ".appref-ms"),
                Path.Combine(programsFolder, app, app + ".appref-ms"),
            }.FirstOrDefault(File.Exists);
            if (path is not null)
                found.Add(new Installation(app, path));
        }
        return found;
    }

    /// <summary>A runner for the first installed Skyline, or null when none is installed.</summary>
    public static SkylineAppRunner? Find() =>
        FindInstallations().FirstOrDefault() is { } installation ? new SkylineAppRunner(installation) : null;

    public void Run(IReadOnlyList<string> args, Action<string> log, CancellationToken cancellationToken)
    {
        var suffix = "-" + Guid.NewGuid();
        var inPipeName = "SkylineInputPipe" + suffix;
        var outPipeName = "SkylineOutputPipe" + suffix;
        log($"{_installation.AppName} {string.Join(" ", args)}");

        var psi = new ProcessStartInfo("cmd.exe")
        {
            CreateNoWindow = true,
            UseShellExecute = false,
            Arguments = $"/c \"{EscapeForCmd(_installation.ShortcutPath)}\" CMD{suffix}",
        };

        using var serverStream = new NamedPipeServerStream(inPipeName);
        using (var launcher = Process.Start(psi))
        {
            if (launcher is null)
                throw new InvalidOperationException($"Could not start {_installation.AppName}.");
        }
        // Cancelled before Skyline connects, nothing is stopped: a Skyline that finds no argument pipe within
        // 5 s exits by itself (Program.Start in Skyline).
        if (!WaitForConnection(serverStream, inPipeName, cancellationToken))
            throw new InvalidOperationException($"{_installation.AppName} did not start within {_startupTimeout.TotalSeconds:F0} s.");

        // The process on the other end of this command's own pipe: the only Skyline a cancel may stop. The Skyline
        // started here is not a child of this process (cmd.exe exits at once), and any other Skyline, headless
        // or not, may belong to the user or to another Glimpse.
        var skylineProcess = ClientProcessId(serverStream);

        using (var writer = new StreamWriter(serverStream))
        {
            // Skyline wraps its output to this width; a WPF host has no console to ask.
            writer.WriteLine("--sw=512");
            writer.WriteLine("--dir=" + Directory.GetCurrentDirectory());
            foreach (var arg in args)
                writer.WriteLine(arg);
        }

        using var outPipe = new NamedPipeClientStream(outPipeName);
        try
        {
            outPipe.ConnectAsync((int)_startupTimeout.TotalMilliseconds, cancellationToken).GetAwaiter().GetResult();
        }
        catch (TimeoutException)
        {
            throw new InvalidOperationException($"{_installation.AppName} started but did not open its output pipe.");
        }
        catch (OperationCanceledException)
        {
            StopSkyline(skylineProcess, log);
            throw;
        }

        // Read on a thread of its own so a Skyline that prints nothing for a long time can still be cancelled.
        var lines = new BlockingCollection<string>();
        var reader = new Thread(() =>
        {
            try
            {
                using var r = new StreamReader(outPipe);
                while (r.ReadLine() is { } line)
                    lines.Add(line);
            }
            catch (Exception)
            {
                // The pipe closed under the reader: that is how it is stopped.
            }
            finally
            {
                lines.CompleteAdding();
            }
        }) { IsBackground = true, Name = "Skyline output" };
        reader.Start();

        var errors = new StringBuilder();
        try
        {
            while (true)
            {
                if (lines.TryTake(out var line, 250, cancellationToken))
                {
                    log(line);
                    if (IsErrorLine(line))
                        errors.AppendLine(line.Trim());
                }
                else if (lines.IsCompleted)
                {
                    break;
                }
            }
        }
        catch (OperationCanceledException)
        {
            StopSkyline(skylineProcess, log);
            throw;
        }
        if (errors.Length > 0)
            throw new InvalidOperationException(errors.ToString().Trim());
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetNamedPipeClientProcessId(SafePipeHandle pipe, out uint clientProcessId);

    /// <summary>The process connected to <paramref name="server"/>, or null when Windows cannot say.</summary>
    private static int? ClientProcessId(NamedPipeServerStream server) =>
        GetNamedPipeClientProcessId(server.SafePipeHandle, out var id) ? (int)id : null;

    /// <summary>
    /// Stop the Skyline that connected to this command's pipe, and nothing else: not a process Windows could
    /// not name, nor one that is not a Skyline.
    /// </summary>
    private void StopSkyline(int? processId, Action<string> log)
    {
        if (processId is not { } id)
        {
            log($"Could not tell which {_installation.AppName} process ran this command; it is left running.");
            return;
        }
        try
        {
            using var process = Process.GetProcessById(id);
            if (!AppNames.Contains(process.ProcessName, StringComparer.OrdinalIgnoreCase))
            {
                log($"Not stopping process {id} ({process.ProcessName}): it is not Skyline.");
                return;
            }
            log($"Stopping the {process.ProcessName} started for this command (process {id}).");
            process.Kill(entireProcessTree: true);
        }
        catch (Exception)
        {
            // Already gone.
        }
    }

    /// <summary>
    /// Skyline starts an error line with "Error:" (after a tab when it adds timestamps). Ported from
    /// SkylineRunner's ErrorChecker, with its Japanese and Chinese prefixes.
    /// </summary>
    internal static bool IsErrorLine(string line) =>
        HasErrorPrefix(line, "Error:", StringComparison.InvariantCulture)
        || HasErrorPrefix(line, "エラー：", StringComparison.CurrentCulture)
        || HasErrorPrefix(line, "错误：", StringComparison.CurrentCulture);

    private static bool HasErrorPrefix(string line, string prefix, StringComparison comparison)
    {
        var i = line.IndexOf(prefix, comparison);
        return i == 0 || (i > 0 && line[i - 1] == '\t');
    }

    private bool WaitForConnection(NamedPipeServerStream serverStream, string inPipeName, CancellationToken cancellationToken)
    {
        // WaitForConnection cannot time out or be cancelled: wait on a thread, and release it by connecting
        // to the pipe when giving up.
        var connected = false;
        using var done = new ManualResetEventSlim(false);
        var waiter = new Thread(() =>
        {
            try
            {
                serverStream.WaitForConnection();
                connected = true;
            }
            catch (Exception)
            {
                // Disposed while waiting.
            }
            finally
            {
                done.Set();
            }
        }) { IsBackground = true };
        waiter.Start();
        var skylineConnected = false;
        try
        {
            skylineConnected = done.Wait(_startupTimeout, cancellationToken) && connected;
            return skylineConnected;
        }
        finally
        {
            // Our own connection below would set connected: what counts is whether Skyline connected first.
            if (!skylineConnected)
            {
                // Release the waiting thread (also when cancelled) by connecting to the pipe ourselves.
                try
                {
                    using var release = new NamedPipeClientStream(inPipeName);
                    release.Connect(10);
                }
                catch (Exception)
                {
                    // Nothing waiting any more.
                }
                done.Wait(1000);
            }
        }
    }

    /// <summary>
    /// cmd.exe needs ^ and &amp; escaped even inside quotes (a user name like "V&amp;V" breaks the command),
    /// and once anything is escaped, spaces too. The caret first, or its own escapes get doubled. Ported from
    /// SkylineRunner.
    /// </summary>
    internal static string EscapeForCmd(string path)
    {
        if (path.IndexOfAny(new[] { '^', '&' }) < 0)
            return path;
        foreach (var ch in new[] { "^", "&", " " })
            path = path.Replace(ch, "^" + ch);
        return path;
    }
}
