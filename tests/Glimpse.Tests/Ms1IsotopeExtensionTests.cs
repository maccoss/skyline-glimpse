using Glimpse.Core.Assignment;
using Glimpse.Core.Chemistry;
using Glimpse.Core.Document;
using Glimpse.Core.Scans;
using Glimpse.Features;
using Glimpse.Pwiz;
using Xunit;

namespace Glimpse.Tests;

public class Ms1IsotopeExtensionTests
{
    /// <summary>
    /// A model with isotopes exactly 1 Da apart (0.5 m/z at 2+) and these abundances, keeping those at or above the
    /// cutoff; it records the masses it was asked about.
    /// </summary>
    private sealed class FixedModel : IPeptideIsotopeModel
    {
        private static readonly double[] Abundance = { 0.6, 1.0, 0.8, 0.4, 0.15, 0.04, 0.005 };

        public List<double> Masses { get; } = new();

        public IReadOnlyList<ModelIsotope> Isotopes(double monoisotopicMass, double minAbundance)
        {
            Masses.Add(monoisotopicMass);
            return Abundance.Select((a, k) => new ModelIsotope(k, k * 1.0, a)).Where(i => i.Abundance >= minAbundance).ToList();
        }
    }

    private static readonly DocProtein Protein = new("P", null, null, null);

    /// <summary>AAK 2+ at 500 with the document's M, M+1 and M+2.</summary>
    private static DocPrecursor Aak(string file = "run1.raw") =>
        Docs.Precursor(new DocProtein("P", null, null, null), "AAK", 2, 500.0, file, 0, 2.5,
            ("precursor", 2, 500.0), ("precursor [M+1]", 2, 500.5), ("precursor [M+2]", 2, 501.0));

    [Fact]
    public void IsotopesPastTheDocumentsLastAreTheModelsAboveTheCutoff()
    {
        var model = new FixedModel();
        var extension = new Ms1IsotopeExtension(model);
        Assert.Equal(0.01, extension.MinAbundance);
        var last = new TheoreticalIon(501.0, IonType.Precursor, 2, 2, "M+2");

        var beyond = extension.Beyond(500.0, 2, last);
        Assert.Equal(new[] { 501.5, 502.0, 502.5 }, beyond.Select(i => i.Mz));   // M+6 at 0.5% is below 1%
        Assert.Equal(new[] { "M+3", "M+4", "M+5" }, beyond.Select(i => i.Label));
        Assert.Equal(new[] { 3, 4, 5 }, beyond.Select(i => i.Ordinal));
        Assert.All(beyond, i => Assert.Equal((IonType.Precursor, 2), (i.Type, i.Charge)));
        Assert.Equal(997.98544706624, model.Masses.Single(), 9);   // the neutral mass: (500 - proton) x 2

        Assert.Equal(new[] { 501.5, 502.0 }, new Ms1IsotopeExtension(model, 0.1).Beyond(500.0, 2, last).Select(i => i.Mz));
        Assert.Equal(new[] { "M+5" }, extension.Beyond(500.0, 2, last with { Ordinal = 4 }).Select(i => i.Label));

        // A negative ion: the mass adds the proton back, the spacing is per |z|.
        model.Masses.Clear();
        var negative = extension.Beyond(500.0, -2, last with { Charge = -2 });
        Assert.Equal(new[] { 501.5, 502.0, 502.5 }, negative.Select(i => i.Mz));
        Assert.All(negative, i => Assert.Equal(-2, i.Charge));
        Assert.Equal(1002.01455293376, model.Masses.Single(), 9);

        Assert.Empty(extension.Beyond(500.0, 0, last));             // uncharged: nothing to space
        Assert.Empty(extension.Beyond(double.NaN, 2, last));
        Assert.Empty(extension.Beyond(Aak(), Array.Empty<TheoreticalIon>()));
    }

