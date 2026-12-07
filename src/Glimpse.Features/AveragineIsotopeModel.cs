using Glimpse.Core.Assignment;
using Glimpse.Features.Hardklor;

namespace Glimpse.Features;

/// <summary>
/// A peptide's expected isotope distribution from its mass alone, as Hardklor models an envelope: the
/// distribution of Hardklor's averagine of that mass, from <see cref="IEnvelopeModel"/>.
/// </summary>
public sealed class AveragineIsotopeModel : IPeptideIsotopeModel
{
    private readonly IEnvelopeModel _model;

    public AveragineIsotopeModel(IEnvelopeModel model) => _model = model;

    public IReadOnlyList<ModelIsotope> Isotopes(double monoisotopicMass, double minAbundance)
    {
        if (!double.IsFinite(monoisotopicMass) || monoisotopicMass <= 0)
            return Array.Empty<ModelIsotope>();
        var formula = Averagine.Compute(monoisotopicMass);
        var mono = HardklorModelLibrary.MonoisotopicMass(formula);
        var peaks = _model.Distribution(formula, minAbundance);
        var isotopes = new ModelIsotope[peaks.Count];
        for (var i = 0; i < peaks.Count; i++)
        {
            var shift = peaks[i].Mass - mono;
            isotopes[i] = new ModelIsotope((int)Math.Round(shift), shift, peaks[i].Abundance);
        }
        return isotopes;
    }
}
