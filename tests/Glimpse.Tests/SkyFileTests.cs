using System.Xml.Linq;
using Glimpse.Core.Chemistry;
using Glimpse.Core.Document;
using Glimpse.Skyline;
using Xunit;

namespace Glimpse.Tests;

/// <summary>
/// Opening a .sky file that no Skyline has open: the installed Skyline is run with no window to export the
/// same reports the Tools menu path reads (<see cref="SkyFileLoader"/>). A fake runner stands in for
/// Skyline, writing the reports the batch asks for, so the batch, the reports and the model are tested
/// without Skyline installed.
/// </summary>
public sealed class SkyFileLoaderTests : IDisposable
{
    private readonly string _dir = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "glimpse-sky-" + Guid.NewGuid().ToString("N"))).FullName;

    public void Dispose() => Directory.Delete(_dir, true);

    // The reports as Skyline-daily wrote them for a real document (headers copied from its parquet output),
    // here as invariant CSV: written under the .parquet names, they also exercise the CSV fallback.
    private const string Files = """
        ReplicateName,FileName,FilePath
        rep1,run1.raw,D:\gone\run1.raw
        rep2,run2.raw,D:\gone\run2.raw
        """;

    private const string Transitions = """
        ProteinName,ProteinAccession,ProteinGene,PeptideSequence,PeptideModifiedSequenceMonoisotopicMasses,ModifiedSequenceMonoisotopicMasses,PrecursorCharge,PrecursorMz,IsotopeLabelType,FragmentIon,ProductCharge,ProductMz
        PRTC,,,SSAAPPPPPR,SSAAPPPPPR,SSAAPPPPPR[+10.008269],2,493.7683,heavy,precursor,2,493.7683
        PRTC,,,SSAAPPPPPR,SSAAPPPPPR,SSAAPPPPPR[+10.008269],2,493.7683,heavy,y7,1,700.4200
        BSA,P02769,ALB,LVNELTEFAK,LVNELTEFAK,LVNELTEFAK,2,582.3190,light,y8,1,951.4782
        """;

    private const string Peaks = """
        ProteinName,PeptideModifiedSequenceMonoisotopicMasses,PrecursorCharge,IsotopeLabelType,ReplicateName,FileName,BestRetentionTime,MinStartTime,MaxEndTime,DetectionQValue,LibraryDotProduct,IsotopeDotProduct
        PRTC,SSAAPPPPPR,2,heavy,rep1,run1.raw,2.865,2.779,2.934,,0.97,0.99
        PRTC,SSAAPPPPPR,2,heavy,rep2,run2.raw,2.856,2.770,2.925,,0.98,0.99
        BSA,LVNELTEFAK,2,light,rep1,run1.raw,12.5,12.25,12.75,0.001,,
        """;

    /// <summary>Plays Skyline: reads the batch file it is given and writes each report it names.</summary>
    private sealed class FakeSkyline : ISkylineCommandRunner
    {
        public Dictionary<string, string> Reports { get; } = new()
        {
            [SkyFileLoader.FilesReport] = Files,
            [SkyFileLoader.TransitionsReport] = Transitions,
            [SkyFileLoader.PeaksReport] = Peaks,
        };

        public List<IReadOnlyList<string>> Runs { get; } = new();

        public List<string> BatchLines { get; } = new();

        public string? Skyr { get; private set; }

        public Exception? Fail { get; init; }

        /// <summary>The batch file Skyline was given, in Glimpse's work folder.</summary>
        public string? Batch { get; private set; }

        /// <summary>When set, a file in the work folder is kept open (as a virus scanner might), so it cannot be removed.</summary>
        public bool HoldAFileOpen { get; init; }

        public FileStream? Held { get; private set; }

        public string Description => "Fake Skyline";

        public void Run(IReadOnlyList<string> args, Action<string> log, CancellationToken cancellationToken)
        {
            Runs.Add(args);
            var batch = args.Single()["--batch-commands=".Length..];
            Batch = batch;
            if (HoldAFileOpen)
                Held = new FileStream(Path.Combine(Path.GetDirectoryName(batch)!, "held.tmp"), FileMode.Create, FileAccess.Write, FileShare.None);
            BatchLines.AddRange(File.ReadAllLines(batch));
            string? name = null;
            foreach (var arg in BatchLines.SelectMany(l => l.Split("\" \"")).Select(a => a.Trim('"')))
            {
                if (arg.StartsWith("--report-add="))
                    Skyr = File.ReadAllText(arg["--report-add=".Length..]);
                if (arg.StartsWith("--report-name="))
                    name = arg["--report-name=".Length..];
                if (arg.StartsWith("--report-file=") && Reports.TryGetValue(name!, out var text))
                    File.WriteAllText(arg["--report-file=".Length..], text);
            }
            log("Report exported successfully.");
            if (Fail is not null)
                throw Fail;
        }
    }

    private string Sky(string settings = "")
    {
        var path = Path.Combine(_dir, "doc with space.sky");
        File.WriteAllText(path, $"<srm_settings format_version=\"24.1\"><settings_summary name=\"Default\">{settings}</settings_summary></srm_settings>");
        return path;
    }

    [Fact]
    public void OneSkylineRunGivesTheTargetsFilesPeaksAndSettings()
    {
        var sky = Sky("<transition_settings><transition_full_scan precursor_mass_analyzer=\"centroided\" precursor_res=\"5\" "
            + "product_mass_analyzer=\"centroided\" product_res=\"20\" /></transition_settings>");
        File.WriteAllText(Path.Combine(_dir, "run2.raw"), "");   // moved next to the document
        var skyline = new FakeSkyline();
        var log = new List<string>();

        var doc = SkyFileLoader.Load(sky, skyline, log.Add);

        Assert.Single(skyline.Runs);
        Assert.Equal(3, skyline.BatchLines.Count);
        Assert.Contains("  Report exported successfully.", log);
        Assert.Contains(log, l => l.StartsWith("Fake Skyline exported the reports of doc with space.sky in ", StringComparison.Ordinal) && l.EndsWith(" s", StringComparison.Ordinal));
        Assert.Contains(log, l => l.StartsWith("Read 2 precursors, 2 result files and 3 peaks from doc with space.sky in ", StringComparison.Ordinal));

        // The reports were written in a folder of this read's own, removed afterwards; only that folder.
        var work = Path.GetDirectoryName(skyline.Batch)!;
        var parent = Path.Combine(Path.GetTempPath(), "SkylineGlimpse");
        Assert.Equal(parent, Path.GetDirectoryName(work), ignoreCase: true);
        Assert.StartsWith($"sky-{Environment.ProcessId}-", Path.GetFileName(work), StringComparison.Ordinal);
        Assert.False(Directory.Exists(work));
        Assert.True(Directory.Exists(parent));

        var model = doc.Model;
        Assert.Equal(sky, model.DocumentPath);
        Assert.Equal(new[] { "PRTC", "BSA" }, model.Proteins.Select(p => p.Name));
        Assert.Equal(2, model.Precursors.Count);
        Assert.Equal(3, model.TransitionCount);
        Assert.Equal("P02769", model.Proteins[1].Accession);

        // Result files: Skyline's path when it exists, else the file next to the document.
        Assert.Equal(new[] { "run1.raw", "run2.raw" }, model.ResultFiles.Select(f => f.FileName));
        Assert.Equal(new[] { "rep1", "rep2" }, model.ResultFiles.Select(f => f.ReplicateName));
        Assert.Equal(@"D:\gone\run1.raw", model.ResultFiles[0].FilePath);
        Assert.Equal(Path.Combine(_dir, "run2.raw"), model.ResultFiles[1].FilePath);

        // Every replicate's peaks in one report, each row tied to its own file.
        Assert.Equal(3, doc.PeakCount);
        Assert.True(model.HasPeaksFor("run1.raw"));
        Assert.True(model.HasPeaksFor("run2.raw"));
        var prtc = model.Precursors.Single(p => p.Charge == 2 && p.LabelType == "heavy");
        Assert.Equal(2.865, prtc.Peaks["run1.raw"].Apex);
        Assert.Equal(2.856, prtc.Peaks["run2.raw"].Apex);
        Assert.Equal(2.770, prtc.Peaks["run2.raw"].Start);
        var bsa = model.Precursors.Single(p => p.LabelType == "light");
        Assert.Equal(12.75, bsa.Peaks["run1.raw"].End);
        Assert.False(bsa.Peaks.ContainsKey("run2.raw"));

        // Settings from the .sky itself.
        Assert.Equal(MzTolerance.Ppm(5), doc.Settings.PrecursorTolerance);
        Assert.Equal(MzTolerance.Ppm(20), doc.Settings.ProductTolerance);
    }

    [Fact]
    public void TheBatchOpensTheDocumentOnceAndExportsEachReportAsInvariantParquet()
    {
        var lines = SkyFileLoader.BatchLines(@"C:\my docs\a.sky", @"C:\t\g.skyr", @"C:\t\f.parquet", @"C:\t\t.parquet", @"C:\t\p.parquet");
        Assert.Equal(new[]
        {
            "\"--in=C:\\my docs\\a.sky\" \"--report-add=C:\\t\\g.skyr\" \"--report-conflict-resolution=overwrite\" "
                + "\"--report-name=Glimpse Files\" \"--report-file=C:\\t\\f.parquet\" \"--report-invariant\"",
            "\"--report-name=Glimpse Transitions\" \"--report-file=C:\\t\\t.parquet\" \"--report-invariant\"",
            "\"--report-name=Glimpse Peaks\" \"--report-file=C:\\t\\p.parquet\" \"--report-invariant\"",
        }, lines);
    }

    [Fact]
    public void ABatchArgumentQuotesTheWaySkylineReadsIt()
    {
        // CommandLine.ParseArgs: a doubled quote inside quotes is one quote.
        Assert.Equal("\"a\" \"b c\" \"say \"\"hi\"\"\"", SkyFileLoader.Line("a", "b c", "say \"hi\""));
    }

    [Fact]
    public void TheReportDefinitionsAskForTheLivePathsColumnsWithoutLocators()
    {
        var views = XDocument.Parse(SkyFileLoader.ReportDefinitions).Root!.Elements("view").ToList();
        Assert.Equal(new[] { "Glimpse Files", "Glimpse Transitions", "Glimpse Peaks" }, views.Select(v => (string?)v.Attribute("name")));
        Assert.Equal(new[] { "Replicate", "Transition", "Precursor" },
            views.Select(v => ((string)v.Attribute("rowsource")!).Split('.').Last()));
        Assert.Equal(new[] { "Files!*", null, "Results!*" }, views.Select(v => (string?)v.Attribute("sublist")));
        Assert.Equal(new[] { 3, 13, 14 }, views.Select(v => v.Elements("column").Count()));
        // The peak report names a target the way the transition report can: by its precursor m/z when it has
        // no other name. Rooted at Precursor, Skyline heads this column PrecursorMz.
        Assert.Contains(views[2].Elements("column"), c => (string?)c.Attribute("name") == "Mz");
        Assert.Equal(new[] { "Precursor.Peptide.MoleculeName", "Peptide.MoleculeName" },
            views.Skip(1).Select(v => (string)v.Elements("column").Last().Attribute("name")!));
        var columns = views.SelectMany(v => v.Elements("column")).Select(c => (string)c.Attribute("name")!).ToList();
        Assert.DoesNotContain(columns, c => c.Contains("Locator", StringComparison.OrdinalIgnoreCase));
        Assert.Contains("Precursor.Peptide.ModifiedSequence.MonoisotopicMasses", columns);
        Assert.Contains("Results!*.Value.PeptideResult.ResultFile.FileName", columns);
        Assert.Contains("Results!*.Value.MaxEndTime", columns);
    }

    /// <summary>A feature Skyline knows only by its m/z, in a closed document: its peak is found by that m/z.</summary>
    [Fact]
    public void AClosedDocumentsUnnamedFeatureHasItsPeak()
    {
        var skyline = new FakeSkyline();
        skyline.Reports[SkyFileLoader.TransitionsReport] = """
            ProteinName,ProteinAccession,ProteinGene,PeptideSequence,PeptideModifiedSequenceMonoisotopicMasses,ModifiedSequenceMonoisotopicMasses,PrecursorCharge,PrecursorMz,IsotopeLabelType,FragmentIon,ProductCharge,ProductMz,MoleculeName
            Features,,,#N/A,,,1,500.25,light,Ion [400.2/400.2],1,400.2,
            """;
        skyline.Reports[SkyFileLoader.PeaksReport] = """
            ProteinName,PeptideModifiedSequenceMonoisotopicMasses,PrecursorCharge,PrecursorMz,IsotopeLabelType,ReplicateName,FileName,BestRetentionTime,MinStartTime,MaxEndTime,DetectionQValue,LibraryDotProduct,IsotopeDotProduct,MoleculeName
            Features,,1,500.25,light,rep1,run1.raw,12.5,12.1,12.9,,,,
            """;

        var doc = SkyFileLoader.Load(Sky(), skyline);

        var feature = Assert.Single(doc.Model.Precursors);
        Assert.Equal("500.25", feature.Peptide.ModifiedSequence);
        Assert.Equal(12.9, feature.Peaks["run1.raw"].End);
    }

    [Fact]
    public void AReportSkylineDidNotWriteIsAnError()
    {
        var skyline = new FakeSkyline();
        skyline.Reports.Remove(SkyFileLoader.PeaksReport);
        var ex = Assert.Throws<InvalidOperationException>(() => SkyFileLoader.Load(Sky(), skyline));
        Assert.Equal("Skyline did not write the Glimpse Peaks report.", ex.Message);
    }

    [Fact]
    public void SkylinesErrorReachesTheCallerAndTheReportsAreCleanedUp()
    {
        var before = TempWorkFolders();
        var skyline = new FakeSkyline { Fail = new InvalidOperationException("Error: The file is not a Skyline document.") };
        var ex = Assert.Throws<InvalidOperationException>(() => SkyFileLoader.Load(Sky(), skyline));
        Assert.Equal("Error: The file is not a Skyline document.", ex.Message);
        Assert.Equal(before, TempWorkFolders());
    }

    [Fact]
    public void AMissingDocumentIsNotHandedToSkyline()
    {
        var skyline = new FakeSkyline();
        var missing = Path.Combine(_dir, "missing.sky");
        var error = Assert.Throws<FileNotFoundException>(() => SkyFileLoader.Load(missing, skyline));
        Assert.Equal($"The Skyline document {missing} does not exist.", error.Message);
        Assert.Equal(missing, error.FileName);
        Assert.Empty(skyline.Runs);
    }

    [Fact]
    public void AWorkFolderThatCannotBeRemovedIsLoggedNotAnError()
    {
        var skyline = new FakeSkyline { HoldAFileOpen = true };
        var log = new List<string>();
        try
        {
            var doc = SkyFileLoader.Load(Sky(), skyline, log.Add);

            Assert.Equal(2, doc.Model.Precursors.Count);
            var work = Path.GetDirectoryName(skyline.Batch)!;
            Assert.Contains(log, l => l.StartsWith($"Could not remove {work}: ", StringComparison.Ordinal));
        }
        finally
        {
            skyline.Held?.Dispose();
            if (skyline.Batch is { } batch)
                Directory.Delete(Path.GetDirectoryName(batch)!, recursive: true);
        }
    }

    [Fact]
    public void UnreadableSettingsFallBackToSkylinesDefaults()
    {
        var path = Path.Combine(_dir, "broken.sky");
        File.WriteAllText(path, "<srm_settings");
        var log = new List<string>();
        Assert.Same(DocumentSettings.Default, SkyFileLoader.ReadSettings(path, log.Add));
        Assert.StartsWith("Could not read settings from " + path, Assert.Single(log));
    }

    private static string[] TempWorkFolders()
    {
        var root = Path.Combine(Path.GetTempPath(), "SkylineGlimpse");
        return Directory.Exists(root)
            ? Directory.GetDirectories(root, $"sky-{Environment.ProcessId}-*").Order().ToArray()
            : Array.Empty<string>();
    }

    /// <summary>
    /// The real thing, when a document is named in GLIMPSE_TEST_SKY and Skyline is installed: the reports
    /// Skyline writes read into a document with peaks in every result file.
    /// </summary>
    [Fact]
    public void ReadsARealDocumentWithTheInstalledSkyline()
    {
        var sky = Environment.GetEnvironmentVariable("GLIMPSE_TEST_SKY");
        if (string.IsNullOrEmpty(sky) || !File.Exists(sky) || SkylineAppRunner.Find() is not { } runner)
            return;
        var doc = SkyFileLoader.Load(sky, runner);
        Assert.NotEmpty(doc.Model.Precursors);
        Assert.NotEmpty(doc.Model.ResultFiles);
        Assert.All(doc.Model.ResultFiles, f => Assert.True(doc.Model.HasPeaksFor(f.FileName), f.FileName));
    }
}

