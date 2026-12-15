namespace Glimpse.Core.Document;

/// <summary>
/// Builds a <see cref="DocumentModel"/> from Skyline report exports (transitions, peaks and result files), using Skyline's invariant
/// column names (<see cref="TransitionColumns"/>, <see cref="PeakColumns"/>).
/// </summary>
/// <remarks>
/// Two reports rather than one: transitions do not vary by replicate, and peak boundaries are per
/// precursor, so one transition-by-replicate report would be (transitions x files) rows - 620,000
/// transitions x 17 files is over ten million - for no information the two smaller ones lack.
/// </remarks>
public static class DocumentModelBuilder
{
    /// <summary>
    /// The transition report, as Skyline names its columns in proteomic mode (see
    /// <see cref="TransitionColumnsFor"/> for the others): one row per transition, no results. No locator
    /// columns: Skyline computes those slowly (see <see cref="SkylineLocators"/>), and they are built from
    /// these names instead.
    /// </summary>
    public static readonly string[] TransitionColumns =
    {
        "ProteinName", "ProteinAccession", "ProteinGene",
        "PeptideSequence", "PeptideModifiedSequenceMonoisotopicMasses",
        "ModifiedSequenceMonoisotopicMasses", "PrecursorCharge", "PrecursorMz", "IsotopeLabelType",
        "FragmentIon", "ProductCharge", "ProductMz",
    };

    /// <summary>
    /// The peak report, as Skyline names its columns in proteomic mode (see <see cref="PeakColumnsFor"/>
    /// for the others): one row per precursor per replicate, the precursor named by the columns its
    /// locator is built from. No FileName or FilePath: asking for a result-file column makes Skyline build
    /// the report at transition level, with the precursor peak columns pivoted across every replicate -
    /// over 250 times the size, measured on a 17 replicate document. Rows are tied to their file through
    /// the replicate name instead.
    /// </summary>
    public static readonly string[] PeakColumns =
    {
        "ProteinName", "PeptideModifiedSequenceMonoisotopicMasses", "PrecursorCharge", "IsotopeLabelType",
        "ReplicateName",
        "BestRetentionTime", "MinStartTime", "MaxEndTime",
        "DetectionQValue", "LibraryDotProduct", "IsotopeDotProduct",
    };

    /// <summary>
    /// The columns small molecule mode hides (Skyline's <c>[Hidden(InUiMode = UiModes.SMALL_MOLECULES)]</c>),
    /// and so refuses by name.
    /// </summary>
    private static readonly HashSet<string> HiddenInSmallMoleculeMode = new(StringComparer.Ordinal)
    {
        "ProteinAccession", "ProteinGene", "PeptideSequence",
        "PeptideModifiedSequenceMonoisotopicMasses", "ModifiedSequenceMonoisotopicMasses",
    };

    /// <summary>
    /// The transition report's columns as Skyline names them in <paramref name="mode"/> (see
    /// <see cref="SkylineUiMode"/>). Outside proteomic mode with the molecule name: Skyline reports a target
    /// that is not a peptide (a small molecule, or a feature known only by m/z) with the sequence "#N/A" and
    /// no modified sequence, so the name is all that tells two of them apart. Proteomic mode hides it, and
    /// asking for it there costs Skyline about a third more time per row on a peptide document anyway.
    /// </summary>
    public static string[] TransitionColumnsFor(SkylineUiMode mode) =>
        InMode(TransitionColumns, mode, mode == SkylineUiMode.Proteomic ? Array.Empty<string>() : new[] { "MoleculeName" });

    /// <summary>
    /// The peak report's columns as Skyline names them in <paramref name="mode"/>. With
    /// <paramref name="molecules"/> (the document has targets that are not peptides) also the molecule name,
    /// where the mode shows it, and the precursor m/z: each such target is found by the name the transition
    /// report gave it, which is its precursor m/z when it has no molecule name. The m/z also finds a target
    /// the transition report named in another mode (see <see cref="ApplyPeaks(DocumentModel, CsvTable, string?, out int)"/>),
    /// so small molecule mode, which hides every sequence column, always asks for it.
    /// </summary>
    public static string[] PeakColumnsFor(SkylineUiMode mode, bool molecules) =>
        InMode(PeakColumns, mode, molecules
            ? mode == SkylineUiMode.Proteomic ? new[] { "PrecursorMz" } : new[] { "MoleculeName", "PrecursorMz" }
            : mode == SkylineUiMode.SmallMolecules ? new[] { "PrecursorMz" } : Array.Empty<string>());

