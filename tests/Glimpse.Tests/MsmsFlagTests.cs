using Glimpse.Core.Chemistry;
using Glimpse.Core.Data;
using Glimpse.Core.Scans;
using Glimpse.Features;
using Glimpse.Features.Msms;
using Xunit;

namespace Glimpse.Tests;

/// <summary>MS/MS spectra flagged as likely glycopeptides (oxonium ions) and as losing H3PO4 from a precursor.</summary>
public sealed class MsmsFlagTests
{
    private static readonly MzTolerance Ppm15 = MzTolerance.Ppm(15);

    // GlyCounter's common ions used below.
    private const double I126 = 126.055, I138 = 138.055, I144 = 144.0655, I168 = 168.0655, I186 = 186.0761, I204 = 204.0867, IHex = 163.0601;

    private static readonly MsmsPeakTargets Targets = MsmsClassifier.PeakTargets(MsmsFlagSettings.Default);

    private static SpectrumData Ms2(int index, double lower, double upper, double[] mz, double[] intensity,
        string? dissociation = null, double? selectedMz = null, int? selectedCharge = null, MassAnalyzer analyzer = MassAnalyzer.Orbitrap,
        bool centroided = true)
    {
        var order = Enumerable.Range(0, mz.Length).OrderBy(i => mz[i]).ToArray();
        var s = FakeSource.Spectrum(index, 2, index * 0.01, order.Select(i => mz[i]).ToArray(), order.Select(i => intensity[i]).ToArray(), 10f, lower, upper);
        return new SpectrumData(s.Header with { Analyzer = analyzer, Centroided = centroided }, s.Mz, s.Intensity,
            s.Details with { Dissociation = dissociation, SelectedIonMz = selectedMz, SelectedIonCharge = selectedCharge });
    }

    private static (MsmsPeaks Peaks, ScanHeader[] Headers) Pass(MsmsPeakTargets targets, params SpectrumData[] spectra)
    {
        var observer = new MsmsPeaksObserver(targets);
        observer.Begin(spectra.Length, 0, 1);
        foreach (var s in spectra)
            observer.Observe(s);
        observer.End();
        return (observer.Result!, spectra.Select(s => s.Header).ToArray());
    }

    private static (MsmsPeaks Peaks, ScanHeader[] Headers) Pass(params SpectrumData[] spectra) => Pass(Targets, spectra);

    /// <summary>The same spectrum <paramref name="times"/> times in a row in one isolation window (DIA: judged by persistence).</summary>
    private static (MsmsPeaks Peaks, ScanHeader[] Headers) Repeated(int times, double[] mz, double[] intensity, string? dissociation = null) =>
        Pass(Enumerable.Range(0, times).Select(i => Ms2(i, 500, 525, mz, intensity, dissociation)).ToArray());

    /// <summary>The spectrum in a window of its own, judged alone (as in DDA).</summary>
    private static (MsmsPeaks Peaks, ScanHeader[] Headers) Alone(double[] mz, double[] intensity, string? dissociation = null) =>
        Pass(Ms2(0, 500, 525, mz, intensity, dissociation));

    private static double[] Hundreds(int n) => Enumerable.Repeat(100.0, n).ToArray();

    // ---- MsmsPeaks ----

    [Fact]
    public void KeepTakesThePeaksInTheRangesRankedAmongAllPeaks()
    {
        var (mz, intensity, rank) = MsmsPeaksObserver.Keep(new[] { 100.0, 200, 300, 400 }, new[] { 5.0, 20, 10, 20 }, new[] { (150.0, 350.0) });
        Assert.Equal(new[] { 200f, 300f }, mz);
        Assert.Equal(new[] { 20f, 10f }, intensity);
        Assert.Equal(new byte[] { 1, 3 }, rank);   // 400 ties with 200 and ranks after it, by m/z

        var (edges, _, _) = MsmsPeaksObserver.Keep(new[] { 100.0, 200, 300 }, new[] { 1.0, 1, 1 }, new[] { (100.0, 100.0), (300.0, 300.0) });
        Assert.Equal(new[] { 100f, 300f }, edges);   // inclusive at both ends
        var (none, _, _) = MsmsPeaksObserver.Keep(new[] { 100.0 }, new[] { 1.0 }, Array.Empty<(double, double)>());
        Assert.Empty(none);
    }

    [Fact]
    public void AWeakOxoniumIonBesideHundredsOfStrongerPeaksIsKept()
    {
        // 300 fragments of other peptides at 1000 (above every oxonium ion and loss band kept); HexNAc at 1, 0.0003% of the TIC.
        var mz = Enumerable.Range(0, 300).Select(i => 1400.0 + i).Append(I204).ToArray();
        var intensity = Enumerable.Repeat(1000.0, 300).Append(1.0).ToArray();
        var (peaks, _) = Pass(Ms2(0, 500, 525, mz, intensity));
        Assert.Equal(new[] { (float)I204 }, peaks.Mz(0).ToArray());
        Assert.Equal(new byte[] { 255 }, peaks.Rank(0).ToArray());   // 301st: ranks stop at 255
        Assert.Equal(255, MsmsPeaks.MaxRank);
    }

    [Fact]
    public void ZeroIntensityEntriesAreNotPeaks()
    {
        var (mz, intensity, rank) = MsmsPeaksObserver.Keep(new[] { 100.0, 200, 300 }, new[] { 0.0, 5, 0 }, new[] { (0.0, 1000.0) });
        Assert.Equal(new[] { 200f }, mz);
        Assert.Equal(new[] { 5f }, intensity);
        Assert.Equal(new byte[] { 1 }, rank);

        // A selected 600 m/z 2+ precursor with a zero-intensity entry at its loss: no loss.
        var spectra = Enumerable.Range(0, 2)
            .Select(i => Ms2(i, 590, 610, new[] { 300.0, Loss2 }, new[] { 100.0, 0 }, selectedMz: 600.0, selectedCharge: 2))
            .ToArray();
        var (peaks, headers) = Pass(spectra);
        Assert.Empty(MsmsClassifier.Classify(peaks, headers, MsmsFlagSettings.Default, Ppm15).PhosphoLoss);
    }

    [Fact]
    public void TargetsKeepTheOxoniumIonsAndTheLossBandsOfTheWindowAndTheSelectedIon()
    {
        var targets = new MsmsPeakTargets(new[] { 300.0, 204.0, 204.1 }, new[] { 50.0 });
        Assert.Equal(new[] { 204.0, 204.1, 300.0 }, targets.Mz);
        var header = Ms2(0, 500, 510, Array.Empty<double>(), Array.Empty<double>()).Header;

        // Targets 0.06 either side (204.0 and 204.1 merge); the window 500-510 less 50; the selected ion 520 less 50.
        var ranges = targets.Ranges(header, 520);
        Assert.Equal(4, ranges.Count);
        Assert.Equal(203.94, ranges[0].Low, 9);
        Assert.Equal(204.16, ranges[0].High, 9);
        Assert.Equal(299.94, ranges[1].Low, 9);
        Assert.Equal(449.94, ranges[2].Low, 9);
        Assert.Equal(460.06, ranges[2].High, 9);
        Assert.Equal(469.94, ranges[3].Low, 9);
        Assert.Equal(470.06, ranges[3].High, 9);

        // An ion trap keeps 0.6 either side; no window and no selected ion: only the targets.
        var trap = header with { Analyzer = MassAnalyzer.IonTrap, IsolationLower = double.NaN, IsolationUpper = double.NaN };
        var trapRanges = targets.Ranges(trap, double.NaN);
        Assert.Equal(2, trapRanges.Count);
        Assert.Equal(203.4, trapRanges[0].Low, 9);
        Assert.Equal(204.7, trapRanges[0].High, 9);
        // Ranges that just touch (100.06) merge.
        var touching = new MsmsPeakTargets(new[] { 100.0, 100.12 }, Array.Empty<double>()).Ranges(header, double.NaN);
        Assert.Equal(99.94, Assert.Single(touching).Low, 9);
        Assert.Equal(100.18, touching[0].High, 9);
        Assert.Equal(0.06, MsmsPeakTargets.HighResolutionHalfWidth);
        Assert.Equal(0.6, MsmsPeakTargets.IonTrapHalfWidth);
    }

    [Fact]
    public void ThePassKeepsAll60OxoniumIonsAndTheLossesAt2And3Plus()
    {
        Assert.Equal(60, Targets.Mz.Count);
        Assert.Equal(new[] { 97.97689557287 / 3, 97.97689557287 / 2 }, Targets.PrecursorOffsets);
        Assert.Equal(new[] { 97.97689557287 / 2 },
            MsmsClassifier.PeakTargets(MsmsFlagSettings.Default with { PhosphoCharges = new[] { 2 } }).PrecursorOffsets);
    }

