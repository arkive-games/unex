using System.Buffers.Binary;
using System.Text;

namespace Unex.Dots;

public sealed record EntityHeader(
    string FileName,
    int[] SectionTable,
    DotsHeader? Embedded,
    string? SceneName,
    string SceneNameSource);

public static class EntityHeaderFile
{
    /// <summary>How many leading int32s of the section table to record (semantics undecoded).</summary>
    public const int SectionTableInts = 8;

    /// <summary>Bytes of the tail scanned for the plaintext scene name.</summary>
    public const int TailScanBytes = 1024;

    public static EntityHeader ParseFile(string path)
    {
        var bytes = File.ReadAllBytes(path);
        var fileName = Path.GetFileName(path);
        var span = bytes.AsSpan();

        var table = new int[Math.Min(SectionTableInts, bytes.Length / 4)];
        for (var i = 0; i < table.Length; i++)
            table[i] = BinaryPrimitives.ReadInt32LittleEndian(span[(i * 4)..]);

        // The nested DOTSBIN! block: locate the magic, then parse from there.
        DotsHeader? embedded = null;
        var magicAt = IndexOf(span, DotsFile.Magic);
        if (magicAt >= 0 && magicAt + DotsFile.FileHeaderSize <= bytes.Length)
        {
            try { embedded = DotsFile.Parse(bytes[magicAt..], fileName).Header; }
            catch (UnexException) { embedded = null; } // reported as unresolved, never fatal
        }

        var (sceneName, source) = RecoverSceneName(span);
        return new EntityHeader(fileName, table, embedded, sceneName, source);
    }

    static int IndexOf(ReadOnlySpan<byte> haystack, ReadOnlySpan<byte> needle)
    {
        for (var i = 0; i + needle.Length <= haystack.Length; i++)
            if (haystack.Slice(i, needle.Length).SequenceEqual(needle)) return i;
        return -1;
    }

    /// <summary>
    /// Longest printable-ASCII identifier run in the file tail. Heuristic, not a decode: the
    /// section-table semantics that would name the field are still undecoded, so the caller
    /// must report the source alongside the value.
    /// </summary>
    static (string? Name, string Source) RecoverSceneName(ReadOnlySpan<byte> span)
    {
        var start = Math.Max(0, span.Length - TailScanBytes);
        var tail = span[start..];
        string? best = null;
        var builder = new StringBuilder();

        foreach (var b in tail)
        {
            var c = (char)b;
            if (c is (>= 'A' and <= 'Z') or (>= 'a' and <= 'z') or (>= '0' and <= '9') or '_')
                builder.Append(c);
            else best = Flush(builder, best);
        }
        best = Flush(builder, best);

        return best is null ? (null, "not-found") : (best, "tail-plaintext-heuristic");
    }

    /// <summary>
    /// Ends the current run, keeping it if it is at least 4 chars and longer than the best so
    /// far. A local function cannot be used here because the enclosing method takes a
    /// ref-like span parameter (CS9108).
    /// </summary>
    static string? Flush(StringBuilder builder, string? best)
    {
        if (builder.Length >= 4 && (best is null || builder.Length > best.Length))
            best = builder.ToString();
        builder.Clear();
        return best;
    }
}
