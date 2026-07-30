namespace Unex.Dots;

/// <summary>
/// A component type, described independently of where the description came from (IL2CPP
/// metadata, a hand-written fixture, or a future reflection source). Field <b>names</b> are
/// deliberately absent: they do not contribute to StableTypeHash.
/// </summary>
public sealed record TypeDescriptor(
    string Namespace,
    IReadOnlyList<string> DeclaringTypeNames,
    string Name,
    string AssemblyName,
    IReadOnlyList<TypeDescriptor> GenericArguments,
    IReadOnlyList<TypeDescriptor> Fields);

/// <summary>
/// Offline recompute of Unity Entities' <c>StableTypeHash</c> (spec §3.10). Pure: no I/O, no
/// game files. Specification read from
/// <c>needle-mirror/com.unity.entities/Unity.Entities/Types/TypeHash.cs</c> (Unity Companion
/// License - a spec to read, not code to copy).
/// </summary>
public static class TypeHash
{
    public const ulong Fnv1A64Basis = 14695981039346656037UL;
    public const ulong Fnv1A64Prime = 1099511628211UL;

    /// <summary>
    /// FNV-1A64 over a string. <b>Unity feeds each UTF-16 char as two bytes</b>
    /// (<c>c &amp; 255</c> then <c>c &gt;&gt; 8</c>), so plain FNV-1a over UTF-8 bytes will not
    /// match - not for non-ASCII text, and not even for ASCII, because the zero high byte is
    /// still fed. This is the single most likely place to get StableTypeHash wrong.
    /// </summary>
    public static ulong FNV1A64(string text)
    {
        var hash = Fnv1A64Basis;
        unchecked
        {
            foreach (var c in text)
            {
                hash = (hash ^ (byte)(c & 255)) * Fnv1A64Prime;
                hash = (hash ^ (byte)(c >> 8)) * Fnv1A64Prime;
            }
        }
        return hash;
    }

    /// <summary>FNV-1A64 over an int, little-endian byte by byte.</summary>
    public static ulong FNV1A64(int value)
    {
        var hash = Fnv1A64Basis;
        unchecked
        {
            hash = (hash ^ (ulong)(value & 0xFF)) * Fnv1A64Prime;
            hash = (hash ^ (ulong)((value >> 8) & 0xFF)) * Fnv1A64Prime;
            hash = (hash ^ (ulong)((value >> 16) & 0xFF)) * Fnv1A64Prime;
            hash = (hash ^ (ulong)((value >> 24) & 0xFF)) * Fnv1A64Prime;
        }
        return hash;
    }

    /// <summary>Folds already-computed hashes into an accumulator, whole ulong at a time.</summary>
    public static ulong CombineFNV1A64(ulong hash, params ulong[] values)
    {
        unchecked
        {
            foreach (var value in values)
            {
                hash ^= value;
                hash *= Fnv1A64Prime;
            }
        }
        return hash;
    }

    /// <summary>
    /// Namespace plus the chain of declaring type names, outermost first.
    /// </summary>
    public static ulong HashNamespace(TypeDescriptor type)
    {
        var hash = FNV1A64(type.Namespace);
        foreach (var declaring in type.DeclaringTypeNames)
            hash = CombineFNV1A64(hash, FNV1A64(declaring));
        return hash;
    }

    /// <summary>
    /// Namespace, declaring types, type name, <b>assembly name</b> (included under
    /// <c>UNITY_2022_3_11F1_OR_NEWER</c>, so active for V Rising's 2022.3.58f1), generic
    /// arguments, then recursively every instance field's type.
    /// Explicit <c>StructLayout</c> size hashing is commented out in Unity's own source
    /// (noted there as inconsistent between IL2CPP and Mono), so it is omitted here too -
    /// that removes a variable rather than adding one.
    /// </summary>
    public static ulong StableTypeHash(TypeDescriptor type) =>
        StableTypeHash(type, new HashSet<TypeDescriptor>());

    static ulong StableTypeHash(TypeDescriptor type, HashSet<TypeDescriptor> visiting)
    {
        // A struct cannot contain itself, but a malformed descriptor could; refuse to spin.
        if (!visiting.Add(type)) return FNV1A64(type.Name);
        try
        {
            var hash = HashNamespace(type);
            hash = CombineFNV1A64(hash, FNV1A64(type.Name));
            hash = CombineFNV1A64(hash, FNV1A64(type.AssemblyName));
            foreach (var argument in type.GenericArguments)
                hash = CombineFNV1A64(hash, StableTypeHash(argument, visiting));
            foreach (var field in type.Fields)
                hash = CombineFNV1A64(hash, StableTypeHash(field, visiting));
            return hash;
        }
        finally { visiting.Remove(type); }
    }
}