    private static string[] InMode(string[] proteomic, SkylineUiMode mode, string[] extra) => proteomic
        .Where(c => mode != SkylineUiMode.SmallMolecules || !HiddenInSmallMoleculeMode.Contains(c))
        .Select(c => c == "ProteinName" && mode != SkylineUiMode.Proteomic ? "MoleculeListName" : c)
        .Concat(extra)
        .ToArray();

    /// <summary>What Skyline writes in a cell that has no value, such as a molecule's peptide sequence.</summary>
    private const string NotAvailable = "#N/A";

    /// <summary>
    /// True when the transition report has targets that are not peptides but no MoleculeName column to
    /// name them, as in proteomic mode, which hides it: they are named by their precursor m/z instead.
    /// </summary>
    public static bool NeedsMoleculeNames(CsvTable transitions)
    {
        if (MoleculeColumn(transitions) >= 0)
            return false;
        int cSeq = transitions.Column("PeptideSequence", "Peptide Sequence"),
            cPepMod = transitions.Column("PeptideModifiedSequenceMonoisotopicMasses", "Peptide Modified Sequence Monoisotopic Masses");
        return transitions.Rows.Any(row => NullIfEmpty(CsvTable.Get(row, cPepMod)) is null && !IsSequence(CsvTable.Get(row, cSeq)));
    }

    private static int MoleculeColumn(CsvTable t) => t.Column("MoleculeName", "Molecule Name", "Molecule");

    private static bool IsSequence(string text) => !string.IsNullOrWhiteSpace(text) && text != NotAvailable;

    private static string? NameOrNull(string text) => IsSequence(text) ? text : null;

    /// <summary>The list column: Skyline calls it MoleculeListName in every mode but proteomic.</summary>
    private static int ListColumn(CsvTable t) =>
        t.Column("ProteinName", "Protein Name", "Protein", "MoleculeListName", "Molecule List Name", "Molecule List");

    /// <summary>The name of a target known only by its precursor m/z, written the same from either report.</summary>
    private static string MzName(string[] row, int cMz) =>
        CsvTable.GetDouble(row, cMz).ToString("0.####", System.Globalization.CultureInfo.InvariantCulture);

