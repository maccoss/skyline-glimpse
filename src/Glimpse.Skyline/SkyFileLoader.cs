#nullable enable

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using Glimpse.Core.Document;

namespace Glimpse.Skyline;

/// <summary>A Skyline document read from its .sky file: targets, result files with every file's peaks, and settings.</summary>
public sealed record SkyFileDocument(DocumentModel Model, DocumentSettings Settings, int PeakCount);

/// <summary>
/// Reads a .sky file that no Skyline has open, by running the installed Skyline with no window
/// (<see cref="SkylineAppRunner"/>) to export the same three reports the live connection asks for
/// (<see cref="SkylineDocumentLoader"/>): result files, transitions, and peaks. Skyline itself reads the
/// document, so the targets, m/z values and peak boundaries are exactly the ones the Tools menu path gets.
/// </summary>
/// <remarks>
/// <para>One Skyline start for all three reports: a <c>--batch-commands</c> file runs each line like its
/// own command line, and the document opened by the first stays open for the rest.</para>
/// <para>The command line has no inline report definitions, so the reports are written as a .skyr whose
/// columns are the property paths Skyline's JSON API resolves Glimpse's column names to. No locator
/// columns (CLAUDE.md, Reports): the precursors are named by the name columns, as on the live path. Unlike
/// there, the peak report covers every replicate at once and names each row's file: Glimpse picks the row
/// source itself, so asking for the file does not drop the report to transition level, and one report
/// costs one walk over the document instead of one per replicate.</para>
/// <para><c>--report-add</c> adds the three reports to the user's Skyline report list (a program setting),
/// as Skyline-PRISM's headless export does. The document is never saved.</para>
/// </remarks>
public static class SkyFileLoader
{
    public const string FilesReport = "Glimpse Files";
    public const string TransitionsReport = "Glimpse Transitions";
    public const string PeaksReport = "Glimpse Peaks";

    /// <summary>The three reports as a Skyline report definition file (.skyr).</summary>
    public const string ReportDefinitions = """
        <?xml version="1.0" encoding="utf-8"?>
        <views>
          <view name="Glimpse Files" rowsource="pwiz.Skyline.Model.Databinding.Entities.Replicate" sublist="Files!*">
            <column name="Name" />
            <column name="Files!*.FileName" />
            <column name="Files!*.FilePath" />
          </view>
          <view name="Glimpse Transitions" rowsource="pwiz.Skyline.Model.Databinding.Entities.Transition">
            <column name="Precursor.Peptide.Protein.Name" />
            <column name="Precursor.Peptide.Protein.Accession" />
            <column name="Precursor.Peptide.Protein.Gene" />
            <column name="Precursor.Peptide.Sequence" />
            <column name="Precursor.Peptide.ModifiedSequence.MonoisotopicMasses" />
            <column name="Precursor.ModifiedSequence.MonoisotopicMasses" />
            <column name="Precursor.Charge" />
            <column name="Precursor.Mz" />
            <column name="Precursor.IsotopeLabelType" />
            <column name="FragmentIon" />
            <column name="ProductCharge" />
            <column name="ProductMz" />
            <column name="Precursor.Peptide.MoleculeName" />
          </view>
          <view name="Glimpse Peaks" rowsource="pwiz.Skyline.Model.Databinding.Entities.Precursor" sublist="Results!*">
            <column name="Peptide.Protein.Name" />
            <column name="Peptide.ModifiedSequence.MonoisotopicMasses" />
            <column name="Charge" />
            <column name="Mz" />
            <column name="IsotopeLabelType" />
            <column name="Results!*.Value.PeptideResult.ResultFile.Replicate.Name" />
            <column name="Results!*.Value.PeptideResult.ResultFile.FileName" />
            <column name="Results!*.Value.BestRetentionTime" />
            <column name="Results!*.Value.MinStartTime" />
            <column name="Results!*.Value.MaxEndTime" />
            <column name="Results!*.Value.DetectionQValue" />
            <column name="Results!*.Value.LibraryDotProduct" />
            <column name="Results!*.Value.IsotopeDotProduct" />
            <column name="Peptide.MoleculeName" />
          </view>
        </views>
        """;

