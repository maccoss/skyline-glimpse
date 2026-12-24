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

    /// <summary>
    /// Spectra judged alone (DDA): the least fraction of the TIC the oxonium ions must make up (GlyCounter's HCD
    /// default; ETD uses 0.05). A DIA spectrum, which holds many peptides, is judged by persistence instead.
    /// </summary>
    public double MinOxoniumFraction { get; init; } = 0.20;

    /// <summary>Spectra judged alone (DDA): an oxonium ion counts only among this many of the most intense peaks (twice this for ETD).</summary>
    public int OxoniumPeakDepth { get; init; } = 25;

    /// <summary>Spectra judged alone (DDA): a phosphate loss is flagged when its peak is among this many of the most intense peaks.</summary>
    public int PhosphoLossMaxRank { get; init; } = 10;

    /// <summary>Precursor charges whose loss of H3PO4 is looked for (-49.0 m/z at 2+, -32.7 at 3+).</summary>
    public IReadOnlyList<int> PhosphoCharges { get; init; } = new[] { 2, 3 };

    /// <summary>
    /// Persistence, as Kronik links MS1 envelopes: a fragment counts only when it is linked across at least this
    /// many spectra of its isolation window, and a DIA spectrum is flagged only when co-eluting oxonium ions (or the
    /// same precursor's loss) are found together in at least this many (1 counts every peak).
    /// </summary>
    public int FragmentMinScans { get; init; } = 2;

    /// <summary>Spectra in a row of the same window that may miss a fragment before it stops persisting (1 with 2 scans: 2 of 3).</summary>
    public int FragmentGapTolerance { get; init; } = 1;

    /// <summary>
    /// DIA: oxonium ions of one glycopeptide co-elute. Their fragment features' most intense spectra may differ by at
    /// most this many spectra of the window.
    /// </summary>
    public int CoElutionApexTolerance { get; init; } = 1;

    /// <summary>
    /// DIA: oxonium ions of one glycopeptide co-elute. The least Pearson correlation of an ion's profile with the
    /// cluster's strongest ion, over both features' spectra (absent counts as 0): the shape, not the signal.
    /// </summary>
    public double MinCoElution { get; init; } = 0.8;

    /// <summary>
    /// DIA: a glycopeptide region is cut where its oxonium-ion signal falls to this fraction of the lower of the two
    /// maxima around it (0.5: a valley at half height), so one region is one elution.
    /// </summary>
    public double RegionValleyFraction { get; init; } = 0.5;

    /// <summary>The Kronik linking of fragment peaks and flagged spectra (the m/z tolerance comes from the classification's).</summary>
    public KronikSettings FragmentLinking => new(0, FragmentGapTolerance, FragmentMinScans);

    /// <summary>
    /// Tests only: ions to look for in place of GlyCounter's, as decoys (every ion shifted by the same mass, which no
    /// glycan gives) to count the clusters chance forms. Their peaks must be kept by the scan pass.
    /// </summary>
    internal IReadOnlyList<OxoniumIon>? IonsOverride { get; init; }

    public IReadOnlyList<OxoniumIon> Ions => IonsOverride ?? (AllOxoniumIons ? OxoniumIons.All : OxoniumIons.Common);
}

/// <summary>The oxonium ions found in one spectrum, and whether they make it a likely glycopeptide.</summary>
/// <param name="Ions">The persistent oxonium ions found, at any depth.</param>
/// <param name="PeakMz">The m/z of the kept peak each of <paramref name="Ions"/> matched (two ions may match one peak).</param>
/// <param name="Intensity">The summed intensity of those peaks, each peak counted once.</param>
/// <param name="TicFraction">That sum over the spectrum's TIC.</param>
/// <param name="Counted">How many of those peaks count toward <paramref name="Required"/>: every one in a DIA spectrum, those
/// among the most intense peaks in a spectrum judged alone.</param>
/// <param name="Required">How many the spectrum needed.</param>
/// <param name="JudgedAlone">True when the spectrum's window does not repeat (DDA): GlyCounter's depth and TIC fraction
/// apply. Otherwise the spectrum is a glycopeptide when enough co-eluting ions are found in it and its neighbors.</param>
public sealed record GlycoCall(IReadOnlyList<OxoniumIon> Ions, IReadOnlyList<double> PeakMz, double Intensity, double TicFraction, int Counted,
    int Required, bool JudgedAlone, bool IsLikely)
{
    /// <summary>True when the spectrum has the oxonium ions it needs (it may still miss the TIC fraction, or its neighbors).</summary>
    public bool HasEnoughIons => Counted >= Required;
}