    public static DocumentModel Build(string? documentPath, CsvTable transitions, CsvTable? peaks)
    {
        var t = transitions;
        int cProt = ListColumn(t),
            cAcc = t.Column("ProteinAccession", "Protein Accession"),
            cGene = t.Column("ProteinGene", "Protein Gene"),
            cProtLoc = t.Column("ProteinLocator", "Protein Locator"),
            cSeq = t.Column("PeptideSequence", "Peptide Sequence"),
            cPepMod = t.Column("PeptideModifiedSequenceMonoisotopicMasses", "Peptide Modified Sequence Monoisotopic Masses"),
            cPepLoc = t.Column("PeptideLocator", "Peptide Locator"),
            cPrecMod = t.Column("ModifiedSequenceMonoisotopicMasses", "Modified Sequence Monoisotopic Masses"),
            cZ = t.Column("PrecursorCharge", "Precursor Charge"),
            cMz = t.Column("PrecursorMz", "Precursor Mz"),
            cLabel = t.Column("IsotopeLabelType", "Isotope Label Type"),
            cPrecLoc = t.Column("PrecursorLocator", "Precursor Locator"),
            cIon = t.Column("FragmentIon", "Fragment Ion"),
            cIonZ = t.Column("ProductCharge", "Product Charge"),
            cIonMz = t.Column("ProductMz", "Product Mz"),
            cMol = MoleculeColumn(t);
        // Small molecule mode has no sequence columns at all; the molecule name then names every target.
        if (cProt < 0 || (cSeq < 0 && cPepMod < 0 && cMol < 0) || cZ < 0 || cMz < 0 || cIonMz < 0)
            throw new InvalidDataException("The transition report is missing required columns: " + string.Join(", ", t.Header));

        var proteins = new List<DocProtein>();
        var proteinByKey = new Dictionary<string, DocProtein>(StringComparer.Ordinal);
        var peptideByKey = new Dictionary<string, DocPeptide>(StringComparer.Ordinal);
        var precursorByKey = new Dictionary<string, DocPrecursor>(StringComparer.Ordinal);

        foreach (var row in t.Rows)
        {
            var protName = CsvTable.Get(row, cProt);
            var protLoc = NullIfEmpty(CsvTable.Get(row, cProtLoc)) ?? SkylineLocators.Protein(protName);
            // Every element is keyed by its locator: Skyline's when the report has one, else built the same way.
            var protKey = protLoc;
            if (!proteinByKey.TryGetValue(protKey, out var protein))
            {
                protein = new DocProtein(protName, NullIfEmpty(CsvTable.Get(row, cAcc)), NullIfEmpty(CsvTable.Get(row, cGene)), protLoc);
                proteinByKey.Add(protKey, protein);
                proteins.Add(protein);
            }

            var seq = CsvTable.Get(row, cSeq);
            var pepMod = NullIfEmpty(CsvTable.Get(row, cPepMod));
            // Not a peptide (a small molecule, or a feature known only by its m/z): Skyline gives it no
            // sequence. It is shown under its own name; without one, under its precursor m/z, so that two
            // of them in one list are not merged into a single target.
            var isMolecule = pepMod is null && !IsSequence(seq);
            if (isMolecule)
            {
                seq = "";
                pepMod = NameOrNull(CsvTable.Get(row, cMol)) ?? MzName(row, cMz);
            }
            pepMod ??= seq;
            var pepLoc = NullIfEmpty(CsvTable.Get(row, cPepLoc)) ?? SkylineLocators.Peptide(protName, pepMod);
            var pepKey = pepLoc;
            if (!peptideByKey.TryGetValue(pepKey, out var peptide))
            {
                peptide = new DocPeptide(protein, seq, pepMod, pepLoc, isMolecule);
                peptideByKey.Add(pepKey, peptide);
                protein.Peptides.Add(peptide);
            }

            var precMod = NullIfEmpty(CsvTable.Get(row, cPrecMod)) ?? pepMod;
            var z = CsvTable.GetInt(row, cZ);
            var label = NullIfEmpty(CsvTable.Get(row, cLabel)) ?? "light";
            var precLoc = NullIfEmpty(CsvTable.Get(row, cPrecLoc)) ?? SkylineLocators.Precursor(protName, pepMod, label, z);
            var precKey = precLoc;
            if (!precursorByKey.TryGetValue(precKey, out var precursor))
            {
                precursor = new DocPrecursor(peptide, precMod, z, CsvTable.GetDouble(row, cMz), label, precLoc);
                precursorByKey.Add(precKey, precursor);
                peptide.Precursors.Add(precursor);
            }

            var productMz = CsvTable.GetDouble(row, cIonMz);
            if (double.IsFinite(productMz))
                precursor.Transitions.Add(new DocTransition(CsvTable.Get(row, cIon), CsvTable.GetInt(row, cIonZ), productMz));
        }

        var files = new List<ResultFileInfo>();
        if (peaks is not null)
            ReadPeaks(peaks, precursorByKey, files);

        return new DocumentModel(documentPath, proteins, files);
    }

