using Glimpse.Core.Document;
using Glimpse.Skyline;
using Xunit;

namespace Glimpse.Tests;

/// <summary>
/// Skyline names report columns by its UI mode, and refuses a name the mode does not use. The rules are
/// Skyline's own (<c>ColumnResolver</c> indexes each column by its invariant caption in the main window's
/// mode, skipping hidden ones): the list name is <c>ProteinName</c> only in proteomic mode and
/// <c>MoleculeListName</c> otherwise; <c>MoleculeName</c> is hidden in proteomic mode; and small molecule mode
/// hides the protein and peptide sequence columns. Skyline puts itself in mixed mode when it opens a
/// document with both peptides and molecules, which is how a request for <c>ProteinName</c> came to fail.
/// </summary>
public sealed class UiModeColumnTests
{
    /// <summary>The column names each mode refuses, from the attributes on Skyline's entity classes.</summary>
    private static readonly Dictionary<string, string[]> Refused = new()
    {
        ["proteomic"] = new[] { "MoleculeListName", "MoleculeName" },
        ["mixed"] = new[] { "ProteinName" },
        ["small_molecules"] = new[]
        {
            "ProteinName", "ProteinAccession", "ProteinGene", "PeptideSequence",
            "PeptideModifiedSequenceMonoisotopicMasses", "ModifiedSequenceMonoisotopicMasses",
        },
    };

    /// <summary>
    /// A Skyline holding a peptide and a molecule. <paramref name="exportMode"/> is the mode the exports
    /// are resolved in; <paramref name="askedModes"/> are the answers to GetUiMode in turn (null: Skyline
    /// does not answer it), the last one repeating.
    /// </summary>
    private sealed class MixedDocumentSkyline : IDisposable
    {
        private readonly FakeSkylineServer _server;
        private readonly Queue<string?> _askedModes;
        private string? _lastAsked;

        public List<string[]> Exports { get; } = new();
        public List<string> Refusals { get; } = new();
        public string ExportMode { get; set; }
        public string MoleculeName { get; set; } = "feat_1";
        public HashSet<string> AlsoRefused { get; } = new();

        public MixedDocumentSkyline(string exportMode, params string?[] askedModes)
        {
            ExportMode = exportMode;
            _askedModes = new Queue<string?>(askedModes.Length > 0 ? askedModes : new[] { exportMode });
            _server = new FakeSkylineServer(Handle);
        }

        public SkylineConnection Connection => SkylineConnection.FromArguments(new[] { _server.RawName })!;

        private object? Handle(string method, System.Text.Json.JsonElement[] args)
        {
            if (method == "GetUiMode")
            {
                if (_askedModes.Count > 0)
                    _lastAsked = _askedModes.Dequeue();
                return _lastAsked ?? throw new InvalidOperationException("Method not found: GetUiMode");
            }
            Assert.Equal("ExportReportFromDefinition", method);
            var select = args[0].GetProperty("select").EnumerateArray().Select(e => e.GetString()!).ToArray();
            var unknown = select.FirstOrDefault(c => Refused[ExportMode].Contains(c) || AlsoRefused.Contains(c));
            if (unknown is not null)
            {
                Refusals.Add(unknown);
                // Skyline's own wording (ColumnResolver.UnresolvedColumnsException).
                throw new InvalidOperationException($"Unknown column '{unknown}'. Did you mean: 'ProductCharge'?");
            }
            Exports.Add(select);
            var path = args[1].GetString()!;
            var peptide = new Dictionary<string, string>
            {
                ["ProteinName"] = "P1", ["MoleculeListName"] = "P1", ["PeptideSequence"] = "AAK",
                ["PeptideModifiedSequenceMonoisotopicMasses"] = "AAK", ["ModifiedSequenceMonoisotopicMasses"] = "AAK",
                ["MoleculeName"] = "C12H24N4O4", ["PrecursorCharge"] = "2", ["PrecursorMz"] = "145.1",
                ["IsotopeLabelType"] = "light", ["FragmentIon"] = "y1", ["ProductCharge"] = "1", ["ProductMz"] = "147.1",
                ["ReplicateName"] = "rep1", ["BestRetentionTime"] = "7", ["MinStartTime"] = "6.5", ["MaxEndTime"] = "7.5",
            };
            var molecule = new Dictionary<string, string>
            {
                ["ProteinName"] = "Features", ["MoleculeListName"] = "Features", ["PeptideSequence"] = "#N/A",
                ["MoleculeName"] = MoleculeName, ["PrecursorCharge"] = "1", ["PrecursorMz"] = "500.25",
                ["IsotopeLabelType"] = "light", ["FragmentIon"] = "Ion [400.2/400.2]", ["ProductCharge"] = "1", ["ProductMz"] = "400.2",
                ["ReplicateName"] = "rep1", ["BestRetentionTime"] = "12.5", ["MinStartTime"] = "12.1", ["MaxEndTime"] = "12.9",
            };
            ReportFiles.Write(path, select, new[] { peptide, molecule }
                .Select(row => select.Select(c => row.TryGetValue(c, out var v) ? v : "").ToArray()).ToArray());
            return new { file_path = path };
        }