    [Fact]
    public void ObserverKeepsOnlyMsmsSpectraWithTheirPrecursorAndDissociation()
    {
        var ms1 = FakeSource.Spectrum(0, 1, 0, new[] { 400.0 }, new[] { 10.0 }, 10f, double.NaN, double.NaN);
        var ms2 = Ms2(1, 500, 525, new[] { 150.0, 250, 350 }, new[] { 30.0, 10, 20 }, "ETD", 512.3, 3);
        var plain = Ms2(2, 500, 525, new[] { 150.0 }, new[] { 30.0 });
        var (peaks, _) = Pass(new MsmsPeakTargets(new[] { 150.0, 350.0 }, Array.Empty<double>()), ms1, ms2, plain);

        Assert.Equal(3, peaks.ScanCount);
        Assert.False(peaks.Has(0));
        Assert.False(peaks.Has(-1));
        Assert.False(peaks.Has(3));
        Assert.True(peaks.Has(1));
        Assert.Equal(new[] { 150f, 350f }, peaks.Mz(1).ToArray());
        Assert.Equal(new[] { 30f, 20f }, peaks.Intensity(1).ToArray());
        Assert.Equal(new byte[] { 1, 2 }, peaks.Rank(1).ToArray());
        Assert.Equal(512.3, peaks.SelectedIonMz(1));
        Assert.Equal(3, peaks.SelectedIonCharge(1));
        Assert.True(peaks.ElectronDissociation(1));
        Assert.True(double.IsNaN(peaks.SelectedIonMz(2)));
        Assert.Equal(0, peaks.SelectedIonCharge(2));
        Assert.False(peaks.ElectronDissociation(2));
    }

    [Fact]
    public void FindReturnsTheMostIntenseKeptPeakInTheRangeWithinARank()
    {
        var (peaks, _) = Pass(new MsmsPeakTargets(new[] { 100.0, 101.0 }, Array.Empty<double>()),
            Ms2(0, 500, 525, new[] { 100.0, 100.01, 100.02, 101 }, new[] { 5.0, 9, 7, 1 }));
        Assert.Equal(1, peaks.Find(0, 100.0, 100.02));
        Assert.Equal(0, peaks.Find(0, 100.0, 100.0));      // inclusive at both ends
        Assert.Equal(3, peaks.Find(0, 101.0, 101.0));
        Assert.Equal(-1, peaks.Find(0, 100.0, 101, maxRank: 0));
        Assert.Equal(0, peaks.Find(0, 99, 100.005, maxRank: 3));
        Assert.Equal(-1, peaks.Find(0, 101.5, 102));
        Assert.Equal(-1, peaks.Find(-1, 0, 1000));
        Assert.Equal(-1, peaks.Find(5, 0, 1000));
    }

    [Fact]
    public void FindSkipsPeaksRankedBelowTheLimit()
    {
        // Ranks: 100.01 -> 1, 100.02 -> 2, 100.0 -> 3.
        var (peaks, _) = Pass(new MsmsPeakTargets(new[] { 100.0 }, Array.Empty<double>()),
            Ms2(0, 500, 525, new[] { 100.0, 100.01, 100.02 }, new[] { 5.0, 9, 7 }));
        Assert.Equal(1, peaks.Find(0, 100.0, 100.02, maxRank: 1));
        Assert.Equal(1, peaks.Find(0, 100.0, 100.02, maxRank: 3));
        Assert.Equal(2, peaks.Find(0, 100.015, 100.02, maxRank: 2));
        Assert.Equal(-1, peaks.Find(0, 100.0, 100.005, maxRank: 2));
    }

    [Theory]
    [InlineData("ETD", true)]
    [InlineData("ecd", true)]
    [InlineData("EThcD", true)]
    [InlineData("HCD, ETD", true)]
    [InlineData("HCD", false)]
    [InlineData("CID", false)]
    [InlineData(null, false)]
    public void ElectronDissociationIsEtdEcdOrEthcd(string? dissociation, bool electron) =>
        Assert.Equal(electron, MsmsPeaksObserver.IsElectron(dissociation));

    [Fact]
    public void ProfileSpectraAreNotKept()
    {
        var (peaks, _) = Pass(Ms2(0, 500, 525, new[] { I204 }, new[] { 100.0 }, centroided: false),
            Ms2(1, 500, 525, new[] { I204 }, new[] { 100.0 }));
        Assert.False(peaks.Has(0));
        Assert.True(peaks.Has(1));
    }

    // ---- ScanFilter.Only ----

    [Fact]
    public void OnlyAcceptsTheListedScansAndIsDescribedByItsName()
    {
        var filter = ScanFilter.Only(new HashSet<int> { 1, 3 }, "Glyco MS/MS");
        var headers = Enumerable.Range(0, 4).Select(i => Ms2(i, 500, 525, new[] { 100.0 }, new[] { 1.0 }).Header).ToArray();
        Assert.Equal(new[] { false, true, false, true }, headers.Select(h => filter.Accepts(h)).ToArray());
        Assert.Equal("Glyco MS/MS", filter.Describe());

        // The other conditions still apply.
        var ms1Only = filter with { MsLevel = 1 };
        Assert.False(ms1Only.Accepts(headers[1]));
    }

    // ---- Oxonium ions ----

    [Fact]
    public void GlyCounterHas60OxoniumIonsAnd17CommonOnes()
    {
        Assert.Equal(60, OxoniumIons.All.Count);
        Assert.Equal(17, OxoniumIons.Common.Count);
        Assert.Equal(new[] { 126.055, 138.055, 144.0655, 168.0655, 186.0761, 204.0867, 163.0601, 243.0264, 274.0921, 292.1027,
                290.0870, 308.0976, 512.1974, 366.1395, 657.2349, 673.2297, 893.3245 }.OrderBy(m => m),
            OxoniumIons.Common.Select(i => i.Mz).OrderBy(m => m));
        Assert.Equal("HexNAc", OxoniumIons.All.Single(i => i.Mz == 204.0867).Name);
        Assert.Equal(163.0601, OxoniumIons.Hex);
        Assert.Equal(60, OxoniumIons.All.Select(i => i.Mz).Distinct().Count());
    }

    [Theory]
    [InlineData(1, false, 4)]
    [InlineData(5, true, 4)]
    [InlineData(6, false, 3)]
    [InlineData(6, true, 3)]
    [InlineData(10, true, 5)]
    [InlineData(12, false, 6)]
    [InlineData(12, true, 5)]
    [InlineData(15, false, 7)]
    [InlineData(16, false, 8)]
    [InlineData(17, true, 5)]
    [InlineData(60, false, 8)]
    public void RequiredIonsFollowGlyCounter(int lookedFor, bool hexFound, int required) =>
        Assert.Equal(required, MsmsClassifier.GlyCounterRequiredIons(lookedFor, hexFound));

    [Fact]
    public void WithoutADocumentIonTrapsGetHalfAnMzAndTheRest15Ppm()
    {
        Assert.Equal((203.5867, 204.5867), MsmsClassifier.DefaultTolerance(MassAnalyzer.IonTrap).WindowAt(204.0867));
        Assert.Equal(204.0867 * 30e-6, MsmsClassifier.DefaultTolerance(MassAnalyzer.Orbitrap).WidthAt(204.0867), 9);
        Assert.Equal(204.0867 * 30e-6, MsmsClassifier.DefaultTolerance(MassAnalyzer.Unknown).WidthAt(204.0867), 9);
    }

    [Fact]
    public void PhosphoricAcidIsH3PO4()
    {
        Assert.Equal(97.976896, Mass.PhosphoricAcid, 6);
        Assert.Equal(new[] { 2, 3 }, MsmsFlagSettings.Default.PhosphoCharges);
    }

    // ---- Fragment persistence (Kronik) ----

    private static readonly MsmsPeakTargets At204And300 = new(new[] { I204, 300.0, 300.5 }, Array.Empty<double>());

    [Fact]
    public void FragmentsPersistWhenKronikLinksThemAcrossTheWindowsSpectra()
    {
        // One window: 204.0867 in scans 0, 2 and 4 (2 of 3 each time); 300 only in scan 1. Another window, seen once,
        // is judged alone (as DDA is).
        var (peaks, headers) = Pass(At204And300,
            Ms2(0, 500, 525, new[] { I204, 300.5 }, new[] { 100.0, 5 }),
            Ms2(1, 500, 525, new[] { 300.0 }, new[] { 50.0 }),
            Ms2(2, 500, 525, new[] { 204.0869 }, new[] { 90.0 }),   // 1 ppm off
            Ms2(3, 500, 525, Array.Empty<double>(), Array.Empty<double>()),
            Ms2(4, 500, 525, new[] { I204 }, new[] { 80.0 }),
            Ms2(5, 600, 625, new[] { I204 }, new[] { 80.0 }));
        var p = MsmsClassifier.Persistence(peaks, headers, new KronikSettings(0, 1, 2), Ppm15);
        Assert.False(p.Dda);
        Assert.Equal(6, p.Ms2);
        Assert.Equal(new[] { true, false }, p.Persists[0]);
        Assert.Equal(new[] { false }, p.Persists[1]);
        Assert.Equal(new[] { true }, p.Persists[2]);
        Assert.Empty(p.Persists[3]!);
        Assert.Equal(new[] { true }, p.Persists[4]);
        Assert.Equal(new[] { true }, p.Persists[5]);
        Assert.Equal(new[] { false, false, false, false, false, true }, p.Alone);
        Assert.Equal(new[] { 0, 1, 2, 3, 4 }, Assert.Single(p.Series));

        // No gap allowed: 0, 2 and 4 are not neighbors.
        var strict = MsmsClassifier.Persistence(peaks, headers, new KronikSettings(0, 0, 2), Ppm15).Persists;
        Assert.Equal(new[] { false, false }, strict[0]);
        Assert.Equal(new[] { false }, strict[4]);

        // Three scans needed: 0, 2 and 4 still make it with a gap of 1.
        Assert.Equal(new[] { true, false }, MsmsClassifier.Persistence(peaks, headers, new KronikSettings(0, 1, 3), Ppm15).Persists[0]);
        Assert.Equal(new[] { false, false }, MsmsClassifier.Persistence(peaks, headers, new KronikSettings(0, 1, 4), Ppm15).Persists[0]);

        // One scan: everything persists.
        Assert.Equal(new[] { true }, MsmsClassifier.Persistence(peaks, headers, new KronikSettings(0, 1, 1), Ppm15).Persists[5]);
    }

