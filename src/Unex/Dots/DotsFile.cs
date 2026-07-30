using System.Buffers.Binary;
using System.Text;

namespace Unex.Dots;

public readonly record struct Hash128(ulong Lo, ulong Hi)
{
    public override string ToString() => $"{Lo:x16}{Hi:x16}";
}

/// <summary>The 152-byte DOTSBIN! FileHeader (spec §3.10).</summary>
public sealed record DotsHeader(
    int FileVersion, int HeaderSize, Hash128 FileId, string FileType,
    int FirstLevelNodesCount,
    long NodesSectionOffset, int NodesSectionSize,
    long MetadataSectionOffset, int MetadataSectionSize,
    long DataSectionOffset, long DataSectionSize);

/// <summary>
/// One NodeHeader plus its children. Records are <b>variable-length</b>: <see cref="Size"/> is
/// this record's own byte length and therefore the stride to the first child. V Rising's world
/// node is 72 bytes and each of its six children is 80 (verified byte-exactly against
/// <c>018be26374d7ad94d99c57e637f5cc42.0.entities</c>, whose 552-byte node section is consumed
/// exactly by 72 + 6*80).
/// <see cref="NextSiblingOffset"/> is an offset from the start of the node section, not a
/// subtree length, and is -1 on the last sibling.
/// <see cref="DataStartingOffset"/> is an <b>absolute file offset</b>, not a delta from the
/// data section.
/// </summary>
public sealed record DotsNode(
    ulong NodeTypeHash, Hash128 Id, int Size, int NextSiblingOffset, int ChildrenCount,
    long MetadataStartingOffset, long MetadataSize,
    long DataStartingOffset, long DataSize,
    List<DotsNode> Children);

public sealed record DotsFileContents(string FileName, DotsHeader Header, List<DotsNode> Roots);

public static class DotsFile
{
    public const int FileHeaderSize = 152;

    /// <summary>
    /// The <b>minimum</b> node record size. Records declare their own length at +24; a child
    /// node in V Rising is 80 bytes (72 of header plus an 8-byte tail).
    /// </summary>
    public const int NodeHeaderSize = 72;
    public static readonly byte[] Magic = "DOTSBIN!"u8.ToArray();

    /// <summary>
    /// FileVersion 77 maps to Unity Entities 1.1.0-pre.3 … 1.2.4 (1.0.x = 76, 1.3.2+ = 78).
    /// All 1,183 V Rising files are 77. Anything else means the layout may have moved, so
    /// refuse rather than silently misread.
    /// </summary>
    public static readonly int[] SupportedFileVersions = [77];

    public static DotsFileContents ParseFile(string path) =>
        Parse(File.ReadAllBytes(path), Path.GetFileName(path));

    public static DotsFileContents Parse(byte[] bytes, string fileName)
    {
        if (bytes.Length < FileHeaderSize)
            throw new UnexException(
                $"{fileName}: {bytes.Length} bytes is shorter than the {FileHeaderSize}-byte DOTSBIN! header.");

        var span = bytes.AsSpan();
        if (!span[..8].SequenceEqual(Magic))
            throw new UnexException(
                $"{fileName}: not a DOTSBIN! file (magic is " +
                $"'{Encoding.ASCII.GetString(span[..8]).Replace('\0', '.')}').");

        var fileVersion = BinaryPrimitives.ReadInt32LittleEndian(span[8..]);
        if (!SupportedFileVersions.Contains(fileVersion))
            throw new UnexException(
                $"{fileName}: unsupported DOTS FileVersion {fileVersion}. " +
                $"Supported: {string.Join(", ", SupportedFileVersions)} " +
                "(77 = Unity Entities 1.1.0-pre.3 .. 1.2.4; 76 = 1.0.x; 78 = 1.3.2+).");

        var headerSize = BinaryPrimitives.ReadInt32LittleEndian(span[12..]);
        if (headerSize != FileHeaderSize)
            throw new UnexException(
                $"{fileName}: HeaderSize is {headerSize}, expected {FileHeaderSize}.");

        var fileId = new Hash128(
            BinaryPrimitives.ReadUInt64LittleEndian(span[16..]),
            BinaryPrimitives.ReadUInt64LittleEndian(span[24..]));

        // FixedString64Bytes: uint16 length then UTF-8 bytes, the whole field padded to 64 B.
        var fileTypeLength = BinaryPrimitives.ReadUInt16LittleEndian(span[32..]);
        if (fileTypeLength > 61)
            throw new UnexException(
                $"{fileName}: FileType length {fileTypeLength} does not fit a FixedString64Bytes.");
        var fileType = Encoding.UTF8.GetString(span.Slice(34, fileTypeLength));

        var header = new DotsHeader(
            FileVersion: fileVersion,
            HeaderSize: headerSize,
            FileId: fileId,
            FileType: fileType,
            FirstLevelNodesCount: BinaryPrimitives.ReadInt32LittleEndian(span[96..]),
            NodesSectionOffset: BinaryPrimitives.ReadInt64LittleEndian(span[104..]),
            NodesSectionSize: BinaryPrimitives.ReadInt32LittleEndian(span[112..]),
            MetadataSectionOffset: BinaryPrimitives.ReadInt64LittleEndian(span[120..]),
            MetadataSectionSize: BinaryPrimitives.ReadInt32LittleEndian(span[128..]),
            DataSectionOffset: BinaryPrimitives.ReadInt64LittleEndian(span[136..]),
            DataSectionSize: BinaryPrimitives.ReadInt64LittleEndian(span[144..]));

        // The node section lives at the END of the file, not the front.
        if (header.NodesSectionOffset < 0 || header.NodesSectionSize < 0 ||
            header.NodesSectionOffset + header.NodesSectionSize > bytes.Length)
            throw new UnexException(
                $"{fileName}: node section [{header.NodesSectionOffset}, " +
                $"+{header.NodesSectionSize}) does not fit in {bytes.Length} bytes.");

        var nodes = span.Slice((int)header.NodesSectionOffset, header.NodesSectionSize);
        var roots = new List<DotsNode>();
        var cursor = 0;
        for (var i = 0; i < header.FirstLevelNodesCount; i++)
        {
            var (node, consumed) = ReadNode(nodes, cursor, fileName);
            roots.Add(node);
            cursor += consumed;
        }

        return new DotsFileContents(fileName, header, roots);
    }

