using System.Buffers.Binary;

namespace Unex.Dots;

/// <summary>
/// One archetype. <paramref name="TypeIndices"/> are indices into the file's hash table, with
/// Unity's TypeIndex flag bits already cleared; <paramref name="RawTypeIndices"/> keeps the
/// values exactly as stored so nothing is lost.
/// </summary>
public sealed record ArchetypeEntry(
    int EntityCount, int ComponentTypeCount, int[] TypeIndices, int[] RawTypeIndices);

/// <summary>
/// Decodes the ArchetypesNode payload (spec §3.10). Layout:
/// <c>int typeCount</c>, <c>ulong[typeCount] StableTypeHash</c>, <c>int archetypeCount</c>,
/// then per archetype <c>int entityCount</c>, <c>int componentTypeCount</c>,
/// <c>int[componentTypeCount] typeIndexIntoHashTable</c>.
/// Every byte of the payload must be consumed - a leftover means the layout is not what we
/// think it is, and a silent partial read would poison every downstream number.
/// </summary>
/// <remarks>
/// The plan spelled this as a record plus a same-named static class, which cannot compile
/// (CS0101). <c>Read</c> therefore lives on the record as a static factory; the call shape
/// <c>ArchetypeTable.Read(payload, label)</c> is unchanged.
/// </remarks>
public sealed record ArchetypeTable(
    ulong[] TypeHashes, List<ArchetypeEntry> Archetypes, int BytesConsumed, int BytesAvailable)
{
    /// <summary>
    /// Unity's <c>TypeManager.ClearFlagsMask</c>. A stored component reference is a
    /// <c>TypeIndex</c>: the low bits index this file's hash table and the high bits are
    /// property flags. In <c>018be26374d7ad94d99c57e637f5cc42.0.entities</c>, 37 of 600
    /// references carry <c>1 &lt;&lt; 29</c> and the rest are unflagged; masking brings all 600
    /// into the 0..86 range of the 87-entry table. <b>Which</b> property that bit denotes is
    /// version-specific and is not decoded at tier 1, so the raw values are preserved in
    /// <see cref="ArchetypeEntry.RawTypeIndices"/> rather than thrown away.
    /// </summary>
    public const int ClearFlagsMask = 0x007FFFFF;

    public int TotalEntities => Archetypes.Sum(a => a.EntityCount);

    /// <summary>The OR of every flag bit seen above <see cref="ClearFlagsMask"/>.</summary>
    public int TypeIndexFlagBits =>
        Archetypes.SelectMany(a => a.RawTypeIndices).Aggregate(0, (acc, v) => acc | (v & ~ClearFlagsMask));

    /// <summary>How many stored component references carry any flag bit.</summary>
    public int FlaggedTypeRefs =>
        Archetypes.SelectMany(a => a.RawTypeIndices).Count(v => (v & ~ClearFlagsMask) != 0);

    public ulong[] HashesOf(ArchetypeEntry archetype) =>
        [.. archetype.TypeIndices.Select(i => TypeHashes[i])];

    // A local function cannot capture a ref-like parameter (CS9108), so the two readers are
    // static helpers that take the span and advance an explicit cursor.
    static int Int32(ReadOnlySpan<byte> payload, ref int at, string label)
    {
        if (at + 4 > payload.Length)
            throw new UnexException(
                $"{label}: archetype payload truncated at +{at} of {payload.Length} bytes.");
        var value = BinaryPrimitives.ReadInt32LittleEndian(payload[at..]);
        at += 4;
        return value;
    }

    static ulong UInt64(ReadOnlySpan<byte> payload, ref int at, string label)
    {
        if (at + 8 > payload.Length)
            throw new UnexException(
                $"{label}: archetype payload truncated at +{at} of {payload.Length} bytes.");
        var value = BinaryPrimitives.ReadUInt64LittleEndian(payload[at..]);
        at += 8;
        return value;
    }

    public static ArchetypeTable Read(ReadOnlySpan<byte> payload, string label)
    {
        var at = 0;

        var typeCount = Int32(payload, ref at, label);
        if (typeCount < 0 || 4 + (long)typeCount * 8 > payload.Length)
            throw new UnexException(
                $"{label}: implausible typeCount {typeCount} for a {payload.Length}-byte payload.");

        var hashes = new ulong[typeCount];
        for (var i = 0; i < typeCount; i++) hashes[i] = UInt64(payload, ref at, label);

        var archetypeCount = Int32(payload, ref at, label);
        if (archetypeCount < 0 || archetypeCount > payload.Length / 8)
            throw new UnexException(
                $"{label}: implausible archetypeCount {archetypeCount} for a " +
                $"{payload.Length}-byte payload.");

        var archetypes = new List<ArchetypeEntry>(archetypeCount);
        for (var a = 0; a < archetypeCount; a++)
        {
            var entityCount = Int32(payload, ref at, label);
            var componentTypeCount = Int32(payload, ref at, label);
            if (componentTypeCount < 0 || at + (long)componentTypeCount * 4 > payload.Length)
                throw new UnexException(
                    $"{label}: archetype {a} claims {componentTypeCount} component types, " +
                    $"which does not fit the remaining {payload.Length - at} bytes.");

            var indices = new int[componentTypeCount];
            var rawIndices = new int[componentTypeCount];
            for (var i = 0; i < componentTypeCount; i++)
            {
                var raw = Int32(payload, ref at, label);
                var index = raw & ClearFlagsMask;
                if (index < 0 || index >= typeCount)
                    throw new UnexException(
                        $"{label}: archetype {a} references type index {index} " +
                        $"(raw 0x{raw:x8}), outside the {typeCount}-entry hash table.");
                rawIndices[i] = raw;
                indices[i] = index;
            }
            archetypes.Add(new ArchetypeEntry(entityCount, componentTypeCount, indices, rawIndices));
        }

        if (at != payload.Length)
            throw new UnexException(
                $"{label}: consumed {at} of {payload.Length} archetype bytes - " +
                $"{payload.Length - at} left over. The layout does not match spec §3.10.");

        return new ArchetypeTable(hashes, archetypes, at, payload.Length);
    }
}