    [Fact]
    public void TheDocumentsIsotopesAreItsPrecursorTransitionsOrMToM2()
    {
        var aak = Aak();
        aak.Transitions.Add(new DocTransition("y2", 1, 300.0));
        Assert.Equal(new[] { "M", "M+1", "M+2" }, Ms1Isotopes.Document(aak).Select(i => i.Label));
        Assert.Equal(new[] { 500.0, 500.5, 501.0 }, Ms1Isotopes.Document(aak).Select(i => i.Mz));

        var bare = Docs.Precursor(Protein, "CCK", 3, 400.0, "run1.raw", 0, 1);
        var fallback = Ms1Isotopes.Document(bare);
        Assert.Equal(new[] { "M", "M+1", "M+2" }, fallback.Select(i => i.Label));
        Assert.Equal(400.0 + 2 * 1.00335483778 / 3, fallback[2].Mz, 9);

        // The last: the highest M+k, and the farther of two with the same k (M-1 parses as 0 too).
        var m = new TheoreticalIon(500.0, IonType.Precursor, 0, 2, "M");
        var mMinus1 = new TheoreticalIon(499.5, IonType.Precursor, 0, 2, "M-1");
        var m1 = new TheoreticalIon(500.5, IonType.Precursor, 1, 2, "M+1");
        Assert.Equal(m1, Ms1Isotopes.Last(new[] { m1, m, mMinus1 }));
        Assert.Equal(m, Ms1Isotopes.Last(new[] { m, mMinus1 }));
        Assert.Equal(m, Ms1Isotopes.Last(new[] { mMinus1, m }));
        Assert.Equal(m, Ms1Isotopes.Last(new[] { m, m1 with { Mz = double.NaN } }));
        Assert.Null(Ms1Isotopes.Last(Array.Empty<TheoreticalIon>()));
    }

    [Fact]
    public void AnMs1SpectrumClaimsFurtherIsotopesWhileTheyAreThere()
    {
        // M to M+4, nothing at M+5 (502.5), then a peak at M+6 (503.0). The model (cutoff 0.1%) expects M+6 too,
        // but the walk stops at the first missing isotope, so it is not claimed.
        var spectrum = FakeSource.Spectrum(0, 1, 1.0,
            new[] { 500.0, 500.5, 501.0, 501.5, 502.0, 503.0 }, new[] { 60.0, 100, 80, 40, 15, 7 }, 10, double.NaN, double.NaN);
        var aak = Aak();
        var settings = DocumentSettings.Default;

        var plain = SpectrumAnnotator.Annotate(spectrum, new[] { aak }, LabelOptions.Default, settings);
        var p = Assert.Single(plain.Precursors);
        Assert.Equal((3, 3, 240.0), (p.MatchedIons, p.TheoreticalIons, p.ExplainedIntensity));
        Assert.Null(plain.ByPeak[3]);

        var options = LabelOptions.Default with { Ms1Extension = new Ms1IsotopeExtension(new FixedModel(), 0.001) };
        var extended = SpectrumAnnotator.Annotate(spectrum, new[] { aak }, options, settings);
        var e = Assert.Single(extended.Precursors);
        // M+3 and M+4 found, M+5 tried and missing: the walk stops there.
        Assert.Equal((5, 6, 295.0), (e.MatchedIons, e.TheoreticalIons, e.ExplainedIntensity));
        Assert.Equal(295.0, e.UniqueIntensity);
        Assert.Equal("M+3", Assert.Single(extended.ByPeak[3]!).Ion.Label);
        Assert.Equal("M+4", Assert.Single(extended.ByPeak[4]!).Ion.Label);
        Assert.Null(extended.ByPeak[5]);
        Assert.Equal(295.0 / 302.0, extended.AssignedFraction, 9);
        // Still labeled once, at the monoisotopic peak.
        Assert.Equal("AAK 2+", PeakLabels.ForPeak(extended.ByPeak[0]!, 1, all: false));
        Assert.Null(PeakLabels.ForPeak(extended.ByPeak[3]!, 1, all: false));

        // The document's last isotope missing: nothing past it is claimed, though M+3 is there.
        var gap = FakeSource.Spectrum(0, 1, 1.0, new[] { 500.0, 500.5, 501.5 }, new[] { 60.0, 100, 40 }, 10, double.NaN, double.NaN);
        var g = Assert.Single(SpectrumAnnotator.Annotate(gap, new[] { aak }, options, settings).Precursors);
        Assert.Equal((2, 3, 160.0), (g.MatchedIons, g.TheoreticalIons, g.ExplainedIntensity));

        // MS2 is not extended: only the document's fragment is matched.
        aak.Transitions.Add(new DocTransition("y2", 1, 300.0));
        var ms2 = FakeSource.Spectrum(0, 2, 1.0, new[] { 300.0, 501.0, 501.5, 502.0 }, new[] { 50.0, 9, 8, 7 }, 10, 495, 505);
        var ms2Options = options with { Source = LabelSource.DocumentTransitions };
        var f = Assert.Single(SpectrumAnnotator.Annotate(ms2, new[] { aak }, ms2Options, settings).Precursors);
        Assert.Equal((1, 1, 50.0), (f.MatchedIons, f.TheoreticalIons, f.ExplainedIntensity));
    }