    /// <summary>
    /// The <c>--batch-commands</c> lines: open the document and add the reports, then export each. Parquet,
    /// chosen by the extension (there is no <c>--report-format=parquet</c>); invariant numbers.
    /// </summary>
    public static IReadOnlyList<string> BatchLines(string skyPath, string skyrPath, string filesReport, string transitionsReport, string peaksReport) => new[]
    {
        Line("--in=" + skyPath, "--report-add=" + skyrPath, "--report-conflict-resolution=overwrite",
            "--report-name=" + FilesReport, "--report-file=" + filesReport, "--report-invariant"),
        Line("--report-name=" + TransitionsReport, "--report-file=" + transitionsReport, "--report-invariant"),
        Line("--report-name=" + PeaksReport, "--report-file=" + peaksReport, "--report-invariant"),
    };

    /// <summary>
    /// One batch line, each argument quoted the way Skyline's <c>CommandLine.ParseArgs</c> reads it: inside
    /// double quotes, a quote doubled.
    /// </summary>
    internal static string Line(params string[] args) =>
        string.Join(" ", args.Select(a => "\"" + a.Replace("\"", "\"\"") + "\""));

    /// <summary>Read <paramref name="skyPath"/> with Skyline run by <paramref name="runner"/>.</summary>
    /// <exception cref="FileNotFoundException">The document does not exist.</exception>
    /// <exception cref="InvalidOperationException">Skyline reported an error, or wrote no reports.</exception>
    public static SkyFileDocument Load(string skyPath, ISkylineCommandRunner runner, Action<string>? log = null, CancellationToken cancellationToken = default)
    {
        skyPath = Path.GetFullPath(skyPath);
        if (!File.Exists(skyPath))
            throw new FileNotFoundException($"The Skyline document {skyPath} does not exist.", skyPath);
        var work = Path.Combine(Path.GetTempPath(), "SkylineGlimpse", $"sky-{Environment.ProcessId}-{Guid.NewGuid():N}");
        Directory.CreateDirectory(work);
        try
        {
            var skyr = Path.Combine(work, "Glimpse.skyr");
            File.WriteAllText(skyr, ReportDefinitions);
            string filesPath = Path.Combine(work, "files.parquet"),
                transitionsPath = Path.Combine(work, "transitions.parquet"),
                peaksPath = Path.Combine(work, "peaks.parquet"),
                batch = Path.Combine(work, "glimpse.batch");
            File.WriteAllLines(batch, BatchLines(skyPath, skyr, filesPath, transitionsPath, peaksPath));

            var clock = Stopwatch.StartNew();
            runner.Run(new[] { "--batch-commands=" + batch }, line => log?.Invoke("  " + line), cancellationToken);
            log?.Invoke($"{runner.Description} exported the reports of {Path.GetFileName(skyPath)} in {clock.Elapsed.TotalSeconds:0.0} s");

            var files = SkylineDocumentLoader.ResolvePaths(DocumentModelBuilder.ReadResultFiles(Report(filesPath, FilesReport)), skyPath);
            var model = DocumentModelBuilder.Build(skyPath, Report(transitionsPath, TransitionsReport), null).WithResultFiles(files);
            var peaks = DocumentModelBuilder.ApplyPeaks(model, Report(peaksPath, PeaksReport));
            log?.Invoke($"Read {model.Precursors.Count:N0} precursors, {files.Count:N0} result files and {peaks:N0} peaks "
                + $"from {Path.GetFileName(skyPath)} in {clock.Elapsed.TotalSeconds:0.0} s");
            return new SkyFileDocument(model, ReadSettings(skyPath, log), peaks);
        }
        finally
        {
            try
            {
                Directory.Delete(work, recursive: true);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                log?.Invoke($"Could not remove {work}: {ex.Message}");
            }
        }
    }

    private static CsvTable Report(string path, string name) =>
        File.Exists(path)
            ? SkylineDocumentLoader.ReadReport(path)
            : throw new InvalidOperationException($"Skyline did not write the {name} report.");

    /// <summary>The document's settings from the .sky file; Skyline's defaults when it cannot be read.</summary>
    internal static DocumentSettings ReadSettings(string skyPath, Action<string>? log)
    {
        try
        {
            return DocumentSettings.Parse(File.ReadAllText(skyPath));
        }
        catch (Exception ex)
        {
            log?.Invoke($"Could not read settings from {skyPath}: {ex.Message}");
            return DocumentSettings.Default;
        }
    }
}