    [Fact]
    public void FragmentsLinkOnlyWithinTheTolerance()
    {
        // 204.0867 and 204.0937 are 34 ppm apart: they link at 40 ppm, not at 15.
        var (peaks, headers) = Pass(
            Ms2(0, 500, 525, new[] { I204 }, new[] { 100.0 }),
            Ms2(1, 500, 525, new[] { 204.0937 }, new[] { 90.0 }));
        var linking = new KronikSettings(0, 1, 2);
        Assert.Equal(new[] { false }, MsmsClassifier.Persistence(peaks, headers, linking, Ppm15).Persists[1]);
        Assert.Equal(new[] { true }, MsmsClassifier.Persistence(peaks, headers, linking, MzTolerance.Ppm(40)).Persists[1]);
    }

    [Fact]
    public void ScansWithoutAnIsolationWindowFormOneSeries()
    {
        var (peaks, headers) = Pass(
            Ms2(0, double.NaN, double.NaN, new[] { I204 }, new[] { 100.0 }),
            Ms2(1, double.NaN, double.NaN, new[] { I204 }, new[] { 90.0 }));
        Assert.Equal(new[] { true }, MsmsClassifier.Persistence(peaks, headers, new KronikSettings(0, 1, 2), Ppm15).Persists[1]);
    }

    [Fact]
    public void InDdaEveryPeakPersistsAndNoRegionIsFormed()
    {
        // More windows than a DIA method has: each spectrum is judged alone.
        var spectra = Enumerable.Range(0, PeptideLikeObserver.MaxDiaWindows + 1)
            .Select(i => Ms2(i, 400 + i, 401 + i, new[] { I204, 300 }, new[] { 100.0, 50 })).ToArray();
        var (peaks, headers) = Pass(spectra);
        var p = MsmsClassifier.Persistence(peaks, headers, new KronikSettings(0, 1, 2), Ppm15);
        Assert.True(p.Dda);
        Assert.Equal(1001, p.Ms2);
        Assert.Equal(new[] { true }, p.Persists[1000]);   // 300 is not kept: no oxonium ion or loss there
        Assert.True(p.Alone[1000]);
        Assert.Empty(p.Series);

        var flags = MsmsClassifier.Classify(peaks, headers, MsmsFlagSettings.Default, Ppm15);
        Assert.True(flags.IsDda);
        Assert.Equal(1001, flags.Ms2Scans);
        Assert.Equal(1001, flags.Glyco.Count);   // 204 found alone in every spectrum
        Assert.True(flags.Glyco[0].JudgedAlone);
        Assert.Empty(flags.Regions);
    }

    [Fact]
    public void FindPersistentSkipsPeaksThatDoNotPersist()
    {
        var (peaks, _) = Pass(new MsmsPeakTargets(new[] { 100.0 }, Array.Empty<double>()),
            Ms2(0, 500, 525, new[] { 100.0, 100.01, 100.02 }, new[] { 5.0, 9, 7 }));
        Assert.Equal(1, MsmsClassifier.FindPersistent(peaks, 0, new[] { true, true, true }, 100.0, 100.02));
        Assert.Equal(2, MsmsClassifier.FindPersistent(peaks, 0, new[] { true, false, true }, 100.0, 100.02));
        Assert.Equal(0, MsmsClassifier.FindPersistent(peaks, 0, new[] { true, false, true }, 100.0, 100.01));
        Assert.Equal(-1, MsmsClassifier.FindPersistent(peaks, 0, new[] { false, false, true }, 100.0, 100.01));
        Assert.Equal(-1, MsmsClassifier.FindPersistent(peaks, 0, new[] { true, true, true }, 100.03, 101));
    }

    // ---- Glycopeptides in DIA: persistence ----

    [Fact]
    public void FiveIonsWithHexPersistingTogetherAreAGlycopeptide()
    {
        // Hex lowers GlyCounter's 8 of 17 to 5; the ions make up 500 of 1500.
        var (peaks, headers) = Repeated(2, new[] { I126, I138, I144, I204, IHex, 900 }, new[] { 100.0, 100, 100, 100, 100, 1000 });
        var flags = MsmsClassifier.Classify(peaks, headers, MsmsFlagSettings.Default, Ppm15);
        var call = flags.Glyco[1];
        Assert.True(call.IsLikely);
        Assert.False(call.JudgedAlone);
        Assert.True(call.HasEnoughIons);
        Assert.Equal(5, call.Ions.Count);
        Assert.Equal(5, call.Counted);
        Assert.Equal(5, call.Required);
        Assert.Equal(500, call.Intensity);
        Assert.Equal(new[] { 126.055f, 138.055f, 144.0655f, 163.0601f, 204.0867f }.Select(m => (double)m), call.PeakMz.OrderBy(m => m));
        Assert.Equal(1.0 / 3, call.TicFraction, 6);
        Assert.Equal(new[] { 0, 1 }, flags.GlycoScans.OrderBy(s => s));
        Assert.Equal(0, Assert.Single(flags.Regions).ApexScan);   // a tie: the first
        // Two flat profiles have the same shape: correlation 1, which a threshold of 1 accepts.
        Assert.Single(MsmsClassifier.Classify(peaks, headers, MsmsFlagSettings.Default with { MinCoElution = 1 }, Ppm15).Regions);
        Assert.False(flags.IsDda);
        Assert.False(flags.HadPeptideLikePrecursors);
        Assert.Equal(Ppm15, flags.Tolerance);
    }

    [Fact]
    public void InDiaWeakPersistentIonsAreAGlycopeptideWhateverTheirShareOfTheTic()
    {
        // 5 ions with Hex at 1 each among 300 fragments of other peptides at 1000: 0.002% of the TIC, below rank 255.
        var mz = Enumerable.Range(0, 300).Select(i => 400.0 + i).Concat(new[] { I126, I138, I144, I204, IHex }).ToArray();
        var intensity = Enumerable.Repeat(1000.0, 300).Concat(Enumerable.Repeat(1.0, 5)).ToArray();
        var (peaks, headers) = Repeated(3, mz, intensity);
        var call = MsmsClassifier.Classify(peaks, headers, MsmsFlagSettings.Default, Ppm15).Glyco[1];
        Assert.True(call.IsLikely);
        Assert.Equal(5, call.Counted);
        Assert.True(call.TicFraction < 0.0001);

        // Judged alone, GlyCounter's depth and TIC fraction reject the same spectrum.
        var (alone, h) = Alone(mz, intensity);
        var single = MsmsClassifier.Classify(alone, h, MsmsFlagSettings.Default, Ppm15).Glyco[0];
        Assert.False(single.IsLikely);
        Assert.True(single.JudgedAlone);
        Assert.Equal(0, single.Counted);
        Assert.Equal(8, single.Required);   // Hex beyond the depth gives no credit
    }

    [Fact]
    public void IonsThatPersistApartAreNotAGlycopeptide()
    {
        // Scan 1 has 126, 138 and 144, scan 2 all five, scan 3 only 204 and Hex. In scan 2 every ion persists (with
        // scan 1 or with scan 3), so it has enough; but no neighbor has them together, so it is not a glycopeptide.
        var (peaks, headers) = Pass(
            Ms2(0, 500, 525, new[] { 900.0 }, new[] { 100.0 }),
            Ms2(1, 500, 525, new[] { I126, I138, I144 }, Hundreds(3)),
            Ms2(2, 500, 525, new[] { I126, I138, I144, I204, IHex }, Hundreds(5)),
            Ms2(3, 500, 525, new[] { I204, IHex }, Hundreds(2)),
            Ms2(4, 500, 525, new[] { 900.0 }, new[] { 100.0 }));
        var flags = MsmsClassifier.Classify(peaks, headers, MsmsFlagSettings.Default, Ppm15);
        var call = flags.Glyco[2];
        Assert.True(call.HasEnoughIons);
        Assert.False(call.IsLikely);
        Assert.Empty(flags.GlycoScans);
        Assert.Empty(flags.Regions);

        // Even counting every peak (1 spectrum), 126-144 fall as 204 and Hex rise: they do not co-elute.
        var one = MsmsClassifier.Classify(peaks, headers, MsmsFlagSettings.Default with { FragmentMinScans = 1 }, Ppm15);
        Assert.True(one.Glyco[2].HasEnoughIons);
        Assert.Empty(one.GlycoScans);
    }

