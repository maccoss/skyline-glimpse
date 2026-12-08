using Glimpse.Core.Data;

namespace Glimpse.Core.Scans;

/// <summary>
/// Where an MS/MS spectrum's peaks are kept, by m/z rather than by intensity: near fixed targets (oxonium ions),
/// and in the bands where a precursor in the isolation window (or the selected ion) would show a neutral loss.
/// A DIA spectrum holds 20 to 100 peptides, so a glycopeptide's oxonium ions or a phosphopeptide's loss can be
/// 1% of another peptide's fragments: keeping the most intense peaks would lose them.
/// </summary>
public sealed record MsmsPeakTargets
{
    /// <param name="mz">Fixed m/z targets (singly charged ions).</param>
    /// <param name="precursorOffsets">m/z subtracted from a precursor's m/z: a neutral loss at each charge looked for.</param>
    public MsmsPeakTargets(IEnumerable<double> mz, IEnumerable<double> precursorOffsets)
    {
        Mz = mz.Order().ToArray();
        PrecursorOffsets = precursorOffsets.Order().ToArray();
    }

    /// <summary>Fixed targets, ascending.</summary>
    public IReadOnlyList<double> Mz { get; }

    /// <summary>Offsets below the precursor m/z, ascending.</summary>
    public IReadOnlyList<double> PrecursorOffsets { get; }

    /// <summary>
    /// How far from a target a peak is kept, in m/z: wide enough for any tolerance the peaks are matched with later
    /// (15 ppm up to 4000 m/z, or Skyline's 0.05 m/z) without reading the file again.
    /// </summary>
    public const double HighResolutionHalfWidth = 0.06;

    /// <summary>The same for an ion trap, matched at unit resolution (0.5 m/z).</summary>
    public const double IonTrapHalfWidth = 0.6;

    public static double HalfWidth(MassAnalyzer analyzer) =>
        analyzer == MassAnalyzer.IonTrap ? IonTrapHalfWidth : HighResolutionHalfWidth;

    /// <summary>The m/z ranges kept from one spectrum, ascending and not overlapping.</summary>
    public IReadOnlyList<(double Low, double High)> Ranges(in ScanHeader header, double? selectedMz)
    {
        var w = HalfWidth(header.Analyzer);
        var ranges = new List<(double Low, double High)>(Mz.Count + 2 * PrecursorOffsets.Count);
        foreach (var mz in Mz)
            ranges.Add((mz - w, mz + w));
        foreach (var offset in PrecursorOffsets)
        {
            if (header.HasIsolationWindow)
                ranges.Add((header.IsolationLower - offset - w, header.IsolationUpper - offset + w));
            if (selectedMz is { } selected && double.IsFinite(selected))
                ranges.Add((selected - offset - w, selected - offset + w));
        }
        ranges.Sort();
        var merged = new List<(double Low, double High)>(ranges.Count);
        foreach (var r in ranges)
        {
            if (merged.Count > 0 && r.Low <= merged[^1].High)
                merged[^1] = (merged[^1].Low, Math.Max(merged[^1].High, r.High));
            else
                merged.Add(r);
        }
        return merged;
    }
}

/// <summary>
/// The peaks of every MS/MS spectrum of a run near its <see cref="MsmsPeakTargets"/>, however weak, kept from
/// the scan pass so its spectra can be classified by their fragments (oxonium ions, a neutral loss from the
/// precursor) afterwards, and again with other settings, without reading the file a second time. About 9 bytes
/// a kept peak.
/// </summary>
public sealed class MsmsPeaks
{
    private readonly float[]?[] _mz;
    private readonly float[]?[] _intensity;
    private readonly byte[]?[] _rank;
    private readonly double[] _selectedMz;
    private readonly int[] _selectedCharge;
    private readonly bool[] _electron;

