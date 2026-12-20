namespace Glimpse.Features.Msms;

/// <summary>A glycan oxonium ion (singly charged): its m/z and what it is.</summary>
public sealed record OxoniumIon(double Mz, string Name)
{
    /// <summary>True for Hex (163.0601), whose presence lowers GlyCounter's thresholds; by name, so a decoy copy shifted in m/z keeps the credit.</summary>
    public bool IsHex => Name == "Hex";
}

/// <summary>
/// The positive-mode oxonium ions GlyCounter looks for. Values ported from GlyCounter
/// (https://github.com/riley-research/GlyCounter, MIT License, Copyright (c) 2025 Riley Research Group @ UW):
/// lib/DefaultIonChecklistValues.cs (HexNAcPos, HexPos, ManPos, SialicPos, FucosePos, OligoPos; its lysine and
/// arginine immonium ions are not oxonium ions and are left out), and the "Check Common Ions" selection in
/// buttons/GlyCounter_OxoIonCheckboxes.cs.
/// </summary>
public static class OxoniumIons
{
    /// <summary>All 60 positive-mode oxonium ions, by group as GlyCounter lists them.</summary>
    public static IReadOnlyList<OxoniumIon> All { get; } = new OxoniumIon[]
    {
        // HexNAc
        new(84.0444, "HexNAc - C2H8O4"), new(126.055, "HexNAc - C2H6O3"), new(138.055, "HexNAc - CH6O3"),
        new(144.0655, "HexNAc - C2H4O2"), new(168.0655, "HexNAc - 2H2O"), new(186.0761, "HexNAc - H2O"), new(204.0867, "HexNAc"),
        // Hex
        new(85.0284, "Hex - C2H6O3"), new(97.0284, "Hex - CH6O3"), new(127.0390, "Hex - 2H2O"), new(145.0495, "Hex - H2O"), new(163.0601, "Hex"),
        // Mannose-6-phosphate
        new(243.0264, "Man-P"), new(405.0798, "Man2-P"),
        // Sialic acids
        new(214.07099, "NeuAc - C2H6O3"), new(230.06589, "NeuGc - C2H6O3"), new(232.08155, "NeuAc - C2H4O2"), new(248.07645, "NeuGc - C2H4O2"),
        new(256.08155, "NeuAc - H2O2"), new(272.07645, "NeuGc - H2O2"), new(274.0921, "NeuAc-H2O"), new(292.1027, "NeuAc"),
        new(316.103, "NeuAc[Ac] - H2O"), new(334.113, "NeuAc[Ac]"), new(290.0870, "NeuGc - H2O"), new(308.0976, "NeuGc"),
        new(332.098, "NeuGc[Ac] - H2O"), new(350.1081, "NeuGc[Ac]"),
        // Fucose
        new(350.1446, "HexNAc-dHex"), new(512.1974, "HexNAc-Hex-dHex (LeX/A)"), new(674.2502, "HexNAc-Hex2-dHex"),
        new(803.2928, "HexNAc-Hex-dHex-NeuAc (sLeX/A)"), new(819.2908, "HexNAc-Hex-dHex-NeuGc"), new(877.3296, "HexNAc2-Hex2-dHex (diLacNAc-Fuc)"),
        // Oligosaccharides
        new(325.1129, "Hex2"), new(366.1395, "HexNAc-Hex"), new(407.1660, "HexNAc2"), new(454.1555, "Hex-NeuAc"), new(470.1503, "Hex-NeuGc"),
        new(495.1821, "HexNAc-NeuAc"), new(511.1769, "HexNAc-NeuGc"), new(528.1923, "HexNAc-Hex2"), new(537.1927, "HexNAc-NeuAc[Ac]"),
        new(553.1875, "HexNAc-NeuGc[Ac]"), new(569.2188, "HexNAc2-Hex"), new(657.2349, "HexNAc-Hex-NeuAc"), new(673.2297, "HexNAc-Hex-NeuGc"),
        new(690.2451, "HexNAc-Hex3"), new(731.2717, "HexNAc2-Hex2 (diLacNAc)"), new(819.2877, "HexNAc-Hex2-NeuAc"), new(835.2825, "HexNAc-Hex2-NeuGc"),
        new(860.3143, "HexNAc2-Hex-NeuAc"), new(876.3091, "HexNAc2-Hex-NeuGc"), new(893.3245, "HexNAc2-Hex3"), new(948.3303, "HexNAc-Hex-NeuAc2"),
        new(964.3251, "HexNAc-Hex-NeuGc2"), new(1022.3671, "HexNAc2-Hex2-NeuAc1"), new(1038.3619, "HexNAc2-Hex2-NeuGc1"),
        new(1313.4625, "HexNAc2-Hex2-NeuAc2"), new(1329.4573, "HexNAc2-Hex2-NeuGc2"),
    };

    // Declared before Common, which is built from it (static initializers run in textual order).
    private static readonly HashSet<double> CommonMz = new()
    {
        126.055, 138.055, 144.0655, 168.0655, 186.0761, 204.0867, 163.0601, 274.0921, 292.1027, 290.0870, 308.0976,
        512.1974, 366.1395, 657.2349, 673.2297, 893.3245, 243.0264,
    };

    /// <summary>
    /// GlyCounter's 17 common ions ("Check Common Ions"): HexNAc and its fragments, Hex, the sialic acids, LeX/A,
    /// HexNAc-Hex and its sialylated forms, HexNAc2-Hex3, and Man-P.
    /// </summary>
    public static IReadOnlyList<OxoniumIon> Common { get; } = All.Where(i => CommonMz.Contains(i.Mz)).ToArray();

    /// <summary>Hex, whose presence lowers GlyCounter's thresholds (oligomannose gives less oxonium signal).</summary>
    public const double Hex = 163.0601;
}
