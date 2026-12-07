using Glimpse.Core.Data;

namespace Glimpse.Core.Scans;

/// <summary>
/// The most intense peaks of every MS/MS spectrum of a run, kept from the scan pass so its spectra can be
/// classified by their fragments (oxonium ions, a neutral loss from the precursor) afterwards, and again with
/// other settings, without reading the file a second time. Per spectrum, about 9 bytes a peak.
/// </summary>
public sealed class MsmsTopPeaks
{
    private readonly float[]?[] _mz;
    private readonly float[]?[] _intensity;
    private readonly byte[]?[] _rank;
    private readonly double[] _selectedMz;
    private readonly int[] _selectedCharge;
    private readonly bool[] _electron;

    internal MsmsTopPeaks(int depth, float[]?[] mz, float[]?[] intensity, byte[]?[] rank, double[] selectedMz, int[] selectedCharge, bool[] electron)
    {
        Depth = depth;
        _mz = mz;
        _intensity = intensity;
        _rank = rank;
        _selectedMz = selectedMz;
        _selectedCharge = selectedCharge;
        _electron = electron;
    }

    /// <summary>How many of each spectrum's most intense peaks were kept.</summary>
    public int Depth { get; }

    /// <summary>Scans in the run (MS1 scans included, with nothing kept).</summary>
    public int ScanCount => _mz.Length;

    /// <summary>True for an MS/MS scan, whose peaks were kept.</summary>
    public bool Has(int scan) => scan >= 0 && scan < _mz.Length && _mz[scan] is not null;

    /// <summary>The kept peaks' m/z, ascending.</summary>
    public ReadOnlySpan<float> Mz(int scan) => _mz[scan];

    /// <summary>The kept peaks' intensities, in the order of <see cref="Mz"/>.</summary>
    public ReadOnlySpan<float> Intensity(int scan) => _intensity[scan];

    /// <summary>Each kept peak's rank by intensity in its spectrum: 1 for the most intense.</summary>
    public ReadOnlySpan<byte> Rank(int scan) => _rank[scan];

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
    public int Find(int scan, double low, double high, int maxRank = byte.MaxValue)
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

/// <summary>Rides on the scan pass, keeping the <see cref="MsmsTopPeaks"/> of every MS/MS spectrum.</summary>
public sealed class MsmsTopPeaksObserver : IScanObserver
{
    /// <summary>Peaks kept per spectrum: twice GlyCounter's oxonium-ion depth (25) for HCD, its depth for ETD.</summary>
    public const int DefaultDepth = 50;

    private readonly int _depth;
    private float[]?[] _mz = Array.Empty<float[]?>();
    private float[]?[] _intensity = Array.Empty<float[]?>();
    private byte[]?[] _rank = Array.Empty<byte[]?>();
    private double[] _selectedMz = Array.Empty<double>();
    private int[] _selectedCharge = Array.Empty<int>();
    private bool[] _electron = Array.Empty<bool>();

    public MsmsTopPeaksObserver(int depth = DefaultDepth)
    {
        if (depth is < 1 or > byte.MaxValue)
            throw new ArgumentOutOfRangeException(nameof(depth), depth, "Keep from 1 to 255 peaks.");
        _depth = depth;
    }

    /// <summary>The kept peaks, once the pass has ended.</summary>
    public MsmsTopPeaks? Result { get; private set; }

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
        // Profile spectra are left out, as the peptide-like search leaves them: their top samples would be the
        // flanks of a few strong peaks, not distinct ions.
        if (h.MsLevel < 2 || !h.Centroided || h.Index < 0 || h.Index >= _mz.Length)
            return;
        var (mz, intensity, rank) = Top(spectrum.Mz, spectrum.Intensity, _depth);
        _mz[h.Index] = mz;
        _intensity[h.Index] = intensity;
        _rank[h.Index] = rank;
        if (spectrum.Details.SelectedIonMz is { } selected)
            _selectedMz[h.Index] = selected;
        _selectedCharge[h.Index] = spectrum.Details.SelectedIonCharge ?? 0;
        _electron[h.Index] = IsElectron(spectrum.Details.Dissociation);
    }

    public void End() =>
        Result = new MsmsTopPeaks(_depth, _mz, _intensity, _rank, _selectedMz, _selectedCharge, _electron);

    /// <summary>ETD, ECD and EThcD as pwiz names them ("ETD", "ECD", "EThcD", or a list with one of them).</summary>
    internal static bool IsElectron(string? dissociation) =>
        dissociation is not null
        && (dissociation.Contains("ETD", StringComparison.OrdinalIgnoreCase)
            || dissociation.Contains("ECD", StringComparison.OrdinalIgnoreCase)
            || dissociation.Contains("EThcD", StringComparison.OrdinalIgnoreCase));

    /// <summary>The <paramref name="depth"/> most intense peaks with signal (zero-intensity entries are not peaks), by m/z, with their rank (1 = most intense).</summary>
    internal static (float[] Mz, float[] Intensity, byte[] Rank) Top(double[] mz, double[] intensity, int depth)
    {
        var order = Enumerable.Range(0, mz.Length).Where(i => intensity[i] > 0).ToArray();
        // Most intense first; equal intensities by m/z, so the ranks do not depend on the sort.
        Array.Sort(order, (a, b) => intensity[a] != intensity[b] ? intensity[b].CompareTo(intensity[a]) : a.CompareTo(b));
        var n = Math.Min(depth, order.Length);
        var kept = order.AsSpan(0, n).ToArray();
        var rankOf = new Dictionary<int, byte>(n);
        for (var r = 0; r < n; r++)
            rankOf[kept[r]] = (byte)(r + 1);
        Array.Sort(kept);   // peak indices ascend with m/z
        var outMz = new float[n];
        var outIntensity = new float[n];
        var outRank = new byte[n];
        for (var k = 0; k < n; k++)
        {
            outMz[k] = (float)mz[kept[k]];
            outIntensity[k] = (float)intensity[kept[k]];
            outRank[k] = rankOf[kept[k]];
        }
        return (outMz, outIntensity, outRank);
    }
}