    /// <summary>
    /// Reads one node and its subtree, returning the bytes consumed. The tree is
    /// self-describing through <c>Size</c> (this record's own length, so the stride to the
    /// first child) and <c>ChildrenCount</c>, so the walk does not depend on
    /// <c>NextSiblingOffset</c>; when that field is populated it is validated against the
    /// measured subtree end, which catches a layout change loudly instead of silently.
    /// </summary>
    static (DotsNode Node, int Consumed) ReadNode(ReadOnlySpan<byte> nodes, int at, string fileName)
    {
        if (at + NodeHeaderSize > nodes.Length)
            throw new UnexException(
                $"{fileName}: node at +{at} runs past the {nodes.Length}-byte node section.");

        var span = nodes[at..];
        var size = BinaryPrimitives.ReadInt32LittleEndian(span[24..]);
        if (size < NodeHeaderSize || at + size > nodes.Length)
            throw new UnexException(
                $"{fileName}: node at +{at} declares Size {size}, which is not a record length " +
                $"that fits the {nodes.Length}-byte node section (minimum {NodeHeaderSize}).");

        var childrenCount = BinaryPrimitives.ReadInt32LittleEndian(span[32..]);
        if (childrenCount < 0 || childrenCount > 4096)
            throw new UnexException($"{fileName}: node at +{at} claims {childrenCount} children.");

        var node = new DotsNode(
            NodeTypeHash: BinaryPrimitives.ReadUInt64LittleEndian(span[0..]),
            Id: new Hash128(
                BinaryPrimitives.ReadUInt64LittleEndian(span[8..]),
                BinaryPrimitives.ReadUInt64LittleEndian(span[16..])),
            Size: size,
            NextSiblingOffset: BinaryPrimitives.ReadInt32LittleEndian(span[28..]),
            ChildrenCount: childrenCount,
            // +36 is 4 bytes of padding: every long below is 8-byte aligned.
            MetadataStartingOffset: BinaryPrimitives.ReadInt64LittleEndian(span[40..]),
            MetadataSize: BinaryPrimitives.ReadInt64LittleEndian(span[48..]),
            DataStartingOffset: BinaryPrimitives.ReadInt64LittleEndian(span[56..]),
            DataSize: BinaryPrimitives.ReadInt64LittleEndian(span[64..]),
            Children: []);

        var consumed = size;
        for (var i = 0; i < childrenCount; i++)
        {
            var (child, childConsumed) = ReadNode(nodes, at + consumed, fileName);
            node.Children.Add(child);
            consumed += childConsumed;
        }

        // NextSiblingOffset is measured from the start of the node section, and is -1 on the
        // last sibling of a level.
        if (node.NextSiblingOffset > 0 && node.NextSiblingOffset != at + consumed)
            throw new UnexException(
                $"{fileName}: node at +{at} declares NextSiblingOffset " +
                $"{node.NextSiblingOffset} but its subtree ends at +{at + consumed}. " +
                "The node layout has changed - re-verify against spec §3.10.");

        return (node, consumed);
    }

    /// <summary>
    /// A node's payload. <c>DataStartingOffset</c> is an absolute file offset, so no section
    /// base is added; the header is still used to check the payload really lies inside the
    /// declared data section.
    /// </summary>
    public static ReadOnlySpan<byte> NodeData(byte[] bytes, DotsHeader header, DotsNode node)
    {
        var start = node.DataStartingOffset;
        if (node.DataSize < 0 || start < 0 || start + node.DataSize > bytes.Length)
            throw new UnexException(
                $"node data [{start}, +{node.DataSize}) does not fit in {bytes.Length} bytes.");
        if (start < header.DataSectionOffset ||
            start + node.DataSize > header.DataSectionOffset + header.DataSectionSize)
            throw new UnexException(
                $"node data [{start}, +{node.DataSize}) falls outside the data section " +
                $"[{header.DataSectionOffset}, +{header.DataSectionSize}).");
        return bytes.AsSpan((int)start, (int)node.DataSize);
    }

    /// <summary>Depth-first flattening, for reporting and for locating a node by kind index.</summary>
    public static IEnumerable<DotsNode> Flatten(DotsNode node)
    {
        yield return node;
        foreach (var child in node.Children)
            foreach (var descendant in Flatten(child))
                yield return descendant;
    }
}
