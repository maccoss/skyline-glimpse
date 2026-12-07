using System.IO;
using Glimpse.Core.Chemistry;
using Glimpse.Core.Chromatograms;
using Glimpse.Core.Data;
using Glimpse.Core.Scans;
using Glimpse.Features.Msms;
using Glimpse.Plotting;
using ScottPlot;

namespace Glimpse.App;

/// <summary>
/// MS/MS spectra flagged by their fragments: likely glycopeptides (GlyCounter's oxonium ions) and the loss of
/// H3PO4 from a precursor in the isolation window. Classified from the top peaks kept in the scan pass, again
/// whenever the peptide-like search ends, the document's MS/MS tolerance changes, or the settings do.
/// </summary>
public partial class MainWindow
{
    private int _msmsRequest;

    private static readonly Color GlycoColor = Color.FromHex("#B0007A");
    private static readonly Color PhosphoColor = Color.FromHex("#0F7F8F");

    /// <summary>Names of the scan filters that step through flagged spectra.</summary>
    private const string GlycoFilterName = "Glyco MS/MS", PhosphoFilterName = "-H3PO4 MS/MS";

    /// <summary>The MS/MS flag settings (Settings, Glyco and phospho).</summary>
    private MsmsFlagSettings MsmsSettings => MsmsFlagSettings.Default with
    {
        AllOxoniumIons = _glimpseSettings.MsmsAllOxoniumIons,
        MinOxoniumIons = _glimpseSettings.MsmsMinOxoniumIons,
        MinOxoniumFraction = _glimpseSettings.MsmsMinOxoniumFraction,
        OxoniumPeakDepth = _glimpseSettings.MsmsOxoniumDepth,
        PhosphoLossMaxRank = _glimpseSettings.MsmsPhosphoMaxRank,
        FragmentMinScans = _glimpseSettings.MsmsFragmentMinScans,
        FragmentGapTolerance = _glimpseSettings.MsmsFragmentGapTolerance,
    };

    /// <summary>
    /// The document's MS/MS tolerance with one open; else null: each spectrum's analyzer's default, GlyCounter's
    /// 15 ppm, or ±0.5 m/z for an ion trap (unit resolution).
    /// </summary>
    private MzTolerance? MsmsTolerance => _document.Precursors.Count > 0 && _settings.ProductTolerance.IsUsable
        ? _settings.ProductTolerance
        : null;

    /// <summary>What the open run's flags were classified with.</summary>
    private sealed record MsmsInputs(MsmsFlagSettings Settings, MzTolerance? Tolerance, Features.PeptideLikeSignal? PeptideLike);

    /// <summary>Classify the open run's MS/MS spectra again when anything they depend on changed.</summary>
    private async Task ClassifyMsmsAsync()
    {
        if (_run is not { TopPeaks: { } peaks } run)
            return;
        var inputs = new MsmsInputs(MsmsSettings, MsmsTolerance, run.PeptideLike);
        if (inputs == run.MsmsInputs)
            return;
        var request = ++_msmsRequest;
        run.MsmsInputs = inputs;
        var headers = run.Index.Headers;
        var clock = System.Diagnostics.Stopwatch.StartNew();
        MsmsFlags flags;
        try
        {
            flags = await Task.Run(() => MsmsClassifier.Classify(peaks, headers, inputs.Settings, inputs.Tolerance, inputs.PeptideLike));
        }
        catch (Exception ex)
        {
            App.WriteLog($"Could not classify the MS/MS spectra: {ex}");
            if (request == _msmsRequest && _run == run)
                run.MsmsInputs = null;
            return;
        }
        if (request != _msmsRequest || _run != run)
            return;
        run.MsmsFlags = flags;
        App.WriteLog($"MS/MS flags for {Path.GetFileName(run.Index.FilePath)} ({inputs.Tolerance?.Describe() ?? "15 ppm, ion trap 0.5 m/z"}): {flags.GlycoScans.Count:N0} likely glycopeptide "
            + $"and {flags.PhosphoScans.Count:N0} -H3PO4 spectra of {flags.Ms2Scans:N0}{(flags.IsDda ? " (DDA: spectra judged alone)" : "")}"
            + $"{(flags.HadPeptideLikePrecursors ? "" : ", before the peptide-like search")}, {clock.ElapsedMilliseconds:N0} ms");
        ShowMsmsFlags();
    }

    /// <summary>The flag checkboxes, scan filters, traces and spectrum labels for the open run's flags.</summary>
    private void ShowMsmsFlags()
    {
        var flags = _run?.MsmsFlags;
        GlycoCheck.IsEnabled = flags is not null;
        PhosphoCheck.IsEnabled = flags is not null;
        GlycoCheck.Content = flags is null ? "Glyco" : $"Glyco ({flags.GlycoScans.Count:N0})";
        PhosphoCheck.Content = flags is null ? "-H3PO4" : $"-H3PO4 ({flags.PhosphoScans.Count:N0})";
        if (_run is null || flags is null)
            return;   // a run just loaded draws itself
        UpdateFlagFilters();
        RefreshChromatogram(autoscale: false);
        if (_currentScan >= 0)
            _ = ShowSpectrumAsync(_currentScan);
    }

    /// <summary>The "Glyco MS/MS" and "-H3PO4 MS/MS" scan filters, after "All scans", for the current flags; the selection kept.</summary>
    private void UpdateFlagFilters()
    {
        var selected = CurrentChromFilter;
        // Removing or inserting items moves the selection: the chromatogram is drawn once, by the caller.
        _suppressFilterChange = true;
        try
        {
            ReplaceFlagFilters(selected);
        }
        finally
        {
            _suppressFilterChange = false;
        }
    }

