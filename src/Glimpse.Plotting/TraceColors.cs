using System.Globalization;
using ScottPlot;

namespace Glimpse.Plotting;

/// <summary>
/// The colors of the chromatogram's run traces, as <c>#RRGGBB</c> text so settings.json can be read and edited by
/// hand. A peptide's XIC is not here: it has its peptide's color (<see cref="PeptideColors"/>), the same as in the
/// spectrum.
/// </summary>
public sealed record TraceColors
{
    public static TraceColors Default { get; } = new();

    public string Tic { get; init; } = "#000000";
    public string BasePeak { get; init; } = "#1F4E9A";

    /// <summary>Signal of document peptides: also their bars in the Charge states tab.</summary>
    public string Assigned { get; init; } = "#2E8B57";
    public string PeptideLike { get; init; } = "#C05A00";

    /// <summary>Likely glycopeptide spectra: also the oxonium and glycan Y ions in the spectrum.</summary>
    public string Glyco { get; init; } = "#B0007A";

    /// <summary>Spectra with an H3PO4 loss: also the loss peak in the spectrum.</summary>
    public string PhosphoLoss { get; init; } = "#0F7F8F";

    /// <summary>The one XIC trace that sums every selected peptide.</summary>
    public string SummedXic { get; init; } = "#FF8C00";

    /// <summary>These colors as <c>#RRGGBB</c>, and one that is not a color (from a hand-edited file) back to its default.</summary>
    public TraceColors Validated()
    {
        var d = Default;
        return new TraceColors
        {
            Tic = Normalize(Tic) ?? d.Tic,
            BasePeak = Normalize(BasePeak) ?? d.BasePeak,
            Assigned = Normalize(Assigned) ?? d.Assigned,
            PeptideLike = Normalize(PeptideLike) ?? d.PeptideLike,
            Glyco = Normalize(Glyco) ?? d.Glyco,
            PhosphoLoss = Normalize(PhosphoLoss) ?? d.PhosphoLoss,
            SummedXic = Normalize(SummedXic) ?? d.SummedXic,
        };
    }

    /// <summary>Six hexadecimal digits, with or without the #, as <c>#RRGGBB</c>; null for anything else.</summary>
    public static string? Normalize(string? text)
    {
        var digits = text?.Trim() ?? "";
        if (digits.StartsWith('#'))
            digits = digits[1..];
        return digits.Length == 6 && digits.All(char.IsAsciiHexDigit) ? "#" + digits.ToUpperInvariant() : null;
    }

    /// <summary>The color of a <c>#RRGGBB</c> text; black when it is not one.</summary>
    public static Color ToColor(string text)
    {
        var rgb = int.Parse((Normalize(text) ?? "#000000").AsSpan(1), NumberStyles.HexNumber, CultureInfo.InvariantCulture);
        return new Color((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb);
    }
}