    [Fact]
    public void TheDocumentPassCountsFurtherIsotopesWhileTheyAreThere()
    {
        var protein = new DocProtein("P", null, null, null);
        Docs.Precursor(protein, "AAK", 2, 500.0, "run1.raw", 0, 2.5,
            ("precursor", 2, 500.0), ("precursor [M+1]", 2, 500.5), ("precursor [M+2]", 2, 501.0));
        var source = new FakeSource()
            .Ms1(1, new[] { 500.0, 500.5, 501.0, 501.5, 502.0, 503.0 }, new[] { 60.0, 100, 80, 40, 15, 7 })
            .Ms1(2, new[] { 500.0, 500.5, 501.5, 502.0 }, new[] { 30.0, 50, 20, 8 })   // no M+2: no M+3 or M+4
            .Ms1(3, new[] { 500.0, 500.5, 501.0, 501.5 }, new[] { 6.0, 10, 8, 4 });   // outside the peak

        DocumentSignals Measure(Ms1IsotopeExtension? extension)
        {
            var observer = new DocumentSignalObserver(Docs.Model(protein), "run1.raw", DocumentSettings.Default, ms1Extension: extension);
            ScanIndexBuilder.Build(source, false, new IScanObserver[] { observer });
            return observer.Result!;
        }

        var plain = Measure(null);
        Assert.Equal(new[] { 240f, 80f, 0f }, plain.AssignedIntensity);
        var xic = plain.Xics.Values.Single();
        Assert.Equal(new[] { 240f, 80f, 24f }, xic.Ms1Values);

        var extended = Measure(new Ms1IsotopeExtension(new FixedModel(), 0.001));
        Assert.Equal(new[] { 295f, 80f, 0f }, extended.AssignedIntensity);
        var ext = extended.Xics.Values.Single();
        Assert.Equal(new[] { 295f, 80f, 28f }, ext.Ms1Values);   // the margin scan's XIC extends too (M+3 there)
        // Claimed inside the peak only: M to M+4 in the first scan, M and M+1 in the second.
        Assert.Equal(new[] { 60f, 100, 80, 40, 15, 30, 50 }, ext.Ms1Claims!.Intensities);
        Assert.Equal(new[] { 0, 0, 0, 0, 0, 1, 1 }, ext.Ms1Claims.Peaks.Select(PeakClaims.ScanOf));
    }

    [Fact]
    public void TheAveragineModelGivesHardkloresDistributionByIsotope()
    {
        var model = new AveragineIsotopeModel(new PwizEnvelopeModel());
        var isotopes = model.Isotopes(2000.0, 0.01);

        Assert.Equal(Enumerable.Range(0, isotopes.Count), isotopes.Select(i => i.Index));
        Assert.All(isotopes, i => Assert.Equal(i.Index * 1.00286864, i.MassShift, 3));
        Assert.All(isotopes, i => Assert.InRange(i.Abundance, 0.01, 1.0));
        Assert.Equal(1.0, isotopes.Max(i => i.Abundance));
        Assert.Equal(1, isotopes.MaxBy(i => i.Abundance).Index);   // at 2 kDa M+1 is the most abundant
        Assert.True(isotopes.Count >= 5, $"{isotopes.Count} isotopes");

        var fewer = model.Isotopes(2000.0, 0.2);
        Assert.True(fewer.Count < isotopes.Count);
        Assert.All(fewer, i => Assert.True(i.Abundance >= 0.2));
        Assert.Equal(0, fewer[0].Index);

        // Heavier: the distribution moves out (M+2 or later is the most abundant at 5 kDa).
        Assert.True(model.Isotopes(5000.0, 0.01).MaxBy(i => i.Abundance).Index >= 2);
        Assert.Empty(model.Isotopes(0, 0.01));
        Assert.Empty(model.Isotopes(double.NaN, 0.01));
    }
}
