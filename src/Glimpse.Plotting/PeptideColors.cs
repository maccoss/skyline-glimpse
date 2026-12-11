using Glimpse.Core.Document;
using ScottPlot;

namespace Glimpse.Plotting;

/// <summary>
/// One color per peptide, the same in the spectrum, the legend and the XIC traces: derived from the
/// peptide's modified sequence, so it does not change as the selection or the spectrum changes.
/// </summary>
public static class PeptideColors
{
    // Tableau 10 without its grey and its pink, then eight darker hues between them. No peptide is ever drawn
    // black or grey (grey means unassigned, black a peptide-like isotope envelope no document peptide explains),
    // nor pink or magenta (a glycopeptide's oxonium and glycan Y ions), nor a pale tint: a label in the peak's
    // color must be readable on white.
    private static readonly Color[] Palette =
    {
        Color.FromHex("#1f77b4"), Color.FromHex("#ff7f0e"), Color.FromHex("#2ca02c"), Color.FromHex("#d62728"),
        Color.FromHex("#9467bd"), Color.FromHex("#8c564b"), Color.FromHex("#bcbd22"), Color.FromHex("#17becf"),
        Color.FromHex("#637939"), Color.FromHex("#8c6d31"), Color.FromHex("#e6550d"), Color.FromHex("#1b7837"),
        Color.FromHex("#843c39"), Color.FromHex("#5e4fa2"), Color.FromHex("#66a61e"), Color.FromHex("#e6ab02"),
    };

    /// <summary>Color for a peak shared by more than one peptide: a navy no peptide has (never black, grey or pink).</summary>
    public static Color Shared { get; } = Color.FromHex("#26348a");

    /// <summary>
    /// A peptide's color dimmed (a peptide other than the focused one): its own hue, 70% of the way to white,
    /// so it stays a peptide's color rather than turning the grey of unassigned peaks.
    /// </summary>
    public static Color Dimmed(Color color) => new(
        (byte)Math.Round(color.R + (255 - color.R) * 0.7), (byte)Math.Round(color.G + (255 - color.G) * 0.7),
        (byte)Math.Round(color.B + (255 - color.B) * 0.7));

    public static Color For(DocPeptide peptide) => ForKey(peptide.Protein.Name + "/" + peptide.ModifiedSequence);

    public static Color For(DocProtein protein) => ForKey(protein.Name);

    public static Color ForKey(string key) => Palette[Slot(key)];

    /// <summary>
    /// Colors for a selection, in selection order: the eight strong hues first, then the darker
    /// ones, so a handful of selected peptides never share a hue (hashing them could give two the
    /// same). Peptides beyond the palette take their usual color.
    /// </summary>
    public static Dictionary<DocPeptide, Color> ForSelection(IEnumerable<DocPeptide> peptides)
    {
        var colors = new Dictionary<DocPeptide, Color>();
        foreach (var peptide in peptides)
        {
            if (colors.ContainsKey(peptide))
                continue;
            colors[peptide] = colors.Count < Palette.Length ? Palette[colors.Count] : For(peptide);
        }
        return colors;
    }

    public static int PaletteSize => Palette.Length;

    /// <summary>The palette, for checking it.</summary>
    internal static IReadOnlyList<Color> All => Palette;

    private static uint Slot(string key)
    {
        // FNV-1a: stable across runs (string.GetHashCode is randomized per process).
        var hash = 2166136261u;
        foreach (var ch in key)
        {
            hash ^= ch;
            hash *= 16777619u;
        }
        return hash % (uint)Palette.Length;
    }
}
