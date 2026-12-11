using Glimpse.Core.Assignment;
using Glimpse.Core.Document;
using Glimpse.Skyline;
using Xunit;

namespace Glimpse.Tests;

/// <summary>
/// Targets that are not peptides: small molecules, or features known only by their m/z. The report rows
/// are the ones Skyline-daily 26.1.1.340 wrote for a document made from a molecule transition list.
/// </summary>
public sealed class MoleculeDocumentTests : IDisposable
{
    private const string Header =
        "ProteinName,ProteinAccession,ProteinGene,PeptideSequence,PeptideModifiedSequenceMonoisotopicMasses,"
        + "ModifiedSequenceMonoisotopicMasses,PrecursorCharge,PrecursorMz,IsotopeLabelType,FragmentIon,ProductCharge,ProductMz";

    private static readonly string[] Rows =
    {
        "Features,,,#N/A,,,2,500.25,light,Ion [400.200549/400.200549],1,400.2",
        "Features,,,#N/A,,,2,500.25,light,Ion [300.100549/300.100549],1,300.1",
        "Features,,,#N/A,,,2,500.25,light,Ion [410.200549/410.200549],1,410.2",
        "Features,,,#N/A,,,2,500.25,light,Ion [310.100549/310.100549],1,310.1",
        "Features,,,#N/A,,,3,620.33,light,Ion [333.100549/333.100549],1,333.1",
        "Features,,,#N/A,,,2,700.4,light,Ion [350.100549/350.100549],1,350.1",
    };

    private static readonly string[] Names = { "feat_1", "feat_1", "feat_2", "feat_2", "feat_3", "feat_4" };

    private static CsvTable Unnamed() => CsvTable.Read(new StringReader(Header + "\n" + string.Join("\n", Rows) + "\n"));

    private static CsvTable Named() => CsvTable.Read(new StringReader(
        Header + ",MoleculeName\n" + string.Join("\n", Rows.Select((r, i) => r + "," + Names[i])) + "\n"));

