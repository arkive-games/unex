using System.Buffers.Binary;
using System.Text;
using Unex.Dots;
using Xunit;

namespace Unex.Tests;

public class DotsFileTests
{
    const int HeaderSize = 152;
    const int RootNodeSize = 72;   // V Rising's world node
    const int ChildNodeSize = 80;  // 72 of header plus an 8-byte tail
    const int NodesSize = RootNodeSize + 2 * ChildNodeSize;

    /// <summary>
    /// Writes one node record. Field offsets, the self-declared record <paramref name="size"/>,
    /// the node-section-relative <paramref name="nextSiblingOffset"/> and the absolute
    /// <paramref name="dataOffset"/> all mirror the real bytes of
    /// <c>018be26374d7ad94d99c57e637f5cc42.0.entities</c>.
    /// </summary>
    static void WriteNode(
        byte[] buffer, int at, ulong nodeTypeHash, int size, int nextSiblingOffset,
        int childrenCount, long metadataOffset, long metadataSize, long dataOffset, long dataSize)
    {
        var span = buffer.AsSpan(at);
        BinaryPrimitives.WriteUInt64LittleEndian(span[0..], nodeTypeHash);
        BinaryPrimitives.WriteUInt64LittleEndian(span[8..], 0xF00DUL + (ulong)at);  // Id.Lo
        BinaryPrimitives.WriteUInt64LittleEndian(span[16..], 0xBEEFUL);             // Id.Hi
        BinaryPrimitives.WriteInt32LittleEndian(span[24..], size);
        BinaryPrimitives.WriteInt32LittleEndian(span[28..], nextSiblingOffset);
        BinaryPrimitives.WriteInt32LittleEndian(span[32..], childrenCount);
        BinaryPrimitives.WriteInt32LittleEndian(span[36..], 0);                     // padding
        BinaryPrimitives.WriteInt64LittleEndian(span[40..], metadataOffset);
        BinaryPrimitives.WriteInt64LittleEndian(span[48..], metadataSize);
        BinaryPrimitives.WriteInt64LittleEndian(span[56..], dataOffset);
        BinaryPrimitives.WriteInt64LittleEndian(span[64..], dataSize);
        // 64 + 8 = 72 of header; an 80-byte record carries 8 more bytes of tail
    }

    /// <summary>
    /// Root with two children, node section placed at the END of the file (as Unity does).
    /// Data section: 3,496 bytes of archetype payload + 128 bytes of chunk payload.
    /// The root is 72 bytes and each child 80, so a parser using a fixed stride misreads the
    /// second child - exactly the failure mode the real game file exposes.
    /// </summary>
    static byte[] BuildFile(string magic = "DOTSBIN!", int fileVersion = 77)
    {
        var nodes = new byte[NodesSize];
        WriteNode(nodes, 0, 0x1111, RootNodeSize, -1, 2, -1, 0, -1, 0);
        WriteNode(nodes, RootNodeSize, 0x2222, ChildNodeSize, RootNodeSize + ChildNodeSize, 0,
            -1, 0, HeaderSize, 3496);
        WriteNode(nodes, RootNodeSize + ChildNodeSize, 0x3333, ChildNodeSize, -1, 0,
            -1, 0, HeaderSize + 3496, 128);

        var data = new byte[3496 + 128];
        for (var i = 0; i < data.Length; i++) data[i] = (byte)(i & 0xFF);

        var file = new byte[HeaderSize + data.Length + nodes.Length];
        var span = file.AsSpan();
        Encoding.ASCII.GetBytes(magic).CopyTo(span[0..8]);
        BinaryPrimitives.WriteInt32LittleEndian(span[8..], fileVersion);
        BinaryPrimitives.WriteInt32LittleEndian(span[12..], HeaderSize);
        BinaryPrimitives.WriteUInt64LittleEndian(span[16..], 0xAABBCCDDUL);   // FileId.Lo
        BinaryPrimitives.WriteUInt64LittleEndian(span[24..], 0x11223344UL);   // FileId.Hi
        BinaryPrimitives.WriteUInt16LittleEndian(span[32..], 16);             // FixedString64Bytes len
        Encoding.UTF8.GetBytes("EntityBinaryFile").CopyTo(span[34..]);
        BinaryPrimitives.WriteInt32LittleEndian(span[96..], 1);               // FirstLevelNodesCount
        BinaryPrimitives.WriteInt64LittleEndian(span[104..], HeaderSize + data.Length);
        BinaryPrimitives.WriteInt32LittleEndian(span[112..], nodes.Length);
        BinaryPrimitives.WriteInt64LittleEndian(span[120..], HeaderSize);     // metadata section
        BinaryPrimitives.WriteInt32LittleEndian(span[128..], 0);
        BinaryPrimitives.WriteInt64LittleEndian(span[136..], HeaderSize);     // data section
        BinaryPrimitives.WriteInt64LittleEndian(span[144..], data.Length);
        data.CopyTo(span[HeaderSize..]);
        nodes.CopyTo(span[(HeaderSize + data.Length)..]);
        return file;
    }

