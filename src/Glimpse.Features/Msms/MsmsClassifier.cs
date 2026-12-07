using Glimpse.Core.Chemistry;
using Glimpse.Core.Data;
using Glimpse.Core.Scans;

namespace Glimpse.Features.Msms;

/// <summary>How MS/MS spectra are called likely glycopeptides and phosphate losers (Settings, Glyco and phospho).</summary>
public sealed record MsmsFlagSettings
{
    public static MsmsFlagSettings Default { get; } = new();

    /// <summary>Look for all 60 oxonium ions; otherwise GlyCounter's 17 common ones.</summary>
    public bool AllOxoniumIons { get; init; }

    /// <summary>Oxonium ions a glycopeptide spectrum needs; 0 for GlyCounter's rule (<see cref="MsmsClassifier.GlyCounterRequiredIons"/>).</summary>
    public int MinOxoniumIons { get; init; }

    /// <summary>The least fraction of a spectrum's TIC its oxonium ions must make up (GlyCounter's HCD default; ETD uses 0.05).</summary>
    public double MinOxoniumFraction { get; init; } = 0.20;

    /// <summary>An oxonium ion counts toward the number needed only among this many of the most intense peaks (twice this for ETD).</summary>
    public int OxoniumPeakDepth { get; init; } = 25;

    /// <summary>A phosphate loss is flagged when its peak is among this many of the most intense peaks.</summary>
    public int PhosphoLossMaxRank { get; init; } = 10;

    /// <summary>Precursor charges whose loss of H3PO4 is looked for (-49.0 m/z at 2+, -32.7 at 3+).</summary>
    public IReadOnlyList<int> PhosphoCharges { get; init; } = new[] { 2, 3 };

    /// <summary>
    /// Fragment persistence, as Kronik links MS1 envelopes: a peak counts only when it is linked across at
    /// least this many spectra of its isolation window (1 counts every peak).
    /// </summary>
    public int FragmentMinScans { get; init; } = 2;

    /// <summary>Spectra in a row of the same window that may miss a fragment before it stops persisting (1 with 2 scans: 2 of 3).</summary>
    public int FragmentGapTolerance { get; init; } = 1;

    /// <summary>The Kronik linking of fragment peaks (the m/z tolerance comes from the classification's).</summary>
    public KronikSettings FragmentLinking => new(0, FragmentGapTolerance, FragmentMinScans);

    public IReadOnlyList<OxoniumIon> Ions => AllOxoniumIons ? OxoniumIons.All : OxoniumIons.Common;
}

/// <summary>The oxonium ions found in one spectrum, and whether they make it a likely glycopeptide.</summary>
/// <param name="Ions">The persistent oxonium ions found, at any depth.</param>
/// <param name="PeakMz">The m/z of the kept peak each of <paramref name="Ions"/> matched (two ions may match one peak).</param>
/// <param name="Intensity">The summed intensity of those peaks, each peak counted once.</param>
/// <param name="TicFraction">That sum over the spectrum's TIC.</param>
/// <param name="WithinDepth">How many of those peaks are among the most intense peaks.</param>
/// <param name="Required">How many the spectrum needed there.</param>
public sealed record GlycoCall(IReadOnlyList<OxoniumIon> Ions, IReadOnlyList<double> PeakMz, double Intensity, double TicFraction, int WithinDepth,
    int Required, bool IsLikely);

/// <summary>A peak at a precursor's m/z less H3PO4/z, from the precursor that explains it best.</summary>
/// <param name="PeakMz">The m/z of the kept peak matched.</param>
/// <param name="Source">Where the precursor was seen: "MS1", "MS2" (unfragmented, in the window's own spectrum), or "selected" (DDA).</param>
public sealed record PhosphoLossCall(double PrecursorMz, int Charge, double LossMz, double PeakMz, double Intensity, int Rank, double TicFraction,
    string Source, bool IsFlagged);

/// <summary>The run's MS/MS spectra classified by their fragments.</summary>
public sealed class MsmsFlags
{
    internal MsmsFlags(Dictionary<int, GlycoCall> glyco, Dictionary<int, PhosphoLossCall> phospho, int ms2Scans, bool isDda, bool hadPrecursors,
        MzTolerance? tolerance)
    {
        Glyco = glyco;
        PhosphoLoss = phospho;
        GlycoScans = glyco.Where(p => p.Value.IsLikely).Select(p => p.Key).ToHashSet();
        PhosphoScans = phospho.Where(p => p.Value.IsFlagged).Select(p => p.Key).ToHashSet();
        Ms2Scans = ms2Scans;
        IsDda = isDda;
        HadPeptideLikePrecursors = hadPrecursors;
        Tolerance = tolerance;
    }

