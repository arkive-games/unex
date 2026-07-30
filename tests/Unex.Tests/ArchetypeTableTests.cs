using System.Buffers.Binary;
using Unex.Dots;
using Xunit;

namespace Unex.Tests;

public class ArchetypeTableTests
{
    /// <summary>
    /// Layout: int typeCount, ulong[typeCount] StableTypeHash, int archetypeCount, then per
    /// archetype int entityCount, int componentTypeCount, int[componentTypeCount] typeIndex.
    /// </summary>
    static byte[] Build(ulong[] hashes, (int Entities, int[] Types)[] archetypes, int extraBytes = 0)
    {
        var size = 4 + hashes.Length * 8 + 4
                   + archetypes.Sum(a => 8 + a.Types.Length * 4) + extraBytes;
        var buffer = new byte[size];
        var span = buffer.AsSpan();
        var at = 0;

        BinaryPrimitives.WriteInt32LittleEndian(span[at..], hashes.Length); at += 4;
        foreach (var hash in hashes) { BinaryPrimitives.WriteUInt64LittleEndian(span[at..], hash); at += 8; }
        BinaryPrimitives.WriteInt32LittleEndian(span[at..], archetypes.Length); at += 4;
        foreach (var (entities, types) in archetypes)
        {
            BinaryPrimitives.WriteInt32LittleEndian(span[at..], entities); at += 4;
            BinaryPrimitives.WriteInt32LittleEndian(span[at..], types.Length); at += 4;
            foreach (var index in types) { BinaryPrimitives.WriteInt32LittleEndian(span[at..], index); at += 4; }
        }
        return buffer;
    }

    [Fact]
    public void Reads_hashes_archetypes_and_entity_counts()
    {
        var payload = Build([0xAAAA, 0xBBBB, 0xCCCC],
            [(100, [0, 1]), (23, [1, 2, 0])]);

        var table = ArchetypeTable.Read(payload, "synthetic");

        Assert.Equal([0xAAAAUL, 0xBBBBUL, 0xCCCCUL], table.TypeHashes);
        Assert.Equal(2, table.Archetypes.Count);
        Assert.Equal(100, table.Archetypes[0].EntityCount);
        Assert.Equal([0, 1], table.Archetypes[0].TypeIndices);
        Assert.Equal([1, 2, 0], table.Archetypes[1].TypeIndices);
        Assert.Equal(123, table.TotalEntities);
        Assert.Equal(payload.Length, table.BytesConsumed);
        Assert.Equal(payload.Length, table.BytesAvailable);
    }

    [Fact]
    public void Leftover_bytes_are_a_hard_error()
    {
        var payload = Build([0xAAAA], [(1, [0])], extraBytes: 4);
        var ex = Assert.Throws<UnexException>(() => ArchetypeTable.Read(payload, "synthetic"));
        Assert.Contains("consumed", ex.Message);
    }

    [Fact]
    public void A_truncated_payload_is_a_hard_error()
    {
        var payload = Build([0xAAAA, 0xBBBB], [(1, [0])]);
        var ex = Assert.Throws<UnexException>(() => ArchetypeTable.Read(payload[..12], "synthetic"));
        Assert.Contains("synthetic", ex.Message);
    }

    [Fact]
    public void A_type_index_outside_the_hash_table_is_a_hard_error()
    {
        var payload = Build([0xAAAA], [(1, [7])]);
        var ex = Assert.Throws<UnexException>(() => ArchetypeTable.Read(payload, "synthetic"));
        Assert.Contains("7", ex.Message);
    }

    /// <summary>
    /// Stored component references are Unity TypeIndex values: the low bits index the file's
    /// hash table and the high bits are property flags. 37 of the 600 references in
    /// 018be26374d7ad94d99c57e637f5cc42.0.entities carry 1 &lt;&lt; 29.
    /// </summary>
    [Fact]
    public void TypeIndex_flag_bits_are_cleared_for_lookup_and_kept_raw()
    {
        const int flagged = unchecked((int)0x20000018);
        var table = ArchetypeTable.Read(Build([.. Enumerable.Range(0, 87).Select(i => (ulong)i)],
            [(1584, [0x37, flagged])]), "synthetic");

        var archetype = table.Archetypes[0];
        Assert.Equal([0x37, 0x18], archetype.TypeIndices);
        Assert.Equal([0x37, flagged], archetype.RawTypeIndices);
        Assert.Equal(0x20000000, table.TypeIndexFlagBits);
        Assert.Equal(1, table.FlaggedTypeRefs);
        Assert.Equal([0x37UL, 0x18UL], table.HashesOf(archetype));
    }

    [Fact]
    public void Hashes_for_an_archetype_are_resolvable_by_index()
    {
        var table = ArchetypeTable.Read(Build([0xAAAA, 0xBBBB], [(5, [1, 0])]), "synthetic");
        Assert.Equal([0xBBBBUL, 0xAAAAUL], table.HashesOf(table.Archetypes[0]));
    }
}