public sealed class SkylineAppRunnerTests : IDisposable
{
    private readonly string _programs = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "glimpse-programs-" + Guid.NewGuid().ToString("N"))).FullName;

    public void Dispose() => Directory.Delete(_programs, true);

    [Theory]
    [InlineData("Error: The report Glimpse Peaks does not exist.")]
    [InlineData("\tError: Failure attempting to save the report.")]   // with timestamps
    [InlineData("エラー：レポートが存在しません")]
    [InlineData("错误：报告不存在")]
    public void AnErrorLineIsAFailure(string line) => Assert.True(SkylineAppRunner.IsErrorLine(line));

    [Theory]
    [InlineData("Report Glimpse Peaks exported successfully to C:\\t\\p.parquet.")]
    [InlineData("Opening file...")]
    [InlineData("")]
    [InlineData(@"Report exported successfully to C:\data\Error: notes\out.csv.")]   // only at a line's start
    [InlineData(" Error: indented by a space")]
    public void OtherLinesAreNot(string line) => Assert.False(SkylineAppRunner.IsErrorLine(line));

    [Theory]
    [InlineData(@"C:\Users\jo\Start Menu\Skyline-daily.appref-ms", @"C:\Users\jo\Start Menu\Skyline-daily.appref-ms")]
    [InlineData(@"C:\Users\A&B\Start Menu\S.appref-ms", @"C:\Users\A^&B\Start^ Menu\S.appref-ms")]
    [InlineData(@"C:\a^b&c", @"C:\a^^b^&c")]   // the caret first, or its escapes are doubled
    [InlineData(@"C:\a^b c", @"C:\a^^b^ c")]
    [InlineData(@"^a b", @"^^a^ b")]   // a caret at the very start counts too
    public void PathsAreEscapedForCmd(string path, string escaped) => Assert.Equal(escaped, SkylineAppRunner.EscapeForCmd(path));

    [Fact]
    public void SkylineDailyIsFoundFirstInEitherLayout()
    {
        Assert.Empty(SkylineAppRunner.FindInstallations(_programs));
        Assert.Empty(SkylineAppRunner.FindInstallations(""));

        var release = Path.Combine(Directory.CreateDirectory(Path.Combine(_programs, "MacCoss Lab, UW")).FullName, "Skyline.appref-ms");
        File.WriteAllText(release, "");
        var daily = Path.Combine(Directory.CreateDirectory(Path.Combine(_programs, "Skyline-daily")).FullName, "Skyline-daily.appref-ms");
        File.WriteAllText(daily, "");

        var found = SkylineAppRunner.FindInstallations(_programs);
        Assert.Equal(new[] { new SkylineAppRunner.Installation("Skyline-daily", daily), new SkylineAppRunner.Installation("Skyline", release) }, found);
        Assert.Equal("Skyline-daily", new SkylineAppRunner(found[0]).Description);
    }

    [Fact]
    public void ThePublishersFolderWinsOverTheApplicationsOwn()
    {
        var own = Path.Combine(Directory.CreateDirectory(Path.Combine(_programs, "Skyline")).FullName, "Skyline.appref-ms");
        File.WriteAllText(own, "");
        Assert.Equal(own, SkylineAppRunner.FindInstallations(_programs).Single().ShortcutPath);
        var publisher = Path.Combine(Directory.CreateDirectory(Path.Combine(_programs, "MacCoss Lab, UW")).FullName, "Skyline.appref-ms");
        File.WriteAllText(publisher, "");
        Assert.Equal(publisher, SkylineAppRunner.FindInstallations(_programs).Single().ShortcutPath);
    }

    /// <summary>A "Skyline" that starts and exits at once, never connecting to the argument pipe.</summary>
    private SkylineAppRunner.Installation NeverConnects()
    {
        var script = Path.Combine(_programs, "never-connects.cmd");
        File.WriteAllText(script, "@exit /b 0\r\n");
        return new SkylineAppRunner.Installation("Skyline-test", script);
    }

    [Fact]
    public void ASkylineThatNeverConnectsTimesOut()
    {
        // Releasing the wait by connecting to the pipe itself must not count as Skyline connecting.
        var runner = new SkylineAppRunner(NeverConnects(), TimeSpan.FromMilliseconds(500));
        var error = Assert.Throws<InvalidOperationException>(() => runner.Run(new[] { "--version" }, _ => { }, CancellationToken.None));
        Assert.StartsWith("Skyline-test did not start within", error.Message);
    }

    [Fact]
    public void CancellingWhileSkylineStartsStopsTheWait()
    {
        var runner = new SkylineAppRunner(NeverConnects(), TimeSpan.FromMinutes(1));
        using var cts = new CancellationTokenSource(TimeSpan.FromMilliseconds(300));
        var clock = System.Diagnostics.Stopwatch.StartNew();
        Assert.ThrowsAny<OperationCanceledException>(() => runner.Run(new[] { "--version" }, _ => { }, cts.Token));
        Assert.True(clock.Elapsed < TimeSpan.FromSeconds(20), $"took {clock.Elapsed}");
    }

    /// <summary>
    /// A "Skyline" whose shortcut only writes down the <c>CMD-&lt;guid&gt;</c> it was started with; the test then
    /// plays the rest of Skyline's side of the protocol (<see cref="PlaySkyline"/>).
    /// </summary>
    private (SkylineAppRunner.Installation Installation, string ArgFile) Scripted()
    {
        var argFile = Path.Combine(_programs, "started-with.txt");
        var script = Path.Combine(_programs, "scripted.cmd");
        File.WriteAllText(script, $"@>\"{argFile}\" echo %1\r\n");
        return (new SkylineAppRunner.Installation("Skyline-test", script), argFile);
    }

    /// <summary>
    /// Skyline's side, as SkylineRunner's protocol has it: connect to the input pipe and read the arguments to
    /// its end, then serve the output pipe and print <paramref name="output"/>. Without an output, the output
    /// pipe is never opened. With <paramref name="holdOpen"/>, the output pipe stays open until it is set.
    /// </summary>
    private static Task<List<string>> PlaySkyline(string argFile, string[]? output, ManualResetEventSlim? holdOpen = null) => Task.Run(() =>
    {
        var clock = System.Diagnostics.Stopwatch.StartNew();
        string started;
        while (!File.Exists(argFile) || !(started = ReadShared(argFile).Trim()).StartsWith("CMD-", StringComparison.Ordinal))
        {
            if (clock.Elapsed > TimeSpan.FromSeconds(30))
                throw new TimeoutException("The scripted Skyline was not started.");
            Thread.Sleep(20);
        }
        var suffix = started["CMD".Length..];

        var args = new List<string>();
        using (var input = new System.IO.Pipes.NamedPipeClientStream(".", "SkylineInputPipe" + suffix, System.IO.Pipes.PipeDirection.InOut))
        {
            input.Connect(30_000);
            using var reader = new StreamReader(input);
            while (reader.ReadLine() is { } line)
                args.Add(line);
        }
        if (output is null)
            return args;

        using var server = new System.IO.Pipes.NamedPipeServerStream("SkylineOutputPipe" + suffix);
        server.WaitForConnection();
        using var writer = new StreamWriter(server) { AutoFlush = true };
        foreach (var line in output)
            writer.WriteLine(line);
        holdOpen?.Wait(TimeSpan.FromSeconds(30));
        return args;
    });

    private static string ReadShared(string path)
    {
        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            return new StreamReader(stream).ReadToEnd();
        }
        catch (IOException)
        {
            return "";   // still being written
        }
    }

    [Fact]
    public async Task TheArgumentsGoToSkylineAndItsOutputComesBack()
    {
        var (installation, argFile) = Scripted();
        var skyline = PlaySkyline(argFile, new[] { "Opening file...", "Report Glimpse Peaks exported successfully." });
        var log = new List<string>();

        new SkylineAppRunner(installation, TimeSpan.FromSeconds(30)).Run(new[] { "--in=C:\\a b\\x.sky", "--version" }, log.Add, CancellationToken.None);

        Assert.Equal(new[] { "--sw=512", "--dir=" + Directory.GetCurrentDirectory(), "--in=C:\\a b\\x.sky", "--version" }, await skyline);
        Assert.Equal(new[] { "Skyline-test --in=C:\\a b\\x.sky --version", "Opening file...", "Report Glimpse Peaks exported successfully." }, log);
    }

    [Fact]
    public async Task ErrorLinesSkylinePrintsFailTheRun()
    {
        var (installation, argFile) = Scripted();
        var skyline = PlaySkyline(argFile, new[] { "Opening file...", "Error: The file is not a Skyline document.", "\tError: Failure attempting to save the report.", "Done." });
        var log = new List<string>();

        var error = Assert.Throws<InvalidOperationException>(() =>
            new SkylineAppRunner(installation, TimeSpan.FromSeconds(30)).Run(new[] { "--version" }, log.Add, CancellationToken.None));

        Assert.Equal("Error: The file is not a Skyline document.\r\nError: Failure attempting to save the report.", error.Message);
        Assert.Equal("Done.", log[^1]);   // every line is still logged
        await skyline;
    }

    [Fact]
    public async Task CancellingWhileSkylineRunsStopsReadingItsOutput()
    {
        var (installation, argFile) = Scripted();
        using var holdOpen = new ManualResetEventSlim(false);
        var skyline = PlaySkyline(argFile, new[] { "Opening file..." }, holdOpen);
        using var cts = new CancellationTokenSource();
        var log = new List<string>();
        try
        {
            Assert.ThrowsAny<OperationCanceledException>(() => new SkylineAppRunner(installation, TimeSpan.FromSeconds(30)).Run(
                new[] { "--version" },
                line =>
                {
                    log.Add(line);
                    if (line == "Opening file...")
                        cts.Cancel();   // Skyline is still running: its output pipe is open
                },
                cts.Token));
            // The process stopped is the one on the other end of this command's pipe: here the test itself, which
            // is left alone because it is not a Skyline.
            Assert.Equal(new[] { "Skyline-test --version", "Opening file...", NotStoppingThisProcess() }, log);
        }
        finally
        {
            holdOpen.Set();
        }
        await skyline;
    }

    private static string NotStoppingThisProcess()
    {
        using var self = System.Diagnostics.Process.GetCurrentProcess();
        return $"Not stopping process {Environment.ProcessId} ({self.ProcessName}): it is not Skyline.";
    }

    [Fact]
    public async Task CancellingBeforeSkylineOpensItsOutputPipeStopsTheWait()
    {
        var (installation, argFile) = Scripted();
        var skyline = PlaySkyline(argFile, output: null);   // reads its arguments, then stalls
        using var cts = new CancellationTokenSource();
        _ = skyline.ContinueWith(_ => cts.Cancel(), TaskScheduler.Default);
        var log = new List<string>();
        var clock = System.Diagnostics.Stopwatch.StartNew();

        Assert.ThrowsAny<OperationCanceledException>(() =>
            new SkylineAppRunner(installation, TimeSpan.FromMinutes(1)).Run(new[] { "--version" }, log.Add, cts.Token));

        Assert.True(clock.Elapsed < TimeSpan.FromSeconds(20), $"took {clock.Elapsed}");
        Assert.Equal(new[] { "Skyline-test --version", NotStoppingThisProcess() }, log);
        Assert.Equal(new[] { "--version" }, (await skyline).Skip(2));
    }

    [Fact]
    public async Task ASkylineThatNeverOpensItsOutputPipeIsAnError()
    {
        var (installation, argFile) = Scripted();
        var skyline = PlaySkyline(argFile, output: null);

        var error = Assert.Throws<InvalidOperationException>(() =>
            new SkylineAppRunner(installation, TimeSpan.FromSeconds(3)).Run(new[] { "--version" }, _ => { }, CancellationToken.None));

        Assert.Equal("Skyline-test started but did not open its output pipe.", error.Message);
        Assert.Equal(new[] { "--version" }, (await skyline).Skip(2));
    }
}

