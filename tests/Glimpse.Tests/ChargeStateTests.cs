using Glimpse.Core.Assignment;
using Glimpse.Core.Data;
using Glimpse.Core.Document;
using Glimpse.Core.Scans;
using Glimpse.Features;
using Xunit;

namespace Glimpse.Tests;

/// <summary>Persistent peptide-like MS1 features by charge state, assigned to a document peptide or not.</summary>
public sealed class ChargeStateTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("glimpse-charge").FullName;

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    /// <summary>
    /// Four MS1 scans (1.0 to 1.3 min, 10 ms each): a 2+ envelope (500.0, 500.5, 501.0) in all four, most intense
    /// in the third (1.2 min); a 1+ envelope at 700 in the first three; a 3+ one at 800 in the first only (not
    /// persistent). Hardklör's intensity is the sum of the envelope's peaks (the test finder).
    /// </summary>
    private static FakeSource Run(float injectionMs = 10f, MassAnalyzer analyzer = MassAnalyzer.Unknown)
    {
        var source = new FakeSource();
        var scale = new[] { 1.0, 2, 4, 3 };
        for (var s = 0; s < 4; s++)
        {
            var mz = new List<double> { 500.0, 500.5, 501.0 };
            var intensity = new List<double> { 100 * scale[s], 50 * scale[s], 25 * scale[s] };
            if (s < 3) { mz.Add(700); intensity.Add(40); }
            if (s == 0) { mz.Add(800); intensity.Add(1000); }
            source.Ms1(1 + s * 0.1, mz.ToArray(), intensity.ToArray(), s == 3 ? injectionMs : 10f, analyzer);
        }
        return source;
    }

    private static PatternEnvelopeFinder Finder() => new((500.0, 2, 3), (700, 1, 1), (800, 3, 1));

    /// <summary>Search the run and, with a document, measure its signals in the same pass.</summary>
    private static (PeptideLikeSignal Signal, DocumentSignals? Document, ScanIndex Index) Search(IMsDataSource source, DocumentModel? document = null)
    {
        using var observer = new PeptideLikeObserver(Finder(), workers: 2);
        var doc = document is null ? null : new DocumentSignalObserver(document, "run1.raw", DocumentSettings.Default);
        var observers = doc is null ? new IScanObserver[] { observer } : new IScanObserver[] { observer, doc };
        var index = ScanIndexBuilder.Build(source, false, observers);
        Assert.True(observer.Completion.Wait(TimeSpan.FromSeconds(30)));
        return (observer.Completion.Result, doc?.Result, index);
    }

    /// <summary>A document with AAAK 2+ at 500.0 integrated from <paramref name="start"/> to <paramref name="end"/>.</summary>
    private static DocumentModel Document(double start, double end)
    {
        var protein = new DocProtein("P", null, null, "MoleculeGroup:/P");
        Docs.Precursor(protein, "AAAK", 2, 500.0, "run1.raw", start, end);
        return Docs.Model(protein);
    }

    private static (int Charge, int Assigned, int Unassigned, double AssignedSignal, double UnassignedSignal)[] Rows(ChargeStateSummary summary) =>
        summary.Bins.Select(b => (b.Charge, b.AssignedFeatures, b.UnassignedFeatures, b.AssignedSignal, b.UnassignedSignal)).ToArray();

    [Fact]
    public void WithoutADocumentEveryFeatureIsUnassigned()
    {
        var (signal, _, _) = Search(Run());
        var summary = ChargeStateSummary.Build(signal, null, IntensityUnits.AsRecorded, null, maxCharge: 4);

        // 1+: 40 in three scans. 2+: 175, 350, 700 and 525. Nothing at 3+ (one scan) or 4+.
        Assert.Equal(new[] { (1, 0, 1, 0.0, 120.0), (2, 0, 1, 0.0, 1750.0), (3, 0, 0, 0.0, 0.0), (4, 0, 0, 0.0, 0.0) }, Rows(summary));
        Assert.False(summary.HasDocument);
        Assert.Equal(2, summary.TotalFeatures);
        Assert.Equal(0, summary.AssignedFeatures);
        Assert.Equal(1870.0, summary.TotalSignal);
        Assert.Equal(0.0, summary.AssignedSignal);
        Assert.Equal(0, summary.FeaturesWithoutSignal);
    }

    [Fact]
    public void TheChargeAxisRunsToTheHighestChargeFound()
    {
        var (signal, _, _) = Search(Run());
        var summary = ChargeStateSummary.Build(signal, null, IntensityUnits.AsRecorded, null);
        Assert.Equal(new[] { 1, 2 }, summary.Bins.Select(b => b.Charge));
        Assert.Equal(new[] { 1, 1 }, summary.Bins.Select(b => b.Features));
        Assert.Equal(new[] { 120.0, 1750.0 }, summary.Bins.Select(b => b.Signal));
    }

    [Fact]
    public void AFeatureIsAssignedWhenTheDocumentClaimsItsApexBasePeak()
    {
        // AAAK 2+ integrated over 1.15-1.35 min claims 500.0 at the feature's apex (1.2 min): assigned. The 1+ is not.
        var (signal, document, _) = Search(Run(), Document(1.15, 1.35));
        var summary = ChargeStateSummary.Build(signal, document, IntensityUnits.AsRecorded, null, maxCharge: 3);
        Assert.Equal(new[] { (1, 0, 1, 0.0, 120.0), (2, 1, 0, 1750.0, 0.0), (3, 0, 0, 0.0, 0.0) }, Rows(summary));
        Assert.True(summary.HasDocument);
        Assert.Equal(1, summary.AssignedFeatures);
        Assert.Equal(1750.0, summary.AssignedSignal);
    }

    [Fact]
    public void ClaimsOutsideTheApexScanDoNotAssign()
    {
        // Integrated over 0.95-1.15 min: AAAK claims the envelope's base peak in the first two scans, not at the
        // apex (1.2 min), so in the apex spectrum the envelope is no document peptide's.
        var (signal, document, _) = Search(Run(), Document(0.95, 1.15));
        Assert.True(document!.Xics.Values.Single().Ms1Claims!.Peaks.Length > 0);
        var summary = ChargeStateSummary.Build(signal, document, IntensityUnits.AsRecorded, null, maxCharge: 2);
        Assert.Equal(new[] { (1, 0, 1, 0.0, 120.0), (2, 0, 1, 0.0, 1750.0) }, Rows(summary));
    }

    [Fact]
    public void AClaimOnAnotherPeakOfTheApexScanDoesNotAssign()
    {
        // CCCK 2+ at 500.5, integrated over the apex, claims the envelope's 500.5 and 501.0 peaks but not its
        // base peak at 500.0: not assigned.
        var protein = new DocProtein("P", null, null, "MoleculeGroup:/P");
        Docs.Precursor(protein, "CCCK", 2, 500.5, "run1.raw", 1.15, 1.35);
        var (signal, document, _) = Search(Run(), Docs.Model(protein));
        Assert.True(document!.Xics.Values.Single().Ms1Claims!.Peaks.Length > 0);   // it claims 500.5 and 501.0
        var summary = ChargeStateSummary.Build(signal, document, IntensityUnits.AsRecorded, null);
        Assert.Equal(0, summary.AssignedFeatures);
    }

    [Fact]
    public void AClaimRecordsThePeakMz()
    {
        var (_, document, _) = Search(Run(), Document(1.15, 1.35));
        var claims = document!.Xics.Values.Single().Ms1Claims!;
        // Scans 2 and 3 (1.2 and 1.3 min), the 2+ envelope's three peaks in each.
        Assert.Equal(new[] { 500.0f, 500.5f, 501.0f, 500.0f, 500.5f, 501.0f }, claims.Mz);
        Assert.Equal(new[] { 2, 2, 2, 3, 3, 3 }, claims.Peaks.Select(PeakClaims.ScanOf));
    }

    [Fact]
    public void IonsUseEachScansInjectionTimeAndAlpha()
    {
        // Every scan 10 ms but the last, 20 ms: 2+ ions are (175 + 350 + 700) x 0.01 + 525 x 0.02 = 22.75; 1+ 1.2.
        var (signal, document, _) = Search(Run(injectionMs: 20f, analyzer: MassAnalyzer.Orbitrap), Document(1.15, 1.35));
        var ions = ChargeStateSummary.Build(signal, document, IntensityUnits.Ions, null);
        Assert.Equal(1.2, ions.Bins[0].UnassignedSignal, 9);
        Assert.Equal(22.75, ions.Bins[1].AssignedSignal, 9);

        // Divided by the Orbitrap's α.
        var calibrated = ChargeStateSummary.Build(signal, document, IntensityUnits.Ions, new IonCalibration(2.5, double.NaN, double.NaN));
        Assert.Equal(0.48, calibrated.Bins[0].UnassignedSignal, 9);
        Assert.Equal(9.1, calibrated.Bins[1].AssignedSignal, 9);
        Assert.Equal(0, calibrated.FeaturesWithoutSignal);
    }

    [Fact]
    public void AFeatureWithAScanWithoutInjectionTimeHasNoIonCount()
    {
        // The last scan has no injection time: the 2+ feature (found in it) has no ion count, the 1+ (not) does.
        var (signal, _, _) = Search(Run(injectionMs: float.NaN));
        var ions = ChargeStateSummary.Build(signal, null, IntensityUnits.Ions, null);
        Assert.Equal(new[] { (1, 0, 1, 0.0, 1.2), (2, 0, 1, 0.0, 0.0) }, Rows(ions).Select(r => (r.Charge, r.Assigned, r.Unassigned, r.AssignedSignal, Math.Round(r.UnassignedSignal, 9))));
        Assert.Equal(1, ions.FeaturesWithoutSignal);

        // As recorded, the injection time does not matter.
        Assert.Equal(0, ChargeStateSummary.Build(signal, null, IntensityUnits.AsRecorded, null).FeaturesWithoutSignal);
    }

    [Fact]
    public void DiaWindowFeaturesAreLeftOut()
    {
        // Three cycles: MS1 with a 2+ envelope at 450, and a DIA window with a 1+ fragment envelope at 300.
        var source = new FakeSource();
        for (var c = 0; c < 3; c++)
        {
            var rt = 1 + c * 0.1;
            source.Ms1(rt, new[] { 450.0, 450.5 }, new[] { 10.0, 5 });
            source.Ms2(rt + 0.01, 400, 410, new[] { 300.0, 301.0 }, new[] { 80.0, 20 });
        }
        using var observer = new PeptideLikeObserver(new PatternEnvelopeFinder((450.0, 2, 2), (300.0, 1, 2)), workers: 2);
        ScanIndexBuilder.Build(source, false, new IScanObserver[] { observer });
        Assert.True(observer.Completion.Wait(TimeSpan.FromSeconds(30)));
        var signal = observer.Completion.Result;
        Assert.Equal(2, signal.Features.Count);   // one MS1 feature, one in the window

        var summary = ChargeStateSummary.Build(signal, null, IntensityUnits.AsRecorded, null);
        Assert.Equal(new[] { (1, 0, 0, 0.0, 0.0), (2, 0, 1, 0.0, 45.0) }, Rows(summary));
    }

    [Fact]
    public void ASearchReadFromAnHkFileIsAssignedTheSameWay()
    {
        var (signal, document, index) = Search(Run(), Document(1.15, 1.35));
        var headers = index.Headers.ToArray();
        var stamp = new HkFile.Stamp(1, new DateTime(2026, 12, 7, 0, 0, 0, DateTimeKind.Utc), headers.Length, "settings");
        var path = Path.Combine(_dir, "run1.hk");
        HkFile.Write(path, signal, stamp);
        var read = HkFile.TryRead(path, stamp, headers)!;
        Assert.False(read.HasPeaks);

        var summary = ChargeStateSummary.Build(read, document, IntensityUnits.AsRecorded, null, maxCharge: 2);
        Assert.Equal(new[] { (1, 0, 1, 0.0, 120.0), (2, 1, 0, 1750.0, 0.0) }, Rows(summary));
    }

    [Fact]
    public void ARunWithNoFeaturesHasEmptyBins()
    {
        var source = new FakeSource().Ms1(1.0, new[] { 900.0 }, new[] { 1.0 });
        var (signal, _, _) = Search(source);
        Assert.Empty(ChargeStateSummary.Build(signal, null, IntensityUnits.AsRecorded, null).Bins);
        var three = ChargeStateSummary.Build(signal, null, IntensityUnits.AsRecorded, null, maxCharge: 3);
        Assert.Equal(new[] { (1, 0, 0, 0.0, 0.0), (2, 0, 0, 0.0, 0.0), (3, 0, 0, 0.0, 0.0) }, Rows(three));
    }
}
