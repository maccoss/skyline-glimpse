namespace Glimpse.Core.Document;

/// <summary>
/// Skyline's UI mode (the proteomic / molecule / mixed buttons), which decides what Skyline calls the
/// columns of a report asked for by name.
/// </summary>
/// <remarks>
/// Skyline resolves a report's column names against the columns its main window shows in the current mode
/// (<c>ColumnResolver</c>, captions taken in the mode, hidden columns skipped), and refuses any other name with
/// "Unknown column". So the list name is <c>ProteinName</c> only in proteomic mode and
/// <c>MoleculeListName</c> otherwise; <c>MoleculeName</c> is hidden in proteomic mode; and small molecule mode
/// hides the protein accession and gene and every peptide sequence column. Skyline puts itself in mixed
/// mode when it opens a document with both peptides and molecules; the user can change it at any time.
/// </remarks>
public enum SkylineUiMode
{
    Proteomic,
    Mixed,
    SmallMolecules,
}

public static class SkylineUiModes
{
    /// <summary>
    /// The mode from Skyline's name for it (<c>GetUiMode</c>: "proteomic", "mixed", "small_molecules").
    /// Null for anything else, such as "none" before Skyline has a main window.
    /// </summary>
    public static SkylineUiMode? Parse(string? text) => text?.Trim().ToLowerInvariant() switch
    {
        "proteomic" => SkylineUiMode.Proteomic,
        "mixed" => SkylineUiMode.Mixed,
        "small_molecules" => SkylineUiMode.SmallMolecules,
        _ => null,
    };
}
