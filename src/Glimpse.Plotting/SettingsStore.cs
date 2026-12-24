using System.Text.Json;
using System.Text.Json.Nodes;

namespace Glimpse.Plotting;

/// <summary>
/// One Glimpse window's settings and the file it shares with every other open Glimpse window. The file holds every
/// setting, so a window that wrote its own copy would undo what the others saved since it started. Only the settings
/// changed here are put into the file, as it is at that moment.
/// </summary>
public sealed class SettingsStore
{
    private readonly string _path;
    private readonly Action<string>? _onProblem;

    /// <summary>The file as this window last read or wrote it: where <see cref="Current"/> differs, it was not saved.</summary>
    private GlimpseSettings _inFile;

    /// <param name="onProblem">Hears why the file could not be read, now or later (<see cref="GlimpseSettings.Load"/>).</param>
    public SettingsStore(string path, Action<string>? onProblem = null)
    {
        _path = path;
        _onProblem = onProblem;
        _inFile = Current = GlimpseSettings.Load(path, onProblem);
    }

    /// <summary>The settings this window uses.</summary>
    public GlimpseSettings Current { get; private set; }

    /// <summary>
    /// The settings to show for editing: the file's as it is now, which another window may have changed, with any
    /// this window could not save. <see cref="Current"/> stays as it is, so cancelling changes nothing.
    /// </summary>
    public GlimpseSettings Latest() => Merge(_inFile, Current, ReadAgain());

    /// <summary>
    /// Use, and save, what was changed from <paramref name="shown"/> to <paramref name="edited"/>, with the rest as
    /// the file has it now. <see cref="Current"/> is set even when saving throws.
    /// </summary>
    public void Apply(GlimpseSettings shown, GlimpseSettings edited)
    {
        Current = Merge(shown, edited, Latest());
        Current.Save(_path);
        _inFile = Current;
    }

    /// <summary>The file's settings now, or as last seen when it is gone or cannot be read.</summary>
    private GlimpseSettings ReadAgain()
    {
        if (!File.Exists(_path))
            return _inFile;
        var readable = true;
        var now = GlimpseSettings.Load(_path, problem =>
        {
            readable = false;
            _onProblem?.Invoke(problem);
        });
        return readable ? now : _inFile;
    }

    /// <summary>
    /// <paramref name="target"/> with every setting that differs between <paramref name="before"/> and
    /// <paramref name="after"/> as <paramref name="after"/> has it. Each font size, line width and trace color is a
    /// setting of its own; a list (the calibration table, the ions labeled) is one setting.
    /// </summary>
    internal static GlimpseSettings Merge(GlimpseSettings before, GlimpseSettings after, GlimpseSettings target)
    {
        // By the saved form, so a setting added later is merged without being named here.
        var merged = ToJson(target);
        CopyChanges(ToJson(before), ToJson(after), merged);
        return merged.Deserialize<GlimpseSettings>(GlimpseSettings.Json)!.Validated();
    }

    private static JsonObject ToJson(GlimpseSettings settings) =>
        JsonSerializer.SerializeToNode(settings, GlimpseSettings.Json)!.AsObject();

    private static void CopyChanges(JsonObject before, JsonObject after, JsonObject target)
    {
        foreach (var (name, value) in after)
        {
            if (value is JsonObject group)
                CopyChanges(before[name]!.AsObject(), group, target[name]!.AsObject());
            else if (!JsonNode.DeepEquals(before[name], value))
                target[name] = value?.DeepClone();
        }
    }
}
