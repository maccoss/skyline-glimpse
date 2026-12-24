using System.Globalization;
using System.Windows;
using System.Windows.Input;
using Glimpse.App.Plotting;
using Glimpse.Core.Data;
using Glimpse.Features;
using Glimpse.Plotting;
using ScottPlot;
using Color = ScottPlot.Color;

namespace Glimpse.App;

/// <summary>
/// The Charge states tab: the run's persistent peptide-like MS1 features by charge state, as counts or summed
/// signal, split into those a document peptide explains (the Assigned trace's color) and those it does not
/// (black, as the spectrum draws them). The counting is <see cref="ChargeStateSummary"/>'s.
/// </summary>
public partial class MainWindow
{
    /// <summary>Features a document peptide explains: the chromatogram's Assigned trace color.</summary>
    private Color ChargeAssignedColor => TraceColors.ToColor(_glimpseSettings.TraceColors.Assigned);

    /// <summary>Features no document peptide explains: black, as the spectrum draws their envelopes.</summary>
    private static readonly Color ChargeUnassignedColor = Colors.Black;

    private ChargeStateSummary? _chargeSummary;

    /// <summary>What <see cref="_chargeSummary"/> was computed from, so a redraw for another reason reuses it.</summary>
    private (PeptideLikeSignal Signal, Core.Assignment.DocumentSignals? Document, IntensityUnits Units, IonCalibration Calibration, int MaxCharge)? _chargeKey;

    private int _chargeRequest;

    private bool ChargeShowsSignal => ChargeValueCombo.SelectedIndex == 1;

    private void InitChargeStates()
    {
        StylePlot(ChargePlot.Plot, "Charge state", "Features");
        PlotClicks.OnReset(ChargePlot, () => RefreshChargeStates());
        ChargePlot.MouseMove += OnChargePlotMouseMove;
    }

    private void OnChargeOptionChanged(object sender, RoutedEventArgs e)
    {
        if (IsLoaded)
            RefreshChargeStates();
    }

    private void OnResetChargeZoom(object sender, RoutedEventArgs e) => RefreshChargeStates();

    /// <summary>Count the open run's features again if what they depend on changed, then draw the bars.</summary>
    private async void RefreshChargeStates()
    {
        var run = _run;
        var request = ++_chargeRequest;
        if (run?.PeptideLike is not { } signal)
        {
            _chargeSummary = null;
            _chargeKey = null;
            // Why there are none: the Peptide-like box's status ("finding...", "not for ion trap data", ...).
            DrawChargeStates(run is null ? "" : run.PeptideLikeSearch is null && run.SavedSearch is null
                ? "No peptide-like search for this file"
                : PeptideLikeCheck.Content is string status && status.Contains('(') ? status : "Finding peptide-like features...");
            return;
        }
        var key = (signal, run.Signals, Units, Calibration, run.SearchMaxCharge);
        if (_chargeKey != key)
        {
            try
            {
                var summary = await Task.Run(() => ChargeStateSummary.Build(key.signal, key.Signals, key.Units, key.Calibration, key.SearchMaxCharge));
                if (request != _chargeRequest || !ReferenceEquals(run, _run))
                    return;   // superseded
                _chargeSummary = summary;
                _chargeKey = key;
            }
            catch (Exception ex)
            {
                App.WriteLog("Charge state summary failed: " + ex);
                if (request == _chargeRequest)
                {
                    _chargeSummary = null;
                    _chargeKey = null;
                    DrawChargeStates("Could not count the features: " + ex.Message);
                }
                return;
            }
        }
        DrawChargeStates(null);
    }

