using Glimpse.Core.Chemistry;
using Glimpse.Features.Msms;
using Xunit;

namespace Glimpse.Tests;

/// <summary>Glycan Y ions (the peptide with the first sugars of its glycan) labeled in glycopeptide spectra.</summary>
public sealed class GlycanYIonTests
{
    private static readonly MzTolerance Ppm15 = MzTolerance.Ppm(15);

    // The Y ions of a peptide of mass 1500 at 2+: alone, then with HexNAc, HexNAc2, HexNAc2-Hex and HexNAc2-Hex2.
    private const double Pep2 = 751.00727647, HexNAc2Plus = 852.54696297, Chitobiose2 = 954.08664947, Hex1 = 1035.11306097, Hex2 = 1116.13947247;

    // AANGTK (560.29182488): alone and with HexNAc, at 1+ and 2+.
    private const string Sequon = "AANGTK";
    private const double Aangtk1 = 561.29910135, AangtkHexNAc1 = 764.37847435, Aangtk2 = 281.15318891, AangtkHexNAc2 = 382.69287541;
    // ...and with HexNAc2 and HexNAc2-Hex at 1+.
    private const double AangtkChitobiose1 = 967.45784735, AangtkHex1 = 1129.51067035;

    // The sugars of the N-linked Y ions after the peptide alone: HexNAc, HexNAc-dHex, HexNAc2, HexNAc2-dHex, HexNAc2-Hex.
    private static readonly double[] Sugars = { 203.079373, 349.137282, 406.158746, 552.216655, 568.211569 };

    /// <summary>The m/z of a peptide of this mass with these sugars, from literal masses (not the code's own).</summary>
    private static double YMz(double peptideMass, double sugars, int charge) => (peptideMass + sugars) / charge + 1.00727646688;

    /// <summary>The first four sugar-bearing N-linked Y ions of a peptide at one charge.</summary>
    private static (double, double)[] FourIons(double peptideMass, int charge, double intensity) =>
        Sugars.Take(4).Select(sugars => (YMz(peptideMass, sugars, charge), intensity)).ToArray();

    private static (double[] Mz, double[] Intensity) Spectrum(params (double Mz, double Intensity)[] peaks)
    {
        var sorted = peaks.OrderBy(p => p.Mz).ToArray();
        return (sorted.Select(p => p.Mz).ToArray(), sorted.Select(p => p.Intensity).ToArray());
    }

    private static string[] Labels(GlycanYLadder ladder) => ladder.Matches.Select(m => m.Label).ToArray();

    [Fact]
    public void TheIonsAreOrionsOffsets()
    {
        Assert.Equal(new[] { 0, 203.079373, 349.137282, 406.158746, 552.216655, 568.211569, 730.264392, 892.317215 },
            GlycanYIons.NLinked.Select(i => Math.Round(i.Offset, 6)));
        Assert.Equal(new[] { "pep", "pep+HexNAc", "pep+HexNAc-dHex", "pep+HexNAc2", "pep+HexNAc2-dHex", "pep+HexNAc2-Hex", "pep+HexNAc2-Hex2", "pep+HexNAc2-Hex3" },
            GlycanYIons.NLinked.Select(i => i.Name));
        Assert.Equal(new[] { 0, 203.079373, 365.132196 }, GlycanYIons.OLinked.Select(i => Math.Round(i.Offset, 6)));
        Assert.Equal("pep+HexNAc-Hex", GlycanYIons.OLinked[2].Name);
        Assert.Equal(new[] { 0, 203.079373, 349.137282, 365.132196, 406.158746, 552.216655, 568.211569, 730.264392, 892.317215 },
            GlycanYIons.Both.Select(i => Math.Round(i.Offset, 6)));
    }

    [Theory]
    [InlineData("AANGTK", 9)]   // a sequon, and so a T
    [InlineData("AANGSK", 9)]
    [InlineData("NGT", 9)]      // the sequon is the whole peptide
    [InlineData("AANPTK", 3)]   // proline: no sequon, O-linked only
    [InlineData("AANGAK", 0)]
    [InlineData("ASK", 3)]
    [InlineData("ATK", 3)]
    [InlineData("AAGK", 0)]
    [InlineData("TGN", 3)]      // backwards is no sequon
    public void APeptideGetsTheIonsOfItsSites(string sequence, int ions)
    {
        Assert.Equal(ions, GlycanYIons.For(sequence)?.Count ?? 0);
    }