/// <summary>A peak at a precursor's m/z less H3PO4/z, from the precursor that explains it best.</summary>
/// <param name="PeakMz">The m/z of the kept peak matched.</param>
/// <param name="Rank">The peak's rank by intensity in its spectrum (<see cref="MsmsPeaks.MaxRank"/> or lower).</param>
/// <param name="Source">Where the precursor was seen: "MS1", "MS2" (unfragmented, in the window's own spectrum), or "selected" (DDA).</param>
/// <param name="JudgedAlone">True when the spectrum's window does not repeat (DDA): flagged by the peak's rank. Otherwise
/// flagged when the same precursor's loss is found in neighboring spectra of the window too.</param>
public sealed record PhosphoLossCall(double PrecursorMz, int Charge, double LossMz, double PeakMz, double Intensity, int Rank, double TicFraction,
    string Source, bool JudgedAlone, bool IsFlagged);

public enum MsmsRegionKind
{
    /// <summary>Oxonium ions found together across neighboring spectra.</summary>
    Glyco,

    /// <summary>One precursor's loss of H3PO4 found across neighboring spectra.</summary>
    PhosphoLoss,
}

/// <summary>
/// A retention-time region of one isolation window where a glycopeptide's oxonium ions, or a phosphopeptide's
/// loss of H3PO4, persist: the spectra Kronik linked into one feature.
/// </summary>
/// <param name="FirstScan">The region's first flagged spectrum (scan index).</param>
/// <param name="LastScan">Its last.</param>
/// <param name="ApexScan">The spectrum with the most oxonium-ion (or loss) signal.</param>
/// <param name="Spectra">Flagged spectra in the region (missed ones in between not counted).</param>
/// <param name="PrecursorMz">The losing precursor's m/z (NaN for a glyco region).</param>
/// <param name="Charge">Its charge (0 for a glyco region).</param>
/// <param name="ApexIntensity">The signal at the apex: the oxonium ions' summed intensity, or the loss peak's.</param>
public sealed record MsmsRegion(MsmsRegionKind Kind, int FirstScan, int LastScan, int ApexScan, int Spectra, double PrecursorMz, int Charge,
    double ApexIntensity);

/// <summary>The run's MS/MS spectra classified by their fragments.</summary>
public sealed class MsmsFlags
{
    internal MsmsFlags(Dictionary<int, GlycoCall> glyco, Dictionary<int, PhosphoLossCall> phospho, IReadOnlyList<MsmsRegion> regions, int ms2Scans,
        bool isDda, bool hadPrecursors, MzTolerance? tolerance)
    {
        Glyco = glyco;
        PhosphoLoss = phospho;
        Regions = regions;
        GlycoScans = glyco.Where(p => p.Value.IsLikely).Select(p => p.Key).ToHashSet();
        PhosphoScans = phospho.Where(p => p.Value.IsFlagged).Select(p => p.Key).ToHashSet();
        Ms2Scans = ms2Scans;
        IsDda = isDda;
        HadPeptideLikePrecursors = hadPrecursors;
        Tolerance = tolerance;
    }

    /// <summary>Per MS/MS scan with any persistent oxonium ion: what was found.</summary>
    public IReadOnlyDictionary<int, GlycoCall> Glyco { get; }

    /// <summary>Per MS/MS scan with a persistent H3PO4 loss from a precursor in its window: the best one (a flagged one first).</summary>
    public IReadOnlyDictionary<int, PhosphoLossCall> PhosphoLoss { get; }

    /// <summary>The scans called likely glycopeptides.</summary>
    public IReadOnlySet<int> GlycoScans { get; }

    /// <summary>The scans flagged for an H3PO4 loss.</summary>
    public IReadOnlySet<int> PhosphoScans { get; }