        public void Dispose() => _server.Dispose();
    }

    private static readonly ResultFileInfo[] Files = { new("run1.raw", null, "rep1") };

    private static DocumentModel LoadWithPeaks(MixedDocumentSkyline skyline, List<string>? log = null)
    {
        var model = SkylineDocumentLoader.LoadTargets(skyline.Connection, null, Files, log is null ? null : log.Add);
        Assert.Equal(2, SkylineDocumentLoader.LoadPeaks(skyline.Connection, model, Files[0], log is null ? null : log.Add));
        return model;
    }

    /// <summary>What was reported: a mixed document read while Skyline is in mixed mode.</summary>
    [Fact]
    public void AMixedDocumentLoadsInMixedMode()
    {
        using var skyline = new MixedDocumentSkyline("mixed");
        var model = LoadWithPeaks(skyline);

        Assert.Empty(skyline.Refusals);
        Assert.Equal(new[] { "P1", "Features" }, model.Proteins.Select(p => p.Name));
        Assert.Equal(new[] { "AAK", "feat_1" }, model.Peptides.Select(p => p.ModifiedSequence));
        Assert.Equal(new[] { false, true }, model.Peptides.Select(p => p.IsMolecule));
        Assert.Equal("AAK", model.Peptides[0].Sequence);
        Assert.Equal(7.0, model.Precursors[0].Peaks["run1.raw"].Apex);
        Assert.Equal(12.5, model.Precursors[1].Peaks["run1.raw"].Apex);
        // One transition report, with the names asked for at once: outside proteomic mode Skyline shows molecules.
        Assert.Equal(2, skyline.Exports.Count);
        Assert.Equal("MoleculeListName", skyline.Exports[0][0]);
        Assert.Contains("MoleculeName", skyline.Exports[0]);
    }

    [Fact]
    public void InSmallMoleculeModeEveryTargetIsReadAsAMolecule()
    {
        using var skyline = new MixedDocumentSkyline("small_molecules");
        var model = LoadWithPeaks(skyline);

        Assert.Empty(skyline.Refusals);
        Assert.Equal(new[] { "P1", "Features" }, model.Proteins.Select(p => p.Name));
        // The mode hides peptide sequences, so the peptide is known by its molecule name.
        Assert.Equal(new[] { "C12H24N4O4", "feat_1" }, model.Peptides.Select(p => p.ModifiedSequence));
        Assert.All(model.Peptides, p => Assert.True(p.IsMolecule));
        Assert.Equal(12.5, model.Precursors[1].Peaks["run1.raw"].Apex);
    }

