using Glimpse.Core.Chemistry;
using Glimpse.Core.Data;

namespace Glimpse.Features.Msms;

/// <summary>A glycan Y ion: the intact peptide with these sugars still on it.</summary>
/// <param name="Offset">The sugars' mass, added to the peptide's.</param>
/// <param name="Name">"pep" for the peptide alone, else "pep+" and the sugars, named as the oxonium ions are.</param>
public sealed record GlycanYIon(double Offset, string Name);

/// <summary>A glycan Y ion found in a spectrum.</summary>
/// <param name="Peak">Index of the spectrum's peak.</param>
/// <param name="Mz">The ion's theoretical m/z at <paramref name="Charge"/>.</param>
public sealed record GlycanYMatch(int Peak, GlycanYIon Ion, int Charge, double Mz)
{
    public string Label => $"{Ion.Name} {Charge}+";
}

/// <summary>The glycan Y ions of one peptide found in a spectrum.</summary>
/// <param name="PeptideMass">The peptide's neutral monoisotopic mass, without its glycan.</param>
/// <param name="Peptide">The document peptide's modified sequence; null when the mass was found from the spectrum.</param>
/// <param name="Matches">Each ion at each charge found.</param>
public sealed record GlycanYLadder(double PeptideMass, string? Peptide, IReadOnlyList<GlycanYMatch> Matches)
{
    /// <summary>The Y ions found, each counted once whatever its charges.</summary>
    public int IonsMatched => Matches.Select(m => m.Ion).Distinct().Count();

    /// <summary>Those of them that carry a sugar: every one but the peptide alone.</summary>
    public int SugarIonsMatched => Matches.Where(m => m.Ion.Offset > 0).Select(m => m.Ion).Distinct().Count();

    /// <summary>True when the peptide with one HexNAc, the Y ion a glycopeptide shows most, was found.</summary>
    public bool HasHexNAc => Matches.Any(m => m.Ion.Offset == GlycanYIons.HexNAc);
}

/// <summary>
/// The glycan Y ions of a glycopeptide: the intact peptide carrying none or the first few sugars of its glycan.
/// Their masses depend on the peptide alone, not on the rest of the glycan. Ported from Orion
/// (Orion.Search/GlycanYIons.cs and Scoring.MatchGlycanYIons, MacCoss Lab): the same ions, charges and
/// fewest ions matched, for a peptide with the N-x-S/T sequon (N-linked) or a serine or threonine (O-linked).
/// Orion always has a peptide; <see cref="Find"/> is Glimpse's own, for a spectrum no document peptide explains.
/// </summary>
public static class GlycanYIons
{
    /// <summary>The fragment charges tried: Y ions are large.</summary>
    public const int MaxCharge = 3;

    /// <summary>
    /// The fewest Y ions of a known peptide that must match for any to count (Orion's number: one is as likely by
    /// chance). Glimpse labels rather than scores, and a DIA spectrum holds many document peptides, so it asks more
    /// of them than Orion does: they must carry a sugar, as the peptide alone at its precursor's charge is the
    /// precursor left unfragmented, and one must be the peptide with one HexNAc.
    /// </summary>
    public const int MinMatched = 2;

    /// <summary>
    /// The fewest Y ions, at one charge, that make a ladder when the peptide is not known: every intense peak is
    /// tried as the peptide with one HexNAc, so two or three ions are found by chance in most spectra.
    /// </summary>
    public const int MinMatchedWithoutPeptide = 4;

    /// <summary>The lightest peptide looked for without a document: below it the glycan's own fragments (HexNAc, HexNAc2, HexNAc2-Hex...) make the same ladder.</summary>
    public const double MinPeptideMass = 500;

    /// <summary>Without a document, the most intense peaks tried as the peptide with one HexNAc.</summary>
    public const int MaxSeeds = 200;

    /// <summary>A peak is an isotope of the one 1.00335/z below it, not a monoisotopic Y ion, when that one is at least this fraction of it.</summary>
    public const double IsotopeFraction = 0.2;

    /// <summary>Without a document, the widest tolerance (full width at 1000 m/z) a ladder is looked for with: an ion trap cannot tell one from chance.</summary>
    public const double MaxFindWidth = 0.1;

    public const double Hex = 162.052823, HexNAc = 203.079373, Fuc = 146.057909;

    /// <summary>The peptide, then the N-glycan core as it builds up: HexNAc, HexNAc2 and HexNAc2-Hex1-3, with the core fucose.</summary>
    public static IReadOnlyList<GlycanYIon> NLinked { get; } = new GlycanYIon[]
    {
        new(0, "pep"), new(HexNAc, "pep+HexNAc"), new(HexNAc + Fuc, "pep+HexNAc-dHex"), new(2 * HexNAc, "pep+HexNAc2"),
        new(2 * HexNAc + Fuc, "pep+HexNAc2-dHex"), new(2 * HexNAc + Hex, "pep+HexNAc2-Hex"), new(2 * HexNAc + 2 * Hex, "pep+HexNAc2-Hex2"),
        new(2 * HexNAc + 3 * Hex, "pep+HexNAc2-Hex3"),
    };