    /// <summary>
    /// The retention-time regions of repeating isolation windows (DIA) where oxonium ions or a precursor's loss
    /// persist, by first scan. Spectra judged alone (DDA) are flagged but form no region.
    /// </summary>
    public IReadOnlyList<MsmsRegion> Regions { get; }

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

/// <summary>Which of each MS/MS spectrum's kept peaks persist, and how the spectra group into series.</summary>
/// <param name="Persists">Per scan (null for scans with no kept peaks), per kept peak.</param>
/// <param name="Series">The MS/MS scans of each isolation window that repeats, in time order.</param>
/// <param name="Alone">Per scan: true when it is judged alone (DDA, or a window seen once).</param>
/// <param name="Linked">Per series in <paramref name="Series"/>: Kronik's fragment features and which each kept peak joined.</param>
internal sealed record FragmentPersistence(bool[]?[] Persists, IReadOnlyList<int[]> Series, IReadOnlyList<KronikResult> Linked, bool[] Alone,
    bool Dda, int Ms2);

/// <summary>
/// Calls MS/MS spectra likely glycopeptides, by their oxonium ions, and finds the loss of phosphoric acid from a
/// precursor in their isolation window, by persistence: the kept peaks of each isolation window's spectra are
/// linked across time by <see cref="Kronik.Link"/>, as MS1 envelopes are, so a fragment counts only when it
/// persists (by default in 2 of 3 spectra in a row). In DIA a spectrum is then flagged only when its finding
/// persists too: enough oxonium ions that co-elute (their fragment features peak together and correlate in shape)
/// found together, or the same precursor's loss linked by the same code, in neighboring spectra. No intensity
/// threshold: a DIA spectrum holds 20 to 100 peptides, and a glycopeptide can be 1% of another. Spectra whose window does not repeat (DDA) are judged alone, with GlyCounter's rules
/// (the ions among the most intense peaks, a fraction of the TIC) and the loss's rank.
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
    /// Where the scan pass keeps each MS/MS spectrum's peaks: near every one of the 60 oxonium ions (so choosing
    /// all of them or the common ones needs no new pass), and where a precursor of a charge in
    /// <see cref="MsmsFlagSettings.PhosphoCharges"/> would show its loss of H3PO4.
    /// </summary>
    public static MsmsPeakTargets PeakTargets(MsmsFlagSettings settings) =>
        new(OxoniumIons.All.Select(i => i.Mz), settings.PhosphoCharges.Select(z => Mass.PhosphoricAcid / z));

    /// <summary>
    /// GlyCounter's number of oxonium ions needed (GetOxoniumIons.CalculateRequiredIons), from how many are
    /// looked for and whether Hex (163) was found.
    /// </summary>
    public static int GlyCounterRequiredIons(int ionsLookedFor, bool hexFound) => ionsLookedFor switch
    {
        < 6 => 4,
        <= 15 when hexFound && ionsLookedFor / 2 > 5 => 5,
        <= 15 => ionsLookedFor / 2,
        _ when hexFound => 5,
        _ => 8,
    };

    /// <param name="peaks">The run's MS/MS peaks, from the scan pass.</param>
    /// <param name="headers">The run's scan headers.</param>
    /// <param name="tolerance">How close a peak must be: the document's MS/MS tolerance; null for each spectrum's
    /// analyzer's default (<see cref="DefaultTolerance"/>).</param>
    /// <param name="peptideLike">The run's persistent isotope envelopes, the precursors whose phosphate loss is looked for; null before the search ends.</param>
    public static MsmsFlags Classify(MsmsPeaks peaks, IReadOnlyList<ScanHeader> headers, MsmsFlagSettings settings, MzTolerance? tolerance,
        PeptideLikeSignal? peptideLike = null, CancellationToken cancellationToken = default)
    {
        var persistence = Persistence(peaks, headers, settings.FragmentLinking, tolerance, cancellationToken);
        var glyco = new Dictionary<int, GlycoCall>();
        var losses = new Dictionary<int, List<PhosphoLossCall>>();
        var lastMs1 = -1;
        for (var s = 0; s < headers.Count; s++)
        {
            if (headers[s].MsLevel == 1)
                lastMs1 = s;
            if (persistence.Persists[s] is not { } kept)
                continue;
            if ((s & 1023) == 0)
                cancellationToken.ThrowIfCancellationRequested();
            var within = tolerance ?? DefaultTolerance(headers[s].Analyzer);
            var alone = persistence.Alone[s];
            if (Glyco(peaks, headers[s], settings, within, kept, alone) is { } g)
                glyco[s] = g;
            if (PhosphoLosses(peaks, headers[s], settings, within, peptideLike, lastMs1, kept, alone) is { Count: > 0 } found)
                losses[s] = found;
        }

        // Co-persistence: in each repeating window, a spectrum is flagged when its finding is linked to its neighbors',
        // and each linked feature is a retention-time region.
        var regions = new List<MsmsRegion>();
        for (var i = 0; i < persistence.Series.Count; i++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var scans = persistence.Series[i];
            regions.AddRange(CoElutingGlyco(peaks, scans, headers[scans[0]], persistence.Linked[i], glyco, settings, tolerance ?? DefaultTolerance(headers[scans[0]].Analyzer)));
            regions.AddRange(CoPersistentLosses(scans, losses, headers, tolerance, settings.FragmentLinking));
        }
        regions.Sort((a, b) => a.FirstScan != b.FirstScan ? a.FirstScan.CompareTo(b.FirstScan) : a.Kind.CompareTo(b.Kind));
        var phospho = new Dictionary<int, PhosphoLossCall>();
        foreach (var (s, found) in losses)
            phospho[s] = found.OrderByDescending(c => c.IsFlagged).ThenByDescending(c => c.Intensity).First();
        return new MsmsFlags(glyco, phospho, regions, persistence.Ms2, persistence.Dda, peptideLike is not null, tolerance);
    }