    /// <returns>
    /// With <paramref name="fileName"/>, the number of precursors left without a peak because the report
    /// gave them differing peaks (a replicate of several files; see <see cref="ApplyPeaks(DocumentModel, CsvTable, string?, out int)"/>).
    /// </returns>
    private static int ReadPeaks(CsvTable p, Dictionary<string, DocPrecursor> precursorByKey, List<ResultFileInfo> files, string? fileName = null)
    {
        int cLoc = p.Column("PrecursorLocator", "Precursor Locator"),
            cProt = ListColumn(p),
            cSeq = p.Column("PeptideSequence", "Peptide Sequence"),
            cPepMod = p.Column("PeptideModifiedSequenceMonoisotopicMasses", "Peptide Modified Sequence Monoisotopic Masses"),
            cZ = p.Column("PrecursorCharge", "Precursor Charge"),
            cLabel = p.Column("IsotopeLabelType", "Isotope Label Type"),
            cFile = p.Column("FileName", "File Name"),
            cPath = p.Column("FilePath", "File Path"),
            cRep = p.Column("ReplicateName", "Replicate Name", "Replicate"),
            cApex = p.Column("BestRetentionTime", "Best Retention Time"),
            cStart = p.Column("MinStartTime", "Min Start Time"),
            cEnd = p.Column("MaxEndTime", "Max End Time"),
            cQ = p.Column("DetectionQValue", "Detection Q Value"),
            cDotp = p.Column("LibraryDotProduct", "Library Dot Product"),
            cIdotp = p.Column("IsotopeDotProduct", "Isotope Dot Product"),
            cMol = MoleculeColumn(p),
            cMz = p.Column("PrecursorMz", "Precursor Mz");
        // A precursor is named by its locator, or by the columns the locator is built from.
        var named = cLoc >= 0 || (cProt >= 0 && (cPepMod >= 0 || cSeq >= 0 || cMol >= 0 || cMz >= 0) && cZ >= 0);
        if (!named || (cFile < 0 && fileName is null))
            return 0;

        var seenFiles = new Dictionary<string, ResultFileInfo>(StringComparer.OrdinalIgnoreCase);
        // Rows taken to belong to fileName: a precursor given two different peaks is ambiguous.
        var taken = fileName is null ? null : new Dictionary<DocPrecursor, PeakBounds?>();
        // Built the first time a row's names find nothing (see FindPrecursor).
        Dictionary<string, DocPrecursor?>? byMz = null;
        foreach (var row in p.Rows)
        {
            var file = fileName ?? CsvTable.Get(row, cFile);
            if (file.Length == 0)
                continue;
            if (!seenFiles.ContainsKey(file))
            {
                var info = new ResultFileInfo(file, NullIfEmpty(CsvTable.Get(row, cPath)), NullIfEmpty(CsvTable.Get(row, cRep)));
                seenFiles.Add(file, info);
                files.Add(info);
            }
            if (FindPrecursor(row) is not { } precursor)
                continue;
            var bounds = new PeakBounds(
                CsvTable.GetDouble(row, cApex), CsvTable.GetDouble(row, cStart), CsvTable.GetDouble(row, cEnd),
                CsvTable.GetNullableDouble(row, cQ), CsvTable.GetNullableDouble(row, cDotp), CsvTable.GetNullableDouble(row, cIdotp));
            var usable = bounds.HasBoundaries || double.IsFinite(bounds.Apex);
            if (taken is not null)
            {
                if (taken.TryGetValue(precursor, out var earlier))
                {
                    // A second row for the same precursor: the replicate has more than one file, and the
                    // report cannot say which row is this file's. Leave the precursor without a peak
                    // rather than keep whichever row came last. Identical rows are harmless.
                    if (earlier != bounds)
                    {
                        taken[precursor] = null;
                        precursor.Peaks.TryRemove(file, out _);
                    }
                    continue;
                }
                taken[precursor] = bounds;
            }
            if (usable)
                precursor.Peaks[file] = bounds;
        }
        return taken?.Count(kv => kv.Value is null) ?? 0;

        // By locator; else by each name the transition report could have given the target, in the order it
        // tries them: modified sequence, sequence, molecule name, and for a target with none, its m/z.
        // Else by list, charge, label and precursor m/z: the user can change Skyline's mode between the two
        // reports, and then they name a target differently (proteomic mode hides a molecule's name; small
        // molecule mode hides a peptide's sequence and calls it pep_<sequence>), while its m/z is the same.
        DocPrecursor? FindPrecursor(string[] row)
        {
            if (cLoc >= 0)
                return precursorByKey.TryGetValue(CsvTable.Get(row, cLoc), out var byLocator) ? byLocator : null;
            var list = CsvTable.Get(row, cProt);
            var label = NullIfEmpty(CsvTable.Get(row, cLabel)) ?? "light";
            var z = CsvTable.GetInt(row, cZ);
            var names = new[]
            {
                NullIfEmpty(CsvTable.Get(row, cPepMod)), NameOrNull(CsvTable.Get(row, cSeq)), NameOrNull(CsvTable.Get(row, cMol)),
                cMz >= 0 ? MzName(row, cMz) : null, CsvTable.Get(row, cSeq),
            };
            foreach (var name in names)
            {
                if (name is not null && precursorByKey.TryGetValue(SkylineLocators.Precursor(list, name, label, z), out var found))
                    return found;
            }
            if (cMz < 0 || !double.IsFinite(CsvTable.GetDouble(row, cMz)))
                return null;
            byMz ??= IndexByMz(precursorByKey.Values);
            return byMz.TryGetValue(MzKey(list, label, z, MzName(row, cMz)), out var byItsMz) ? byItsMz : null;
        }
    }

