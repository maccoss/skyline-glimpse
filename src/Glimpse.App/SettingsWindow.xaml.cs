using System.Collections.ObjectModel;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Glimpse.Core.Chemistry;
using Glimpse.Core.Data;
using Glimpse.Plotting;

namespace Glimpse.App;

/// <summary>Every setting Glimpse keeps, edited together, one tab per subject, and saved by the main window.</summary>
public partial class SettingsWindow : Window
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    /// <summary>The tab a figure size is on.</summary>
    private enum FigureTab { Plots, Chromatogram, Spectrum }

    /// <summary>One editable figure size: its tab, its label, how to read it, how to set it.</summary>
    private sealed record FigureField(FigureTab Tab, string Label, Func<FigureSettings, float> Get, Func<FigureSettings, float, FigureSettings> Set);

    /// <summary>One editable trace color: its label, how to read it, how to set it.</summary>
    private sealed record ColorField(string Label, Func<TraceColors, string> Get, Func<TraceColors, string, TraceColors> Set);

    private static readonly ColorField[] ColorFields =
    {
        new("TIC", c => c.Tic, (c, v) => c with { Tic = v }),
        new("Base peak", c => c.BasePeak, (c, v) => c with { BasePeak = v }),
        new("Assigned", c => c.Assigned, (c, v) => c with { Assigned = v }),
        new("Peptide-like", c => c.PeptideLike, (c, v) => c with { PeptideLike = v }),
        new("Glyco", c => c.Glyco, (c, v) => c with { Glyco = v }),
        new("-H3PO4", c => c.PhosphoLoss, (c, v) => c with { PhosphoLoss = v }),
        new("Summed XIC", c => c.SummedXic, (c, v) => c with { SummedXic = v }),
    };

    /// <summary>The tab shown last, so changing a view option again starts where it was changed before.</summary>
    private static int _lastTab;

    private static readonly FigureField[] Fields =
    {
        new(FigureTab.Plots, "Axis title font size", f => f.AxisLabelFontSize, (f, v) => f with { AxisLabelFontSize = v }),
        new(FigureTab.Plots, "Tick label font size", f => f.TickLabelFontSize, (f, v) => f with { TickLabelFontSize = v }),
        new(FigureTab.Plots, "Legend font size", f => f.LegendFontSize, (f, v) => f with { LegendFontSize = v }),
        new(FigureTab.Spectrum, "Peak label font size", f => f.PeakLabelFontSize, (f, v) => f with { PeakLabelFontSize = v }),
        new(FigureTab.Plots, "Axis frame thickness", f => f.FrameWidth, (f, v) => f with { FrameWidth = v }),
        new(FigureTab.Plots, "Major tick length", f => f.MajorTickLength, (f, v) => f with { MajorTickLength = v }),
        new(FigureTab.Plots, "Major tick thickness", f => f.MajorTickWidth, (f, v) => f with { MajorTickWidth = v }),
        new(FigureTab.Plots, "Minor tick length", f => f.MinorTickLength, (f, v) => f with { MinorTickLength = v }),
        new(FigureTab.Plots, "Minor tick thickness", f => f.MinorTickWidth, (f, v) => f with { MinorTickWidth = v }),
        new(FigureTab.Chromatogram, "Run trace line width (TIC, base peak, ...)", f => f.TraceWidth, (f, v) => f with { TraceWidth = v }),
        new(FigureTab.Chromatogram, "XIC line width (a few traces)", f => f.XicWidth, (f, v) => f with { XicWidth = v }),
        new(FigureTab.Spectrum, "Stick width", f => f.StickWidth, (f, v) => f with { StickWidth = v }),
        new(FigureTab.Spectrum, "Assigned peak stick width", f => f.AssignedStickWidth, (f, v) => f with { AssignedStickWidth = v }),
    };

    private readonly TextBox[] _boxes;
    private readonly TextBox[] _colorBoxes;
    private readonly Dictionary<IonType, CheckBox> _ionTypeChecks = new();
    private readonly Dictionary<int, CheckBox> _chargeChecks = new();
    private readonly CheckBox _precursorCheck = LabelChoice(Fragments.Name(IonType.Precursor));
    private readonly ObservableCollection<AlphaRow> _alphas = new();

    public SettingsWindow(GlimpseSettings settings)
    {
        InitializeComponent();
        Result = settings;
        _boxes = Fields.Select(f => AddFigureRow(GridOf(f.Tab), f.Label)).ToArray();
        _colorBoxes = ColorFields.Select(AddColorRow).ToArray();
        foreach (var type in Fragments.FragmentTypes)
            IonTypePanel.Children.Add(_ionTypeChecks[type] = LabelChoice(Fragments.Name(type)));
        IonTypePanel.Children.Add(_precursorCheck);
        for (var z = 1; z <= GlimpseSettings.MaxLabelCharge; z++)
            ChargePanel.Children.Add(_chargeChecks[z] = LabelChoice($"{z}+"));
        ShowPlots(settings);
        ShowChromatogram(settings);
        ShowSpectrum(settings);
        Tabs.SelectedIndex = _lastTab;
        Closed += (_, _) => _lastTab = Tabs.SelectedIndex;

        AnalyzerColumn.ItemsSource = new[] { MassAnalyzer.Orbitrap, MassAnalyzer.Astral, MassAnalyzer.IonTrap };
        ShowAlphas(settings.IonCalibration);
        AlphaGrid.ItemsSource = _alphas;
        PeptideLikeChargeCheck.IsChecked = settings.PeptideLikeMs1MinCharge >= 2;
        ExtendIsotopesCheck.IsChecked = settings.ExtendMs1Isotopes;
        MaxChargeBox.Text = settings.HardklorMaxCharge.ToString(Inv);
        DepthBox.Text = settings.HardklorDepth.ToString(Inv);
        IdotPBox.Text = settings.HardklorMinIdotP.ToString("0.###", Inv);
        PpmBox.Text = settings.KronikPpmTolerance.ToString("0.###", Inv);
        GapBox.Text = settings.KronikGapTolerance.ToString(Inv);
        MinScansBox.Text = settings.KronikMinScans.ToString(Inv);
        AllOxoniumCheck.IsChecked = settings.MsmsAllOxoniumIons;
        MinOxoniumBox.Text = settings.MsmsMinOxoniumIons.ToString(Inv);
        OxoniumFractionBox.Text = settings.MsmsMinOxoniumFraction.ToString("0.###", Inv);
        OxoniumDepthBox.Text = settings.MsmsOxoniumDepth.ToString(Inv);
        PhosphoRankBox.Text = settings.MsmsPhosphoMaxRank.ToString(Inv);
        FragmentGapBox.Text = settings.MsmsFragmentGapTolerance.ToString(Inv);
        FragmentMinScansBox.Text = settings.MsmsFragmentMinScans.ToString(Inv);
    }

    /// <summary>The settings as edited, once OK is pressed.</summary>
    public GlimpseSettings Result { get; private set; }

    private Grid GridOf(FigureTab tab) => tab switch
    {
        FigureTab.Chromatogram => ChromatogramFigureGrid,
        FigureTab.Spectrum => SpectrumFigureGrid,
        _ => FigureGrid,
    };

    /// <summary>A size's label and box as the next row of <paramref name="grid"/>.</summary>
    private static TextBox AddFigureRow(Grid grid, string label)
    {
        if (grid.ColumnDefinitions.Count == 0)
        {
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(90) });
        }
        var row = AddRow(grid, label);
        var box = new TextBox { Margin = new Thickness(0, 3, 0, 3) };
        Place(grid, box, row, 1);
        return box;
    }

    /// <summary>A trace color's label, swatch (click to pick) and #RRGGBB box as the next row of the color grid.</summary>
    private TextBox AddColorRow(ColorField field)
    {
        var row = AddRow(ColorGrid, field.Label);
        var fill = new System.Windows.Shapes.Rectangle { Width = 24, Height = 14 };
        var swatch = new Button { Content = fill, Margin = new Thickness(0, 3, 8, 3), ToolTip = $"Pick the {field.Label} color" };
        System.Windows.Automation.AutomationProperties.SetName(swatch, $"{field.Label} color");
        var box = new TextBox { Margin = new Thickness(0, 3, 0, 3), VerticalContentAlignment = VerticalAlignment.Center };
        System.Windows.Automation.AutomationProperties.SetName(box, $"{field.Label} color code");
        // The swatch follows the box while it holds a color, and is empty while it does not.
        box.TextChanged += (_, _) => fill.Fill = TraceColors.Normalize(box.Text) is { } hex ? BrushOf(hex) : Brushes.Transparent;
        swatch.Click += (_, _) =>
        {
            if (ColorPicker.Pick(this, box.Text) is { } picked)
                box.Text = picked;
        };
        Place(ColorGrid, swatch, row, 1);
        Place(ColorGrid, box, row, 2);
        return box;
    }

    private static SolidColorBrush BrushOf(string hex)
    {
        var c = TraceColors.ToColor(hex);
        return new SolidColorBrush(Color.FromRgb(c.R, c.G, c.B));
    }

    private static int AddRow(Grid grid, string label)
    {
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        var row = grid.RowDefinitions.Count - 1;
        Place(grid, new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 3, 12, 3) }, row, 0);
        return row;
    }

    private static void Place(Grid grid, UIElement element, int row, int column)
    {
        Grid.SetRow(element, row);
        Grid.SetColumn(element, column);
        grid.Children.Add(element);
    }

    private static CheckBox LabelChoice(string text) => new() { Content = text, Margin = new Thickness(0, 0, 14, 4) };

    private void ShowFigures(FigureSettings figures, FigureTab tab)
    {
        for (var i = 0; i < Fields.Length; i++)
        {
            if (Fields[i].Tab == tab)
                _boxes[i].Text = Fields[i].Get(figures).ToString("0.##", Inv);
        }
    }

    /// <summary>The Plots tab's settings, of <paramref name="settings"/>.</summary>
    private void ShowPlots(GlimpseSettings settings)
    {
        ShowFigures(settings.Figures, FigureTab.Plots);
        ScaleWithSizeCheck.IsChecked = settings.Figures.ScaleWithPlotSize;
    }

    /// <summary>The Chromatogram tab's settings, of <paramref name="settings"/>.</summary>
    private void ShowChromatogram(GlimpseSettings settings)
    {
        ShowFigures(settings.Figures, FigureTab.Chromatogram);
        LegendCheck.IsChecked = settings.ShowChromatogramLegend;
        XicSeparateCheck.IsChecked = settings.ScaleXicsSeparately;
        IntegratedOnlyCheck.IsChecked = settings.XicIntegratedOnly;
        for (var i = 0; i < ColorFields.Length; i++)
            _colorBoxes[i].Text = ColorFields[i].Get(settings.TraceColors);
    }

    /// <summary>The Spectrum tab's settings, of <paramref name="settings"/>.</summary>
    private void ShowSpectrum(GlimpseSettings settings)
    {
        ShowFigures(settings.Figures, FigureTab.Spectrum);
        foreach (var (type, check) in _ionTypeChecks)
            check.IsChecked = settings.LabelIonTypes.Contains(type);
        foreach (var (charge, check) in _chargeChecks)
            check.IsChecked = settings.LabelCharges.Contains(charge);
        _precursorCheck.IsChecked = settings.LabelPrecursor;
        LabelMzCheck.IsChecked = settings.LabelMz;
        LabelDuplicatesCheck.IsChecked = settings.LabelDuplicates;
        LabelDecimalsBox.Text = settings.PeptideLikeLabelDecimals.ToString(Inv);
    }

    private void ShowAlphas(IEnumerable<AlphaEntry> entries)
    {
        _alphas.Clear();
        foreach (var e in entries)
            _alphas.Add(new AlphaRow { Instrument = e.Instrument, Analyzer = e.Analyzer, Alpha = e.Alpha.ToString("0.###", Inv) });
    }

    private void OnRestoreFigureDefaults(object sender, RoutedEventArgs e) => ShowPlots(GlimpseSettings.Default);

    private void OnRestoreChromatogramDefaults(object sender, RoutedEventArgs e) => ShowChromatogram(GlimpseSettings.Default);

    private void OnRestoreSpectrumDefaults(object sender, RoutedEventArgs e) => ShowSpectrum(GlimpseSettings.Default);

    private void OnRestorePublishedAlphas(object sender, RoutedEventArgs e) => ShowAlphas(IonCalibrationTable.Published);

    private void OnOk(object sender, RoutedEventArgs e)
    {
        AlphaGrid.CommitEdit(DataGridEditingUnit.Row, true);
        var figures = FigureSettings.Default with { ScaleWithPlotSize = ScaleWithSizeCheck.IsChecked == true };
        for (var i = 0; i < Fields.Length; i++)
        {
            if (!float.TryParse(_boxes[i].Text, NumberStyles.Float, Inv, out var v) || !float.IsFinite(v) || v <= 0)
            {
                Refuse($"\"{Fields[i].Label}\" needs a positive number (for example 2 or 1.5).", _boxes[i]);
                return;
            }
            figures = Fields[i].Set(figures, v);
        }

        var colors = TraceColors.Default;
        for (var i = 0; i < ColorFields.Length; i++)
        {
            if (TraceColors.Normalize(_colorBoxes[i].Text) is not { } hex)
            {
                Refuse($"The {ColorFields[i].Label} color needs six hexadecimal digits (for example #1F4E9A).", _colorBoxes[i]);
                return;
            }
            colors = ColorFields[i].Set(colors, hex);
        }

        var entries = new List<AlphaEntry>();
        foreach (var row in _alphas)
        {
            if (string.IsNullOrWhiteSpace(row.Instrument) && string.IsNullOrWhiteSpace(row.Alpha))
                continue;   // an empty row the grid added
            if (string.IsNullOrWhiteSpace(row.Instrument)
                || !double.TryParse(row.Alpha, NumberStyles.Float, Inv, out var alpha) || !double.IsFinite(alpha) || alpha <= 0)
            {
                Refuse($"Each calibration row needs an instrument name and a positive α (row \"{row.Instrument}\", α \"{row.Alpha}\").", null);
                return;
            }
            entries.Add(new AlphaEntry(row.Instrument.Trim(), row.Analyzer, alpha));
        }
        // Only the first row of an instrument and analyzer would count, so a second is refused, not ignored.
        if (IonCalibrationTable.FirstDuplicate(entries) is { } twice)
        {
            Refuse($"\"{twice.Instrument}\" has two {twice.Analyzer} rows. Keep one α per instrument and analyzer.", null);
            return;
        }

        if (!int.TryParse(LabelDecimalsBox.Text, NumberStyles.Integer, Inv, out var decimals) || decimals < 0 || decimals > GlimpseSettings.MaxLabelDecimals)
        {
            Refuse($"The envelope label decimals need a whole number from 0 to {GlimpseSettings.MaxLabelDecimals}.", LabelDecimalsBox);
            return;
        }

        if (!TryWhole(MaxChargeBox, 1, GlimpseSettings.MaxHardklorCharge, "The highest charge state", out var maxCharge)
            || !TryWhole(DepthBox, 1, GlimpseSettings.MaxDepth, "The overlapping envelopes kept", out var depth)
            || !TryWhole(GapBox, 0, GlimpseSettings.MaxGapTolerance, "The missed scans allowed", out var gap)
            || !TryWhole(MinScansBox, 1, GlimpseSettings.MaxMinScans, "The fewest scans", out var minScans))
            return;
        if (!double.TryParse(IdotPBox.Text, NumberStyles.Float, Inv, out var idotp) || !double.IsFinite(idotp)
            || idotp < GlimpseSettings.MinIdotP || idotp > GlimpseSettings.MaxIdotP)
        {
            Refuse($"The min isotope dot product needs a number from {GlimpseSettings.MinIdotP.ToString(Inv)} to {GlimpseSettings.MaxIdotP.ToString(Inv)}.", IdotPBox);
            return;
        }
        if (!double.TryParse(PpmBox.Text, NumberStyles.Float, Inv, out var ppm) || !double.IsFinite(ppm)
            || ppm < GlimpseSettings.MinPpm || ppm > GlimpseSettings.MaxPpm)
        {
            Refuse($"The mass tolerance needs a number of ppm from {GlimpseSettings.MinPpm.ToString(Inv)} to {GlimpseSettings.MaxPpm.ToString(Inv)}.", PpmBox);
            return;
        }
        if (!TryWhole(MinOxoniumBox, 0, GlimpseSettings.MaxOxoniumIons, "The oxonium ions needed", out var minOxonium)
            || !TryWhole(OxoniumDepthBox, 1, GlimpseSettings.MaxOxoniumDepth, "The most intense peaks oxonium ions count among", out var oxoniumDepth)
            || !TryWhole(PhosphoRankBox, 1, GlimpseSettings.MaxPhosphoRank, "The most intense peaks a phosphate loss is flagged among", out var phosphoRank)
            || !TryWhole(FragmentGapBox, 0, GlimpseSettings.MaxGapTolerance, "The missed spectra allowed", out var fragmentGap)
            || !TryWhole(FragmentMinScansBox, 1, GlimpseSettings.MaxMinScans, "The fewest spectra a fragment is in", out var fragmentMinScans))
            return;
        if (!double.TryParse(OxoniumFractionBox.Text, NumberStyles.Float, Inv, out var fraction) || !double.IsFinite(fraction) || fraction < 0 || fraction > 1)
        {
            Refuse("The least fraction of the TIC needs a number from 0 to 1 (GlyCounter: 0.2).", OxoniumFractionBox);
            return;
        }

        Result = new GlimpseSettings
        {
            Figures = figures,
            TraceColors = colors,
            ShowChromatogramLegend = LegendCheck.IsChecked == true,
            ScaleXicsSeparately = XicSeparateCheck.IsChecked == true,
            XicIntegratedOnly = IntegratedOnlyCheck.IsChecked == true,
            LabelIonTypes = _ionTypeChecks.Where(c => c.Value.IsChecked == true).Select(c => c.Key).ToList(),
            LabelCharges = _chargeChecks.Where(c => c.Value.IsChecked == true).Select(c => c.Key).ToList(),
            LabelPrecursor = _precursorCheck.IsChecked == true,
            LabelMz = LabelMzCheck.IsChecked == true,
            LabelDuplicates = LabelDuplicatesCheck.IsChecked == true,
            IonCalibration = entries,
            PeptideLikeMs1MinCharge = PeptideLikeChargeCheck.IsChecked == true ? 2 : 1,
            ExtendMs1Isotopes = ExtendIsotopesCheck.IsChecked == true,
            PeptideLikeLabelDecimals = decimals,
            HardklorMaxCharge = maxCharge,
            HardklorDepth = depth,
            HardklorMinIdotP = idotp,
            KronikPpmTolerance = ppm,
            KronikGapTolerance = gap,
            KronikMinScans = minScans,
            MsmsAllOxoniumIons = AllOxoniumCheck.IsChecked == true,
            MsmsMinOxoniumIons = minOxonium,
            MsmsMinOxoniumFraction = fraction,
            MsmsOxoniumDepth = oxoniumDepth,
            MsmsPhosphoMaxRank = phosphoRank,
            MsmsFragmentGapTolerance = fragmentGap,
            MsmsFragmentMinScans = fragmentMinScans,
        }.Validated();
        DialogResult = true;
    }

    /// <summary>A whole number from <paramref name="min"/> to <paramref name="max"/> in <paramref name="box"/>, or a refusal naming it.</summary>
    private bool TryWhole(TextBox box, int min, int max, string what, out int value)
    {
        if (int.TryParse(box.Text, NumberStyles.Integer, Inv, out value) && value >= min && value <= max)
            return true;
        Refuse($"{what} needs a whole number from {min} to {max}.", box);
        return false;
    }

    private void Refuse(string message, TextBox? focus)
    {
        // OK reads every tab: show the one the box is on, which may not be the one open.
        for (DependencyObject? at = focus; at is not null; at = LogicalTreeHelper.GetParent(at))
        {
            if (at is TabItem tab)
                tab.IsSelected = true;
        }
        MessageBox.Show(this, message, "Glimpse settings", MessageBoxButton.OK, MessageBoxImage.Warning);
        focus?.Focus();
    }

    /// <summary>One editable row of the calibration table (α kept as text so a half-typed number is not lost).</summary>
    public sealed class AlphaRow
    {
        public string Instrument { get; set; } = "";
        public MassAnalyzer Analyzer { get; set; } = MassAnalyzer.Orbitrap;
        public string Alpha { get; set; } = "";
    }
}