    [Theory]
    [InlineData("AANGTK", true)]
    [InlineData("AANGSK", true)]
    [InlineData("AANPTK", false)]
    [InlineData("AANGT", true)]
    [InlineData("ANG", false)]
    [InlineData("AQGTK", false)]
    public void ASequonIsNxSOrTWithoutProline(string sequence, bool expected)
    {
        Assert.Equal(expected, GlycanYIons.HasSequon(sequence));
    }

    [Fact]
    public void AnIonsMzIsThePeptideAndSugarsOverTheChargePlusAProton()
    {
        Assert.Equal(602.54696297, GlycanYIons.Mz(1000, GlycanYIons.NLinked[1], 2), 6);
        Assert.Equal(1001.00727647, GlycanYIons.Mz(1000, GlycanYIons.NLinked[0], 1), 6);
    }

    [Fact]
    public void ThePeptideMassLeavesOutAGlycanWrittenAsAModification()
    {
        Assert.Equal(560.291825, GlycanYIons.PeptideMass(ModifiedSequence.TryParse("AAN[+1216.422863]GTK")!), 5);
        Assert.Equal(560.291825, GlycanYIons.PeptideMass(ModifiedSequence.TryParse("AANGT[+203.079373]K")!), 5);
        Assert.Equal(560.291825, GlycanYIons.PeptideMass(ModifiedSequence.TryParse("AANGTK")!), 5);
        // A phosphate is not a glycan, nor is a heavy modification of another residue or of the N-terminus.
        Assert.Equal(384.141001, GlycanYIons.PeptideMass(ModifiedSequence.TryParse("AS[+79.966331]K")!), 5);
        Assert.Equal(533.337603, GlycanYIons.PeptideMass(ModifiedSequence.TryParse("[+229.162932]SAK")!), 5);
        Assert.Equal(533.337603, GlycanYIons.PeptideMass(ModifiedSequence.TryParse("SAK[+229.162932]")!), 5);
        // ...but a glycan on the first residue is, with an N-terminal modification kept.
        Assert.Equal(533.337603, GlycanYIons.PeptideMass(ModifiedSequence.TryParse("[+229.162932]S[+203.079373]AK")!), 5);
        // GAN (260.112070) with an N-terminal modification and a glycan on its N.
        Assert.Equal(489.275002, GlycanYIons.PeptideMass(ModifiedSequence.TryParse("[+229.162932]GAN[+1216.422863]")!), 5);
    }

    [Fact]
    public void MatchFindsEachIonAtEachCharge()
    {
        var (mz, intensity) = Spectrum((Pep2, 10), (HexNAc2Plus, 30), (1704.08664947, 5), (900, 100));
        var ladder = GlycanYIons.Match(mz, intensity, Ppm15, 1500, GlycanYIons.NLinked);
        Assert.Equal(new[] { "pep 2+", "pep+HexNAc 1+", "pep+HexNAc 2+" }, Labels(ladder));
        Assert.Equal(new[] { 0, 3, 1 }, ladder.Matches.Select(m => m.Peak));
        Assert.Equal(2, ladder.IonsMatched);
        Assert.Equal(1500, ladder.PeptideMass);
        Assert.Null(ladder.Peptide);
        Assert.Equal(852.54696297, ladder.Matches[2].Mz, 6);
    }

    [Fact]
    public void MatchStopsAtTheChargeGiven()
    {
        var (mz, intensity) = Spectrum((Pep2, 10), (HexNAc2Plus, 30), (1704.08664947, 5), (501.00727647, 7));
        Assert.Equal(new[] { "pep+HexNAc 1+" }, Labels(GlycanYIons.Match(mz, intensity, Ppm15, 1500, GlycanYIons.NLinked, maxCharge: 1)));
        Assert.Equal(new[] { "pep 2+", "pep 3+", "pep+HexNAc 1+", "pep+HexNAc 2+" }, Labels(GlycanYIons.Match(mz, intensity, Ppm15, 1500, GlycanYIons.NLinked)));
    }