    /// <summary>Per MS/MS scan with any persistent oxonium ion: what was found.</summary>
    public IReadOnlyDictionary<int, GlycoCall> Glyco { get; }

    /// <summary>Per MS/MS scan with a persistent H3PO4 loss from a precursor in its window: the best one.</summary>
    public IReadOnlyDictionary<int, PhosphoLossCall> PhosphoLoss { get; }

    /// <summary>The scans called likely glycopeptides.</summary>
    public IReadOnlySet<int> GlycoScans { get; }

    /// <summary>The scans whose H3PO4 loss is among their most intense peaks.</summary>
    public IReadOnlySet<int> PhosphoScans { get; }

    public int Ms2Scans { get; }

    /// <summary>True when every spectrum was judged alone (DDA: more isolation windows than a DIA method has).</summary>
    public bool IsDda { get; }

    /// <summary>True when precursors came from the peptide-like search (else only from DDA's selected ions).</summary>
    public bool HadPeptideLikePrecursors { get; }

    /// <summary>The tolerance every spectrum was matched with (the document's), or null for each analyzer's default.</summary>
    public MzTolerance? Tolerance { get; }

    /// <summary>The tolerance a spectrum was matched with.</summary>
    public MzTolerance ToleranceFor(in ScanHeader header) => Tolerance ?? MsmsClassifier.DefaultTolerance(header.Analyzer);
}

/// <summary>
/// Calls MS/MS spectra likely glycopeptides, by their oxonium ions as GlyCounter does, and finds the loss of
/// phosphoric acid from a precursor in their isolation window. A fragment counts only when it persists: the
/// kept peaks of each isolation window's spectra are linked across time by <see cref="Kronik.Link"/>, as MS1
/// envelopes are, with <see cref="MsmsFlagSettings.FragmentMinScans"/> and
/// <see cref="MsmsFlagSettings.FragmentGapTolerance"/> (by default a peak in 2 of 3 spectra in a row). Spectra
/// whose window does not repeat (DDA) are judged alone.
/// </summary>
public static class MsmsClassifier
{
    /// <summary>
    /// The tolerance without a document: GlyCounter's 15 ppm, or ±0.5 m/z for ion trap spectra (unit resolution;
    /// GlyCounter's own ion trap tolerance is in Da).
    /// </summary>
    public static MzTolerance DefaultTolerance(MassAnalyzer analyzer) =>
        analyzer == MassAnalyzer.IonTrap ? MzTolerance.Th(0.5) : MzTolerance.Ppm(15);

    /// <summary>
    /// GlyCounter's number of oxonium ions needed (GetOxoniumIons.CalculateRequiredIons), from how many are
    /// looked for and whether Hex (163) was found among the most intense peaks.
    /// </summary>
    public static int GlyCounterRequiredIons(int ionsLookedFor, bool hexFound) => ionsLookedFor switch
    {
        < 6 => 4,
        <= 15 when hexFound && ionsLookedFor / 2 > 5 => 5,
        <= 15 => ionsLookedFor / 2,
        _ when hexFound => 5,
        _ => 8,
    };

    /// <param name="peaks">The run's MS/MS top peaks, from the scan pass.</param>
    /// <param name="headers">The run's scan headers.</param>
    /// <param name="tolerance">How close a peak must be: the document's MS/MS tolerance; null for each spectrum's
    /// analyzer's default (<see cref="DefaultTolerance"/>).</param>
    /// <param name="peptideLike">The run's persistent isotope envelopes, the precursors whose phosphate loss is looked for; null before the search ends.</param>
    public static MsmsFlags Classify(MsmsTopPeaks peaks, IReadOnlyList<ScanHeader> headers, MsmsFlagSettings settings, MzTolerance? tolerance,
        PeptideLikeSignal? peptideLike = null, CancellationToken cancellationToken = default)
    {
        var (persists, dda, ms2) = Persistence(peaks, headers, settings.FragmentLinking, tolerance, cancellationToken);
        var glyco = new Dictionary<int, GlycoCall>();
        var phospho = new Dictionary<int, PhosphoLossCall>();
        var lastMs1 = -1;
        for (var s = 0; s < headers.Count; s++)
        {
            if (headers[s].MsLevel == 1)
                lastMs1 = s;
            if (persists[s] is not { } kept)
                continue;
            if ((s & 1023) == 0)
                cancellationToken.ThrowIfCancellationRequested();
            var within = tolerance ?? DefaultTolerance(headers[s].Analyzer);
            if (Glyco(peaks, headers[s], settings, within, kept) is { } g)
                glyco[s] = g;
            if (PhosphoLoss(peaks, headers[s], settings, within, peptideLike, lastMs1, kept) is { } p)
                phospho[s] = p;
        }
        return new MsmsFlags(glyco, phospho, ms2, dda, peptideLike is not null, tolerance);
    }