    /// <summary>A Kronik feature over a window's spectra (<paramref name="scans"/>) as a region of scan indices.</summary>
    private static MsmsRegion Region(MsmsRegionKind kind, PersistentFeature f, int[] scans, double precursorMz, int charge) =>
        new(kind, scans[f.FirstScan], scans[f.LastScan], scans[f.BestScan], f.ScanCount, precursorMz, charge, f.BestIntensity);

    /// <summary>
    /// For each MS/MS scan (null for others), which of its kept peaks persist: Kronik links the peaks of each
    /// isolation window's spectra (windows grouped to 0.01 m/z as the peptide-like search groups them, and by
    /// analyzer) within the m/z tolerance's half-width. Every peak of a spectrum whose window does not repeat, and
    /// of every spectrum of a DDA run (more windows than a DIA method has), persists: it is judged alone.
    /// </summary>
    internal static FragmentPersistence Persistence(MsmsPeaks peaks, IReadOnlyList<ScanHeader> headers,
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
        var alone = new bool[headers.Count];
        var repeating = new List<int[]>();
        var linkedSeries = new List<KronikResult>();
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
                    alone[s] = true;
                }
                continue;
            }
            repeating.Add(scans.ToArray());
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
            linkedSeries.Add(linked);
            for (var k = 0; k < scans.Count; k++)
                persists[scans[k]] = Array.ConvertAll(linked.FeatureOf[k], f => f >= 0);
        }
        return new FragmentPersistence(persists, repeating, linkedSeries, alone, dda, ms2);
    }

    /// <summary>The most intense persistent kept peak from <paramref name="low"/> to <paramref name="high"/> m/z (inclusive), or -1.</summary>
    internal static int FindPersistent(MsmsPeaks peaks, int scan, bool[] persists, double low, double high)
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

    /// <summary>
    /// The oxonium ions of one spectrum. Judged alone, GlyCounter's call: enough ions among the most intense peaks,
    /// making up enough of the TIC. In a repeating window, every persistent ion counts and the call waits for
    /// <see cref="CoElutingGlyco"/>.
    /// </summary>
    private static GlycoCall? Glyco(MsmsPeaks peaks, in ScanHeader h, MsmsFlagSettings settings, MzTolerance tolerance, bool[] persists, bool alone)
    {
        var s = h.Index;
        var electron = peaks.ElectronDissociation(s);
        // GlyCounter's ETD defaults: twice the depth, half the ions, a twentieth of the TIC.
        var depth = !alone ? MsmsPeaks.MaxRank : electron ? 2 * settings.OxoniumPeakDepth : settings.OxoniumPeakDepth;
        var mz = peaks.Mz(s);
        var intensity = peaks.Intensity(s);
        var rank = peaks.Rank(s);
        var found = new List<OxoniumIon>();
        var foundMz = new List<double>();
        var counted = new HashSet<int>();
        double total = 0;
        int within = 0;
        var hex = false;
        var lookedFor = 0;
        foreach (var ion in settings.Ions)
        {
            // An ion outside the scan's range can never be found, so it is not looked for (nor counted in GlyCounter's number).
            if (!h.ScanRangeContains(ion.Mz))
                continue;
            lookedFor++;
            var (low, high) = tolerance.WindowAt(ion.Mz);
            var p = FindPersistent(peaks, s, persists, low, high);
            if (p < 0)
                continue;
            found.Add(ion);
            foundMz.Add(mz[p]);
            if (rank[p] <= depth)
                hex |= ion.IsHex;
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
            : GlyCounterRequiredIons(lookedFor, hex) / (electron ? 2 : 1);
        var fraction = h.TotalIonCurrent > 0 ? total / h.TotalIonCurrent : 0;
        var threshold = electron ? 0.05 : settings.MinOxoniumFraction;
        // GlyCounter: oligomannose gives less oxonium signal, so Hex lowers the bar by 5% of the TIC.
        var likely = alone && within >= required && fraction + (hex ? 0.05 : 0) >= threshold;
        return new GlycoCall(found, foundMz, total, fraction, within, required, alone, likely);
    }

    /// <summary>
    /// A repeating window's glycopeptides: its oxonium ions clustered by co-elution. Each ion's fragment features
    /// (Kronik's, from <see cref="Persistence"/>) are taken strongest first as seeds; a feature of another ion
    /// joins a seed's cluster when its most intense spectrum is within <see cref="MsmsFlagSettings.CoElutionApexTolerance"/>
    /// of the seed's and its profile correlates with the seed's by at least <see cref="MsmsFlagSettings.MinCoElution"/>.
    /// A cluster with enough ions (each feature, one peak, standing for one ion: <see cref="DistinctIons"/>; GlyCounter's number, Hex found among them
    /// lowering it) is a glycopeptide: the spectra where enough of its ions are present together, in at least
    /// <see cref="KronikSettings.MinScans"/> of them, are likely glycopeptides, and they make its region. Ions that
    /// persist on their own but peak at other times, as other peptides' fragments that happen to match do, are not
    /// a cluster.
    /// </summary>
    private static IEnumerable<MsmsRegion> CoElutingGlyco(MsmsPeaks peaks, int[] scans, ScanHeader first, KronikResult linked,
        Dictionary<int, GlycoCall> glyco, MsmsFlagSettings settings, MzTolerance tolerance)
    {
        // The fragment features that are oxonium ions, with the ions each matches: those inside the window's scan range.
        var ions = settings.Ions.Where(i => first.ScanRangeContains(i.Mz)).ToArray();
        var candidates = new List<(int Feature, List<int> Ions, bool Hex)>();
        for (var fi = 0; fi < linked.Features.Count; fi++)
        {
            var mz = linked.Features[fi].MonoMass;
            List<int>? matched = null;
            for (var j = 0; j < ions.Length; j++)
            {
                var (low, high) = tolerance.WindowAt(ions[j].Mz);
                if (mz >= low && mz <= high)
                    (matched ??= new List<int>()).Add(j);
            }
            if (matched is not null)
                candidates.Add((fi, matched, matched.Any(j => ions[j].IsHex)));
        }
        if (candidates.Count == 0)
            yield break;

        // Their profiles over the window's spectra.
        var profile = new Dictionary<int, float[]>();
        foreach (var c in candidates)
            profile[c.Feature] = new float[scans.Length];
        for (var k = 0; k < scans.Length; k++)
        {
            var of = linked.FeatureOf[k];
            var intensity = peaks.Intensity(scans[k]);
            for (var p = 0; p < of.Length; p++)
            {
                if (of[p] >= 0 && profile.TryGetValue(of[p], out var trace))
                    trace[k] = intensity[p];
            }
        }

        var electron = peaks.ElectronDissociation(scans[0]);
        var order = candidates.OrderByDescending(c => linked.Features[c.Feature].BestIntensity).ThenBy(c => c.Feature).ToList();
        var used = new HashSet<int>();
        foreach (var seed in order)
        {
            if (used.Contains(seed.Feature))
                continue;
            var sf = linked.Features[seed.Feature];
            var members = new List<int> { seed.Feature };
            var memberIons = new List<List<int>> { seed.Ions };
            var hex = seed.Hex;
            foreach (var other in order)
            {
                if (other.Feature == seed.Feature || used.Contains(other.Feature))
                    continue;
                var of = linked.Features[other.Feature];
                if (Math.Abs(of.BestScan - sf.BestScan) > settings.CoElutionApexTolerance
                    || Correlation(profile[seed.Feature], profile[other.Feature], Math.Min(sf.FirstScan, of.FirstScan),
                        Math.Max(sf.LastScan, of.LastScan)) < settings.MinCoElution)
                    continue;
                members.Add(other.Feature);
                memberIons.Add(other.Ions);
                hex |= other.Hex;
            }
            var required = settings.MinOxoniumIons > 0
                ? settings.MinOxoniumIons
                : GlyCounterRequiredIons(ions.Length, hex) / (electron ? 2 : 1);
            if (DistinctIons(memberIons) < required)
                continue;

            // The spectra with enough of the cluster's ions together.
            var flagged = new List<int>();
            var signal = new List<double>();
            for (var k = 0; k < scans.Length; k++)
            {
                var present = new List<List<int>>();
                double sum = 0;
                for (var m = 0; m < members.Count; m++)
                {
                    if (profile[members[m]][k] > 0)
                    {
                        present.Add(memberIons[m]);
                        sum += profile[members[m]][k];
                    }
                }
                if (DistinctIons(present) < required)
                    continue;
                flagged.Add(k);
                signal.Add(sum);
            }
            if (flagged.Count < settings.FragmentMinScans)
                continue;
            used.UnionWith(members);
            foreach (var k in flagged)
            {
                if (glyco.TryGetValue(scans[k], out var call))
                    glyco[scans[k]] = call with { IsLikely = true };
            }
            // One region for each elution: oxonium ions that persist through many glycopeptides in a row (an enriched
            // sample) link into one cluster minutes long, which is several glycopeptides, not one.
            foreach (var (from, to) in SplitAtValleys(signal, settings.FragmentMinScans, settings.RegionValleyFraction))
            {
                var apex = from;
                for (var i = from + 1; i <= to; i++)
                {
                    if (signal[i] > signal[apex])
                        apex = i;
                }
                yield return new MsmsRegion(MsmsRegionKind.Glyco, scans[flagged[from]], scans[flagged[to]], scans[flagged[apex]], to - from + 1,
                    double.NaN, 0, signal[apex]);
            }
        }
    }

    /// <summary>
    /// A profile cut into its peaks: at each lowest point between two maxima that is at most
    /// <paramref name="valleyFraction"/> of the lower one, the valley starting the later peak. No cut leaves a peak
    /// of fewer than <paramref name="minLength"/> points.
    /// </summary>
    /// <returns>Each peak's first and last index, in order; the whole profile when it has no such valley.</returns>
    internal static List<(int From, int To)> SplitAtValleys(IReadOnlyList<double> signal, int minLength, double valleyFraction)
    {
        var parts = new List<(int, int)>();
        var start = 0;
        var top = 0;      // the highest point since the start
        var valley = 0;   // the lowest point since the top
        for (var i = 1; i < signal.Count; i++)
        {
            if (signal[i] < signal[valley])
                valley = i;
            if (valley > top && signal[valley] <= valleyFraction * Math.Min(signal[top], signal[i])
                && valley - start >= minLength && signal.Count - valley >= minLength)
            {
                parts.Add((start, valley - 1));
                (start, top, valley) = (valley, i, i);
            }
            else if (signal[i] >= signal[top])
            {
                (top, valley) = (i, i);
            }
        }
        if (signal.Count > 0)
            parts.Add((start, signal.Count - 1));
        return parts;
    }

    /// <summary>
    /// How many ions the peaks stand for, each peak for one of the ions it matches and each ion counted once (the
    /// largest matching): two peaks near HexNAc are one ion, and a peak two ions match (819.2877 and 819.2908) is one
    /// unless another peak stands for the other.
    /// </summary>
    /// <param name="ionsOfPeak">Per peak, the indices of the ions it matches.</param>
    internal static int DistinctIons(IReadOnlyList<List<int>> ionsOfPeak)
    {
        var peakOfIon = new Dictionary<int, int>();
        var count = 0;
        for (var p = 0; p < ionsOfPeak.Count; p++)
        {
            if (Assign(p, new HashSet<int>()))
                count++;
        }
        return count;

        // Kuhn's augmenting path: give peak p an ion, moving earlier peaks to their other ions when needed.
        bool Assign(int p, HashSet<int> seen)
        {
            foreach (var ion in ionsOfPeak[p])
            {
                if (!seen.Add(ion))
                    continue;
                if (!peakOfIon.TryGetValue(ion, out var holder) || Assign(holder, seen))
                {
                    peakOfIon[ion] = p;
                    return true;
                }
            }
            return false;
        }
    }

    /// <summary>
    /// Pearson correlation of two profiles from position <paramref name="first"/> to <paramref name="last"/>: 1 when
    /// both are flat (the same shape), 0 when only one is.
    /// </summary>
    internal static double Correlation(float[] a, float[] b, int first, int last)
    {
        var n = last - first + 1;
        double sa = 0, sb = 0;
        for (var k = first; k <= last; k++)
        {
            sa += a[k];
            sb += b[k];
        }
        double ma = sa / n, mb = sb / n, cov = 0, va = 0, vb = 0;
        for (var k = first; k <= last; k++)
        {
            double da = a[k] - ma, db = b[k] - mb;
            cov += da * db;
            va += da * da;
            vb += db * db;
        }
        if (va == 0 || vb == 0)
            return va == vb ? 1 : 0;
        return cov / Math.Sqrt(va * vb);
    }
    /// <param name="lastMs1">The last MS1 scan before this one (-1 for none): its precursors are looked for only when
    /// it was searched, never those of an older MS1 scan.</param>
    /// <returns>Each precursor's loss found persisting in this spectrum, one per loss peak and charge; judged alone,
    /// flagged by rank, otherwise unflagged until <see cref="CoPersistentLosses"/>.</returns>
    private static List<PhosphoLossCall> PhosphoLosses(MsmsPeaks peaks, in ScanHeader h, MsmsFlagSettings settings, MzTolerance tolerance,
        PeptideLikeSignal? peptideLike, int lastMs1, bool[] persists, bool alone)
    {
        var s = h.Index;
        var header = h;
        var found = new List<PhosphoLossCall>();
        var seen = new HashSet<(int Peak, int Charge)>();

        void Try(double precursorMz, int charge, string source)
        {
            if (!settings.PhosphoCharges.Contains(charge))
                return;
            var lossMz = precursorMz - Mass.PhosphoricAcid / charge;
            var (low, high) = tolerance.WindowAt(lossMz);
            var p = FindPersistent(peaks, s, persists, low, high);
            if (p < 0 || !seen.Add((p, charge)))
                return;
            var peak = peaks.Intensity(s)[p];
            var rank = peaks.Rank(s)[p];
            var fraction = header.TotalIonCurrent > 0 ? peak / header.TotalIonCurrent : 0;
            found.Add(new PhosphoLossCall(precursorMz, charge, lossMz, peaks.Mz(s)[p], peak, rank, fraction, source, alone,
                alone && rank <= settings.PhosphoLossMaxRank));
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
        return found;
    }

    /// <summary>
    /// A repeating window's losses, linked across time by Kronik by their precursor's m/z and charge: a loss
    /// found for the same precursor in at least <see cref="KronikSettings.MinScans"/> spectra in a row (gaps
    /// allowed) is flagged in each of them.
    /// </summary>
    /// <returns>The regions: one per linked feature, at its seed's precursor m/z and charge.</returns>
    private static IEnumerable<MsmsRegion> CoPersistentLosses(int[] scans, Dictionary<int, List<PhosphoLossCall>> losses, IReadOnlyList<ScanHeader> headers,
        MzTolerance? tolerance, KronikSettings linking)
    {
        var within = tolerance ?? DefaultTolerance(headers[scans[0]].Analyzer);
        var keys = new IReadOnlyList<EnvelopeKey>[scans.Length];
        for (var k = 0; k < scans.Length; k++)
        {
            keys[k] = losses.TryGetValue(scans[k], out var found)
                ? found.Select(c => new EnvelopeKey(c.PrecursorMz, c.Charge, (float)c.Intensity)).ToArray()
                : Array.Empty<EnvelopeKey>();
        }
        var linked = Kronik.Link(keys, linking, tolerance: mz => within.WidthAt(mz) / 2);
        for (var k = 0; k < scans.Length; k++)
        {
            if (!losses.TryGetValue(scans[k], out var found))
                continue;
            for (var c = 0; c < found.Count; c++)
            {
                if (linked.FeatureOf[k][c] >= 0)
                    found[c] = found[c] with { IsFlagged = true };
            }
        }
        return linked.Features.Select(f => Region(MsmsRegionKind.PhosphoLoss, f, scans, f.MonoMass, f.Charge));
    }
}