    internal MsmsPeaks(float[]?[] mz, float[]?[] intensity, byte[]?[] rank, double[] selectedMz, int[] selectedCharge,
        bool[] electron)
    {
        _mz = mz;
        _intensity = intensity;
        _rank = rank;
        _selectedMz = selectedMz;
        _selectedCharge = selectedCharge;
        _electron = electron;
    }

    /// <summary>Scans in the run (MS1 scans included, with nothing kept).</summary>
    public int ScanCount => _mz.Length;

    /// <summary>True for an MS/MS scan, whose peaks were kept.</summary>
    public bool Has(int scan) => scan >= 0 && scan < _mz.Length && _mz[scan] is not null;

    /// <summary>The kept peaks' m/z, ascending.</summary>
    public ReadOnlySpan<float> Mz(int scan) => _mz[scan];

    /// <summary>The kept peaks' intensities, in the order of <see cref="Mz"/>.</summary>
    public ReadOnlySpan<float> Intensity(int scan) => _intensity[scan];

    /// <summary>
    /// Each kept peak's rank by intensity among all the spectrum's peaks: 1 for the most intense, and
    /// <see cref="MaxRank"/> for that one and every peak below it.
    /// </summary>
    public ReadOnlySpan<byte> Rank(int scan) => _rank[scan];

    /// <summary>The largest rank recorded; lower peaks share it.</summary>
    public const int MaxRank = byte.MaxValue;

    /// <summary>The precursor the instrument selected (DDA), or NaN.</summary>
    public double SelectedIonMz(int scan) => _selectedMz[scan];

    /// <summary>The selected precursor's charge, or 0 when not reported.</summary>
    public int SelectedIonCharge(int scan) => _selectedCharge[scan];

    /// <summary>True for electron-driven dissociation (ETD, ECD, EThcD), which makes fewer oxonium ions.</summary>
    public bool ElectronDissociation(int scan) => _electron[scan];

    /// <summary>
    /// Position (in <see cref="Mz"/>) of the most intense kept peak from <paramref name="low"/> to
    /// <paramref name="high"/> m/z (inclusive) whose rank is at most <paramref name="maxRank"/>, or -1.
    /// </summary>
    public int Find(int scan, double low, double high, int maxRank = MaxRank)
    {
        if (!Has(scan))
            return -1;
        var mz = _mz[scan]!;
        var intensity = _intensity[scan]!;
        var rank = _rank[scan]!;
        var i = LowerBound(mz, low);
        var best = -1;
        for (; i < mz.Length && mz[i] <= high; i++)
        {
            if (rank[i] <= maxRank && (best < 0 || intensity[i] > intensity[best]))
                best = i;
        }
        return best;
    }

    private static int LowerBound(float[] sorted, double value)
    {
        int lo = 0, hi = sorted.Length;
        while (lo < hi)
        {
            var mid = (lo + hi) >>> 1;
            if (sorted[mid] < value)
                lo = mid + 1;
            else
                hi = mid;
        }
        return lo;
    }
}

/// <summary>Rides on the scan pass, keeping the <see cref="MsmsPeaks"/> of every MS/MS spectrum.</summary>
public sealed class MsmsPeaksObserver : IScanObserver
{
    private readonly MsmsPeakTargets _targets;
    private float[]?[] _mz = Array.Empty<float[]?>();
    private float[]?[] _intensity = Array.Empty<float[]?>();
    private byte[]?[] _rank = Array.Empty<byte[]?>();
    private double[] _selectedMz = Array.Empty<double>();
    private int[] _selectedCharge = Array.Empty<int>();
    private bool[] _electron = Array.Empty<bool>();

    public MsmsPeaksObserver(MsmsPeakTargets targets) => _targets = targets;

    /// <summary>The kept peaks, once the pass has ended.</summary>
    public MsmsPeaks? Result { get; private set; }