    [Fact]
    public void MatchTakesTheMostIntensePeakWithinTheTolerance()
    {
        // 15 ppm of 852.547 is 0.0128: the peaks at -0.02 and +0.02 are outside, those at -0.01, +0.005 and +0.0128 inside.
        var (mz, intensity) = Spectrum((HexNAc2Plus - 0.02, 900), (HexNAc2Plus - 0.01, 10), (HexNAc2Plus + 0.005, 40), (HexNAc2Plus + 0.0127, 20),
            (HexNAc2Plus + 0.02, 900));
        var ladder = GlycanYIons.Match(mz, intensity, Ppm15, 1500, GlycanYIons.NLinked, maxCharge: 2);
        Assert.Equal(2, Assert.Single(ladder.Matches).Peak);
        // A peak at the window's edge is inside, and a peak of no intensity is no peak.
        var edge = GlycanYIons.Match(new[] { 1000, 1001.00727647 }, new[] { 5.0, 0 }, MzTolerance.Th(1.00727647), 1000, GlycanYIons.OLinked, maxCharge: 1);
        Assert.Equal(0, Assert.Single(edge.Matches).Peak);
        Assert.Empty(GlycanYIons.Match(new[] { 1001.00727647 }, new[] { 0.0 }, Ppm15, 1000, GlycanYIons.OLinked, maxCharge: 1).Matches);
        // The first peak of the spectrum, the more intense of two in the window, is kept.
        Assert.Equal(0, Assert.Single(GlycanYIons.Match(new[] { 1001.007, 1001.008 }, new[] { 9.0, 4 }, Ppm15, 1000, GlycanYIons.OLinked, maxCharge: 1).Matches).Peak);
    }

    private static readonly (double, double)[] Ladder1500 = { (Pep2, 20), (HexNAc2Plus, 100), (Chitobiose2, 60), (Hex1, 40), (Hex2, 30) };

    // HexNAc, HexNAc-dHex, HexNAc2, HexNAc2-Hex, HexNAc2-Hex2 and HexNAc2-Hex3: the glycan's own fragments, a ladder on a "peptide" of mass 0.
    private static readonly (double, double)[] Oxonium = { (204.0867, 900), (350.1446, 500), (407.1660, 400), (569.2188, 300), (731.2717, 300), (893.3245, 300) };

    [Fact]
    public void FindFindsThePeptideMassFromTheLadder()
    {
        var (mz, intensity) = Spectrum(Ladder1500.Concat(Oxonium).Concat(new[] { (612.3, 50.0), (801.4, 70.0), (1300.7, 20.0) }).ToArray());
        var ladder = GlycanYIons.Find(mz, intensity, Ppm15);
        Assert.NotNull(ladder);
        Assert.Equal(1500, ladder.PeptideMass, 4);
        Assert.Null(ladder.Peptide);
        Assert.Equal(new[] { "pep 2+", "pep+HexNAc 2+", "pep+HexNAc2 2+", "pep+HexNAc2-Hex 2+", "pep+HexNAc2-Hex2 2+" }, Labels(ladder));
        Assert.Equal(5, ladder.IonsMatched);
    }

    [Fact]
    public void FindNeedsFourIonsAtOneCharge()
    {
        var four = Spectrum(Ladder1500.Take(4).ToArray());
        Assert.Equal(4, GlycanYIons.Find(four.Mz, four.Intensity, Ppm15)?.IonsMatched);
        var three = Spectrum(Ladder1500.Take(3).ToArray());
        Assert.Null(GlycanYIons.Find(three.Mz, three.Intensity, Ppm15));
        // A peak of no intensity is not tried as the peptide with a HexNAc (nor counted).
        var empty = Spectrum(Ladder1500.Select((p, i) => (p.Item1, i == 1 ? 0.0 : p.Item2)).ToArray());
        Assert.Null(GlycanYIons.Find(empty.Mz, empty.Intensity, Ppm15));
        // Three at 2+ and one at 1+ are not four at one charge.
        var split = Spectrum(Ladder1500.Take(3).Append((YMz(1500, Sugars[4], 1), 40)).ToArray());
        Assert.Null(GlycanYIons.Find(split.Mz, split.Intensity, Ppm15));
    }

    [Fact]
    public void FindLeavesTheGlycansOwnFragmentsAlone()
    {
        var (mz, intensity) = Spectrum(Oxonium);
        Assert.Null(GlycanYIons.Find(mz, intensity, Ppm15));
        // The same ladder on a peptide of 500 is one (499.99 is not).
        var at500 = Spectrum(FourIons(500, 1, 10));
        Assert.Equal(500, GlycanYIons.Find(at500.Mz, at500.Intensity, Ppm15)!.PeptideMass, 6);
        var under = Spectrum(FourIons(499.99, 1, 10));
        Assert.Null(GlycanYIons.Find(under.Mz, under.Intensity, Ppm15));
    }