    private readonly string _dir = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "glimpse-mol-" + Guid.NewGuid().ToString("N"))).FullName;

    public void Dispose() => Directory.Delete(_dir, true);

    [Fact]
    public void EachFeatureIsItsOwnTargetUnderItsName()
    {
        var model = DocumentModelBuilder.Build(null, Named(), null);
        Assert.Equal("Features", Assert.Single(model.Proteins).Name);
        Assert.Equal(new[] { "feat_1", "feat_2", "feat_3", "feat_4" }, model.Peptides.Select(p => p.ModifiedSequence));
        Assert.All(model.Peptides, p => Assert.True(p.IsMolecule));
        Assert.All(model.Peptides, p => Assert.Equal("", p.Sequence));
        Assert.Equal(new[] { 2, 2, 1, 1 }, model.Precursors.Select(p => p.Transitions.Count));
        Assert.Equal(new[] { 500.25, 500.25, 620.33, 700.4 }, model.Precursors.Select(p => p.Mz));
        Assert.Equal("feat_2", model.Precursors[1].ModifiedSequence);
        // The locators Skyline gave these same targets.
        Assert.Equal("Molecule:/Features/feat_1", model.Peptides[0].Locator);
        Assert.Equal("Precursor:/Features/feat_3/light+++", model.Precursors[2].Locator);
    }

    [Fact]
    public void WithoutNamesFeaturesAreToldApartByPrecursorMz()
    {
        var model = DocumentModelBuilder.Build(null, Unnamed(), null);
        Assert.Equal(new[] { "500.25", "620.33", "700.4" }, model.Peptides.Select(p => p.ModifiedSequence));
        Assert.All(model.Peptides, p => Assert.True(p.IsMolecule));
    }

    [Fact]
    public void APeptideIsNotAMolecule()
    {
        var csv = Header + ",MoleculeName\nP1,,,AAK,AAK,AAK,2,145.1,light,y1,1,147.1,C12H24N4O4\n";
        var table = CsvTable.Read(new StringReader(csv));
        var peptide = Assert.Single(DocumentModelBuilder.Build(null, table, null).Peptides);
        Assert.False(peptide.IsMolecule);
        Assert.Equal("AAK", peptide.Sequence);
        Assert.Equal("AAK", peptide.ModifiedSequence);
        Assert.False(DocumentModelBuilder.NeedsMoleculeNames(table));
    }

    [Fact]
    public void NamesAreNeededOnlyWhenATargetHasNoSequenceAndTheReportNoNames()
    {
        Assert.True(DocumentModelBuilder.NeedsMoleculeNames(Unnamed()));
        Assert.False(DocumentModelBuilder.NeedsMoleculeNames(Named()));
        Assert.False(DocumentModelBuilder.NeedsMoleculeNames(CsvTable.Read(new StringReader(
            Header + "\nP1,,,AAK,AAK,AAK,2,145.1,light,y1,1,147.1\nP1,,,AAR,,,2,159.1,light,y1,1,175.1\n"))));
        // An empty sequence cell (a null in a Parquet report) is no sequence either.
        Assert.True(DocumentModelBuilder.NeedsMoleculeNames(CsvTable.Read(new StringReader(
            Header + "\nFeatures,,,,,,2,500.25,light,Ion,1,400.2\n"))));
    }

    [Fact]
    public void OneTargetWithoutASequenceAmongPeptidesIsEnoughToNeedNames()
    {
        Assert.True(DocumentModelBuilder.NeedsMoleculeNames(CsvTable.Read(new StringReader(
            Header + "\nP1,,,AAK,AAK,AAK,2,145.1,light,y1,1,147.1\nFeatures,,,#N/A,,,2,500.25,light,Ion,1,400.2\n"))));
        // The name column is found wherever it is, the first column included.
        Assert.False(DocumentModelBuilder.NeedsMoleculeNames(CsvTable.Read(new StringReader(
            "MoleculeName," + Header + "\nfeat_1,Features,,,#N/A,,,2,500.25,light,Ion,1,400.2\n"))));
    }

    [Fact]
    public void AnUnnamedFeaturesMzIsWrittenToFourDecimals()
    {
        var table = CsvTable.Read(new StringReader(Header + "\nFeatures,,,#N/A,,,2,620.333349,light,Ion,1,400.2\n"));
        Assert.Equal("620.3333", Assert.Single(DocumentModelBuilder.Build(null, table, null).Peptides).ModifiedSequence);
    }

    /// <summary>A peak row that names a peptide by its sequence is that peptide's, whatever its molecule name.</summary>
    [Fact]
    public void APeptidesPeakIsFoundBySequenceNotByMoleculeName()
    {
        var model = DocumentModelBuilder.Build(null, CsvTable.Read(new StringReader(
            Header + "\nP1,,,AAK,AAK,AAK,2,145.1,light,y1,1,147.1\n")), null);
        var peaks = CsvTable.Read(new StringReader(
            "ProteinName,PeptideSequence,PrecursorCharge,ReplicateName,BestRetentionTime,MinStartTime,MaxEndTime,MoleculeName\n"
            + "P1,AAK,2,rep1,7,6.5,7.5,C12H24N4O4\n"));
        Assert.Equal(1, DocumentModelBuilder.ApplyPeaks(model, peaks, "run1.raw"));
        Assert.Equal(7.0, model.Precursors[0].Peaks["run1.raw"].Apex);
    }

    [Fact]
    public void TheColumnListsAddTheMoleculeNameLast()
    {
        Assert.Equal(13, DocumentModelBuilder.MoleculeTransitionColumns.Length);
        Assert.Equal("MoleculeName", DocumentModelBuilder.MoleculeTransitionColumns[12]);
        Assert.Equal("ProteinName", DocumentModelBuilder.MoleculeTransitionColumns[0]);
        Assert.Equal(12, DocumentModelBuilder.MoleculePeakColumns.Length);
        Assert.Equal("MoleculeName", DocumentModelBuilder.MoleculePeakColumns[11]);
        Assert.Equal("IsotopeDotProduct", DocumentModelBuilder.MoleculePeakColumns[10]);
    }

    [Fact]
    public void PeaksFindAFeatureByItsName()
    {
        var model = DocumentModelBuilder.Build(null, Named(), null);
        var peaks = CsvTable.Read(new StringReader(
            "ProteinName,PeptideModifiedSequenceMonoisotopicMasses,PrecursorCharge,IsotopeLabelType,ReplicateName,BestRetentionTime,MinStartTime,MaxEndTime,"
            + "DetectionQValue,LibraryDotProduct,IsotopeDotProduct,MoleculeName\n"
            + "Features,,2,light,rep1,12.5,12.1,12.9,,,,feat_2\n"
            + "Features,,3,light,rep1,30,29.5,30.5,,,,feat_3\n"));
        Assert.Equal(2, DocumentModelBuilder.ApplyPeaks(model, peaks, "run1.raw"));
        Assert.Empty(model.Precursors[0].Peaks);
        Assert.Equal(12.5, model.Precursors[1].Peaks["run1.raw"].Apex);
        Assert.Equal(30.5, model.Precursors[2].Peaks["run1.raw"].End);
    }

    [Fact]
    public void AListWithoutANameIsShownAsSuch()
    {
        Assert.Equal("(no name)", new DocProtein("", null, null, null).DisplayName);
        Assert.Equal("(no name)", new DocProtein("  ", null, null, null).DisplayName);
        Assert.Equal("Features", new DocProtein("Features", null, null, null).DisplayName);
    }

    /// <summary>A molecule named like a peptide of its own m/z is still labeled only with its document ions.</summary>
    [Fact]
    public void AMoleculeIsNeverFragmentedAsAPeptide()
    {
        DocPrecursor Target(bool molecule)
        {
            var protein = new DocProtein("Features", null, null, null);
            var peptide = new DocPeptide(protein, molecule ? "" : "PEPTIDE", "PEPTIDE", null, molecule);
            var precursor = new DocPrecursor(peptide, "PEPTIDE", 2, 400.68726, "light", null);
            precursor.Transitions.Add(new DocTransition("Ion [300.1/300.1]", 1, 300.1));
            return precursor;
        }
        var options = LabelOptions.Default with { Source = LabelSource.AllIons };
        var ions = SpectrumAnnotator.IonsFor(new PrecursorAnnotation(Target(true)), 2, options, DocumentSettings.Default, null);
        Assert.Equal(300.1, Assert.Single(ions).Mz);
        Assert.True(SpectrumAnnotator.IonsFor(new PrecursorAnnotation(Target(false)), 2, options, DocumentSettings.Default, null).Count > 5);
    }

    /// <summary>The live path asks again, with the names, only for a document that has such targets.</summary>
    [Theory]
    [InlineData(true, 2)]
    [InlineData(false, 1)]
    public void TheLiveLoaderAsksForNamesWhenTargetsHaveNoSequence(bool molecules, int exports)
    {
        var asked = new List<string[]>();
        using var server = new FakeSkylineServer((method, args) =>
        {
            Assert.Equal("ExportReportFromDefinition", method);
            var select = args[0].GetProperty("select").EnumerateArray().Select(e => e.GetString()!).ToArray();
            asked.Add(select);
            var path = args[1].GetString()!;
            var values = new Dictionary<string, string>
            {
                ["ProteinName"] = "Features", ["PeptideSequence"] = molecules ? "#N/A" : "AAK",
                ["PeptideModifiedSequenceMonoisotopicMasses"] = molecules ? "" : "AAK",
                ["PrecursorCharge"] = "2", ["PrecursorMz"] = "500.25", ["IsotopeLabelType"] = "light",
                ["FragmentIon"] = "Ion", ["ProductCharge"] = "1", ["ProductMz"] = "400.2", ["MoleculeName"] = "feat_1",
                ["ReplicateName"] = "rep1", ["BestRetentionTime"] = "5", ["MinStartTime"] = "4.5", ["MaxEndTime"] = "5.5",
            };
            ReportFiles.Write(path, select, new[] { select.Select(c => values.TryGetValue(c, out var v) ? v : "").ToArray() });
            return new { file_path = path };
        });
        var skyline = SkylineConnection.FromArguments(new[] { server.RawName })!;
        var files = new[] { new ResultFileInfo("run1.raw", null, "rep1") };
        var model = SkylineDocumentLoader.LoadTargets(skyline, null, files);

        Assert.Equal(exports, asked.Count);
        Assert.DoesNotContain("MoleculeName", asked[0]);
        Assert.Equal(molecules ? "feat_1" : "AAK", Assert.Single(model.Peptides).ModifiedSequence);
        if (molecules)
            Assert.Equal("MoleculeName", asked[1][^1]);

        Assert.Equal(1, SkylineDocumentLoader.LoadPeaks(skyline, model, files[0]));
        Assert.Equal(molecules, asked[^1].Contains("MoleculeName"));
        Assert.Equal(5.0, model.Precursors[0].Peaks["run1.raw"].Apex);
    }
}
