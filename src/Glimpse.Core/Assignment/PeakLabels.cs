using System.Globalization;
using System.Text.RegularExpressions;
using Glimpse.Core.Chemistry;
using Glimpse.Core.Document;

namespace Glimpse.Core.Assignment;

/// <summary>The text drawn over an annotated peak.</summary>
public static class PeakLabels
{
    /// <summary>
    /// A fragment's own name in MS2 ("y7", "b4++"). In MS1 a precursor is labeled once, at its monoisotopic
    /// peak, with whose it is: "LMSPTGGR 2+", with the label type when it is not light ("ACK heavy 2+"), as
    /// peptide-like envelopes are. Its other isotopes (M+1, M+2, M-1) still match and color their peaks but
    /// get no label (null).
    /// </summary>
    public static string? For(PeakMatch match, int msLevel) =>
        msLevel <= 1 && match.Ion.Type == IonType.Precursor
            ? match.Ion.Label is "" or "M" ? Precursor(match.Owner.Precursor) : null
            : match.Ion.Label;

    /// <summary>
    /// The label of a peak from the matches shown on it (null when none of them is labeled): every distinct
    /// label joined with "/" when <paramref name="all"/>, else the first one, with "*" when the peak has more
    /// matches than that one.
    /// </summary>
    public static string? ForPeak(IReadOnlyList<PeakMatch> matches, int msLevel, bool all)
    {
        var labels = matches.Select(m => For(m, msLevel)).OfType<string>().ToList();
        if (labels.Count == 0)
            return null;
        return all ? string.Join("/", labels.Distinct()) : labels[0] + (matches.Count > 1 ? "*" : "");
    }

    /// <summary>
    /// A peak's label with a second account of the peak added ("b6 / -H3PO4 2+"): the mark alone when the peak
    /// has no label, and the label unchanged when it already names the mark.
    /// </summary>
    public static string WithMark(string? label, string mark) =>
        string.IsNullOrEmpty(label) ? mark
        : label.Split(" / ").Contains(mark) ? label
        : label + " / " + mark;

    public static string Precursor(DocPrecursor precursor)
    {
        var label = string.Equals(precursor.LabelType, "light", StringComparison.OrdinalIgnoreCase) ? "" : " " + precursor.LabelType;
        return string.Create(CultureInfo.InvariantCulture,
            $"{CompactSequence(precursor.Peptide.ModifiedSequence)}{label} {precursor.Charge}+");
    }

    private static readonly Regex MassDelta = new(@"\[([+-])(\d+(?:\.\d+)?)\]");

    /// <summary>
    /// A modified sequence with its modification masses to the nearest dalton ("VYAMC[+57]QIK"), as
    /// Skyline's graphs show them: six decimal places make a label three times as wide for nothing.
    /// </summary>
    public static string CompactSequence(string modifiedSequence) =>
        MassDelta.Replace(modifiedSequence, m =>
            "[" + m.Groups[1].Value
            + Math.Round(double.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture), MidpointRounding.AwayFromZero).ToString(CultureInfo.InvariantCulture)
            + "]");
}