    [Fact]
    public void FindTakesTheMonoisotopicPeakNotItsIsotope()
    {
        // Each ion's 13C peak (0.50168 above at 2+) is the more intense, as in a heavy Y ion.
        var (mz, intensity) = Spectrum(Ladder1500.SelectMany(p => new[] { p, (p.Item1 + 0.50167742, p.Item2 * 1.5) }).ToArray());
        Assert.Equal(1500, GlycanYIons.Find(mz, intensity, Ppm15)!.PeptideMass, 4);
        // A peak below that is under a fifth of the seed is not its monoisotopic peak; one that is a fifth is.
        // (Without the peptide alone, so that peak is the spectrum's first.)
        (double, double)[] Shifted(double below) =>
            Ladder1500.Skip(1).Select(p => (p.Item1 + 0.50167742, p.Item2)).Append((HexNAc2Plus, below)).ToArray();
        var weak = Spectrum(Shifted(19.9));
        Assert.Equal(1501.00335, GlycanYIons.Find(weak.Mz, weak.Intensity, Ppm15)!.PeptideMass, 4);
        var fifth = Spectrum(Shifted(20));
        Assert.Null(GlycanYIons.Find(fifth.Mz, fifth.Intensity, Ppm15));
    }

    [Fact]
    public void FindPrefersMoreIonsThenMoreSignal()
    {
        // Peptides of 1500 (5 ions, weak) and 1700 (4 ions, intense): the one with more ions.
        var other = FourIons(1700, 2, 1000);
        var more = Spectrum(Ladder1500.Concat(other).ToArray());
        Assert.Equal(1500, GlycanYIons.Find(more.Mz, more.Intensity, Ppm15)!.PeptideMass, 4);
        // Four ions each: the one with more signal, whichever is tried first.
        var tie = Spectrum(Ladder1500.Skip(1).Concat(other).ToArray());
        Assert.Equal(1700, GlycanYIons.Find(tie.Mz, tie.Intensity, Ppm15)!.PeptideMass, 4);
        // Fewer ions never win on signal: 5 ions (an intense HexNAc ion, tried first, the rest weak) against 4 intense ones.
        var first = Spectrum(Ladder1500.Select((p, i) => (p.Item1, i == 1 ? 1000.0 : 1)).Concat(other.Select(p => (p.Item1, 900.0))).ToArray());
        Assert.Equal(1500, GlycanYIons.Find(first.Mz, first.Intensity, Ppm15)!.PeptideMass, 4);
        var weaker = Spectrum(Ladder1500.Skip(1).Select(p => (p.Item1, p.Item2 * 100)).Concat(other.Select(p => (p.Item1, 50.0))).ToArray());
        Assert.Equal(1500, GlycanYIons.Find(weaker.Mz, weaker.Intensity, Ppm15)!.PeptideMass, 4);
    }

    [Fact]
    public void FindIsHeldToTheChargeAndMassGiven()
    {
        var (mz, intensity) = Spectrum(Ladder1500);
        Assert.Null(GlycanYIons.Find(mz, intensity, Ppm15, maxCharge: 1));
        Assert.NotNull(GlycanYIons.Find(mz, intensity, Ppm15, maxCharge: 2));
        Assert.Null(GlycanYIons.Find(mz, intensity, Ppm15, maxPeptideMass: 1499.9));
        Assert.NotNull(GlycanYIons.Find(mz, intensity, Ppm15, maxPeptideMass: 1500.1));
    }

    [Fact]
    public void FindIsNotTriedAtUnitResolution()
    {
        var (mz, intensity) = Spectrum(Ladder1500);
        Assert.Null(GlycanYIons.Find(mz, intensity, MzTolerance.Th(0.5)));
        Assert.Null(GlycanYIons.Find(mz, intensity, MzTolerance.Th(0.051)));   // 0.102 wide
        Assert.NotNull(GlycanYIons.Find(mz, intensity, MzTolerance.Th(0.05))); // 0.1 wide
    }