    /// <summary>The peptide, then HexNAc and HexNAc-Hex.</summary>
    public static IReadOnlyList<GlycanYIon> OLinked { get; } = new[] { NLinked[0], NLinked[1], new GlycanYIon(HexNAc + Hex, "pep+HexNAc-Hex") };

    /// <summary>Every ion of both, lowest first.</summary>
    public static IReadOnlyList<GlycanYIon> Both { get; } = NLinked.Concat(OLinked).Distinct().OrderBy(i => i.Offset).ToArray();

    /// <summary>The Y ions a peptide of this (unmodified) sequence can show; null for one with no glycosylation site.</summary>
    public static IReadOnlyList<GlycanYIon>? For(string sequence)
    {
        if (HasSequon(sequence))
            return Both;   // a sequon holds an S or T, so the O-linked ions too (as Orion offers both)
        return sequence.Contains('S') || sequence.Contains('T') ? OLinked : null;
    }

    /// <summary>True when the sequence holds N-x-S/T with x not proline.</summary>
    public static bool HasSequon(string sequence)
    {
        for (var i = 0; i + 2 < sequence.Length; i++)
        {
            if (sequence[i] == 'N' && sequence[i + 1] != 'P' && sequence[i + 2] is 'S' or 'T')
                return true;
        }
        return false;
    }

    /// <summary>
    /// The peptide's mass without its glycan: a document that writes the glycan as a modification puts at least a
    /// HexNAc on an N, S or T, and no other modification of those residues is that heavy.
    /// </summary>
    public static double PeptideMass(ModifiedSequence peptide)
    {
        var mass = peptide.MonoisotopicMass;
        for (var i = 0; i < peptide.Length; i++)
        {
            var delta = peptide.ModificationDeltas[i] - (i == 0 ? peptide.NTerminalDelta : 0);
            if (peptide.Sequence[i] is 'N' or 'S' or 'T' && delta >= HexNAc - 0.01)
                mass -= delta;
        }
        return mass;
    }

    /// <summary>The m/z of a Y ion of a peptide of this mass.</summary>
    public static double Mz(double peptideMass, GlycanYIon ion, int charge) => (peptideMass + ion.Offset) / charge + Mass.Proton;

    /// <summary>The Y ions of a peptide of this mass in a spectrum: each of <paramref name="ions"/> at each charge to <paramref name="maxCharge"/>, at its most intense peak within the tolerance.</summary>
    public static GlycanYLadder Match(double[] mz, double[] intensity, MzTolerance tolerance, double peptideMass, IReadOnlyList<GlycanYIon> ions,
        int maxCharge = MaxCharge, string? peptide = null)
    {
        var matches = new List<GlycanYMatch>();
        foreach (var ion in ions)
        {
            for (var charge = 1; charge <= maxCharge; charge++)
            {
                var at = Mz(peptideMass, ion, charge);
                if (PeakAt(mz, intensity, tolerance, at) is var p and >= 0)
                    matches.Add(new GlycanYMatch(p, ion, charge, at));
            }
        }
        return new GlycanYLadder(peptideMass, peptide, matches);
    }

    /// <summary>
    /// A Y-ion ladder in a spectrum whose peptide is not known. Each of the most intense peaks, at each charge, is
    /// tried as the peptide with one HexNAc (the Y ion a glycopeptide shows most), unless it is an isotope of the
    /// peak below it; the peptide mass with the most Y ions at that charge wins (then the most signal), and needs
    /// <see cref="MinMatchedWithoutPeptide"/> of them.
    /// </summary>
    /// <param name="maxPeptideMass">The heaviest peptide: a selected precursor's mass less a HexNAc.</param>
    /// <returns>The ladder, at every charge to <paramref name="maxCharge"/>; null when there is none.</returns>
    public static GlycanYLadder? Find(double[] mz, double[] intensity, MzTolerance tolerance, int maxCharge = MaxCharge,
        double maxPeptideMass = double.PositiveInfinity)
    {
        if (tolerance.WidthAt(1000) > MaxFindWidth)
            return null;
        var seeds = Enumerable.Range(0, mz.Length).Where(i => intensity[i] > 0).OrderByDescending(i => intensity[i]).ThenBy(i => i).Take(MaxSeeds);
        var bestMass = double.NaN;
        var bestCount = 0;
        double bestSignal = 0;
        foreach (var seed in seeds)
        {
            for (var charge = 1; charge <= maxCharge; charge++)
            {
                var mass = (mz[seed] - Mass.Proton) * charge - HexNAc;
                if (mass < MinPeptideMass || mass > maxPeptideMass)
                    continue;
                var below = PeakAt(mz, intensity, tolerance, mz[seed] - Mass.IsotopeSpacing / charge);
                if (below >= 0 && intensity[below] >= IsotopeFraction * intensity[seed])
                    continue;
                var count = 0;
                double signal = 0;
                foreach (var ion in Both)
                {
                    if (PeakAt(mz, intensity, tolerance, Mz(mass, ion, charge)) is var p and >= 0)
                    {
                        count++;
                        signal += intensity[p];
                    }
                }
                if (count > bestCount || (count == bestCount && signal > bestSignal))
                    (bestMass, bestCount, bestSignal) = (mass, count, signal);
            }
        }
        return bestCount >= MinMatchedWithoutPeptide ? Match(mz, intensity, tolerance, bestMass, Both, maxCharge) : null;
    }

