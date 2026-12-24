using System.Globalization;
using Glimpse.Core.Data;
using Glimpse.Core.Scans;
using Glimpse.Features.Msms;
using Glimpse.Pwiz;
using Xunit;
using Xunit.Abstractions;

namespace Glimpse.Tests;

/// <summary>
/// How many glycopeptide regions chance gives on a real run. Set GLIMPSE_GLYCO_RAW to a file to run it; otherwise
/// it does nothing. The classifier runs once with GlyCounter's oxonium ions and once with each decoy set: every ion
/// shifted by the same mass (-5, -3, +3 or +5 Da), which no glycan gives but peptide fragments hit as often. Real
/// glycopeptides show as more regions with the real ions than with the decoys; as many means the regions are chance.
/// GLIMPSE_GLYCO_ALL=1 looks for all 60 ions instead of the 17 common ones.
/// </summary>
/// <remarks>
/// A decoy ion below the scan range is not looked for, as a real one is not: HexNAc shifted by -5 (199.09) is lost on
/// a scan from 200 m/z. And a decoy can land on a common peptide fragment: HexNAc shifted by -3 is 201.087, the b2 ion
/// of AE and EA. Read the decoys together, not one alone.
/// </remarks>
public sealed class OxoniumDecoyScanTests(ITestOutputHelper output)
{
    private static readonly double[] Shifts = { 0, -5, -3, 3, 5 };

    [Fact]
    public void GlycoRegionsAgainstDecoyIons()
    {
        var path = Environment.GetEnvironmentVariable("GLIMPSE_GLYCO_RAW");
        if (string.IsNullOrEmpty(path))
        {
            output.WriteLine("GLIMPSE_GLYCO_RAW not set; skipped.");
            return;
        }
        var baseline = MsmsFlagSettings.Default with { AllOxoniumIons = Environment.GetEnvironmentVariable("GLIMPSE_GLYCO_ALL") == "1" };
        var sets = Shifts.Select(d => baseline.Ions.Select(i => new OxoniumIon(i.Mz + d, i.Name)).ToArray()).ToArray();

        // One pass keeps the peaks near every set's ions.
        using var source = PwizMsDataSource.Open(path);
        var peaks = new MsmsPeaksObserver(new MsmsPeakTargets(sets.SelectMany(s => s.Select(i => i.Mz)), Array.Empty<double>()));
        var index = ScanIndexBuilder.Build(source, centroid: true, new IScanObserver[] { peaks });
        var headers = index.Headers;
        var ms2 = headers.FirstOrDefault(h => h.MsLevel == 2);
        output.WriteLine($"{Path.GetFileName(path)}: {headers.Count(h => h.MsLevel == 2):N0} MS/MS, scan range {ms2.ScanLower}-{ms2.ScanUpper} m/z, "
            + $"{baseline.Ions.Count(i => ms2.ScanRangeContains(i.Mz))} of {baseline.Ions.Count} ions inside it");

        // GlyCounter's number (0), then fixed numbers of ions, to see where real and decoy part.
        var needed = new[] { 0, 3, 4, 5, 6 };
        output.WriteLine("shift   " + string.Join("  ", needed.Select(n => n == 0 ? "GlyCounter" : $"{n} ions".PadLeft(10))) + "   (regions / spectra)");
        MsmsFlags? real = null;
        for (var s = 0; s < sets.Length; s++)
        {
            var cells = new List<string>();
            foreach (var n in needed)
            {
                var flags = MsmsClassifier.Classify(peaks.Result!, headers, baseline with { IonsOverride = sets[s], MinOxoniumIons = n }, tolerance: null);
                var regions = flags.Regions.Count(r => r.Kind == MsmsRegionKind.Glyco);
                cells.Add($"{regions,4} / {flags.GlycoScans.Count,-5}");
                if (Shifts[s] == 0 && n == 0)
                    real = flags;
            }
            output.WriteLine($"{Shifts[s].ToString("+0;-0;0", CultureInfo.InvariantCulture),5}   {string.Join("  ", cells)}");
        }

        // The real ions' regions, strongest first, with the ions at each apex.
        foreach (var r in real!.Regions.Where(r => r.Kind == MsmsRegionKind.Glyco).OrderByDescending(r => r.ApexIntensity).Take(15))
        {
            var h = headers[r.ApexScan];
            var ions = real.Glyco.TryGetValue(r.ApexScan, out var call)
                ? string.Join(" ", call.Ions.Select(i => i.Mz.ToString("0.000", CultureInfo.InvariantCulture)))
                : "";
            output.WriteLine($"  window {h.IsolationLower:0.00}-{h.IsolationUpper:0.00}  RT {headers[r.FirstScan].RetentionTime:0.00}-{headers[r.LastScan].RetentionTime:0.00}  "
                + $"{r.Spectra} spectra  apex {r.ApexIntensity:E1}: {ions}");
        }
    }
}