public sealed class StandaloneShortcutTests : IDisposable
{
    private readonly string _dir = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "glimpse-lnk-" + Guid.NewGuid().ToString("N"))).FullName;

    public void Dispose() => Directory.Delete(_dir, true);

    /// <summary>The shortcut's own fields, read back with Windows Script Host as Explorer would show them.</summary>
    private static (string Description, string Icon, string WorkingDirectory) ReadLink(string path)
    {
        dynamic shell = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell")!)!;
        try
        {
            dynamic link = shell.CreateShortcut(path);
            return ((string)link.Description, (string)link.IconLocation, (string)link.WorkingDirectory);
        }
        finally
        {
            System.Runtime.InteropServices.Marshal.FinalReleaseComObject(shell);
        }
    }

    private string Exe(string folder)
    {
        var path = Path.Combine(Directory.CreateDirectory(Path.Combine(_dir, folder)).FullName, "SkylineGlimpse.exe");
        File.WriteAllText(path, "");
        return path;
    }

    [Fact]
    public void TheShortcutOpensTheExecutableItWasMadeFor()
    {
        var exe = Exe("build1");
        var shortcut = new StandaloneShortcut(Path.Combine(_dir, "Start Menu"), exe);
        Assert.False(shortcut.Exists);
        Assert.Null(shortcut.ReadTarget());

        var path = shortcut.Create();

        Assert.Equal(Path.Combine(_dir, "Start Menu", "Skyline Glimpse.lnk"), path);
        Assert.True(shortcut.Exists);
        Assert.Equal(exe, shortcut.ReadTarget(), ignoreCase: true);
        var (description, icon, workingDirectory) = ReadLink(path);
        Assert.Equal("Skyline Glimpse: browse raw data, with or without a Skyline document", description);
        Assert.Equal(exe + ",0", icon, ignoreCase: true);
        Assert.Equal(Path.Combine(_dir, "build1"), workingDirectory, ignoreCase: true);
        shortcut.Remove();
        Assert.False(File.Exists(path));
    }

    [Fact]
    public void AnUpdatedSkylineMovesTheShortcutToTheNewBuild()
    {
        var folder = Path.Combine(_dir, "Start Menu");
        var oldExe = Exe("skyl..tion_old");
        var newExe = Exe("skyl..tion_new");
        new StandaloneShortcut(folder, oldExe).Create();
        var log = new List<string>();

        var current = new StandaloneShortcut(folder, newExe);
        Assert.True(current.Refresh(log.Add));

        Assert.Equal(newExe, current.ReadTarget(), ignoreCase: true);
        Assert.Equal("Pointed the Start Menu shortcut at this build: " + newExe, Assert.Single(log));
        Assert.False(current.Refresh(log.Add));   // already pointing here
        Assert.Single(log);
    }

    [Fact]
    public void RefreshNeverCreatesAShortcutTheUserDidNotAskFor()
    {
        var shortcut = new StandaloneShortcut(Path.Combine(_dir, "Start Menu"), Exe("b"));
        Assert.False(shortcut.Refresh());
        Assert.False(shortcut.Exists);
        Assert.False(Directory.Exists(shortcut.Folder));
    }

    [Fact]
    public void AMissingExecutableIsReportedNotLinked()
    {
        var shortcut = new StandaloneShortcut(Path.Combine(_dir, "Start Menu"), Path.Combine(_dir, "nowhere", "SkylineGlimpse.exe"));
        Assert.Throws<FileNotFoundException>(() => shortcut.Create());
        Assert.False(shortcut.Exists);

        // Refresh of an existing shortcut to a build that is gone logs and leaves it.
        var good = new StandaloneShortcut(shortcut.Folder, Exe("b"));
        good.Create();
        var log = new List<string>();
        Assert.False(shortcut.Refresh(log.Add));
        Assert.StartsWith("Could not update the Start Menu shortcut: Could not find ", Assert.Single(log));
        Assert.Equal(good.ExePath, good.ReadTarget(), ignoreCase: true);
    }

    [Fact]
    public void ThisBuildsShortcutGoesWhereSkylinesOwnIs()
    {
        var shortcut = StandaloneShortcut.ForThisBuild();
        Assert.Equal(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), "MacCoss Lab, UW"), shortcut.Folder);
        Assert.Equal(Path.Combine(AppContext.BaseDirectory, "SkylineGlimpse.exe"), shortcut.ExePath);
    }
}