    /// <summary>
    /// Precursors by list, label, charge and precursor m/z (as <see cref="MzName"/> writes it). A key two
    /// precursors share, such as two peptides of one composition in one protein, holds null: the m/z cannot
    /// say which a peak belongs to, and a peak left out is better than one given to the wrong target.
    /// </summary>
    private static Dictionary<string, DocPrecursor?> IndexByMz(IEnumerable<DocPrecursor> precursors)
    {
        var index = new Dictionary<string, DocPrecursor?>(StringComparer.Ordinal);
        foreach (var p in precursors.Distinct())
        {
            var key = MzKey(p.Peptide.Protein.Name, p.LabelType, p.Charge,
                p.Mz.ToString("0.####", System.Globalization.CultureInfo.InvariantCulture));
            index[key] = index.ContainsKey(key) ? null : p;
        }
        return index;
    }

    private static string MzKey(string list, string label, int charge, string mz) => $"{list}\n{label}\n{charge}\n{mz}";

    /// <summary>
    /// Add the peaks of a peak report to an existing model. Precursors are matched by locator, and when no
    /// name the report gives matches (Skyline's mode changed since the targets were read), by list, charge,
    /// label and precursor m/z, if that m/z is one precursor's alone. With
    /// <paramref name="fileName"/>, every row is taken to belong to that file (a report filtered to one
    /// replicate carries no file column). Returns the number of peaks added.
    /// </summary>
    public static int ApplyPeaks(DocumentModel model, CsvTable peaks, string? fileName = null) =>
        ApplyPeaks(model, peaks, fileName, out _);

    /// <summary>
    /// <see cref="ApplyPeaks(DocumentModel, CsvTable, string?)"/>, also counting the precursors left
    /// without a peak in <paramref name="fileName"/> because the report gave them more than one. That
    /// happens when the replicate holds several files: a report filtered to the replicate has a row per
    /// file and no column saying which file each row is.
    /// </summary>
    public static int ApplyPeaks(DocumentModel model, CsvTable peaks, string? fileName, out int ambiguous)
    {
        var byLocator = new Dictionary<string, DocPrecursor>(StringComparer.Ordinal);
        foreach (var p in model.Precursors)
        {
            if (p.Locator is not null)
                byLocator.TryAdd(p.Locator, p);
        }
        var before = model.Precursors.Sum(p => p.Peaks.Count);
        ambiguous = ReadPeaks(peaks, byLocator, new List<ResultFileInfo>(), fileName);
        return model.Precursors.Sum(p => p.Peaks.Count) - before;
    }

    /// <summary>The replicate-level report columns that list the document's result files.</summary>
    public static readonly string[] ResultFileColumns = { "ReplicateName", "FileName", "FilePath" };

    /// <summary>Result files from the replicate-level report, in report order, one per file name.</summary>
    public static List<ResultFileInfo> ReadResultFiles(CsvTable table)
    {
        int cRep = table.Column("ReplicateName", "Replicate Name", "Replicate"),
            cFile = table.Column("FileName", "File Name"),
            cPath = table.Column("FilePath", "File Path");
        var files = new List<ResultFileInfo>();
        if (cFile < 0)
            return files;
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var row in table.Rows)
        {
            var file = CsvTable.Get(row, cFile);
            if (file.Length > 0 && seen.Add(file))
                files.Add(new ResultFileInfo(file, NullIfEmpty(CsvTable.Get(row, cPath)), NullIfEmpty(CsvTable.Get(row, cRep))));
        }
        return files;
    }

    private static string? NullIfEmpty(string s) => string.IsNullOrWhiteSpace(s) ? null : s;
}