    [Fact]
    public void FindTriesOnlyTheMostIntensePeaks()
    {
        // 200 more intense peaks ahead of the ladder's HexNAc ion: it is never tried.
        var noise = Enumerable.Range(0, 200).Select(i => (2000.0 + i * 0.37, 500.0)).ToArray();
        var hidden = Spectrum(Ladder1500.Concat(noise).ToArray());
        Assert.Null(GlycanYIons.Find(hidden.Mz, hidden.Intensity, Ppm15));
        var seen = Spectrum(Ladder1500.Concat(noise.Take(199)).ToArray());
        Assert.NotNull(GlycanYIons.Find(seen.Mz, seen.Intensity, Ppm15));
    }

    [Fact]
    public void AnnotateLabelsADocumentPeptidesIons()
    {
        var (mz, intensity) = Spectrum((Aangtk1, 10), (AangtkHexNAc1, 20), (Aangtk2, 5), (AangtkHexNAc2, 8), (AangtkChitobiose1, 6));
        var ladder = Assert.Single(GlycanYIons.Annotate(mz, intensity, Ppm15, new[] { ("AAN[+1216.422863]GTK", 2), ("AAGK", 2) }));
        Assert.Equal("AAN[+1216.422863]GTK", ladder.Peptide);
        Assert.Equal(560.291825, ladder.PeptideMass, 5);
        Assert.Equal(new[] { "pep 1+", "pep 2+", "pep+HexNAc 1+", "pep+HexNAc 2+", "pep+HexNAc2 1+" }, Labels(ladder));
        Assert.Equal(3, ladder.IonsMatched);
        Assert.Equal(2, ladder.SugarIonsMatched);
        Assert.True(ladder.HasHexNAc);
        // To the precursor's charge, and never past 3+.
        Assert.Equal(new[] { "pep 1+", "pep+HexNAc 1+", "pep+HexNAc2 1+" }, Labels(Assert.Single(GlycanYIons.Annotate(mz, intensity, Ppm15, new[] { (Sequon, 1) }))));
        var third = Spectrum((Aangtk1, 10), (AangtkHexNAc1, 20), (AangtkChitobiose1, 6), (187.77121241, 5), (141.08022749, 5));   // pep at 3+ and 4+
        Assert.Equal(new[] { "pep 1+", "pep 3+", "pep+HexNAc 1+", "pep+HexNAc2 1+" },
            Labels(Assert.Single(GlycanYIons.Annotate(third.Mz, third.Intensity, Ppm15, new[] { (Sequon, 5) }))));
        // The same peptide at two charges is one ladder, at the higher.
        Assert.Equal(5, Assert.Single(GlycanYIons.Annotate(mz, intensity, Ppm15, new[] { (Sequon, 1), (Sequon, 2) })).Matches.Count);
    }

    [Fact]
    public void AnnotateNeedsTwoSugarIonsOfADocumentPeptideOneOfThemHexNAc()
    {
        var peptide = new[] { (Sequon, 2) };
        // The peptide alone is its precursor left unfragmented: with one sugar ion it is not a ladder.
        var one = Spectrum((Aangtk1, 10), (Aangtk2, 5), (AangtkHexNAc1, 8));
        Assert.Empty(GlycanYIons.Annotate(one.Mz, one.Intensity, Ppm15, peptide));
        // One sugar ion at two charges is one ion.
        var twice = Spectrum((AangtkHexNAc1, 8), (AangtkHexNAc2, 8));
        Assert.Empty(GlycanYIons.Annotate(twice.Mz, twice.Intensity, Ppm15, peptide));
        // Two sugar ions without the peptide with one HexNAc are not one either.
        var noHexNAc = Spectrum((Aangtk1, 10), (AangtkChitobiose1, 5), (AangtkHex1, 5));
        Assert.Empty(GlycanYIons.Annotate(noHexNAc.Mz, noHexNAc.Intensity, Ppm15, peptide));
        var two = Spectrum((AangtkHexNAc2, 5), (AangtkChitobiose1, 5));
        Assert.Equal(new[] { "pep+HexNAc 2+", "pep+HexNAc2 1+" }, Labels(Assert.Single(GlycanYIons.Annotate(two.Mz, two.Intensity, Ppm15, peptide))));
        // A sequence that cannot be read, or without a site, has none.
        Assert.Empty(GlycanYIons.Annotate(two.Mz, two.Intensity, Ppm15, new[] { ("AAN[Glycan]GTK", 2), ("AANGAK", 2) }));
    }