    [Fact]
    public void AGlycopeptideIsARegionOfItsWindow()
    {
        // Window A: the ions in scans 1-4 (strongest in 3), with scan 2 missing them (1 gap allowed); window B: in
        // scans 6 and 7.
        SpectrumData Glyco(int i, double lower, double scale) =>
            Ms2(i, lower, lower + 25, new[] { I126, I138, I144, I204, IHex }, Enumerable.Repeat(100 * scale, 5).ToArray());
        SpectrumData Other(int i, double lower) => Ms2(i, lower, lower + 25, new[] { 900.0 }, new[] { 100.0 });
        var (peaks, headers) = Pass(Other(0, 500), Glyco(1, 500, 1), Other(2, 500), Glyco(3, 500, 3), Glyco(4, 500, 2), Other(5, 500),
            Glyco(6, 600, 1), Glyco(7, 600, 1));
        var flags = MsmsClassifier.Classify(peaks, headers, MsmsFlagSettings.Default with { FragmentMinScans = 2 }, Ppm15);
        Assert.Equal(new[] { 1, 3, 4, 6, 7 }, flags.GlycoScans.OrderBy(s => s));
        Assert.Equal(2, flags.Regions.Count);
        var a = flags.Regions[0];
        Assert.Equal(MsmsRegionKind.Glyco, a.Kind);
        Assert.Equal(1, a.FirstScan);
        Assert.Equal(4, a.LastScan);
        Assert.Equal(3, a.ApexScan);
        Assert.Equal(3, a.Spectra);
        Assert.Equal(1500, a.ApexIntensity);
        Assert.True(double.IsNaN(a.PrecursorMz));
        Assert.Equal(0, a.Charge);
        Assert.Equal((6, 7), (flags.Regions[1].FirstScan, flags.Regions[1].LastScan));
    }

    [Fact]
    public void ARegionIsCutAtAValleyBetweenTwoElutions()
    {
        // Five ions with one profile: two elutions (apexes 300 and 400) with a valley of 120 between, under half of 300.
        var two = new double[] { 100, 300, 120, 400, 150 };
        var (peaks, headers) = Profiles(new[] { I126, I138, I144, I204, IHex }.Select(mz => (mz, two)).ToArray());
        var flags = MsmsClassifier.Classify(peaks, headers, MsmsFlagSettings.Default, Ppm15);
        Assert.Equal(new[] { 0, 1, 2, 3, 4 }, flags.GlycoScans.OrderBy(s => s));
        Assert.Equal(new[] { (0, 1, 1, 2, 1500.0), (2, 4, 3, 3, 2000.0) },
            flags.Regions.Select(r => (r.FirstScan, r.LastScan, r.ApexScan, r.Spectra, r.ApexIntensity)));
        // A valley above half the lower apex is one elution; so is any valley when the fraction is 0.
        var one = new double[] { 100, 300, 160, 400, 150 };
        var (p1, h1) = Profiles(new[] { I126, I138, I144, I204, IHex }.Select(mz => (mz, one)).ToArray());
        var whole = Assert.Single(MsmsClassifier.Classify(p1, h1, MsmsFlagSettings.Default, Ppm15).Regions);
        Assert.Equal((0, 4, 3, 5, 2000.0), (whole.FirstScan, whole.LastScan, whole.ApexScan, whole.Spectra, whole.ApexIntensity));
        Assert.Single(MsmsClassifier.Classify(peaks, headers, MsmsFlagSettings.Default with { RegionValleyFraction = 0 }, Ppm15).Regions);
    }

    [Fact]
    public void SplitAtValleysCutsAtTheLowestPointBetweenTwoMaxima()
    {
        static (int, int)[] Split(int minLength, double fraction, params double[] signal) =>
            MsmsClassifier.SplitAtValleys(signal, minLength, fraction).ToArray();
        Assert.Empty(Split(2, 0.5));
        Assert.Equal(new[] { (0, 0) }, Split(2, 0.5, 7));
        Assert.Equal(new[] { (0, 4) }, Split(2, 0.5, 1, 2, 3, 2, 1));                       // one peak
        Assert.Equal(new[] { (0, 2), (3, 6) }, Split(2, 0.5, 2, 10, 6, 5, 8, 10, 3));       // the valley (5) starts the later peak
        Assert.Equal(new[] { (0, 6) }, Split(2, 0.5, 2, 10, 6, 5.1, 8, 10, 3));             // above half of 10
        Assert.Equal(new[] { (0, 2), (3, 6) }, Split(2, 0.5, 2, 10, 6, 4, 8, 20, 3));       // half of the lower maximum (10), cut when 8 is reached
        Assert.Equal(new[] { (0, 6) }, Split(2, 0.5, 2, 20, 6, 4.1, 8, 3, 2));              // the later maximum is 8: 4.1 is over half
        Assert.Equal(new[] { (0, 1), (2, 3), (4, 5) }, Split(2, 0.5, 10, 9, 1, 10, 1, 10)); // three peaks
        // No peak shorter than the minimum: the valley at 1 would leave one point before it, that at 3 one after.
        Assert.Equal(new[] { (0, 3) }, Split(2, 0.5, 10, 1, 10, 9));
        Assert.Equal(new[] { (0, 3) }, Split(2, 0.5, 9, 10, 10, 1));
        Assert.Equal(new[] { (0, 2), (3, 4) }, Split(2, 0.5, 9, 10, 9, 1, 10));
        Assert.Equal(new[] { (0, 0), (1, 2) }, Split(1, 0.5, 10, 1, 10));
        Assert.Equal(new[] { (0, 1), (2, 3) }, Split(2, 0.5, 10, 9, 1, 10));
        // Of two equal lowest points the first starts the later peak.
        Assert.Equal(new[] { (0, 0), (1, 3) }, Split(1, 0.5, 10, 1, 1, 10));
        // The minimum length is counted from the peak's own start, not the profile's: the valley at 5 is 2 past the cut at 3.
        Assert.Equal(new[] { (0, 2), (3, 8) }, Split(3, 0.5, 10, 9, 8, 1, 10, 1, 10, 9, 9));
        // A maximum equal to the last starts the valley search again: 4 (too near the start) no longer hides 4.5.
        Assert.Equal(new[] { (0, 2), (3, 4) }, Split(2, 0.5, 10, 4, 10, 4.5, 10));
        // A flat profile has no valley, nor a falling or a rising one.
        Assert.Equal(new[] { (0, 3) }, Split(1, 0.5, 5, 5, 5, 5));
        Assert.Equal(new[] { (0, 3) }, Split(1, 0.5, 8, 4, 2, 1));
        Assert.Equal(new[] { (0, 3) }, Split(1, 0.5, 1, 2, 4, 8));
    }

    /// <summary>One window's spectra 0..n-1, each with the given ions at the given intensities (0: absent) and a peptide's fragment at 900.</summary>
    private static (MsmsPeaks Peaks, ScanHeader[] Headers) Profiles(params (double Mz, double[] Intensity)[] ions) => Profiles(Targets, ions);

    private static (MsmsPeaks Peaks, ScanHeader[] Headers) Profiles(MsmsPeakTargets targets, params (double Mz, double[] Intensity)[] ions)
    {
        var n = ions[0].Intensity.Length;
        return Pass(targets, Enumerable.Range(0, n).Select(k =>
        {
            var present = ions.Where(i => i.Intensity[k] > 0).ToArray();
            return Ms2(k, 500, 525, present.Select(i => i.Mz).Append(900).ToArray(), present.Select(i => i.Intensity[k]).Append(1000).ToArray());
        }).ToArray());
    }

    private static readonly double[] Peak = { 0, 10, 40, 100, 40, 10, 0 };
    private static readonly double[] Late = { 0, 0, 10, 40, 100, 40, 10 };
    private static readonly double[] Later = { 0, 0, 0, 10, 40, 100, 40 };

    [Fact]
    public void OxoniumIonsThatRiseAndFallTogetherAreAGlycopeptideRegion()
    {
        // Five ions eluting together over 5 spectra, at 1 to 10 in a spectrum whose peptide gives 1000. Hex, weaker
        // than the strongest ion, joins its cluster and lowers the ions needed from 8 to 5.
        var (peaks, headers) = Profiles((I126, Peak), (I138, Peak), (I144, Peak), (I204, Peak.Select(x => x / 10).ToArray()),
            (IHex, Peak.Select(x => x / 2).ToArray()));
        var flags = MsmsClassifier.Classify(peaks, headers, MsmsFlagSettings.Default, Ppm15);
        Assert.Equal(new[] { 1, 2, 3, 4, 5 }, flags.GlycoScans.OrderBy(s => s));
        var region = Assert.Single(flags.Regions);
        Assert.Equal((1, 5, 3, 5), (region.FirstScan, region.LastScan, region.ApexScan, region.Spectra));
        Assert.Equal(360, region.ApexIntensity);
    }