    [Fact]
    public void InProteomicModeMoleculesAreNamedByPrecursorMzAndSaySo()
    {
        using var skyline = new MixedDocumentSkyline("proteomic");
        var log = new List<string>();
        var model = LoadWithPeaks(skyline, log);

        Assert.Empty(skyline.Refusals);
        Assert.Equal(new[] { "AAK", "500.25" }, model.Peptides.Select(p => p.ModifiedSequence));
        Assert.Equal(12.5, model.Precursors[1].Peaks["run1.raw"].Apex);
        Assert.Contains(log, l => l.Contains("proteomic mode", StringComparison.Ordinal) && l.Contains("mixed mode", StringComparison.Ordinal));
        // Proteomic mode needs nothing new for a peptide document: the same two reports as before.
        Assert.Equal("ProteinName", skyline.Exports[0][0]);
        Assert.DoesNotContain("MoleculeName", skyline.Exports[0]);
    }

    /// <summary>
    /// A feature Skyline knows only by its m/z has no molecule name, and was named by its precursor m/z
    /// already; its peak is found the same way.
    /// </summary>
    [Fact]
    public void AnUnnamedFeaturesPeakIsFoundByItsPrecursorMz()
    {
        using var skyline = new MixedDocumentSkyline("mixed") { MoleculeName = "" };
        var model = LoadWithPeaks(skyline);
        Assert.Equal("500.25", model.Peptides[1].ModifiedSequence);
        Assert.Equal(12.9, model.Precursors[1].Peaks["run1.raw"].End);
    }

    /// <summary>A Skyline that cannot be asked its mode: the column it refuses says which names to use.</summary>
    [Fact]
    public void ARefusedListColumnIsAskedForUnderItsOtherName()
    {
        using var skyline = new MixedDocumentSkyline("mixed", new string?[] { null });
        var model = LoadWithPeaks(skyline);

        Assert.Equal(new[] { "ProteinName", "ProteinName" }, skyline.Refusals);   // once per report
        Assert.Equal(new[] { "AAK", "feat_1" }, model.Peptides.Select(p => p.ModifiedSequence));
        Assert.Equal(12.5, model.Precursors[1].Peaks["run1.raw"].Apex);
    }

    /// <summary>The mode switched between asking and exporting (the user clicked the mode button).</summary>
    [Fact]
    public void AModeSwitchedMidwayIsAskedAgain()
    {
        using var skyline = new MixedDocumentSkyline("mixed", "proteomic", "mixed");
        var model = LoadWithPeaks(skyline);

        Assert.Equal(new[] { "ProteinName" }, skyline.Refusals);
        Assert.Equal(new[] { "AAK", "feat_1" }, model.Peptides.Select(p => p.ModifiedSequence));
    }

    /// <summary>A column a mode really does not have is still an error, not an endless retry.</summary>
    [Fact]
    public void AColumnNoModeKnowsIsStillAnError()
    {
        using var skyline = new MixedDocumentSkyline("mixed");
        skyline.AlsoRefused.Add("PrecursorMz");
        var error = Assert.ThrowsAny<Exception>(() => SkylineDocumentLoader.LoadTargets(skyline.Connection, null, Files));
        Assert.Contains("Unknown column 'PrecursorMz'", error.Message);
        Assert.Single(skyline.Refusals);
    }

    [Fact]
    public void TheModeIsReadFromSkylinesOwnNames()
    {
        Assert.Equal(SkylineUiMode.Proteomic, SkylineUiModes.Parse("proteomic"));
        Assert.Equal(SkylineUiMode.Mixed, SkylineUiModes.Parse("mixed"));
        Assert.Equal(SkylineUiMode.SmallMolecules, SkylineUiModes.Parse("small_molecules"));
        Assert.Null(SkylineUiModes.Parse("none"));     // no main window yet
        Assert.Null(SkylineUiModes.Parse(null));
        Assert.Null(SkylineUiModes.Parse(""));
    }