    /// <summary>
    /// For each MS/MS scan (null for others), which of its kept peaks persist: Kronik links the peaks of each
    /// isolation window's spectra (windows grouped to 0.01 m/z as the peptide-like search groups them, and by
    /// analyzer) within the m/z tolerance's half-width. Every peak of a spectrum whose window does not repeat, and
    /// of every spectrum of a DDA run (more windows than a DIA method has), persists: it is judged alone.
    /// </summary>
    internal static (bool[]?[] Persists, bool Dda, int Ms2) Persistence(MsmsTopPeaks peaks, IReadOnlyList<ScanHeader> headers,
        KronikSettings linking, MzTolerance? tolerance, CancellationToken cancellationToken = default)
    {
        var series = new Dictionary<(long, long, MassAnalyzer), List<int>>();
        var ms2 = 0;
        for (var s = 0; s < headers.Count; s++)
        {
            if (!peaks.Has(s))
                continue;
            ms2++;
            var h = headers[s];
            var key = h.HasIsolationWindow
                ? ((long)Math.Round(h.IsolationLower * 100), (long)Math.Round(h.IsolationUpper * 100), h.Analyzer)
                : (-1L, -1L, h.Analyzer);
            if (!series.TryGetValue(key, out var scans))
                series[key] = scans = new List<int>();
            scans.Add(s);
        }
        var persists = new bool[]?[headers.Count];
        var dda = series.Count > PeptideLikeObserver.MaxDiaWindows;
        foreach (var scans in series.Values)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (dda || scans.Count == 1)
            {
                foreach (var s in scans)
                {
                    var all = new bool[peaks.Mz(s).Length];
                    Array.Fill(all, true);
                    persists[s] = all;
                }
                continue;
            }
            var within = tolerance ?? DefaultTolerance(headers[scans[0]].Analyzer);
            double HalfWidth(double mz) => within.WidthAt(mz) / 2;
            var keys = new IReadOnlyList<EnvelopeKey>[scans.Count];
            for (var k = 0; k < scans.Count; k++)
            {
                var mz = peaks.Mz(scans[k]);
                var intensity = peaks.Intensity(scans[k]);
                var row = new EnvelopeKey[mz.Length];
                for (var i = 0; i < row.Length; i++)
                    row[i] = new EnvelopeKey(mz[i], 1, intensity[i]);
                keys[k] = row;
            }
            var linked = Kronik.Link(keys, linking, tolerance: HalfWidth);
            for (var k = 0; k < scans.Count; k++)
                persists[scans[k]] = Array.ConvertAll(linked.FeatureOf[k], f => f >= 0);
        }
        return (persists, dda, ms2);
    }

    /// <summary>The most intense persistent kept peak from <paramref name="low"/> to <paramref name="high"/> m/z (inclusive), or -1.</summary>
    internal static int FindPersistent(MsmsTopPeaks peaks, int scan, bool[] persists, double low, double high)
    {
        var mz = peaks.Mz(scan);
        var intensity = peaks.Intensity(scan);
        var best = -1;
        for (var i = 0; i < mz.Length && mz[i] <= high; i++)
        {
            if (mz[i] >= low && persists[i] && intensity[i] > 0 && (best < 0 || intensity[i] > intensity[best]))
                best = i;
        }
        return best;
    }

    private static GlycoCall? Glyco(MsmsTopPeaks peaks, in ScanHeader h, MsmsFlagSettings settings, MzTolerance tolerance, bool[] persists)
    {
        var s = h.Index;
        var electron = peaks.ElectronDissociation(s);
        // GlyCounter's ETD defaults: twice the depth, half the ions, a twentieth of the TIC.
        var depth = electron ? 2 * settings.OxoniumPeakDepth : settings.OxoniumPeakDepth;
        var mz = peaks.Mz(s);
        var intensity = peaks.Intensity(s);
        var rank = peaks.Rank(s);
        var found = new List<OxoniumIon>();
        var foundMz = new List<double>();
        var counted = new HashSet<int>();
        double total = 0;
        int within = 0;
        var hex = false;
        foreach (var ion in settings.Ions)
        {
            var (low, high) = tolerance.WindowAt(ion.Mz);
            var p = FindPersistent(peaks, s, persists, low, high);
            if (p < 0)
                continue;
            found.Add(ion);
            foundMz.Add(mz[p]);
            if (rank[p] <= depth)
                hex |= ion.Mz == OxoniumIons.Hex;
            // A peak two ions match (819.2877 and 819.2908 at 15 ppm) is one peak: its signal and its place among
            // the most intense count once.
            if (!counted.Add(p))
                continue;
            total += intensity[p];
            if (rank[p] <= depth)
                within++;
        }
        if (found.Count == 0)
            return null;
        var required = settings.MinOxoniumIons > 0
            ? settings.MinOxoniumIons
            : GlyCounterRequiredIons(settings.Ions.Count, hex) / (electron ? 2 : 1);
        var fraction = h.TotalIonCurrent > 0 ? total / h.TotalIonCurrent : 0;
        var threshold = electron ? 0.05 : settings.MinOxoniumFraction;
        // GlyCounter: oligomannose gives less oxonium signal, so Hex lowers the bar by 5% of the TIC.
        var likely = within >= required && fraction + (hex ? 0.05 : 0) >= threshold;
        return new GlycoCall(found, foundMz, total, fraction, within, required, likely);
    }

    /// <param name="lastMs1">The last MS1 scan before this one (-1 for none): its precursors are looked for only when
    /// it was searched, never those of an older MS1 scan.</param>
    private static PhosphoLossCall? PhosphoLoss(MsmsTopPeaks peaks, in ScanHeader h, MsmsFlagSettings settings, MzTolerance tolerance,
        PeptideLikeSignal? peptideLike, int lastMs1, bool[] persists)
    {
        var s = h.Index;
        PhosphoLossCall? best = null;
        var header = h;

        void Try(double precursorMz, int charge, string source)
        {
            if (!settings.PhosphoCharges.Contains(charge))
                return;
            var lossMz = precursorMz - Mass.PhosphoricAcid / charge;
            var (low, high) = tolerance.WindowAt(lossMz);
            var p = FindPersistent(peaks, s, persists, low, high);
            if (p < 0)
                return;
            var peak = peaks.Intensity(s)[p];
            var rank = peaks.Rank(s)[p];
            if (best is not null && peak <= best.Intensity)
                return;
            var fraction = header.TotalIonCurrent > 0 ? peak / header.TotalIonCurrent : 0;
            best = new PhosphoLossCall(precursorMz, charge, lossMz, peaks.Mz(s)[p], peak, rank, fraction, source, rank <= settings.PhosphoLossMaxRank);
        }

        void FromEnvelopes(int scan, string source)
        {
            if (peptideLike is null || !peptideLike.Envelopes.TryGetValue(scan, out var env) || !peptideLike.FeatureOf.TryGetValue(scan, out var ids))
                return;
            for (var e = 0; e < env.Keys.Length; e++)
            {
                var key = env.Keys[e];
                if (ids[e] < 0 || key.Charge <= 0)
                    continue;   // not persistent
                var mz = (key.MonoMass + key.Charge * Mass.Proton) / key.Charge;
                if (header.IsolationContains(mz))
                    Try(mz, key.Charge, source);
            }
        }

        if (double.IsFinite(peaks.SelectedIonMz(s)) && peaks.SelectedIonCharge(s) > 0)
            Try(peaks.SelectedIonMz(s), peaks.SelectedIonCharge(s), "selected");
        if (h.HasIsolationWindow)
        {
            // The precursor in the MS1 scan just before this one, and unfragmented in this spectrum itself.
            if (lastMs1 >= 0)
                FromEnvelopes(lastMs1, "MS1");
            FromEnvelopes(s, "MS2");
        }
        return best;
    }
}
