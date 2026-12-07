using Glimpse.Core.Chemistry;
using Glimpse.Core.Document;

namespace Glimpse.Core.Assignment;

/// <summary>One isotope peak of a model distribution: M+<see cref="Index"/>, its mass above M, and its abundance.</summary>
/// <param name="Index">0 for M, 1 for M+1, ...</param>
/// <param name="MassShift">Mass above the monoisotopic peak (Da).</param>
/// <param name="Abundance">Relative to the most abundant peak of the distribution (= 1).</param>
public readonly record struct ModelIsotope(int Index, double MassShift, double Abundance);

/// <summary>The expected isotope distribution of a peptide of a given monoisotopic mass.</summary>
public interface IPeptideIsotopeModel
{
    /// <summary>
    /// The isotope peaks of a peptide of neutral monoisotopic mass <paramref name="monoisotopicMass"/> with at least
    /// <paramref name="minAbundance"/> of the most abundant peak's abundance, by ascending <see cref="ModelIsotope.Index"/>.
    /// </summary>
    IReadOnlyList<ModelIsotope> Isotopes(double monoisotopicMass, double minAbundance);
}

/// <summary>A precursor's MS1 isotope peaks.</summary>
public static class Ms1Isotopes
{
    /// <summary>
    /// The isotopes the Skyline document extracts for <paramref name="precursor"/>: its precursor transitions
    /// (as many as the document's MS1 filtering includes), or M to M+2 when it has none.
    /// </summary>
    public static List<TheoreticalIon> Document(DocPrecursor precursor)
    {
        var isotopes = precursor.Transitions.Where(t => t.IsPrecursor).Select(ToIon).ToList();
        return isotopes.Count > 0 ? isotopes : Fragments.PrecursorIsotopes(precursor.Mz, precursor.Charge);
    }

    /// <summary>A Skyline transition as the ion it extracts.</summary>
    internal static TheoreticalIon ToIon(DocTransition t)
    {
        var (type, ordinal, label) = Fragments.ParseSkylineFragment(t.FragmentIon, t.ProductCharge);
        return new TheoreticalIon(t.ProductMz, type, ordinal, t.ProductCharge, label);
    }

    /// <summary>
    /// The highest of <paramref name="isotopes"/> (the largest M+k, the farthest of two with the same k), the
    /// one an extension continues from; null for none.
    /// </summary>
    public static TheoreticalIon? Last(IReadOnlyList<TheoreticalIon> isotopes) =>
        isotopes.Where(i => double.IsFinite(i.Mz)).OrderBy(i => i.Ordinal).ThenBy(i => i.Mz).Select(i => (TheoreticalIon?)i).LastOrDefault();
}

/// <summary>
/// Counts a precursor's MS1 isotopes beyond the ones the Skyline document extracts while their signal is there:
/// M+k for each k past the document's last isotope that the model expects at <see cref="MinAbundance"/> or more of
/// the most abundant isotope, in order, stopping at the first with no peak within the precursor tolerance (and
/// not starting when the document's last isotope has none). Hardklor keeps an envelope's peaks the same way: model
/// peaks above 1% of the most abundant that are observed.
/// </summary>
public sealed class Ms1IsotopeExtension
{
    /// <summary>Hardklor's cutoff: isotope peaks below 1% of the most abundant are not modeled.</summary>
    public const double DefaultMinAbundance = 0.01;

    private readonly IPeptideIsotopeModel _model;

    public Ms1IsotopeExtension(IPeptideIsotopeModel model, double minAbundance = DefaultMinAbundance)
    {
        _model = model;
        MinAbundance = minAbundance;
    }

    /// <summary>Lowest expected abundance, relative to the most abundant isotope, of an isotope looked for.</summary>
    public double MinAbundance { get; }

    /// <summary>
    /// The isotopes after <paramref name="last"/> to look for, in order: M+k at
    /// m/z = <paramref name="monoMz"/> + (the model's mass shift of M+k) / charge, labeled "M+k".
    /// Empty for an uncharged precursor.
    /// </summary>
    public List<TheoreticalIon> Beyond(double monoMz, int charge, TheoreticalIon last)
    {
        var ions = new List<TheoreticalIon>();
        var z = Math.Abs(charge);
        if (z == 0 || !double.IsFinite(monoMz))
            return ions;
        var mass = (monoMz - Math.Sign(charge) * Mass.Proton) * z;
        foreach (var isotope in _model.Isotopes(mass, MinAbundance))
        {
            if (isotope.Index <= last.Ordinal)
                continue;
            ions.Add(new TheoreticalIon(monoMz + isotope.MassShift / z, IonType.Precursor, isotope.Index, charge, $"M+{isotope.Index}"));
        }
        return ions;
    }

    /// <summary>The isotopes after the document's own for <paramref name="precursor"/> (see <see cref="Beyond(double, int, TheoreticalIon)"/>).</summary>
    public List<TheoreticalIon> Beyond(DocPrecursor precursor, IReadOnlyList<TheoreticalIon> documentIsotopes) =>
        Ms1Isotopes.Last(documentIsotopes) is { } last ? Beyond(precursor.Mz, precursor.Charge, last) : new List<TheoreticalIon>();
}