    private void ReplaceFlagFilters(ScanFilter selected)
    {
        for (var i = _scanFilters.Count - 1; i >= 0; i--)
        {
            if (_scanFilters[i].Name is GlycoFilterName or PhosphoFilterName)
            {
                _scanFilters.RemoveAt(i);
                ScanFilterCombo.Items.RemoveAt(i);
            }
        }
        var at = _scanFilters.IndexOf(ScanFilter.All) + 1;
        if (_run?.MsmsFlags is { } flags)
        {
            foreach (var (scans, name) in new[] { (flags.GlycoScans, GlycoFilterName), (flags.PhosphoScans, PhosphoFilterName) })
            {
                if (scans.Count == 0)
                    continue;
                _scanFilters.Insert(at, ScanFilter.Only(scans, name));
                ScanFilterCombo.Items.Insert(at, new System.Windows.Controls.ComboBoxItem { Content = $"{name} ({scans.Count:N0})" });
                at++;
            }
        }
        var keep = _scanFilters.FindIndex(f => f.Name is { } n ? n == selected.Name : f == selected);
        ScanFilterCombo.SelectedIndex = keep >= 0 ? keep : 0;
        // A flagged filter that is stepped through keeps stepping through the new flags.
        if (_currentScanFilter.Name is { } stepping)
            _currentScanFilter = _scanFilters.FirstOrDefault(f => f.Name == stepping) ?? ScanFilter.Ms2;
    }

    private bool _suppressFilterChange;

    /// <summary>
    /// One point per flagged spectrum the chromatogram's scan filter accepts (every flagged spectrum when it shows
    /// MS1): its oxonium-ion signal, or its H3PO4-loss peak, in the chosen units.
    /// </summary>
    private void AddFlagTraces(Plot plot, ScanFilter filter, IntensityUnits units, IYAxis axis, bool dimmed)
    {
        if (_run?.MsmsFlags is not { } flags)
            return;
        var calibration = Calibration;
        bool Shown(int scan) => filter.MsLevel == 1 || filter.Accepts(_run.Index[scan]);

        void Points(IEnumerable<int> scans, Func<int, double> value, string name, Color color)
        {
            var shown = scans.Where(Shown).OrderBy(s => s).ToArray();
            if (shown.Length == 0)
                return;
            var xs = shown.Select(s => _run.Index[s].RetentionTime).ToArray();
            var ys = shown.Select(s => IntensityConversion.Convert(value(s), _run.Index[s], units, calibration)).ToArray();
            var points = plot.Add.ScatterPoints(xs, ys);
            points.Color = dimmed ? color.WithAlpha(0.6) : color;
            points.MarkerSize = FigureStyle.TraceWidth * 4;
            points.LegendText = $"{name} ({shown.Length:N0})";
            points.Axes.YAxis = axis;
        }

        if (GlycoCheck.IsChecked == true)
            Points(flags.GlycoScans, s => flags.Glyco[s].Intensity, "Glyco MS/MS oxonium ions", GlycoColor);
        if (PhosphoCheck.IsChecked == true)
            Points(flags.PhosphoScans, s => flags.PhosphoLoss[s].Intensity, "-H3PO4 peak", PhosphoColor);
    }

    private bool ShowsFlagTraces => _run?.MsmsFlags is not null && (GlycoCheck.IsChecked == true || PhosphoCheck.IsChecked == true);

    /// <summary>A flagged spectrum's oxonium ions and H3PO4-loss peak: peak index, label and color.</summary>
    private List<(int Peak, string Label, Color Color)> MsmsMarks(SpectrumData s)
    {
        var marks = new List<(int, string, Color)>();
        if (_run?.MsmsFlags is not { } flags || s.Header.MsLevel < 2)
            return marks;
        // The very peaks the classification matched (kept as float m/z), not the most intense peak near the ion.
        int PeakAt(double mz) => s.MostIntenseIn(mz - MatchedPeakSlack, mz + MatchedPeakSlack);
        if (flags.Glyco.TryGetValue(s.Header.Index, out var glyco))
        {
            for (var i = 0; i < glyco.Ions.Count; i++)
            {
                if (PeakAt(glyco.PeakMz[i]) is var p and >= 0)
                    marks.Add((p, glyco.Ions[i].Name, GlycoColor));
            }
        }
        if (flags.PhosphoLoss.TryGetValue(s.Header.Index, out var loss) && PeakAt(loss.PeakMz) is var lossPeak and >= 0)
            marks.Add((lossPeak, $"-H3PO4 {loss.Charge}+", PhosphoColor));
        return marks;
    }

    /// <summary>How far a spectrum's peak may be from a matched peak's m/z, kept as a float (about 1e-4 at 2000 m/z).</summary>
    private const double MatchedPeakSlack = 0.001;

    /// <summary>The spectrum title's account of why it was flagged, or "".</summary>
    private string MsmsTitle(int scan)
    {
        if (_run?.MsmsFlags is not { } flags)
            return "";
        var text = "";
        if (flags.Glyco.TryGetValue(scan, out var g))
            text += $"  {(g.IsLikely ? "likely glycopeptide: " : "")}{g.Ions.Count} oxonium ion{(g.Ions.Count == 1 ? "" : "s")} "
                + $"({g.WithinDepth} of {g.Required} needed in the top peaks), {g.TicFraction:P0} of TIC";
        if (flags.PhosphoLoss.TryGetValue(scan, out var p))
            text += $"  -H3PO4 from {p.PrecursorMz:0.000} {p.Charge}+ ({p.Source}), rank {p.Rank}{(p.IsFlagged ? "" : " (not flagged)")}";
        return text;
    }
}