    [Fact]
    public void IonsPeakingApartAreNotAGlycopeptide()
    {
        // 126, 138 and 144 peak in spectrum 3; 204 and Hex in spectrum 5, as another peptide's fragments that
        // happen to match would.
        var (peaks, headers) = Profiles((I126, Peak), (I138, Peak), (I144, Peak), (I204, Later), (IHex, Later));
        Assert.Empty(MsmsClassifier.Classify(peaks, headers, MsmsFlagSettings.Default, Ppm15).Regions);

        // Ignoring shape, an apex 2 spectra apart is still too far at 1, not at 2.
        var anyShape = MsmsFlagSettings.Default with { MinCoElution = -1 };
        Assert.Empty(MsmsClassifier.Classify(peaks, headers, anyShape, Ppm15).Regions);
        Assert.Single(MsmsClassifier.Classify(peaks, headers, anyShape with { CoElutionApexTolerance = 2 }, Ppm15).Regions);

        // One spectrum apart is near enough, but its shape (correlation 0.32 with the seed over spectra 1 to 6) joins only when little is asked of it.
        var (near, h2) = Profiles((I126, Peak), (I138, Peak), (I144, Peak), (I204, Late), (IHex, Late));
        Assert.Empty(MsmsClassifier.Classify(near, h2, MsmsFlagSettings.Default, Ppm15).Regions);
        Assert.Single(MsmsClassifier.Classify(near, h2, MsmsFlagSettings.Default with { MinCoElution = 0.3 }, Ppm15).Regions);
        // An ion with an extra bump in the spectrum before: over spectra 0 to 5 it correlates 0.71 with the seed.
        var (bump, h3) = Profiles((I126, Peak), (I138, Peak), (I144, new double[] { 60, 9, 36, 90, 36, 9, 0 }), (I204, Peak), (IHex, Peak));
        Assert.Empty(MsmsClassifier.Classify(bump, h3, MsmsFlagSettings.Default, Ppm15).Regions);
        Assert.Single(MsmsClassifier.Classify(bump, h3, MsmsFlagSettings.Default with { MinCoElution = 0.7 }, Ppm15).Regions);
        Assert.Equal(1, MsmsFlagSettings.Default.CoElutionApexTolerance);
        Assert.Equal(0.8, MsmsFlagSettings.Default.MinCoElution);
    }

    [Fact]
    public void TheStrongestIonSeedsACluster()
    {
        // 126 peaks in spectrum 3, 138 in 4, 144 in 5: 138 is near both, and joins the strongest, 126.
        var (peaks, headers) = Profiles((I126, Peak), (I138, Late.Select(x => x / 2).ToArray()), (I144, Later.Select(x => x / 10).ToArray()));
        var settings = MsmsFlagSettings.Default with { MinOxoniumIons = 2, MinCoElution = -1 };
        var region = Assert.Single(MsmsClassifier.Classify(peaks, headers, settings, Ppm15).Regions);
        Assert.Equal((2, 5, 3, 4), (region.FirstScan, region.LastScan, region.ApexScan, region.Spectra));
    }

    [Fact]
    public void AnIonCountsOnceHoweverManyPeaksMatchIt()
    {
        // Two peaks 10 ppm apart, both within 15 ppm of HexNAc: separate fragments, one ion.
        var (peaks, headers) = Profiles((I126, Peak), (I138, Peak), (I144, Peak), (204.0857, Peak), (204.0877, Peak));
        var settings = MsmsFlagSettings.Default with { MinOxoniumIons = 5 };
        Assert.Empty(MsmsClassifier.Classify(peaks, headers, settings, Ppm15).Regions);
        Assert.Single(MsmsClassifier.Classify(peaks, headers, settings with { MinOxoniumIons = 4 }, Ppm15).Regions);

        // A peak two ions match (819.2877 and 819.2908 at 5 ppm) is one ion on its own; with a second peak near
        // 819.2908, the two peaks stand for both, whichever is stronger.
        var all = MsmsFlagSettings.Default with { AllOxoniumIons = true, MinOxoniumIons = 2 };
        var (one, h1) = Profiles((819.289, Peak));
        Assert.Empty(MsmsClassifier.Classify(one, h1, all, MzTolerance.Ppm(5)).Regions);
        var (two, h2) = Profiles((819.289, Peak), (819.2945, Peak.Select(x => x / 2).ToArray()));
        Assert.Single(MsmsClassifier.Classify(two, h2, all, MzTolerance.Ppm(5)).Regions);
        var (swapped, h3) = Profiles((819.289, Peak.Select(x => x / 2).ToArray()), (819.2945, Peak));
        Assert.Single(MsmsClassifier.Classify(swapped, h3, all, MzTolerance.Ppm(5)).Regions);
    }

    [Fact]
    public void ASpectrumNeedsEnoughDistinctIonsPresentTogether()
    {
        // Five ions, two of them peaks near HexNAc, over spectra 1-5; a sixth, 168, only in spectra 2-4. Five ions are
        // present together only where 168 is.
        var (peaks, headers) = Profiles((I126, Peak), (I138, Peak), (I144, Peak), (204.0857, Peak), (204.0877, Peak),
            (I168, new double[] { 0, 0, 40, 100, 40, 0, 0 }));
        var flags = MsmsClassifier.Classify(peaks, headers, MsmsFlagSettings.Default with { MinOxoniumIons = 5 }, Ppm15);
        Assert.Equal(new[] { 2, 3, 4 }, flags.GlycoScans.OrderBy(s => s));
        Assert.Equal((2, 4), (flags.Regions[0].FirstScan, flags.Regions[0].LastScan));
    }

    [Fact]
    public void IonsTogetherInOneSpectrumAreNotARegion()
    {
        // 126 in spectra 1-2 and 138 in 2-3: each persists, both peak in spectrum 2, but they are together only there.
        var (peaks, headers) = Profiles((I126, new double[] { 0, 50, 100, 0, 0 }), (I138, new double[] { 0, 0, 100, 50, 0 }));
        var settings = MsmsFlagSettings.Default with { MinOxoniumIons = 2, MinCoElution = -1 };
        Assert.Empty(MsmsClassifier.Classify(peaks, headers, settings, Ppm15).Regions);
        Assert.Single(MsmsClassifier.Classify(peaks, headers, settings with { FragmentMinScans = 1 }, Ppm15).Regions);
    }

    [Fact]
    public void HexJoiningTheStrongestIonLowersTheIonsItsClusterNeeds()
    {
        // 126 peaks in spectrum 3; Hex in 4 and the other three ions in 2, each one spectrum from 126 but two from
        // each other. Only 126's cluster holds all five, with Hex's credit.
        double[] early = { 10, 40, 100, 40, 10, 0, 0 };
        var (peaks, headers) = Profiles((I126, Peak), (I138, early.Select(x => x / 2).ToArray()), (I144, early.Select(x => x / 2).ToArray()),
            (I204, early.Select(x => x / 2).ToArray()), (IHex, Late.Select(x => x / 2).ToArray()));
        var region = Assert.Single(MsmsClassifier.Classify(peaks, headers, MsmsFlagSettings.Default with { MinCoElution = -1 }, Ppm15).Regions);
        Assert.Equal((2, 4), (region.FirstScan, region.LastScan));
    }
    [Fact]
    public void DistinctIonsIsTheLargestMatching()
    {
        static List<int> L(params int[] ions) => ions.ToList();
        Assert.Equal(0, MsmsClassifier.DistinctIons(new List<List<int>>()));
        Assert.Equal(1, MsmsClassifier.DistinctIons(new[] { L(0), L(0) }));
        Assert.Equal(1, MsmsClassifier.DistinctIons(new[] { L(0, 1) }));
        Assert.Equal(2, MsmsClassifier.DistinctIons(new[] { L(0, 1), L(0) }));   // the first moves to ion 1
        Assert.Equal(2, MsmsClassifier.DistinctIons(new[] { L(0), L(0, 1), L(1) }));
        Assert.Equal(3, MsmsClassifier.DistinctIons(new[] { L(0, 1), L(1, 2), L(0) }));
        Assert.Equal(0, MsmsClassifier.DistinctIons(new[] { L() }));
    }
    [Fact]
    public void CorrelationComparesShapesNotSignal()
    {
        var a = new float[] { 0, 1, 4, 10, 4, 1, 0 };
        Assert.Equal(1, MsmsClassifier.Correlation(a, a.Select(x => x / 100).ToArray(), 0, 6), 9);
        Assert.Equal(0.401486989, MsmsClassifier.Correlation(a, new float[] { 0, 0, 1, 4, 10, 4, 1 }, 0, 6), 9);
        Assert.Equal(1, MsmsClassifier.Correlation(new float[] { 0, 5, 5, 0 }, new float[] { 9, 2, 2, 9 }, 1, 2));   // both flat
        Assert.Equal(0, MsmsClassifier.Correlation(new float[] { 5, 5 }, new float[] { 1, 2 }, 0, 1));
        Assert.Equal(-1, MsmsClassifier.Correlation(new float[] { 1, 2, 3 }, new float[] { 3, 2, 1 }, 0, 2), 9);
    }
    [Fact]
    public void WithoutHexEightOfTheCommonIonsAreNeeded()
    {
        var (peaks, headers) = Repeated(2, new[] { I126, I138, I144, I168, I186, I204, 900 }, new[] { 100.0, 100, 100, 100, 100, 100, 100 });
        var call = MsmsClassifier.Classify(peaks, headers, MsmsFlagSettings.Default, Ppm15).Glyco[0];
        Assert.False(call.IsLikely);
        Assert.Equal(6, call.Counted);
        Assert.Equal(8, call.Required);

        var six = MsmsClassifier.Classify(peaks, headers, MsmsFlagSettings.Default with { MinOxoniumIons = 6 }, Ppm15).Glyco[0];
        Assert.True(six.IsLikely);
        Assert.Equal(6, six.Required);
        var seven = MsmsClassifier.Classify(peaks, headers, MsmsFlagSettings.Default with { MinOxoniumIons = 7 }, Ppm15).Glyco[0];
        Assert.False(seven.IsLikely);

        // Looking for all 60 ions needs 8 as well.
        var all = MsmsClassifier.Classify(peaks, headers, MsmsFlagSettings.Default with { AllOxoniumIons = true }, Ppm15).Glyco[0];
        Assert.Equal(8, all.Required);
    }