    /// <summary>Literal names, not the builder's own lists: comparing those with themselves proves nothing.</summary>
    [Fact]
    public void TheColumnsAreSkylinesNamesInEachMode()
    {
        Assert.Equal(new[]
        {
            "ProteinName", "ProteinAccession", "ProteinGene",
            "PeptideSequence", "PeptideModifiedSequenceMonoisotopicMasses",
            "ModifiedSequenceMonoisotopicMasses", "PrecursorCharge", "PrecursorMz", "IsotopeLabelType",
            "FragmentIon", "ProductCharge", "ProductMz",
        }, DocumentModelBuilder.TransitionColumnsFor(SkylineUiMode.Proteomic));
        Assert.Equal(new[]
        {
            "MoleculeListName", "ProteinAccession", "ProteinGene",
            "PeptideSequence", "PeptideModifiedSequenceMonoisotopicMasses",
            "ModifiedSequenceMonoisotopicMasses", "PrecursorCharge", "PrecursorMz", "IsotopeLabelType",
            "FragmentIon", "ProductCharge", "ProductMz", "MoleculeName",
        }, DocumentModelBuilder.TransitionColumnsFor(SkylineUiMode.Mixed));
        Assert.Equal(new[]
        {
            "MoleculeListName", "PrecursorCharge", "PrecursorMz", "IsotopeLabelType",
            "FragmentIon", "ProductCharge", "ProductMz", "MoleculeName",
        }, DocumentModelBuilder.TransitionColumnsFor(SkylineUiMode.SmallMolecules));

        Assert.Equal(new[]
        {
            "ProteinName", "PeptideModifiedSequenceMonoisotopicMasses", "PrecursorCharge", "IsotopeLabelType",
            "ReplicateName", "BestRetentionTime", "MinStartTime", "MaxEndTime",
            "DetectionQValue", "LibraryDotProduct", "IsotopeDotProduct",
        }, DocumentModelBuilder.PeakColumnsFor(SkylineUiMode.Proteomic, molecules: false));
        Assert.Equal(new[]
        {
            "ProteinName", "PeptideModifiedSequenceMonoisotopicMasses", "PrecursorCharge", "IsotopeLabelType",
            "ReplicateName", "BestRetentionTime", "MinStartTime", "MaxEndTime",
            "DetectionQValue", "LibraryDotProduct", "IsotopeDotProduct", "PrecursorMz",
        }, DocumentModelBuilder.PeakColumnsFor(SkylineUiMode.Proteomic, molecules: true));
        Assert.Equal(new[]
        {
            "MoleculeListName", "PeptideModifiedSequenceMonoisotopicMasses", "PrecursorCharge", "IsotopeLabelType",
            "ReplicateName", "BestRetentionTime", "MinStartTime", "MaxEndTime",
            "DetectionQValue", "LibraryDotProduct", "IsotopeDotProduct", "MoleculeName", "PrecursorMz",
        }, DocumentModelBuilder.PeakColumnsFor(SkylineUiMode.Mixed, molecules: true));
        Assert.Equal(new[]
        {
            "MoleculeListName", "PrecursorCharge", "IsotopeLabelType",
            "ReplicateName", "BestRetentionTime", "MinStartTime", "MaxEndTime",
            "DetectionQValue", "LibraryDotProduct", "IsotopeDotProduct", "MoleculeName", "PrecursorMz",
        }, DocumentModelBuilder.PeakColumnsFor(SkylineUiMode.SmallMolecules, molecules: true));
    }

    /// <summary>A report headed the way a non-proteomic mode heads it, as a closed document's can be.</summary>
    [Fact]
    public void AMoleculeListNameHeaderIsTheListName()
    {
        var table = CsvTable.Read(new StringReader(
            "MoleculeListName,PrecursorCharge,PrecursorMz,IsotopeLabelType,FragmentIon,ProductCharge,ProductMz,MoleculeName\n"
            + "Features,1,500.25,light,Ion,1,400.2,feat_1\n"));
        var target = Assert.Single(DocumentModelBuilder.Build(null, table, null).Peptides);
        Assert.Equal("Features", target.Protein.Name);
        Assert.Equal("feat_1", target.ModifiedSequence);
        Assert.True(target.IsMolecule);
    }
}
