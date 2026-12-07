using Glimpse.Core.Assignment;
using Glimpse.Core.Data;

namespace Glimpse.Features;

/// <summary>The persistent MS1 features of one charge state, split by whether a document peptide explains them.</summary>
/// <param name="Charge">The charge state.</param>
/// <param name="AssignedFeatures">Features assigned to a document peptide.</param>
/// <param name="UnassignedFeatures">Features no document peptide explains.</param>
/// <param name="AssignedSignal">Summed signal of the assigned features (in the units asked for).</param>
/// <param name="UnassignedSignal">Summed signal of the others.</param>
public sealed record ChargeStateBin(int Charge, int AssignedFeatures, int UnassignedFeatures, double AssignedSignal, double UnassignedSignal)
{
    public int Features => AssignedFeatures + UnassignedFeatures;

    public double Signal => AssignedSignal + UnassignedSignal;
}

/// <summary>
/// A run's persistent peptide-like MS1 features (Hardklör envelopes linked across scans by Kronik) by charge
/// state: how many there are, and their summed signal, each split into those assigned to a document peptide
/// and those without one.
/// </summary>
/// <remarks>
/// <para><b>Assignment.</b> A feature is assigned when the base peak of its most intense envelope (Kronik's
/// seed, the feature's apex) is a peak the document claims in that scan: one of a precursor's MS1 isotope
/// transitions, inside the document's extraction tolerance and Skyline's integrated peak (the claims the
/// Assigned trace and the assigned-fraction heatmap count). In the spectrum at the feature's apex its envelope
/// is then drawn in a peptide's color rather than in black: the spectrum view's test (an envelope belongs to a
/// document peptide when its base peak is matched) applied at one scan per feature. The peak is recognized by
/// its m/z, which both the claim and the envelope record from the same spectrum, so a search read back from a
/// .hk file (which keeps no peak positions) is assigned the same way.</para>
/// <para><b>Signal.</b> A feature's signal is the sum, over the scans it was found in, of its envelope's
/// intensity as Hardklör reports it (the model distribution scaled to the observed peaks), each scan converted
/// with <see cref="IntensityConversion.Convert(double, in ScanHeader, IntensityUnits, IonCalibration?)"/>. In
/// ions a feature with a scan that has no injection time has no signal: it is counted, its signal left out of
/// the sums, and <see cref="FeaturesWithoutSignal"/> says how many.</para>
/// <para>Only MS1 features count. DIA window features are fragment ions, mostly 1+, linked in each isolation
/// window on its own; their charge states say nothing about the peptides in the run.</para>
/// </remarks>
public sealed class ChargeStateSummary
{
    private ChargeStateSummary(IReadOnlyList<ChargeStateBin> bins, bool hasDocument, int featuresWithoutSignal)
    {
        Bins = bins;
        HasDocument = hasDocument;
        FeaturesWithoutSignal = featuresWithoutSignal;
    }

    /// <summary>One bin per charge state, from 1+ up to the highest charge asked for or found.</summary>
    public IReadOnlyList<ChargeStateBin> Bins { get; }

    /// <summary>True when document signals were given (otherwise every feature is unassigned).</summary>
    public bool HasDocument { get; }

    /// <summary>Features whose signal could not be converted (ions asked for, a scan without an injection time).</summary>
    public int FeaturesWithoutSignal { get; }

    public int AssignedFeatures => Bins.Sum(b => b.AssignedFeatures);

    public int TotalFeatures => Bins.Sum(b => b.Features);

    public double AssignedSignal => Bins.Sum(b => b.AssignedSignal);

    public double TotalSignal => Bins.Sum(b => b.Signal);