    /// <summary>Draw <see cref="_chargeSummary"/> (or <paramref name="message"/> in its place).</summary>
    private void DrawChargeStates(string? message)
    {
        var plot = ChargePlot.Plot;
        plot.Clear();
        plot.Legend.ManualItems.Clear();
        ChargeHoverText.Text = "";
        if (message is not null || _chargeSummary is not { } summary)
        {
            ChargeSummaryText.Text = "";
            plot.Axes.Bottom.TickGenerator = new ScottPlot.TickGenerators.NumericAutomatic();   // not the last run's charges
            plot.Axes.Left.Label.Text = "";
            plot.Title(message ?? "");
            ChargePlot.Refresh();
            return;
        }

        var signal = ChargeShowsSignal;
        var stacked = ChargeStackedCheck.IsChecked == true;
        var ions = Units == IntensityUnits.Ions;
        double Assigned(ChargeStateBin b) => signal ? b.AssignedSignal : b.AssignedFeatures;
        double Unassigned(ChargeStateBin b) => signal ? b.UnassignedSignal : b.UnassignedFeatures;

        var width = stacked ? 0.7 : 0.38;
        var assignedBars = new List<Bar>();
        var unassignedBars = new List<Bar>();
        foreach (var b in summary.Bins)
        {
            var a = Assigned(b);
            var u = Unassigned(b);
            if (stacked)
            {
                assignedBars.Add(new Bar { Position = b.Charge, ValueBase = 0, Value = a, Size = width, FillColor = ChargeAssignedColor, LineWidth = 0 });
                unassignedBars.Add(new Bar { Position = b.Charge, ValueBase = a, Value = a + u, Size = width, FillColor = ChargeUnassignedColor, LineWidth = 0 });
            }
            else
            {
                assignedBars.Add(new Bar { Position = b.Charge - 0.2, Value = a, Size = width, FillColor = ChargeAssignedColor, LineWidth = 0 });
                // Beside the assigned bar; on the tick when there is no document (and so no assigned bar).
                unassignedBars.Add(new Bar { Position = summary.HasDocument ? b.Charge + 0.2 : b.Charge, Value = u, Size = width, FillColor = ChargeUnassignedColor, LineWidth = 0 });
            }
        }
        if (summary.HasDocument)
            plot.Add.Bars(assignedBars);
        plot.Add.Bars(unassignedBars);

        if (summary.HasDocument)
            plot.Legend.ManualItems.Add(new LegendItem { LabelText = "Document peptide", FillColor = ChargeAssignedColor });
        plot.Legend.ManualItems.Add(new LegendItem { LabelText = summary.HasDocument ? "No document peptide" : "No document open", FillColor = ChargeUnassignedColor });
        plot.ShowLegend(Alignment.UpperRight);
        plot.Legend.FontSize = FigureStyle.LegendFontSize;

        plot.Title("");
        plot.Axes.Bottom.Label.Text = "Charge state";
        plot.Axes.Left.Label.Text = signal ? (ions ? "Summed ions" : "Summed intensity") : "Persistent MS1 features";
        plot.Axes.Bottom.TickGenerator = new ScottPlot.TickGenerators.NumericManual(
            summary.Bins.Select(b => new Tick(b.Charge, b.Charge.ToString(Inv) + "+")).ToArray());
        var top = summary.Bins.Select(b => stacked ? Assigned(b) + Unassigned(b) : Math.Max(Assigned(b), Unassigned(b))).DefaultIfEmpty(0).Max();
        plot.Axes.SetLimits(0.4, Math.Max(1, summary.Bins.Count) + 0.6, 0, top > 0 ? top * 1.08 : 1);
        ChargePlot.Refresh();

        ChargeSummaryText.Text = DescribeCharges(summary, ions);
    }

    private static string DescribeCharges(ChargeStateSummary s, bool ions)
    {
        var text = s.TotalFeatures.ToString("N0", Inv) + " persistent MS1 features";
        if (s.HasDocument && s.TotalFeatures > 0)
        {
            text += $"; {s.AssignedFeatures.ToString("N0", Inv)} ({((double)s.AssignedFeatures / s.TotalFeatures).ToString("P1", Inv)}) assigned to document peptides";
            if (s.TotalSignal > 0)
                text += $", {(s.AssignedSignal / s.TotalSignal).ToString("P1", Inv)} of their {(ions ? "ions" : "signal")}";
        }
        if (s.FeaturesWithoutSignal > 0)
            text += $"; {s.FeaturesWithoutSignal.ToString("N0", Inv)} without an ion count (a scan with no injection time)";
        return text;
    }

    private void OnChargePlotMouseMove(object sender, MouseEventArgs e)
    {
        if (_chargeSummary is not { } summary)
            return;
        var c = PlotClicks.ToCoordinates(ChargePlot, e);
        var bin = summary.Bins.FirstOrDefault(b => Math.Abs(c.X - b.Charge) <= 0.5);
        if (bin is null)
        {
            ChargeHoverText.Text = "";
            return;
        }
        var unit = Units == IntensityUnits.Ions ? "ions" : "intensity";
        var text = $"{bin.Charge.ToString(Inv)}+: {bin.Features.ToString("N0", Inv)} features";
        if (summary.HasDocument)
            text += $" ({bin.AssignedFeatures.ToString("N0", Inv)} document peptide, {bin.UnassignedFeatures.ToString("N0", Inv)} none)";
        text += $"; {unit} {FigureStyle.TickLabel(bin.Signal)}";
        if (summary.HasDocument)
            text += $" ({FigureStyle.TickLabel(bin.AssignedSignal)} document peptide, {FigureStyle.TickLabel(bin.UnassignedSignal)} none)";
        ChargeHoverText.Text = text;
        ChargeHoverText.ToolTip = text;
    }
}
