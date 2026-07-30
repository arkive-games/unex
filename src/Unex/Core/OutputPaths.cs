namespace Unex.Core;

/// <summary>
/// Allocates export-tree paths. Stateful: remembers issued paths so the collision
/// policy is deterministic within one export run.
/// </summary>
public sealed class OutputPaths
{
    readonly HashSet<string> _taken = new(StringComparer.OrdinalIgnoreCase);

    public static string ExtensionFor(string typeName) => typeName switch
    {
        "Texture2D" or "Sprite" or "Cubemap" => ".png",
        "TextAsset" => ".bytes",
        "AudioClip" => ".wav",
        _ => ".json",
    };

    public static string Sanitize(string name)
    {
        var chars = name.ToCharArray();
        var invalid = Path.GetInvalidFileNameChars();
        for (var i = 0; i < chars.Length; i++)
            if (Array.IndexOf(invalid, chars[i]) >= 0) chars[i] = '_';
        return new string(chars);
    }

    /// <summary>
    /// Type-first, GUID-qualified on collision, PathID-qualified on further collision.
    /// See spec §5.4.
    /// </summary>
    public string Allocate(VfsEntry e)
    {
        var ext = ExtensionFor(e.TypeName);
        var stem = e.Name.Length > 0 ? Sanitize(e.Name) : e.PathId.ToString();
        var dir = Sanitize(e.TypeName);
        var shortContainer = e.Container.Length > 8 ? e.Container[..8] : e.Container;

        foreach (var candidate in new[]
        {
            $"{dir}/{stem}{ext}",
            $"{dir}/{stem}_{shortContainer}{ext}",
            $"{dir}/{stem}_{shortContainer}_{e.PathId}{ext}",
        })
        {
            if (_taken.Add(candidate)) return candidate;
        }

        throw new UnexException(
            $"could not allocate an output path for {e.TypeName}/{e.Name} " +
            $"in {e.Container} (pathId {e.PathId})");
    }
}
