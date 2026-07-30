namespace Unex.Core;

/// <summary>
/// One addressable object. <paramref name="Container"/> is the bundle GUID for bundle
/// objects, or the file name for classic serialized files.
/// </summary>
public readonly record struct VfsEntry(
    string VfsPath,
    string Container,
    long PathId,
    int ClassId,
    string TypeName,
    string Name);
