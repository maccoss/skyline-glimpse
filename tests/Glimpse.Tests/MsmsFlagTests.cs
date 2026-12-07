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

    private static SpectrumData Ms2(int index, double lower, double upper, double[] mz, double[] intensity,
        string? dissociation = null, double? selectedMz = null, int? selectedCharge = null, MassAnalyzer analyzer = MassAnalyzer.Orbitrap,
        bool centroided = true)
    {
        var order = Enumerable.Range(0, mz.Length).OrderBy(i => mz[i]).ToArray();
        var s = FakeSource.Spectrum(index, 2, index * 0.01, order.Select(i => mz[i]).ToArray(), order.Select(i => intensity[i]).ToArray(), 10f, lower, upper);
        return new SpectrumData(s.Header with { Analyzer = analyzer, Centroided = centroided }, s.Mz, s.Intensity,
            s.Details with { Dissociation = dissociation, SelectedIonMz = selectedMz, SelectedIonCharge = selectedCharge });
    }

    private static (MsmsTopPeaks Peaks, ScanHeader[] Headers) Pass(int depth, params SpectrumData[] spectra)
    {
        var observer = new MsmsTopPeaksObserver(depth);
        observer.Begin(spectra.Length, 0, 1);
        foreach (var s in spectra)
            observer.Observe(s);
        observer.End();
        return (observer.Result!, spectra.Select(s => s.Header).ToArray());
    }

    private static (MsmsTopPeaks Peaks, ScanHeader[] Headers) Pass(params SpectrumData[] spectra) => Pass(MsmsTopPeaksObserver.DefaultDepth, spectra);

    /// <summary>The same spectrum <paramref name="times"/> times in a row in one isolation window.</summary>
    private static (MsmsTopPeaks Peaks, ScanHeader[] Headers) Repeated(int times, double[] mz, double[] intensity, string? dissociation = null) =>
        Pass(Enumerable.Range(0, times).Select(i => Ms2(i, 500, 525, mz, intensity, dissociation)).ToArray());

    private static double[] Hundreds(int n) => Enumerable.Repeat(100.0, n).ToArray();

    // ---- MsmsTopPeaks ----

    [Fact]
    public void TopKeepsTheMostIntensePeaksByMzWithTheirRanks()
    {
        var (mz, intensity, rank) = MsmsTopPeaksObserver.Top(new[] { 100.0, 200, 300, 400 }, new[] { 5.0, 20, 10, 20 }, 3);
        Assert.Equal(new[] { 200f, 300f, 400f }, mz);
        Assert.Equal(new[] { 20f, 10f, 20f }, intensity);
        Assert.Equal(new byte[] { 1, 3, 2 }, rank);   // equal intensities rank by m/z

        var (few, _, fewRank) = MsmsTopPeaksObserver.Top(new[] { 100.0, 200 }, new[] { 1.0, 2 }, 50);
        Assert.Equal(new[] { 100f, 200f }, few);
        Assert.Equal(new byte[] { 2, 1 }, fewRank);
    }

    [Fact]
    public void ObserverKeepsOnlyMsmsSpectraWithTheirPrecursorAndDissociation()
    {
        var ms1 = FakeSource.Spectrum(0, 1, 0, new[] { 400.0 }, new[] { 10.0 }, 10f, double.NaN, double.NaN);
        var ms2 = Ms2(1, 500, 525, new[] { 150.0, 250, 350 }, new[] { 30.0, 10, 20 }, "ETD", 512.3, 3);
        var plain = Ms2(2, 500, 525, new[] { 150.0 }, new[] { 30.0 });
        var (peaks, _) = Pass(2, ms1, ms2, plain);

        Assert.Equal(2, peaks.Depth);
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
        var (peaks, _) = Pass(Ms2(0, 500, 525, new[] { 100.0, 100.01, 100.02, 101 }, new[] { 5.0, 9, 7, 1 }));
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
        var (peaks, _) = Pass(Ms2(0, 500, 525, new[] { 100.0, 100.01, 100.02 }, new[] { 5.0, 9, 7 }));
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
        Assert.Equal(electron, MsmsTopPeaksObserver.IsElectron(dissociation));

    [Theory]
    [InlineData(0)]
    [InlineData(256)]
    public void ObserverKeepsFrom1To255Peaks(int depth) =>
        Assert.Throws<ArgumentOutOfRangeException>(() => new MsmsTopPeaksObserver(depth));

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

    [Fact]
    public void FragmentsPersistWhenKronikLinksThemAcrossTheWindowsSpectra()
    {
        // One window: 204.0867 in scans 0, 2 and 4 (2 of 3 each time); 300 only in scan 1. Another window, seen once,
        // is judged alone (as DDA is).
        var (peaks, headers) = Pass(
            Ms2(0, 500, 525, new[] { I204, 300.5 }, new[] { 100.0, 5 }),
            Ms2(1, 500, 525, new[] { 300.0 }, new[] { 50.0 }),
            Ms2(2, 500, 525, new[] { 204.0869 }, new[] { 90.0 }),   // 1 ppm off
            Ms2(3, 500, 525, Array.Empty<double>(), Array.Empty<double>()),
            Ms2(4, 500, 525, new[] { I204 }, new[] { 80.0 }),
            Ms2(5, 600, 625, new[] { I204 }, new[] { 80.0 }));
        var (persists, dda, ms2) = MsmsClassifier.Persistence(peaks, headers, new KronikSettings(0, 1, 2), Ppm15);
        Assert.False(dda);
        Assert.Equal(6, ms2);
        Assert.Equal(new[] { true, false }, persists[0]);
        Assert.Equal(new[] { false }, persists[1]);
        Assert.Equal(new[] { true }, persists[2]);
        Assert.Empty(persists[3]!);
        Assert.Equal(new[] { true }, persists[4]);
        Assert.Equal(new[] { true }, persists[5]);

        // No gap allowed: 0, 2 and 4 are not neighbors.
        var (strict, _, _) = MsmsClassifier.Persistence(peaks, headers, new KronikSettings(0, 0, 2), Ppm15);
        Assert.Equal(new[] { false, false }, strict[0]);
        Assert.Equal(new[] { false }, strict[4]);

        // Three scans needed: 0, 2 and 4 still make it with a gap of 1.
        var (three, _, _) = MsmsClassifier.Persistence(peaks, headers, new KronikSettings(0, 1, 3), Ppm15);
        Assert.Equal(new[] { true, false }, three[0]);
        var (four, _, _) = MsmsClassifier.Persistence(peaks, headers, new KronikSettings(0, 1, 4), Ppm15);
        Assert.Equal(new[] { false, false }, four[0]);

        // One scan: everything persists.
        var (one, _, _) = MsmsClassifier.Persistence(peaks, headers, new KronikSettings(0, 1, 1), Ppm15);
        Assert.Equal(new[] { true }, one[5]);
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
    public void InDdaEveryPeakPersists()
    {
        // More windows than a DIA method has: each spectrum is judged alone.
        var spectra = Enumerable.Range(0, PeptideLikeObserver.MaxDiaWindows + 1)
            .Select(i => Ms2(i, 400 + i, 401 + i, new[] { I204, 300 }, new[] { 100.0, 50 })).ToArray();
        var (peaks, headers) = Pass(spectra);
        var (persists, dda, ms2) = MsmsClassifier.Persistence(peaks, headers, new KronikSettings(0, 1, 2), Ppm15);
        Assert.True(dda);
        Assert.Equal(1001, ms2);
        Assert.Equal(new[] { true, true }, persists[1000]);

        var flags = MsmsClassifier.Classify(peaks, headers, MsmsFlagSettings.Default, Ppm15);
        Assert.True(flags.IsDda);
        Assert.Equal(1001, flags.Ms2Scans);
        Assert.Equal(1001, flags.Glyco.Count);   // 204 found alone in every spectrum
    }

    [Fact]
    public void FindPersistentSkipsPeaksThatDoNotPersist()
    {
        var (peaks, _) = Pass(Ms2(0, 500, 525, new[] { 100.0, 100.01, 100.02 }, new[] { 5.0, 9, 7 }));
        Assert.Equal(1, MsmsClassifier.FindPersistent(peaks, 0, new[] { true, true, true }, 100.0, 100.02));
        Assert.Equal(2, MsmsClassifier.FindPersistent(peaks, 0, new[] { true, false, true }, 100.0, 100.02));
        Assert.Equal(0, MsmsClassifier.FindPersistent(peaks, 0, new[] { true, false, true }, 100.0, 100.01));
        Assert.Equal(-1, MsmsClassifier.FindPersistent(peaks, 0, new[] { false, false, true }, 100.0, 100.01));
        Assert.Equal(-1, MsmsClassifier.FindPersistent(peaks, 0, new[] { true, true, true }, 100.03, 101));
    }

    // ---- Glycopeptides ----

    [Fact]
    public void FiveIonsWithHexAndAFifthOfTheTicAreAGlycopeptide()
    {
        // Hex lowers GlyCounter's 8 of 17 to 5; the ions make up 500 of 1500.
        var (peaks, headers) = Repeated(2, new[] { I126, I138, I144, I204, IHex, 900 }, new[] { 100.0, 100, 100, 100, 100, 1000 });
        var flags = MsmsClassifier.Classify(peaks, headers, MsmsFlagSettings.Default, Ppm15);
        var call = flags.Glyco[1];
        Assert.True(call.IsLikely);
        Assert.Equal(5, call.Ions.Count);
        Assert.Equal(5, call.WithinDepth);
        Assert.Equal(5, call.Required);
        Assert.Equal(500, call.Intensity);
        Assert.Equal(new[] { 126.055f, 138.055f, 144.0655f, 163.0601f, 204.0867f }.Select(m => (double)m), call.PeakMz.OrderBy(m => m));
        Assert.Equal(1.0 / 3, call.TicFraction, 6);
        Assert.Equal(new[] { 0, 1 }, flags.GlycoScans.OrderBy(s => s));
        Assert.False(flags.IsDda);
        Assert.False(flags.HadPeptideLikePrecursors);
        Assert.Equal(Ppm15, flags.Tolerance);
    }

    [Fact]
    public void WithoutHexEightOfTheCommonIonsAreNeeded()
    {
        var (peaks, headers) = Repeated(2, new[] { I126, I138, I144, I168, I186, I204, 900 }, new[] { 100.0, 100, 100, 100, 100, 100, 100 });
        var call = MsmsClassifier.Classify(peaks, headers, MsmsFlagSettings.Default, Ppm15).Glyco[0];
        Assert.False(call.IsLikely);
        Assert.Equal(6, call.WithinDepth);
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
    public void HexLowersTheTicFractionByFivePercent()
    {
        // 500 of 2900 is 17%: short of 20% without Hex, enough with it.
        var settings = MsmsFlagSettings.Default with { MinOxoniumIons = 4 };
        var (without, h1) = Repeated(2, new[] { I126, I138, I144, I168, I186, 900 }, new[] { 100.0, 100, 100, 100, 100, 2400 });
        var plain = MsmsClassifier.Classify(without, h1, settings, Ppm15).Glyco[0];
        Assert.False(plain.IsLikely);
        Assert.Equal(500.0 / 2900, plain.TicFraction, 6);

        var (with, h2) = Repeated(2, new[] { I126, I138, I144, I168, IHex, 900 }, new[] { 100.0, 100, 100, 100, 100, 2400 });
        Assert.True(MsmsClassifier.Classify(with, h2, settings, Ppm15).Glyco[0].IsLikely);

        // And the fraction itself is a setting.
        Assert.True(MsmsClassifier.Classify(without, h1, settings with { MinOxoniumFraction = 0.17 }, Ppm15).Glyco[0].IsLikely);
    }

    [Fact]
    public void HexBeyondTheDepthGivesNoCredit()
    {
        // Hex is the 6th most intense peak; with a depth of 5 it neither counts nor lowers the bars.
        var (peaks, headers) = Repeated(2, new[] { I126, I138, I144, I168, IHex, 900 }, new[] { 100.0, 100, 100, 100, 50, 300 });
        var settings = MsmsFlagSettings.Default with { OxoniumPeakDepth = 5 };
        var call = MsmsClassifier.Classify(peaks, headers, settings, Ppm15).Glyco[0];
        Assert.Equal(5, call.Ions.Count);
        Assert.Equal(4, call.WithinDepth);
        Assert.Equal(8, call.Required);
        Assert.Equal(450, call.Intensity);   // all found ions count toward the signal

        var deeper = MsmsClassifier.Classify(peaks, headers, MsmsFlagSettings.Default with { OxoniumPeakDepth = 6 }, Ppm15).Glyco[0];
        Assert.Equal(5, deeper.WithinDepth);
        Assert.Equal(5, deeper.Required);
        Assert.True(deeper.IsLikely);
    }

    [Fact]
    public void EtdNeedsHalfTheIonsAFifthOfTheFractionAndLooksTwiceAsDeep()
    {
        // 4 ions, 400 of 4400 (9%): not HCD's 8 and 20%, but ETD's 4 and 5%.
        var mz = new[] { I126, I138, I144, I204, 900 };
        var intensity = new[] { 100.0, 100, 100, 100, 4000 };
        var (hcd, h1) = Repeated(2, mz, intensity);
        Assert.False(MsmsClassifier.Classify(hcd, h1, MsmsFlagSettings.Default, Ppm15).Glyco[0].IsLikely);

        var (etd, h2) = Repeated(2, mz, intensity, "ETD");
        var call = MsmsClassifier.Classify(etd, h2, MsmsFlagSettings.Default, Ppm15).Glyco[0];
        Assert.True(call.IsLikely);
        Assert.Equal(4, call.Required);

        // Depth 2 for HCD keeps 1 ion (rank 2); ETD looks 4 deep: 3 ions.
        var shallow = MsmsFlagSettings.Default with { OxoniumPeakDepth = 2 };
        Assert.Equal(1, MsmsClassifier.Classify(hcd, h1, shallow, Ppm15).Glyco[0].WithinDepth);
        Assert.Equal(3, MsmsClassifier.Classify(etd, h2, shallow, Ppm15).Glyco[0].WithinDepth);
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

        // Counting every peak (1 scan), the first spectrum is a glycopeptide too.
        var single = MsmsClassifier.Classify(peaks, headers, MsmsFlagSettings.Default with { FragmentMinScans = 1 }, Ppm15);
        Assert.Equal(new[] { 0, 2 }, single.GlycoScans.OrderBy(s => s));
    }

    // ---- Review fixes (PR 9) ----

    [Fact]
    public void ZeroIntensityEntriesAreNotPeaks()
    {
        var (mz, intensity, rank) = MsmsTopPeaksObserver.Top(new[] { 100.0, 200, 300 }, new[] { 0.0, 5, 0 }, 50);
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
    public void ProfileSpectraAreNotKept()
    {
        var (peaks, _) = Pass(Ms2(0, 500, 525, new[] { I204 }, new[] { 100.0 }, centroided: false),
            Ms2(1, 500, 525, new[] { I204 }, new[] { 100.0 }));
        Assert.False(peaks.Has(0));
        Assert.True(peaks.Has(1));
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
        Assert.Equal(1, call.WithinDepth);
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
        var top = new MsmsTopPeaksObserver();
        using var observer = new PeptideLikeObserver(new PatternEnvelopeFinder((600.0, 2, 2)) { Refused = new[] { MassAnalyzer.IonTrap } },
            new KronikSettings(MinScans: 2), workers: 2);
        var index = ScanIndexBuilder.Build(source, false, new IScanObserver[] { top, observer });
        Assert.True(observer.Completion.Wait(TimeSpan.FromSeconds(30)));
        var flags = MsmsClassifier.Classify(top.Result!, index.Headers, MsmsFlagSettings.Default, Ppm15, observer.Completion.Result);
        Assert.Equal(new[] { 1, 3 }, flags.PhosphoLoss.Keys.OrderBy(s => s));
        Assert.All(flags.PhosphoLoss.Values, c => Assert.Equal("MS1", c.Source));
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
    public void TheSelectedPrecursorLosingH3po4IsFlagged()
    {
        var spectra = Enumerable.Range(0, 2)
            .Select(i => Ms2(i, 590, 610, new[] { 300.0, 551.0116, 700 }, new[] { 50.0, 400, 100 }, selectedMz: 600.0, selectedCharge: 2))
            .ToArray();
        var (peaks, headers) = Pass(spectra);
        var flags = MsmsClassifier.Classify(peaks, headers, MsmsFlagSettings.Default, Ppm15);
        var call = flags.PhosphoLoss[1];
        Assert.True(call.IsFlagged);
        Assert.Equal("selected", call.Source);
        Assert.Equal(600.0, call.PrecursorMz);
        Assert.Equal(2, call.Charge);
        Assert.Equal(551.0115522, call.LossMz, 6);
        Assert.Equal(400, call.Intensity);
        Assert.Equal((double)551.0116f, call.PeakMz);
        Assert.Equal(1, call.Rank);
        Assert.Equal(400.0 / 550, call.TicFraction, 6);
        Assert.Equal(new[] { 0, 1 }, flags.PhosphoScans.OrderBy(s => s));
    }

    [Fact]
    public void ALossBelowTheRankLimitIsReportedButNotFlagged()
    {
        // The loss is the 3rd most intense peak.
        var spectra = Enumerable.Range(0, 2)
            .Select(i => Ms2(i, 590, 610, new[] { 300.0, Loss2, 700 }, new[] { 500.0, 100, 400 }, selectedMz: 600.0, selectedCharge: 2))
            .ToArray();
        var (peaks, headers) = Pass(spectra);
        var settings = MsmsFlagSettings.Default with { PhosphoLossMaxRank = 2 };
        var call = MsmsClassifier.Classify(peaks, headers, settings, Ppm15).PhosphoLoss[0];
        Assert.Equal(3, call.Rank);
        Assert.False(call.IsFlagged);
        Assert.True(MsmsClassifier.Classify(peaks, headers, settings with { PhosphoLossMaxRank = 3 }, Ppm15).PhosphoLoss[0].IsFlagged);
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
        var top = new MsmsTopPeaksObserver();
        using var observer = new PeptideLikeObserver(new PatternEnvelopeFinder((600.0, 2, 2)), new KronikSettings(MinScans: 2), workers: 2);
        var index = ScanIndexBuilder.Build(source, false, new IScanObserver[] { top, observer });
        Assert.True(observer.Completion.Wait(TimeSpan.FromSeconds(30)));
        var signal = observer.Completion.Result;
        var headers = index.Headers;
        return (MsmsClassifier.Classify(top.Result!, headers, MsmsFlagSettings.Default, Ppm15, signal), signal);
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