    [Fact]
    public void OxoniumIonsMustPersist()
    {
        // The window's second spectrum has only HexNAc: in the first spectrum the other ions do not persist.
        var (peaks, headers) = Pass(
            Ms2(0, 500, 525, new[] { I126, I138, I144, I204, IHex }, Hundreds(5)),
            Ms2(1, 500, 525, new[] { I204 }, new[] { 100.0 }),
            Ms2(2, 600, 625, new[] { I126, I138, I144, I204, IHex }, Hundreds(5)));
        var flags = MsmsClassifier.Classify(peaks, headers, MsmsFlagSettings.Default, Ppm15);
        Assert.Equal(new[] { 204.0867 }, flags.Glyco[0].Ions.Select(i => i.Mz));
        Assert.False(flags.Glyco[0].IsLikely);
        Assert.Equal(new[] { 2 }, flags.GlycoScans);   // alone in its window: judged alone, as in DDA

        // Counting every peak (1 scan), the first spectrum has all five ions; but HexNAc goes on into the second
        // spectrum, the other four do not: only four co-elute, and Hex's credit asks for five.
        var single = MsmsClassifier.Classify(peaks, headers, MsmsFlagSettings.Default with { FragmentMinScans = 1 }, Ppm15);
        Assert.Equal(5, single.Glyco[0].Ions.Count);
        Assert.Equal(new[] { 2 }, single.GlycoScans);
        Assert.Equal(new[] { 0, 2 },
            MsmsClassifier.Classify(peaks, headers, MsmsFlagSettings.Default with { FragmentMinScans = 1, MinOxoniumIons = 4 }, Ppm15).GlycoScans.OrderBy(s => s));
    }

    [Fact]
    public void APeakTwoIonsMatchCountsOnce()
    {
        // 819.289 is within 15 ppm of both 819.2877 and 819.2908: two ions, one peak of 100 in a TIC of 200.
        var (peaks, headers) = Repeated(2, new[] { 819.289, 900 }, new[] { 100.0, 100 });
        var call = MsmsClassifier.Classify(peaks, headers, MsmsFlagSettings.Default with { AllOxoniumIons = true }, Ppm15).Glyco[0];
        Assert.Equal(new[] { 819.2877, 819.2908 }, call.Ions.Select(i => i.Mz).OrderBy(m => m));
        Assert.Equal(new[] { (double)819.289f, (double)819.289f }, call.PeakMz);
        Assert.Equal(100, call.Intensity);
        Assert.Equal(0.5, call.TicFraction);
        Assert.Equal(1, call.Counted);
    }

    // ---- The scan range: ions it cannot hold are not looked for ----

    private const double I274 = 274.0921, I292 = 292.1027, I366 = 366.1395, I512 = 512.1974;

    /// <summary>The headers as an Astral MS/MS scan's: 200 to 2000 m/z.</summary>
    private static ScanHeader[] From200(ScanHeader[] headers) => headers.Select(h => h with { ScanLower = 200, ScanUpper = 2000 }).ToArray();

    [Fact]
    public void AloneOnlyTheIonsInsideTheScanRangeAreLookedFor()
    {
        // 11 of the 17 common ions are at 200 m/z or above: GlyCounter's number for 11 is 5, not the 8 for 17. A
        // peak at 138 (below the range, as no Astral scan could hold) is not an ion found.
        var (peaks, headers) = Alone(new[] { I138, I204, I274, I292, I366, I512, 900 }, new[] { 100.0, 100, 100, 100, 100, 100, 1000 });
        var astral = MsmsClassifier.Classify(peaks, From200(headers), MsmsFlagSettings.Default, Ppm15).Glyco[0];
        Assert.True(astral.IsLikely);
        Assert.Equal((5, 5, 5), (astral.Ions.Count, astral.Counted, astral.Required));

        var unknown = MsmsClassifier.Classify(peaks, headers, MsmsFlagSettings.Default, Ppm15).Glyco[0];
        Assert.False(unknown.IsLikely);
        Assert.Equal((6, 6, 8), (unknown.Ions.Count, unknown.Counted, unknown.Required));
    }

    [Fact]
    public void InDiaOnlyTheIonsInsideTheScanRangeAreLookedFor()
    {
        // Five co-eluting ions from 204 up: a glycopeptide when the scan starts at 200 (5 of 11 needed), not when
        // all 17 could have been seen (8 needed).
        var (peaks, headers) = Profiles((I204, Peak), (I274, Peak), (I292, Peak), (I366, Peak), (I512, Peak));
        var region = Assert.Single(MsmsClassifier.Classify(peaks, From200(headers), MsmsFlagSettings.Default, Ppm15).Regions);
        Assert.Equal((1, 5, 5), (region.FirstScan, region.LastScan, region.Spectra));
        Assert.Empty(MsmsClassifier.Classify(peaks, headers, MsmsFlagSettings.Default, Ppm15).Regions);

        // Four are not enough.
        var (four, h4) = Profiles((I204, Peak), (I274, Peak), (I292, Peak), (I366, Peak));
        Assert.Empty(MsmsClassifier.Classify(four, From200(h4), MsmsFlagSettings.Default, Ppm15).Regions);
    }

    // ---- Decoy ions (the opt-in decoy scan, OxoniumDecoyScanTests) ----

    [Fact]
    public void DecoyIonsAreLookedForInPlaceOfGlyCounters()
    {
        // GlyCounter's 17 common ions shifted by +3 Da: five of them co-eluting, one the shifted Hex (166.0601),
        // which keeps Hex's credit by name (5 of 17 needed, not 8). The real ions find nothing there.
        var decoys = OxoniumIons.Common.Select(i => new OxoniumIon(i.Mz + 3, i.Name)).ToArray();
        var targets = new MsmsPeakTargets(decoys.Select(i => i.Mz), Array.Empty<double>());
        var (peaks, headers) = Profiles(targets, (129.055, Peak), (141.055, Peak), (147.0655, Peak), (207.0867, Peak), (166.0601, Peak));
        var settings = MsmsFlagSettings.Default with { IonsOverride = decoys };
        Assert.Same(decoys, settings.Ions);
        var region = Assert.Single(MsmsClassifier.Classify(peaks, headers, settings, Ppm15).Regions);
        Assert.Equal((1, 5, 5), (region.FirstScan, region.LastScan, region.Spectra));
        Assert.Empty(MsmsClassifier.Classify(peaks, headers, MsmsFlagSettings.Default, Ppm15).Regions);

        // Without the shifted Hex, 8 are needed.
        var (noHex, h2) = Profiles(targets, (129.055, Peak), (141.055, Peak), (147.0655, Peak), (207.0867, Peak), (171.0655, Peak));
        Assert.Empty(MsmsClassifier.Classify(noHex, h2, settings, Ppm15).Regions);
    }

    [Fact]
    public void HexIsKnownByName()
    {
        Assert.True(new OxoniumIon(166.0601, "Hex").IsHex);
        Assert.False(new OxoniumIon(163.0601, "Hex - H2O").IsHex);
        Assert.Equal(new[] { 163.0601 }, OxoniumIons.All.Where(i => i.IsHex).Select(i => i.Mz));
    }

    // ---- Glycopeptides judged alone (DDA): GlyCounter ----

    [Fact]
    public void AloneFiveIonsWithHexAndAFifthOfTheTicAreAGlycopeptide()
    {
        var (peaks, headers) = Alone(new[] { I126, I138, I144, I204, IHex, 900 }, new[] { 100.0, 100, 100, 100, 100, 1000 });
        var call = MsmsClassifier.Classify(peaks, headers, MsmsFlagSettings.Default, Ppm15).Glyco[0];
        Assert.True(call.IsLikely);
        Assert.True(call.JudgedAlone);
        Assert.Equal(5, call.Counted);
    }

    [Fact]
    public void HexLowersTheTicFractionByFivePercent()
    {
        // 500 of 2900 is 17%: short of 20% without Hex, enough with it.
        var settings = MsmsFlagSettings.Default with { MinOxoniumIons = 4 };
        var (without, h1) = Alone(new[] { I126, I138, I144, I168, I186, 900 }, new[] { 100.0, 100, 100, 100, 100, 2400 });
        var plain = MsmsClassifier.Classify(without, h1, settings, Ppm15).Glyco[0];
        Assert.False(plain.IsLikely);
        Assert.True(plain.HasEnoughIons);
        Assert.Equal(500.0 / 2900, plain.TicFraction, 6);

        var (with, h2) = Alone(new[] { I126, I138, I144, I168, IHex, 900 }, new[] { 100.0, 100, 100, 100, 100, 2400 });
        Assert.True(MsmsClassifier.Classify(with, h2, settings, Ppm15).Glyco[0].IsLikely);

        // And the fraction itself is a setting.
        Assert.True(MsmsClassifier.Classify(without, h1, settings with { MinOxoniumFraction = 0.17 }, Ppm15).Glyco[0].IsLikely);

        // In DIA the same spectra persist and need no fraction of the TIC.
        var (dia, h3) = Repeated(2, new[] { I126, I138, I144, I168, I186, 900 }, new[] { 100.0, 100, 100, 100, 100, 2400 });
        Assert.True(MsmsClassifier.Classify(dia, h3, settings, Ppm15).Glyco[0].IsLikely);
    }