    [Fact]
    public void AnnotateTriesHigherChargesWhenTheInstrumentsHoldsNoLadder()
    {
        // A peptide of 1500 with HexNAc2-Hex3 (892.317217; 2392.317217 together): 798.446349 at 3+. The instrument calls
        // it 2+, a precursor of 1594.878145: too light for the peptide with a HexNAc (1703.079373).
        var (mz, intensity) = Spectrum(Ladder1500);
        var none = Array.Empty<(string, int)>();
        Assert.Equal(1500, Assert.Single(GlycanYIons.Annotate(mz, intensity, Ppm15, none, selectedMz: 798.446349, selectedCharge: 2)).PeptideMass, 4);
        // Reported 1+ with 2+ Y ions: found at 2+.
        Assert.Equal(5, Assert.Single(GlycanYIons.Annotate(mz, intensity, Ppm15, none, selectedMz: 3000, selectedCharge: 1)).IonsMatched);
        // At a charge the instrument did not give, four ions are not enough.
        var four = Spectrum(Ladder1500.Take(4).ToArray());
        Assert.Empty(GlycanYIons.Annotate(four.Mz, four.Intensity, Ppm15, none, selectedMz: 798.446349, selectedCharge: 2));
        Assert.Single(GlycanYIons.Annotate(four.Mz, four.Intensity, Ppm15, none, selectedMz: 798.446349, selectedCharge: 3));
        // No charge to 6+ puts a precursor at 285 m/z above the peptide with a HexNAc (1703.079373 needs 1704.2 at 6+).
        Assert.Empty(GlycanYIons.Annotate(mz, intensity, Ppm15, none, selectedMz: 284.5, selectedCharge: 2));
        Assert.Single(GlycanYIons.Annotate(mz, intensity, Ppm15, none, selectedMz: 285.0, selectedCharge: 2));
    }

    [Fact]
    public void AnnotateFindsTheLadderWhenNoDocumentPeptideHasOne()
    {
        var (mz, intensity) = Spectrum(Ladder1500);
        var none = Array.Empty<(string, int)>();
        var ladder = Assert.Single(GlycanYIons.Annotate(mz, intensity, Ppm15, new[] { (Sequon, 2) }));
        Assert.Null(ladder.Peptide);
        Assert.Equal(1500, ladder.PeptideMass, 4);
        // A document peptide with a ladder is shown instead.
        var both = Spectrum(Ladder1500.Concat(new[] { (AangtkChitobiose1, 10.0), (AangtkHexNAc1, 20.0) }).ToArray());
        Assert.Equal(Sequon, Assert.Single(GlycanYIons.Annotate(both.Mz, both.Intensity, Ppm15, new[] { (Sequon, 2) })).Peptide);
        // A selected precursor holds the peptide under its mass less a HexNAc (1703.079373: 852.54696 at 2+), and the ions to its charge.
        Assert.Single(GlycanYIons.Annotate(mz, intensity, Ppm15, none, selectedMz: 852.54696297, selectedCharge: 2));
        Assert.Single(GlycanYIons.Annotate(mz, intensity, Ppm15, none, selectedMz: 852.50, selectedCharge: 2));   // 0.094 under: the precursor's error
        var four = Spectrum(Ladder1500.Take(4).ToArray());
        Assert.Single(GlycanYIons.Annotate(four.Mz, four.Intensity, Ppm15, none, selectedMz: 852.50, selectedCharge: 2));
        Assert.Empty(GlycanYIons.Annotate(four.Mz, four.Intensity, Ppm15, none, selectedMz: 852.49, selectedCharge: 2));
        Assert.Single(GlycanYIons.Annotate(mz, intensity, Ppm15, none, selectedMz: 1000, selectedCharge: 3));
        // A charge above the highest tried is still tried itself.
        Assert.Single(GlycanYIons.Annotate(four.Mz, four.Intensity, Ppm15, none, selectedMz: 300, selectedCharge: 7));
        // A selected m/z without a charge holds nothing.
        Assert.Single(GlycanYIons.Annotate(mz, intensity, Ppm15, none, selectedMz: 300));
        Assert.Single(GlycanYIons.Annotate(mz, intensity, Ppm15, none, selectedMz: 300, selectedCharge: 0));
        Assert.Single(GlycanYIons.Annotate(mz, intensity, Ppm15, none, selectedCharge: 1));
    }
}
