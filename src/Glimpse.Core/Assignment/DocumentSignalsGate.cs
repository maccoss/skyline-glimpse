namespace Glimpse.Core.Assignment;

/// <summary>
/// What a file's document signals were measured against: the document and the MS1 isotope setting. A file read
/// or document pass takes a stamp when it makes its <see cref="DocumentSignalObserver"/>; if either input changed
/// before it finished, its signals belong to the old inputs and are dropped, and the file is measured again.
/// </summary>
public sealed class DocumentSignalsGate
{
    private int _generation;

    /// <summary>The stamp for a measurement starting now.</summary>
    public int Begin() => _generation;

    /// <summary>The document or the MS1 isotope setting changed: measurements begun before now are stale.</summary>
    public void InputsChanged() => _generation++;

    /// <summary>True when nothing changed since <paramref name="stamp"/> was taken.</summary>
    public bool IsCurrent(int stamp) => stamp == _generation;
}