    [Fact]
    public void Header_fields_are_read_from_the_documented_offsets()
    {
        var parsed = DotsFile.Parse(BuildFile(), "synthetic.entities");
        var header = parsed.Header;

        Assert.Equal(77, header.FileVersion);
        Assert.Equal(152, header.HeaderSize);
        Assert.Equal("EntityBinaryFile", header.FileType);
        Assert.Equal(1, header.FirstLevelNodesCount);
        Assert.Equal(0xAABBCCDDUL, header.FileId.Lo);
        Assert.Equal(0x11223344UL, header.FileId.Hi);
        Assert.Equal(152 + 3624, header.NodesSectionOffset);
        Assert.Equal(NodesSize, header.NodesSectionSize);
        Assert.Equal(152, header.DataSectionOffset);
        Assert.Equal(3624, header.DataSectionSize);
    }

    [Fact]
    public void The_node_tree_is_walked_from_the_end_of_the_file()
    {
        var parsed = DotsFile.Parse(BuildFile(), "synthetic.entities");

        Assert.Single(parsed.Roots);
        var root = parsed.Roots[0];
        Assert.Equal(0x1111UL, root.NodeTypeHash);
        Assert.Equal(RootNodeSize, root.Size);
        Assert.Equal(2, root.ChildrenCount);
        Assert.Equal(2, root.Children.Count);
        Assert.Equal(0x2222UL, root.Children[0].NodeTypeHash);
        Assert.Equal(ChildNodeSize, root.Children[0].Size);
        Assert.Equal(3496, root.Children[0].DataSize);
        // the second child is only found at the right place if the stride came from Size
        Assert.Equal(0x3333UL, root.Children[1].NodeTypeHash);
        Assert.Equal(ChildNodeSize, root.Children[1].Size);
        Assert.Equal(152 + 3496, root.Children[1].DataStartingOffset); // absolute file offset
        Assert.Equal(128, root.Children[1].DataSize);
    }

    [Fact]
    public void Node_payloads_are_sliced_out_of_the_data_section()
    {
        var bytes = BuildFile();
        var parsed = DotsFile.Parse(bytes, "synthetic.entities");
        var archetypes = parsed.Roots[0].Children[0];

        var payload = DotsFile.NodeData(bytes, parsed.Header, archetypes);
        Assert.Equal(3496, payload.Length);
        Assert.Equal(0, payload[0]);
        Assert.Equal(1, payload[1]);
    }

    [Fact]
    public void Bad_magic_is_rejected()
    {
        var ex = Assert.Throws<UnexException>(
            () => DotsFile.Parse(BuildFile(magic: "NOTDOTS!"), "synthetic.entities"));
        Assert.Contains("DOTSBIN!", ex.Message);
    }

    [Fact]
    public void An_unsupported_file_version_is_rejected_by_number()
    {
        var ex = Assert.Throws<UnexException>(
            () => DotsFile.Parse(BuildFile(fileVersion: 78), "synthetic.entities"));
        Assert.Contains("78", ex.Message);
        Assert.Contains("77", ex.Message);
    }

    [Fact]
    public void A_truncated_file_is_rejected_rather_than_read_out_of_bounds()
    {
        var truncated = BuildFile()[..100];
        Assert.Throws<UnexException>(() => DotsFile.Parse(truncated, "synthetic.entities"));
    }
}