    public void Begin(int spectrumCount, double rtFirst, double rtLast)
    {
        _mz = new float[]?[spectrumCount];
        _intensity = new float[]?[spectrumCount];
        _rank = new byte[]?[spectrumCount];
        _selectedMz = new double[spectrumCount];
        Array.Fill(_selectedMz, double.NaN);
        _selectedCharge = new int[spectrumCount];
        _electron = new bool[spectrumCount];
    }

    public void Observe(SpectrumData spectrum)
    {
        var h = spectrum.Header;
        // Profile spectra are left out, as the peptide-like search leaves them: their samples near a target would
        // be the flanks of a peak, not distinct ions.
        if (h.MsLevel < 2 || !h.Centroided || h.Index < 0 || h.Index >= _mz.Length)
            return;
        var (mz, intensity, rank) = Keep(spectrum.Mz, spectrum.Intensity, _targets.Ranges(h, spectrum.Details.SelectedIonMz));
        _mz[h.Index] = mz;
        _intensity[h.Index] = intensity;
        _rank[h.Index] = rank;
        if (spectrum.Details.SelectedIonMz is { } selected)
            _selectedMz[h.Index] = selected;
        _selectedCharge[h.Index] = spectrum.Details.SelectedIonCharge ?? 0;
        _electron[h.Index] = IsElectron(spectrum.Details.Dissociation);
    }

    public void End() =>
        Result = new MsmsPeaks(_mz, _intensity, _rank, _selectedMz, _selectedCharge, _electron);

    /// <summary>ETD, ECD and EThcD as pwiz names them ("ETD", "ECD", "EThcD", or a list with one of them).</summary>
    internal static bool IsElectron(string? dissociation) =>
        dissociation is not null
        && (dissociation.Contains("ETD", StringComparison.OrdinalIgnoreCase)
            || dissociation.Contains("ECD", StringComparison.OrdinalIgnoreCase)
            || dissociation.Contains("EThcD", StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// The peaks with signal (zero-intensity entries are not peaks) inside <paramref name="ranges"/> (inclusive), by
    /// m/z, each with its rank by intensity among all the spectrum's peaks with signal (1 = most intense; equal
    /// intensities by m/z), <see cref="MsmsPeaks.MaxRank"/> at most.
    /// </summary>
    internal static (float[] Mz, float[] Intensity, byte[] Rank) Keep(double[] mz, double[] intensity, IReadOnlyList<(double Low, double High)> ranges)
    {
        var kept = new List<int>();
        var r = 0;
        for (var i = 0; i < mz.Length && r < ranges.Count; i++)
        {
            while (r < ranges.Count && ranges[r].High < mz[i])
                r++;
            if (r < ranges.Count && mz[i] >= ranges[r].Low && intensity[i] > 0)
                kept.Add(i);
        }
        var outMz = new float[kept.Count];
        var outIntensity = new float[kept.Count];
        var outRank = new byte[kept.Count];
        if (kept.Count == 0)
            return (outMz, outIntensity, outRank);
        // Most intense first; equal intensities by m/z, so the ranks do not depend on the sort.
        var order = Enumerable.Range(0, mz.Length).Where(i => intensity[i] > 0).ToArray();
        Array.Sort(order, (a, b) => intensity[a] != intensity[b] ? intensity[b].CompareTo(intensity[a]) : a.CompareTo(b));
        var rankOf = new Dictionary<int, byte>(Math.Min(order.Length, MsmsPeaks.MaxRank));
        for (var n = 0; n < order.Length && n < MsmsPeaks.MaxRank; n++)
            rankOf[order[n]] = (byte)(n + 1);
        for (var k = 0; k < kept.Count; k++)
        {
            var i = kept[k];
            outMz[k] = (float)mz[i];
            outIntensity[k] = (float)intensity[i];
            outRank[k] = rankOf.TryGetValue(i, out var rank) ? rank : (byte)MsmsPeaks.MaxRank;
        }
        return (outMz, outIntensity, outRank);
    }
}