    [Fact]
    public void HexBeyondTheDepthGivesNoCredit()
    {
        // Hex is the 6th most intense peak; with a depth of 5 it neither counts nor lowers the bars.
        var (peaks, headers) = Alone(new[] { I126, I138, I144, I168, IHex, 900 }, new[] { 100.0, 100, 100, 100, 50, 300 });
        var settings = MsmsFlagSettings.Default with { OxoniumPeakDepth = 5 };
        var call = MsmsClassifier.Classify(peaks, headers, settings, Ppm15).Glyco[0];
        Assert.Equal(5, call.Ions.Count);
        Assert.Equal(4, call.Counted);
        Assert.Equal(8, call.Required);
        Assert.Equal(450, call.Intensity);   // all found ions count toward the signal

        var deeper = MsmsClassifier.Classify(peaks, headers, MsmsFlagSettings.Default with { OxoniumPeakDepth = 6 }, Ppm15).Glyco[0];
        Assert.Equal(5, deeper.Counted);
        Assert.Equal(5, deeper.Required);
        Assert.True(deeper.IsLikely);
    }

    [Fact]
    public void EtdNeedsHalfTheIonsAFifthOfTheFractionAndLooksTwiceAsDeep()
    {
        // 4 ions, 400 of 4400 (9%): not HCD's 8 and 20%, but ETD's 4 and 5%.
        var mz = new[] { I126, I138, I144, I204, 900 };
        var intensity = new[] { 100.0, 100, 100, 100, 4000 };
        var (hcd, h1) = Alone(mz, intensity);
        Assert.False(MsmsClassifier.Classify(hcd, h1, MsmsFlagSettings.Default, Ppm15).Glyco[0].IsLikely);

        var (etd, h2) = Alone(mz, intensity, "ETD");
        var call = MsmsClassifier.Classify(etd, h2, MsmsFlagSettings.Default, Ppm15).Glyco[0];
        Assert.True(call.IsLikely);
        Assert.Equal(4, call.Required);

        // Depth 2 for HCD keeps 1 ion (rank 2); ETD looks 4 deep: 3 ions.
        var shallow = MsmsFlagSettings.Default with { OxoniumPeakDepth = 2 };
        Assert.Equal(1, MsmsClassifier.Classify(hcd, h1, shallow, Ppm15).Glyco[0].Counted);
        Assert.Equal(3, MsmsClassifier.Classify(etd, h2, shallow, Ppm15).Glyco[0].Counted);

        // In DIA, ETD needs half the ions too, and no fraction of the TIC.
        var (dia, h3) = Repeated(2, mz, intensity, "ETD");
        var persistent = MsmsClassifier.Classify(dia, h3, MsmsFlagSettings.Default, Ppm15).Glyco[0];
        Assert.Equal(4, persistent.Required);
        Assert.True(persistent.IsLikely);
    }

    [Fact]
    public void WithoutADocumentEachAnalyzerHasItsOwnTolerance()
    {
        // Orbitrap and ion trap spectra of one window: HexNAc at 204.0867, and at 204.3 and 204.25 in the ion trap
        // (245 ppm apart: linked only at the ion trap's 0.5 m/z).
        var (peaks, headers) = Pass(
            Ms2(0, 500, 525, new[] { I204 }, new[] { 100.0 }),
            Ms2(1, 500, 525, new[] { 204.3 }, new[] { 100.0 }, analyzer: MassAnalyzer.IonTrap),
            Ms2(2, 500, 525, new[] { I204 }, new[] { 100.0 }),
            Ms2(3, 500, 525, new[] { 204.25 }, new[] { 100.0 }, analyzer: MassAnalyzer.IonTrap));
        var flags = MsmsClassifier.Classify(peaks, headers, MsmsFlagSettings.Default, tolerance: null);
        Assert.Null(flags.Tolerance);
        Assert.Equal(new[] { 0, 1, 2, 3 }, flags.Glyco.Keys.OrderBy(s => s));
        Assert.Equal(new[] { (double)204.3f }, flags.Glyco[1].PeakMz);
        Assert.Equal(1.0, flags.ToleranceFor(headers[1]).WidthAt(204.3), 9);
        Assert.Equal(204.0867 * 30e-6, flags.ToleranceFor(headers[0]).WidthAt(204.0867), 9);

        // The document's tolerance applies to every spectrum.
        var document = MsmsClassifier.Classify(peaks, headers, MsmsFlagSettings.Default, Ppm15);
        Assert.Equal(new[] { 0, 2 }, document.Glyco.Keys.OrderBy(s => s));
        Assert.Equal(Ppm15, document.ToleranceFor(headers[1]));
    }

    [Fact]
    public void ClassifyingCanBeCancelled()
    {
        var (peaks, headers) = Repeated(2, new[] { I204 }, new[] { 100.0 });
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        Assert.Throws<OperationCanceledException>(() => MsmsClassifier.Classify(peaks, headers, MsmsFlagSettings.Default, Ppm15, null, cts.Token));
    }

    [Fact]
    public void FragmentLinkingUsesTheFragmentSettings()
    {
        var linking = (MsmsFlagSettings.Default with { FragmentMinScans = 3, FragmentGapTolerance = 2 }).FragmentLinking;
        Assert.Equal(3, linking.MinScans);
        Assert.Equal(2, linking.GapTolerance);
        Assert.Equal(2, MsmsFlagSettings.Default.FragmentMinScans);
        Assert.Equal(1, MsmsFlagSettings.Default.FragmentGapTolerance);
        Assert.Same(OxoniumIons.Common, MsmsFlagSettings.Default.Ions);
        Assert.Same(OxoniumIons.All, (MsmsFlagSettings.Default with { AllOxoniumIons = true }).Ions);
    }

    // ---- Phosphate loss ----

    private const double Loss2 = 600.0 - 97.97689557287 / 2;   // 551.0115522
    private const double Loss3 = 600.0 - 97.97689557287 / 3;   // 567.3410348

    [Fact]
    public void TheSelectedPrecursorLosingH3po4InNeighboringSpectraIsFlagged()
    {
        var spectra = Enumerable.Range(0, 2)
            .Select(i => Ms2(i, 590, 610, new[] { 300.0, 551.0116, 700 }, new[] { 50.0, 400, 100 }, selectedMz: 600.0, selectedCharge: 2))
            .ToArray();
        var (peaks, headers) = Pass(spectra);
        var flags = MsmsClassifier.Classify(peaks, headers, MsmsFlagSettings.Default, Ppm15);
        var call = flags.PhosphoLoss[1];
        Assert.True(call.IsFlagged);
        Assert.False(call.JudgedAlone);
        Assert.Equal("selected", call.Source);
        Assert.Equal(600.0, call.PrecursorMz);
        Assert.Equal(2, call.Charge);
        Assert.Equal(551.0115522, call.LossMz, 6);
        Assert.Equal(400, call.Intensity);
        Assert.Equal((double)551.0116f, call.PeakMz);
        Assert.Equal(1, call.Rank);
        Assert.Equal(400.0 / 550, call.TicFraction, 6);
        Assert.Equal(new[] { 0, 1 }, flags.PhosphoScans.OrderBy(s => s));
        var region = Assert.Single(flags.Regions);
        Assert.Equal(MsmsRegionKind.PhosphoLoss, region.Kind);
        Assert.Equal((0, 1, 2), (region.FirstScan, region.LastScan, region.Spectra));
        Assert.Equal(600.0, region.PrecursorMz);
        Assert.Equal(2, region.Charge);
    }

    [Fact]
    public void InDiaALossIsFlaggedWhateverItsRank()
    {
        // The loss is the 3rd most intense peak: past a rank limit of 2, which only spectra judged alone use.
        SpectrumData Spectrum(int i, double lower) =>
            Ms2(i, lower, lower + 20, new[] { 300.0, Loss2, 700 }, new[] { 500.0, 100, 400 }, selectedMz: 600.0, selectedCharge: 2);
        var settings = MsmsFlagSettings.Default with { PhosphoLossMaxRank = 2 };
        var (dia, h1) = Pass(Spectrum(0, 590), Spectrum(1, 590));
        Assert.True(MsmsClassifier.Classify(dia, h1, settings, Ppm15).PhosphoLoss[0].IsFlagged);

        var (alone, h2) = Pass(Spectrum(0, 590));
        var call = MsmsClassifier.Classify(alone, h2, settings, Ppm15).PhosphoLoss[0];
        Assert.Equal(3, call.Rank);
        Assert.True(call.JudgedAlone);
        Assert.False(call.IsFlagged);
        Assert.True(MsmsClassifier.Classify(alone, h2, settings with { PhosphoLossMaxRank = 3 }, Ppm15).PhosphoLoss[0].IsFlagged);
    }

    [Fact]
    public void RegionsStartingTogetherListTheGlycopeptideFirst()
    {
        // One window (first seen in scan 0) has a glycopeptide losing H3PO4 in scans 2 and 4; another (first seen in
        // scan 1) an oxonium-only region in scans 1 and 3. Regions are listed by start, then glycopeptide first.
        var (peaks, headers) = Pass(
            Ms2(0, 590, 610, new[] { 900.0 }, new[] { 100.0 }, selectedMz: 600.0, selectedCharge: 2),
            Ms2(1, 700, 720, new[] { I126, I138, I144, I204, IHex }, Hundreds(5)),
            Ms2(2, 590, 610, new[] { I126, I138, I144, I204, IHex, Loss2 }, Hundreds(6), selectedMz: 600.0, selectedCharge: 2),
            Ms2(3, 700, 720, new[] { I126, I138, I144, I204, IHex }, Hundreds(5)),
            Ms2(4, 590, 610, new[] { I126, I138, I144, I204, IHex, Loss2 }, Hundreds(6), selectedMz: 600.0, selectedCharge: 2));
        var flags = MsmsClassifier.Classify(peaks, headers, MsmsFlagSettings.Default, Ppm15);
        Assert.Equal(new[] { (1, MsmsRegionKind.Glyco), (2, MsmsRegionKind.Glyco), (2, MsmsRegionKind.PhosphoLoss) },
            flags.Regions.Select(r => (r.FirstScan, r.Kind)));
    }

