using Glimpse.Core.Chemistry;
using Glimpse.Core.Data;
using Glimpse.Plotting;
using Xunit;

namespace Glimpse.Tests;

/// <summary>Tests that change <see cref="FigureStyle.Current"/> run alone: every plot test reads it.</summary>
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class FigureStyleCollection
{
    public const string Name = "FigureStyle";
}

[Collection(FigureStyleCollection.Name)]
public sealed class SettingsTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("glimpse-settings").FullName;

    public void Dispose()
    {
        FigureStyle.Current = FigureSettings.Default;
        Directory.Delete(_dir, recursive: true);
    }

    private string File(string name) => Path.Combine(_dir, name);

    [Fact]
    public void TheDefaultsAreTodaysSizesAndThePublishedTable()
    {
        var d = FigureSettings.Default;
        Assert.Equal(
            new[] { 18f, 16f, 15f, 14f, 2f, 8f, 2f, 4f, 1.5f, 2f, 2.5f, 1.5f, 2.5f },
            new[]
            {
                d.AxisLabelFontSize, d.TickLabelFontSize, d.LegendFontSize, d.PeakLabelFontSize, d.FrameWidth,
                d.MajorTickLength, d.MajorTickWidth, d.MinorTickLength, d.MinorTickWidth, d.TraceWidth, d.XicWidth,
                d.StickWidth, d.AssignedStickWidth,
            });
        Assert.True(d.ScaleWithPlotSize);
        Assert.True(GlimpseSettings.Default.ShowChromatogramLegend);
        // The chromatogram and spectrum as they were before these could be set.
        Assert.True(GlimpseSettings.Default.ScaleXicsSeparately);
        Assert.True(GlimpseSettings.Default.XicIntegratedOnly);
        Assert.Equal(new[] { IonType.B, IonType.Y }, GlimpseSettings.Default.LabelIonTypes);
        Assert.Equal(new[] { 1, 2 }, GlimpseSettings.Default.LabelCharges);
        Assert.True(GlimpseSettings.Default.LabelPrecursor);
        Assert.False(GlimpseSettings.Default.LabelMz);
        Assert.False(GlimpseSettings.Default.LabelDuplicates);
        Assert.Equal(1, GlimpseSettings.Default.PeptideLikeMs1MinCharge);   // every MS1 charge counts
        Assert.Equal(2, GlimpseSettings.Default.PeptideLikeLabelDecimals);
        Assert.False(GlimpseSettings.Default.ExtendMs1Isotopes);   // the document's isotopes, as Skyline
        var d0 = GlimpseSettings.Default;
        // Skyline's and Kronik's, except idotp 0.85 (Skyline 0.9) and 2 scans (Kronik 3).
        Assert.Equal((7, 10.0, 1, 2), (d0.HardklorMaxCharge, d0.KronikPpmTolerance, d0.KronikGapTolerance, d0.KronikMinScans));
        Assert.Equal((2, 0.85), (d0.HardklorDepth, d0.HardklorMinIdotP));
        // GlyCounter's oxonium-ion defaults; fragments persist in 2 of 3 spectra.
        Assert.Equal((false, 0, 0.20, 25, 10), (d0.MsmsAllOxoniumIons, d0.MsmsMinOxoniumIons, d0.MsmsMinOxoniumFraction, d0.MsmsOxoniumDepth, d0.MsmsPhosphoMaxRank));
        Assert.Equal((2, 1), (d0.MsmsFragmentMinScans, d0.MsmsFragmentGapTolerance));
        Assert.Same(IonCalibrationTable.Published, GlimpseSettings.Default.IonCalibration);
        Assert.EndsWith(Path.Combine("SkylineGlimpse", "settings.json"), GlimpseSettings.DefaultPath);
    }

    [Fact]
    public void SettingsSurviveASaveAndLoad()
    {
        var settings = new GlimpseSettings
        {
            Figures = FigureSettings.Default with { AxisLabelFontSize = 24, TraceWidth = 3.5f, ScaleWithPlotSize = false },
            IonCalibration = new[] { new AlphaEntry("Orbitrap Astral", MassAnalyzer.Astral, 1.4), new AlphaEntry("Stellar", MassAnalyzer.IonTrap, 1.0) },
            TraceColors = TraceColors.Default with { Tic = "#123456", SummedXic = "#ABCDEF" },
            ShowChromatogramLegend = false,
            ScaleXicsSeparately = false,
            XicIntegratedOnly = false,
            LabelIonTypes = new[] { IonType.C, IonType.ZDot },
            LabelCharges = new[] { 1, 3 },
            LabelPrecursor = false,
            LabelMz = true,
            LabelDuplicates = true,
            PeptideLikeMs1MinCharge = 2,
            ExtendMs1Isotopes = true,
            PeptideLikeLabelDecimals = 4,
            HardklorMaxCharge = 5,
            HardklorDepth = 3,
            HardklorMinIdotP = 0.85,
            KronikPpmTolerance = 7.5,
            KronikGapTolerance = 2,
            KronikMinScans = 4,
            MsmsAllOxoniumIons = true,
            MsmsMinOxoniumIons = 6,
            MsmsMinOxoniumFraction = 0.1,
            MsmsOxoniumDepth = 20,
            MsmsPhosphoMaxRank = 5,
            MsmsFragmentMinScans = 3,
            MsmsFragmentGapTolerance = 0,
        };
        var path = File("nested/settings.json");
        GlimpseSettings.Default.Save(path);
        settings.Save(path);                    // over the earlier file
        var loaded = GlimpseSettings.Load(path);

        Assert.Equal(settings.Figures, loaded.Figures);
        Assert.Equal(settings.IonCalibration, loaded.IonCalibration);
        Assert.Equal(("#123456", "#1F4E9A", "#ABCDEF"), (loaded.TraceColors.Tic, loaded.TraceColors.BasePeak, loaded.TraceColors.SummedXic));
        Assert.Equal((false, false, false), (loaded.ShowChromatogramLegend, loaded.ScaleXicsSeparately, loaded.XicIntegratedOnly));
        Assert.Equal(new[] { IonType.C, IonType.ZDot }, loaded.LabelIonTypes);
        Assert.Equal(new[] { 1, 3 }, loaded.LabelCharges);
        Assert.Equal((false, true, true), (loaded.LabelPrecursor, loaded.LabelMz, loaded.LabelDuplicates));
        Assert.Equal(2, loaded.PeptideLikeMs1MinCharge);
        Assert.True(loaded.ExtendMs1Isotopes);
        Assert.Equal(4, loaded.PeptideLikeLabelDecimals);
        Assert.Equal((5, 7.5, 2, 4), (loaded.HardklorMaxCharge, loaded.KronikPpmTolerance, loaded.KronikGapTolerance, loaded.KronikMinScans));
        Assert.Equal((3, 0.85), (loaded.HardklorDepth, loaded.HardklorMinIdotP));
        Assert.Equal((true, 6, 0.1, 20, 5), (loaded.MsmsAllOxoniumIons, loaded.MsmsMinOxoniumIons, loaded.MsmsMinOxoniumFraction, loaded.MsmsOxoniumDepth, loaded.MsmsPhosphoMaxRank));
        Assert.Equal((3, 0), (loaded.MsmsFragmentMinScans, loaded.MsmsFragmentGapTolerance));
        var text = System.IO.File.ReadAllText(path);
        Assert.Contains("\"IonTrap\"", text);   // analyzers by name, not number
        Assert.Contains("\"ZDot\"", text);
        Assert.Contains("\n  \"Figures\"", text.ReplaceLineEndings("\n"));   // indented, for editing by hand
        Assert.False(System.IO.File.Exists(path + ".tmp"));
    }

    [Fact]
    public void AWindowSavesOnlyWhatWasChangedInIt()
    {
        var path = File("settings.json");
        var a = new SettingsStore(path);
        var b = new SettingsStore(path);

        // A saves an instrument's α, a color and a font size; B, started before that, hides the legend.
        a.Apply(a.Current, a.Current with
        {
            IonCalibration = new[] { new AlphaEntry("Stellar", MassAnalyzer.IonTrap, 1.5) },
            TraceColors = a.Current.TraceColors with { Tic = "#123456" },
            Figures = a.Current.Figures with { LegendFontSize = 20 },
        });
        var shown = b.Latest();
        Assert.Equal("#123456", shown.TraceColors.Tic);      // the dialog shows what A saved
        Assert.Equal("#000000", b.Current.TraceColors.Tic);  // cancelled, B is as it was
        b.Apply(shown, shown with { ShowChromatogramLegend = false, TraceColors = shown.TraceColors with { Glyco = "#ABCDEF" } });

        var saved = GlimpseSettings.Load(path);
        foreach (var s in new[] { saved, b.Current })
        {
            Assert.Equal(new[] { new AlphaEntry("Stellar", MassAnalyzer.IonTrap, 1.5) }, s.IonCalibration);
            Assert.Equal(("#123456", "#ABCDEF"), (s.TraceColors.Tic, s.TraceColors.Glyco));
            Assert.Equal(20f, s.Figures.LegendFontSize);
            Assert.False(s.ShowChromatogramLegend);
        }
    }

    [Fact]
    public void SettingsSavedWhileTheDialogWasOpenAreKept()
    {
        var path = File("settings.json");
        var a = new SettingsStore(path);
        var b = new SettingsStore(path);
        var shownInB = b.Latest();
        a.Apply(a.Current, a.Current with { KronikMinScans = 3, LabelCharges = new[] { 1 } });
        b.Apply(shownInB, shownInB with { LabelCharges = new[] { 1, 2, 3 } });

        var saved = GlimpseSettings.Load(path);
        Assert.Equal(3, saved.KronikMinScans);
        Assert.Equal(new[] { 1, 2, 3 }, saved.LabelCharges);    // changed in both: the last saved

        // Changed back to the default is a change too.
        var shownInA = a.Latest();
        a.Apply(shownInA, shownInA with { KronikMinScans = 2 });
        Assert.Equal(2, GlimpseSettings.Load(path).KronikMinScans);
        Assert.Equal(new[] { 1, 2, 3 }, a.Current.LabelCharges);
    }

    [Fact]
    public void SettingsThatCouldNotBeSavedAreUsedAndSavedNextTime()
    {
        var path = File("settings.json");
        var store = new SettingsStore(path);
        Directory.CreateDirectory(path + ".tmp");    // in the way of the temporary file
        Assert.ThrowsAny<Exception>(() => store.Apply(store.Current, store.Current with { KronikMinScans = 3 }));
        Assert.Equal(3, store.Current.KronikMinScans);
        Assert.False(System.IO.File.Exists(path));

        Directory.Delete(path + ".tmp");
        var shown = store.Latest();
        Assert.Equal(3, shown.KronikMinScans);
        store.Apply(shown, shown with { ShowChromatogramLegend = false });
        var saved = GlimpseSettings.Load(path);
        Assert.Equal((3, false), (saved.KronikMinScans, saved.ShowChromatogramLegend));
    }

    [Fact]
    public void AFileBrokenOrDeletedMeanwhileDoesNotResetTheWindow()
    {
        var path = File("settings.json");
        (GlimpseSettings.Default with { KronikMinScans = 3 }).Save(path);
        var problems = new List<string>();
        var store = new SettingsStore(path, problems.Add);
        Assert.Empty(problems);

        System.IO.File.WriteAllText(path, "{ not json");
        Assert.Equal(3, store.Latest().KronikMinScans);
        Assert.Single(problems);
        System.IO.File.Delete(path);
        Assert.Equal(3, store.Latest().KronikMinScans);
        Assert.Single(problems);

        store.Apply(store.Current, store.Current with { ShowChromatogramLegend = false });
        var saved = GlimpseSettings.Load(path);
        Assert.Equal((3, false), (saved.KronikMinScans, saved.ShowChromatogramLegend));
    }

    [Fact]
    public void TheDefaultTraceColorsAreTheOnesTheyAlwaysHad()
    {
        var d = TraceColors.Default;
        Assert.Equal(new[] { "#000000", "#1F4E9A", "#2E8B57", "#C05A00", "#B0007A", "#0F7F8F", "#FF8C00" },
            new[] { d.Tic, d.BasePeak, d.Assigned, d.PeptideLike, d.Glyco, d.PhosphoLoss, d.SummedXic });
        // ScottPlot's named colors, which the assigned trace and the summed XIC were drawn in.
        Assert.Equal(ScottPlot.Colors.SeaGreen, TraceColors.ToColor(d.Assigned));
        Assert.Equal(ScottPlot.Colors.DarkOrange, TraceColors.ToColor(d.SummedXic));
        Assert.Equal(d, GlimpseSettings.Default.TraceColors);
    }

    [Theory]
    [InlineData("#1f4e9a", "#1F4E9A")]
    [InlineData(" 1F4E9A ", "#1F4E9A")]
    [InlineData("#1F4E9", null)]
    [InlineData("#1F4E9A0", null)]
    [InlineData("#1F4E9G", null)]
    [InlineData("##1F4E9", null)]
    [InlineData("red", null)]
    [InlineData("", null)]
    [InlineData(null, null)]
    public void AColorIsSixHexDigits(string? text, string? expected) => Assert.Equal(expected, TraceColors.Normalize(text));

    [Fact]
    public void AColorTextGivesItsRedGreenAndBlue()
    {
        var c = TraceColors.ToColor("#1F4E9A");
        Assert.Equal((0x1F, 0x4E, 0x9A, 0xFF), ((int)c.R, (int)c.G, (int)c.B, (int)c.A));
        c = TraceColors.ToColor("not a color");
        Assert.Equal((0, 0, 0, 0xFF), ((int)c.R, (int)c.G, (int)c.B, (int)c.A));
    }

    [Fact]
    public void AHandEditedColorOrLabelChoiceIsMended()
    {
        System.IO.File.WriteAllText(File("colors.json"), """
            {
              "TraceColors": { "Tic": "00ff7f", "BasePeak": "blue", "Assigned": null, "PeptideLike": "#12", "Glyco": "", "PhosphoLoss": "?", "SummedXic": "#GGGGGG" },
              "LabelIonTypes": [ "Y", "Precursor", "A", "Y" ],
              "LabelCharges": [ 9, 3, 0, 1, 3 ]
            }
            """);
        var s = GlimpseSettings.Load(File("colors.json"));
        Assert.Equal(TraceColors.Default with { Tic = "#00FF7F" }, s.TraceColors);
        Assert.Equal(new[] { IonType.A, IonType.Y }, s.LabelIonTypes);     // the precursor has its own setting
        Assert.Equal(new[] { 1, 3 }, s.LabelCharges);
        Assert.Equal(new[] { 1, 2, 3, 4 }, (GlimpseSettings.Default with { LabelCharges = new[] { 5, 4, 3, 2, 1 } }).Validated().LabelCharges);

        // Nothing chosen is a choice; no list is not.
        System.IO.File.WriteAllText(File("empty.json"), """{ "LabelIonTypes": [], "LabelCharges": [] }""");
        s = GlimpseSettings.Load(File("empty.json"));
        Assert.Empty(s.LabelIonTypes);
        Assert.Empty(s.LabelCharges);
        System.IO.File.WriteAllText(File("nulls.json"), """{ "TraceColors": null, "LabelIonTypes": null, "LabelCharges": null }""");
        s = GlimpseSettings.Load(File("nulls.json"));
        Assert.Equal(TraceColors.Default, s.TraceColors);
        Assert.Equal(new[] { IonType.B, IonType.Y }, s.LabelIonTypes);
        Assert.Equal(new[] { 1, 2 }, s.LabelCharges);
    }

    [Fact]
    public void AMissingOrUnreadableFileGivesTheDefaults()
    {
        var problems = new List<string>();
        Assert.Same(GlimpseSettings.Default, GlimpseSettings.Load(File("none.json"), problems.Add));
        Assert.Empty(problems);                                        // no file is no problem
        System.IO.File.WriteAllText(File("bad.json"), "{ not json");
        Assert.Same(GlimpseSettings.Default, GlimpseSettings.Load(File("bad.json"), problems.Add));
        // Said why, and kept a copy so a later save cannot lose the user's table.
        var problem = Assert.Single(problems);
        Assert.StartsWith("Could not read bad.json (", problem);
        Assert.EndsWith("), so Glimpse uses the default settings. The file was kept as bad.json.unreadable.", problem);
        Assert.Equal("{ not json", System.IO.File.ReadAllText(File("bad.json.unreadable")));
        Assert.Equal(File("bad.json.unreadable"), GlimpseSettings.UnreadablePath(File("bad.json")));
        // An analyzer name Glimpse does not know makes the file unreadable too.
        System.IO.File.WriteAllText(File("tof.json"), """{ "IonCalibration": [ { "Instrument": "X", "Analyzer": "TOF", "Alpha": 1 } ] }""");
        Assert.Same(GlimpseSettings.Default, GlimpseSettings.Load(File("tof.json"), problems.Add));
        Assert.Equal(2, problems.Count);
        // Read again (Glimpse started again): the earlier copy is replaced, still kept.
        GlimpseSettings.Load(File("tof.json"), problems.Add);
        Assert.EndsWith("The file was kept as tof.json.unreadable.", problems[^1]);
        // No copy possible (a folder in its place): said without claiming one.
        System.IO.File.WriteAllText(File("stuck.json"), "{ not json");
        Directory.CreateDirectory(File("stuck.json.unreadable"));
        GlimpseSettings.Load(File("stuck.json"), problems.Add);
        Assert.EndsWith("), so Glimpse uses the default settings.", problems[^1]);
        Assert.Same(GlimpseSettings.Default, GlimpseSettings.Load(File("tof.json")));   // nobody to tell: still the defaults
        System.IO.File.WriteAllText(File("null.json"), "null");
        Assert.Same(GlimpseSettings.Default, GlimpseSettings.Load(File("null.json")));
        Assert.Equal("{ not json", System.IO.File.ReadAllText(File("bad.json")));   // left alone
    }

    [Fact]
    public void AHandEditedFileIsBroughtIntoRange()
    {
        System.IO.File.WriteAllText(File("edited.json"), """
            {
              "Figures": { "AxisLabelFontSize": 500, "TickLabelFontSize": 1, "FrameWidth": 0, "TraceWidth": 100 },
              "IonCalibration": [
                { "Instrument": "  Orbitrap Astral ", "Analyzer": "Astral", "Alpha": 1.5 },
                { "Instrument": "", "Analyzer": "Orbitrap", "Alpha": 10 },
                { "Instrument": "Stellar", "Analyzer": "IonTrap", "Alpha": -1 },
                { "Instrument": "Stellar", "Analyzer": "IonTrap", "Alpha": 0 }
              ]
            }
            """);
        var s = GlimpseSettings.Load(File("edited.json"));
        Assert.Equal(48f, s.Figures.AxisLabelFontSize);
        Assert.Equal(6f, s.Figures.TickLabelFontSize);
        Assert.Equal(0.5f, s.Figures.FrameWidth);
        Assert.Equal(20f, s.Figures.TraceWidth);
        Assert.Equal(15f, s.Figures.LegendFontSize);    // not in the file: the default
        Assert.True(s.Figures.ScaleWithPlotSize);
        // A file from before these settings: the plots as they were.
        Assert.Equal((true, true, true), (s.ShowChromatogramLegend, s.ScaleXicsSeparately, s.XicIntegratedOnly));
        Assert.Equal(TraceColors.Default, s.TraceColors);
        Assert.Equal(new[] { IonType.B, IonType.Y }, s.LabelIonTypes);
        Assert.Equal(new[] { 1, 2 }, s.LabelCharges);
        Assert.Equal((true, false, false), (s.LabelPrecursor, s.LabelMz, s.LabelDuplicates));
        Assert.Equal(1, s.PeptideLikeMs1MinCharge);    // not in the file: the default
        Assert.Equal(2, (GlimpseSettings.Default with { PeptideLikeMs1MinCharge = 5 }).Validated().PeptideLikeMs1MinCharge);
        Assert.Equal(1, (GlimpseSettings.Default with { PeptideLikeMs1MinCharge = 0 }).Validated().PeptideLikeMs1MinCharge);
        Assert.Equal(6, (GlimpseSettings.Default with { PeptideLikeLabelDecimals = 9 }).Validated().PeptideLikeLabelDecimals);
        Assert.Equal(0, (GlimpseSettings.Default with { PeptideLikeLabelDecimals = -1 }).Validated().PeptideLikeLabelDecimals);
        Assert.Equal(2, s.PeptideLikeLabelDecimals);    // not in the file: the default
        GlimpseSettings Clamp(GlimpseSettings x) => x.Validated();
        var low = Clamp(GlimpseSettings.Default with { HardklorMaxCharge = 0, KronikPpmTolerance = 0.01, KronikGapTolerance = -1, KronikMinScans = 0 });
        Assert.Equal((1, 0.1, 0, 1), (low.HardklorMaxCharge, low.KronikPpmTolerance, low.KronikGapTolerance, low.KronikMinScans));
        var high = Clamp(GlimpseSettings.Default with { HardklorMaxCharge = 20, KronikPpmTolerance = 500, KronikGapTolerance = 9, KronikMinScans = 50 });
        Assert.Equal((10, 100.0, 5, 20), (high.HardklorMaxCharge, high.KronikPpmTolerance, high.KronikGapTolerance, high.KronikMinScans));
        Assert.Equal(10.0, Clamp(GlimpseSettings.Default with { KronikPpmTolerance = double.NaN }).KronikPpmTolerance);
        Assert.Equal((1, 0.5), (Clamp(GlimpseSettings.Default with { HardklorDepth = 0, HardklorMinIdotP = 0.1 }).HardklorDepth,
            Clamp(GlimpseSettings.Default with { HardklorDepth = 0, HardklorMinIdotP = 0.1 }).HardklorMinIdotP));
        Assert.Equal((10, 0.99), (Clamp(GlimpseSettings.Default with { HardklorDepth = 50, HardklorMinIdotP = 2 }).HardklorDepth,
            Clamp(GlimpseSettings.Default with { HardklorDepth = 50, HardklorMinIdotP = 2 }).HardklorMinIdotP));
        Assert.Equal(0.85, Clamp(GlimpseSettings.Default with { HardklorMinIdotP = double.NaN }).HardklorMinIdotP);
        var msmsLow = Clamp(GlimpseSettings.Default with
        {
            MsmsMinOxoniumIons = -1, MsmsMinOxoniumFraction = -0.5, MsmsOxoniumDepth = 0, MsmsPhosphoMaxRank = 0, MsmsFragmentMinScans = 0, MsmsFragmentGapTolerance = -1,
        });
        Assert.Equal((0, 0.0, 1, 1, 1, 0), (msmsLow.MsmsMinOxoniumIons, msmsLow.MsmsMinOxoniumFraction, msmsLow.MsmsOxoniumDepth, msmsLow.MsmsPhosphoMaxRank,
            msmsLow.MsmsFragmentMinScans, msmsLow.MsmsFragmentGapTolerance));
        var msmsHigh = Clamp(GlimpseSettings.Default with
        {
            MsmsMinOxoniumIons = 61, MsmsMinOxoniumFraction = 2, MsmsOxoniumDepth = 26, MsmsPhosphoMaxRank = 51, MsmsFragmentMinScans = 21, MsmsFragmentGapTolerance = 6,
        });
        Assert.Equal((60, 1.0, 25, 50, 20, 5), (msmsHigh.MsmsMinOxoniumIons, msmsHigh.MsmsMinOxoniumFraction, msmsHigh.MsmsOxoniumDepth, msmsHigh.MsmsPhosphoMaxRank,
            msmsHigh.MsmsFragmentMinScans, msmsHigh.MsmsFragmentGapTolerance));
        Assert.Equal(0.20, Clamp(GlimpseSettings.Default with { MsmsMinOxoniumFraction = double.NaN }).MsmsMinOxoniumFraction);
        Assert.Equal(new[] { new AlphaEntry("Orbitrap Astral", MassAnalyzer.Astral, 1.5) }, s.IonCalibration);

        System.IO.File.WriteAllText(File("notable.json"), """{ "IonCalibration": null }""");
        Assert.Same(IonCalibrationTable.Published, GlimpseSettings.Load(File("notable.json")).IonCalibration);
    }

    [Fact]
    public void AnUnreadableSizeGoesBackToItsDefault()
    {
        var bad = FigureSettings.Default with
        {
            AxisLabelFontSize = float.NaN, TickLabelFontSize = float.PositiveInfinity, LegendFontSize = float.NaN,
            PeakLabelFontSize = float.NaN, FrameWidth = float.NaN, MajorTickLength = float.NaN, MajorTickWidth = float.NaN,
            MinorTickLength = float.NaN, MinorTickWidth = float.NaN, TraceWidth = float.NaN, XicWidth = float.NaN,
            StickWidth = float.NaN, AssignedStickWidth = float.NaN,
        };
        Assert.Equal(FigureSettings.Default, bad.Validated());
        var wide = (FigureSettings.Default with
        {
            LegendFontSize = 100, PeakLabelFontSize = 2, MajorTickLength = 50, MajorTickWidth = 0.1f, MinorTickLength = 0,
            MinorTickWidth = 40, XicWidth = 0.2f, StickWidth = 30, AssignedStickWidth = 0.1f,
        }).Validated();
        Assert.Equal(new[] { 48f, 6f, 20f, 0.5f, 0.5f, 20f, 0.5f, 20f, 0.5f },
            new[] { wide.LegendFontSize, wide.PeakLabelFontSize, wide.MajorTickLength, wide.MajorTickWidth, wide.MinorTickLength,
                wide.MinorTickWidth, wide.XicWidth, wide.StickWidth, wide.AssignedStickWidth });
    }

    [Fact]
    public void PlotsDrawWithTheCurrentSettings()
    {
        FigureStyle.Current = FigureSettings.Default with { TraceWidth = 3, XicWidth = 5, TickLabelFontSize = 20, StickWidth = 2, ScaleWithPlotSize = false };
        Assert.Equal(3f, FigureStyle.TraceWidth);
        Assert.Equal(20f, FigureStyle.TickLabelFontSize);
        Assert.Equal(new[] { 5f, 5f, 3f, 3f, 3f }, new[] { 1, 20, 21, 200, 201 }.Select(FigureStyle.XicWidth));
        Assert.Equal(2f, new StickPlottable(new[] { 100.0 }, new[] { 1.0 }).StickWidth);
        // Not growing with the plot: always 1.
        Assert.Equal(1.0, FigureStyle.SizeScale(2000, 800));

        var plot = new ScottPlot.Plot();
        FigureStyle.Apply(plot, "x", "y");
        Assert.Equal(20f, plot.Axes.Bottom.TickLabelStyle.FontSize);
    }
}