    /// <summary>
    /// The glycan Y ions to label in a glycopeptide's spectrum: those of each document peptide in it with a
    /// glycosylation site and at least <see cref="MinMatched"/> Y ions that carry a sugar, the peptide with one HexNAc
    /// among them (to its precursor's charge); with none, the ladder <see cref="Find"/> finds, held under a selected
    /// precursor's mass and charge, and failing that under its mass at each higher charge to
    /// <see cref="MaxPrecursorCharge"/> with <see cref="MinMatchedAtAnotherCharge"/> ions (the instrument's charge can be too low).
    /// </summary>
    /// <param name="peptides">The document precursors in the spectrum: modified sequence (masses) and charge.</param>
    public static IReadOnlyList<GlycanYLadder> Annotate(double[] mz, double[] intensity, MzTolerance tolerance,
        IEnumerable<(string ModifiedSequence, int Charge)> peptides, double? selectedMz = null, int? selectedCharge = null)
    {
        var ladders = new List<GlycanYLadder>();
        var seen = new HashSet<string>();
        foreach (var (text, charge) in peptides.OrderByDescending(p => p.Charge))
        {
            if (!seen.Add(text) || ModifiedSequence.TryParse(text) is not { } peptide || For(peptide.Sequence) is not { } ions)
                continue;
            var ladder = Match(mz, intensity, tolerance, PeptideMass(peptide), ions, Math.Min(MaxCharge, charge), text);
            if (ladder.HasHexNAc && ladder.SugarIonsMatched >= MinMatched)
                ladders.Add(ladder);
        }
        if (ladders.Count > 0)
            return ladders;
        if (selectedMz is not { } precursorMz || selectedCharge is not > 0)
            return Find(mz, intensity, tolerance) is { } any ? new[] { any } : Array.Empty<GlycanYLadder>();
        // The instrument's charge first. It can be wrong (a co-isolated or misjudged envelope), and a lower one than
        // the truth hides the ladder under too light a ceiling, so each higher charge is tried in turn: the lowest
        // that holds a ladder, which must then have one ion more (the ceiling no longer argues for it). A lower
        // charge than reported can only search less, so none is tried.
        for (var charge = selectedCharge.Value; charge <= Math.Max(selectedCharge.Value, MaxPrecursorCharge); charge++)
        {
            var needed = charge == selectedCharge.Value ? MinMatchedWithoutPeptide : MinMatchedAtAnotherCharge;
            if (Find(mz, intensity, tolerance, Math.Min(MaxCharge, charge), (precursorMz - Mass.Proton) * charge - HexNAc + PrecursorSlack) is { } found
                && found.IonsMatched >= needed)
                return new[] { found };
        }
        return Array.Empty<GlycanYLadder>();
    }

    /// <summary>The highest precursor charge tried when the instrument's own holds no ladder.</summary>
    public const int MaxPrecursorCharge = 6;

    /// <summary>The Y ions a ladder needs when it fits the precursor only at a higher charge than the instrument gave.</summary>
    public const int MinMatchedAtAnotherCharge = 5;

    /// <summary>How far past a selected precursor's mass less a HexNAc a peptide may be (the precursor's own error).</summary>
    private const double PrecursorSlack = 0.1;

    /// <summary>The most intense peak within the tolerance of <paramref name="at"/>, or -1.</summary>
    private static int PeakAt(double[] mz, double[] intensity, MzTolerance tolerance, double at)
    {
        var (low, high) = tolerance.WindowAt(at);
        var best = -1;
        for (var i = SpectrumData.LowerBound(mz, low); i < mz.Length && mz[i] <= high; i++)
        {
            if (intensity[i] > 0 && (best < 0 || intensity[i] > intensity[best]))
                best = i;
        }
        return best;
    }
}