    /// <summary>
    /// Count and sum the run's persistent MS1 features by charge state.
    /// </summary>
    /// <param name="signal">The run's peptide-like signal.</param>
    /// <param name="document">The document's signals in this run, or null without a document (nothing assigned).</param>
    /// <param name="units">Intensity as recorded, or ions.</param>
    /// <param name="calibration">The run's ion calibration (α per analyzer), for ions.</param>
    /// <param name="maxCharge">Show charges up to at least this (the search's highest charge), even when empty.</param>
    public static ChargeStateSummary Build(PeptideLikeSignal signal, DocumentSignals? document, IntensityUnits units,
        IonCalibration? calibration, int maxCharge = 0)
    {
        var ms1 = signal.Series.Count > 0 ? signal.Series[0] : Array.Empty<int>();
        var features = signal.Features;
        var isMs1 = features.Select(f => f.Series == 0).ToArray();
        var featureSignal = new double[features.Count];
        var seedMz = new double[features.Count];
        Array.Fill(seedMz, double.NaN);

        foreach (var scan in ms1)
        {
            if (!signal.Envelopes.TryGetValue(scan, out var envelopes) || !signal.FeatureOf.TryGetValue(scan, out var ids))
                continue;
            var header = signal.Headers[scan];
            for (var e = 0; e < ids.Length; e++)
            {
                var id = ids[e];
                if (id < 0 || !isMs1[id])
                    continue;
                featureSignal[id] += IntensityConversion.Convert(envelopes.Keys[e].Intensity, header, units, calibration);
                if (ms1[features[id].Feature.BestScan] == scan)
                    seedMz[id] = envelopes.Details[e].BasePeakMz;
            }
        }

        var claimed = document is null ? null : ClaimedMz(document, features, ms1, isMs1);
        var highest = Math.Max(maxCharge, features.Where((_, i) => isMs1[i]).Select(f => f.Feature.Charge).DefaultIfEmpty(0).Max());
        var assignedCount = new int[highest + 1];
        var unassignedCount = new int[highest + 1];
        var assignedSum = new double[highest + 1];
        var unassignedSum = new double[highest + 1];
        var withoutSignal = 0;
        for (var id = 0; id < features.Count; id++)
        {
            if (!isMs1[id])
                continue;
            var feature = features[id].Feature;
            var z = feature.Charge;
            var assigned = claimed is not null && !double.IsNaN(seedMz[id])
                && claimed.TryGetValue(ms1[feature.BestScan], out var mzs) && mzs.Contains((float)seedMz[id]);
            var value = featureSignal[id];
            if (double.IsNaN(value))
            {
                withoutSignal++;
                value = 0;
            }
            if (assigned)
            {
                assignedCount[z]++;
                assignedSum[z] += value;
            }
            else
            {
                unassignedCount[z]++;
                unassignedSum[z] += value;
            }
        }

        var bins = Enumerable.Range(1, highest)
            .Select(z => new ChargeStateBin(z, assignedCount[z], unassignedCount[z], assignedSum[z], unassignedSum[z]))
            .ToArray();
        return new ChargeStateSummary(bins, document is not null, withoutSignal);
    }

    /// <summary>Per apex scan of an MS1 feature: the m/z of the peaks the document claims in it.</summary>
    private static Dictionary<int, HashSet<float>> ClaimedMz(DocumentSignals document,
        IReadOnlyList<(int Series, PersistentFeature Feature)> features, int[] ms1, bool[] isMs1)
    {
        var apexScans = new HashSet<int>(features.Where((_, i) => isMs1[i]).Select(f => ms1[f.Feature.BestScan]));
        var result = new Dictionary<int, HashSet<float>>();
        // A peptide under several proteins shares one claims object: read it once.
        foreach (var claims in document.Xics.Values.Select(x => x.Ms1Claims).OfType<PeakClaims>().Distinct(ReferenceEqualityComparer.Instance).Cast<PeakClaims>())
        {
            for (var k = 0; k < claims.Mz.Length; k++)
            {
                var scan = PeakClaims.ScanOf(claims.Peaks[k]);
                if (!apexScans.Contains(scan))
                    continue;
                if (!result.TryGetValue(scan, out var set))
                    result[scan] = set = new HashSet<float>();
                set.Add(claims.Mz[k]);
            }
        }
        return result;
    }
}