    [Fact]
    public void ALossPeakFromDifferentPrecursorsIsNotFlagged()
    {
        // 551.0116 persists, but it is 600 (2+) less H3PO4 in one spectrum and 583.67 (3+) less H3PO4 in the next.
        const double precursor3 = 551.0115522 + 97.97689557287 / 3;
        var (peaks, headers) = Pass(
            Ms2(0, 540, 610, new[] { Loss2 }, new[] { 100.0 }, selectedMz: 600.0, selectedCharge: 2),
            Ms2(1, 540, 610, new[] { Loss2 }, new[] { 100.0 }, selectedMz: precursor3, selectedCharge: 3));
        var flags = MsmsClassifier.Classify(peaks, headers, MsmsFlagSettings.Default, Ppm15);
        Assert.Equal(2, flags.PhosphoLoss[0].Charge);
        Assert.Equal(3, flags.PhosphoLoss[1].Charge);
        Assert.Empty(flags.PhosphoScans);
        Assert.Empty(flags.Regions);
    }

    [Fact]
    public void OnlyTheChosenChargesAreLookedFor()
    {
        var spectra = Enumerable.Range(0, 2)
            .Select(i => Ms2(i, 590, 610, new[] { Loss3 }, new[] { 100.0 }, selectedMz: 600.0, selectedCharge: 3))
            .ToArray();
        var (peaks, headers) = Pass(spectra);
        Assert.Equal(3, MsmsClassifier.Classify(peaks, headers, MsmsFlagSettings.Default, Ppm15).PhosphoLoss[0].Charge);
        Assert.Empty(MsmsClassifier.Classify(peaks, headers, MsmsFlagSettings.Default with { PhosphoCharges = new[] { 2 } }, Ppm15).PhosphoLoss);
    }

    [Fact]
    public void ALossThatDoesNotPersistIsIgnored()
    {
        var (peaks, headers) = Pass(
            Ms2(0, 590, 610, new[] { Loss2 }, new[] { 100.0 }, selectedMz: 600.0, selectedCharge: 2),
            Ms2(1, 590, 610, new[] { 300.0 }, new[] { 100.0 }, selectedMz: 600.0, selectedCharge: 2));
        Assert.Empty(MsmsClassifier.Classify(peaks, headers, MsmsFlagSettings.Default, Ppm15).PhosphoLoss);
    }

    [Fact]
    public void OnlyTheMs1ScanJustBeforeGivesPrecursors()
    {
        // The third MS1 scan is an ion trap scan, not searched: the spectrum after it has no MS1 precursor, and
        // the older Orbitrap MS1 scan's envelope is not used in its place.
        var source = new FakeSource();
        for (var i = 0; i < 3; i++)
        {
            source.Ms1(i * 0.02, new[] { 600.0, 600.5, 800 }, new[] { 1000.0, 600, 10 }, analyzer: i == 2 ? MassAnalyzer.IonTrap : MassAnalyzer.Orbitrap);
            source.Ms2(i * 0.02 + 0.01, 590, 610, new[] { 300.0, Loss2 }, new[] { 50.0, 400 });
        }
        var peaks = new MsmsPeaksObserver(Targets);
        using var observer = new PeptideLikeObserver(new PatternEnvelopeFinder((600.0, 2, 2)) { Refused = new[] { MassAnalyzer.IonTrap } },
            new KronikSettings(MinScans: 2), workers: 2);
        var index = ScanIndexBuilder.Build(source, false, new IScanObserver[] { peaks, observer });
        Assert.True(observer.Completion.Wait(TimeSpan.FromSeconds(30)));
        var flags = MsmsClassifier.Classify(peaks.Result!, index.Headers, MsmsFlagSettings.Default, Ppm15, observer.Completion.Result);
        Assert.Equal(new[] { 1, 3 }, flags.PhosphoLoss.Keys.OrderBy(s => s));
        Assert.All(flags.PhosphoLoss.Values, c => Assert.Equal("MS1", c.Source));
    }

    /// <summary>MS1 and MS2 scans alternating; the peptide-like search finds a 2+ envelope at 600 where its pattern is.</summary>
    private static (MsmsFlags Flags, PeptideLikeSignal Signal) WithPeptideLike(bool inMs1, bool inMs2, double windowLower = 590, double windowUpper = 610)
    {
        var source = new FakeSource();
        for (var i = 0; i < 3; i++)
        {
            source.Ms1(i * 0.02, inMs1 ? new[] { 600.0, 600.5, 800 } : new[] { 800.0 }, inMs1 ? new[] { 1000.0, 600, 10 } : new[] { 10.0 });
            source.Ms2(i * 0.02 + 0.01, windowLower, windowUpper,
                inMs2 ? new[] { 300.0, Loss2, 600.0, 600.5 } : new[] { 300.0, Loss2 },
                inMs2 ? new[] { 50.0, 400, 30, 20 } : new[] { 50.0, 400 });
        }
        var peaks = new MsmsPeaksObserver(Targets);
        using var observer = new PeptideLikeObserver(new PatternEnvelopeFinder((600.0, 2, 2)), new KronikSettings(MinScans: 2), workers: 2);
        var index = ScanIndexBuilder.Build(source, false, new IScanObserver[] { peaks, observer });
        Assert.True(observer.Completion.Wait(TimeSpan.FromSeconds(30)));
        var signal = observer.Completion.Result;
        var headers = index.Headers;
        return (MsmsClassifier.Classify(peaks.Result!, headers, MsmsFlagSettings.Default, Ppm15, signal), signal);
    }

    [Fact]
    public void APrecursorInTheMs1BeforeIsLookedFor()
    {
        var (flags, _) = WithPeptideLike(inMs1: true, inMs2: false);
        Assert.True(flags.HadPeptideLikePrecursors);
        var call = flags.PhosphoLoss[3];
        Assert.Equal("MS1", call.Source);
        Assert.Equal(2, call.Charge);
        Assert.Equal(600.0, call.PrecursorMz, 3);
        Assert.True(call.IsFlagged);
        Assert.Equal(new[] { 1, 3, 5 }, flags.PhosphoScans.OrderBy(s => s));
        var region = Assert.Single(flags.Regions);
        Assert.Equal((1, 5, 3), (region.FirstScan, region.LastScan, region.Spectra));
    }

    [Fact]
    public void ASpectrumShowsItsCoPersistentLossBeforeAStrongerOneThatIsNot()
    {
        // 600 (2+) is in all four MS1 scans, 610 (2+) in the first two. Both losses persist as fragments, but with
        // three spectra needed only 600's loss is found in enough of them: the first spectrum shows it, though 610's
        // loss is stronger.
        const double loss610 = 610.0 - 97.97689557287 / 2;
        var source = new FakeSource();
        for (var i = 0; i < 4; i++)
        {
            source.Ms1(i * 0.02, i < 2 ? new[] { 600.0, 600.5, 610, 610.5 } : new[] { 600.0, 600.5 }, i < 2 ? new[] { 1000.0, 600, 1000, 600 } : new[] { 1000.0, 600 });
            source.Ms2(i * 0.02 + 0.01, 590, 620, new[] { Loss2, loss610 }, new[] { 100.0, 400 });
        }
        var peaks = new MsmsPeaksObserver(Targets);
        using var observer = new PeptideLikeObserver(new PatternEnvelopeFinder((600.0, 2, 2), (610.0, 2, 2)), new KronikSettings(MinScans: 2), workers: 2);
        var index = ScanIndexBuilder.Build(source, false, new IScanObserver[] { peaks, observer });
        Assert.True(observer.Completion.Wait(TimeSpan.FromSeconds(30)));
        var flags = MsmsClassifier.Classify(peaks.Result!, index.Headers, MsmsFlagSettings.Default with { FragmentMinScans = 3 }, Ppm15,
            observer.Completion.Result);
        var first = flags.PhosphoLoss[1];
        Assert.Equal(600.0, first.PrecursorMz, 3);
        Assert.True(first.IsFlagged);
        Assert.Equal(new[] { 1, 3, 5, 7 }, flags.PhosphoScans.OrderBy(s => s));
        Assert.Equal(600.0, Assert.Single(flags.Regions).PrecursorMz, 3);
    }

    [Fact]
    public void APrecursorLeftInTheMs2IsLookedFor()
    {
        var (flags, _) = WithPeptideLike(inMs1: false, inMs2: true);
        Assert.Equal("MS2", flags.PhosphoLoss[1].Source);
        Assert.Equal(new[] { 1, 3, 5 }, flags.PhosphoScans.OrderBy(s => s));
    }

    [Fact]
    public void APrecursorOutsideTheIsolationWindowIsNot()
    {
        var (flags, _) = WithPeptideLike(inMs1: true, inMs2: false, windowLower: 610, windowUpper: 630);
        Assert.Empty(flags.PhosphoLoss);
    }
}
