namespace Unex.Core;

/// <summary>How a file under a bundle root is packaged.</summary>
public enum BundleKind
{
    /// <summary>Not something this tool can read - skip it silently.</summary>
    Unknown = 0,

    /// <summary>A bare <c>UnityFS</c> bundle, as V Rising ships them.</summary>
    Plain,

    /// <summary>A Ragnarok Online 3 <c>RO3V</c> container holding N sub-files.</summary>
    Ro3v,
}

/// <summary>One sub-file inside an <c>RO3V</c> container.</summary>
public readonly record struct Ro3vSlice(ulong Id, long Offset, long Length)
{
    /// <summary>The id as it appears in bundle file names elsewhere in the VFS.</summary>
    public string IdHex => Id.ToString("x16");
}

/// <summary>
/// Reader for Ragnarok Online 3's <c>RO3V</c> container (the game's "VFS"), which wraps one or
/// more ordinary <c>UnityFS</c> bundles behind a trailing index:
/// <code>
/// 0x00 char[4] "RO3V"
/// 0x04 uint32  version (observed 1)
/// 0x08 uint64  indexOffset
/// 0x10 uint64  indexLength     // indexOffset + indexLength == file length
/// ...          sub-file payloads, the first starting at 0x18
/// @indexOffset uint32 count
///              count * { uint64 id; uint64 offset }
///              uint64 backPointer  // == indexOffset
/// </code>
/// Sub-file <i>i</i> therefore spans <c>[offset_i, offset_{i+1})</c>, the last ending at the
/// index. The layout was confirmed against the shipped tree (4,852 containers, 187,734 embedded
/// bundles): every embedded bundle's own declared size equals the extent the index implies, with
/// no mismatches, which is what rules out a coincidentally self-consistent reading.
///
/// The same tree also holds ~15.7k <c>HPY\0</c> files, which are <b>not</b> Unity bundles and
/// must be skipped rather than fed to a bundle reader.
/// </summary>
public static class Ro3vContainer
{
    /// <summary>Bytes needed to classify a file.</summary>
    public const int SniffLength = 24;

    const uint MagicRo3v = 0x5633_4F52; // "RO3V" little-endian
    const int HeaderLength = 24;
    const int EntryLength = 16;
    const int IndexOverhead = 4 + 8; // count + back-pointer

    static readonly byte[] UnityFsMagic = "UnityFS\0"u8.ToArray();

    /// <summary>Classify from the first <see cref="SniffLength"/> bytes of a file.</summary>
    public static BundleKind Classify(ReadOnlySpan<byte> head)
    {
        if (head.Length >= UnityFsMagic.Length && head[..UnityFsMagic.Length].SequenceEqual(UnityFsMagic))
            return BundleKind.Plain;
        if (head.Length >= 4 && BitConverter.ToUInt32(head[..4]) == MagicRo3v)
            return BundleKind.Ro3v;
        return BundleKind.Unknown;
    }

    /// <summary>Classify a file on disk. Unreadable files classify as <see cref="BundleKind.Unknown"/>.</summary>
    public static BundleKind Classify(string path)
    {
        try
        {
            using var fs = File.OpenRead(path);
            Span<byte> head = stackalloc byte[SniffLength];
            var read = fs.ReadAtLeast(head, SniffLength, throwOnEndOfStream: false);
            return Classify(head[..read]);
        }
        catch (IOException) { return BundleKind.Unknown; }
        catch (UnauthorizedAccessException) { return BundleKind.Unknown; }
    }

    /// <summary>
    /// Read the sub-file table. The stream must be seekable and positioned anywhere; it is left
    /// at an unspecified position. Throws <see cref="UnexException"/> when the magic matches but
    /// the structure does not - a corrupt container is worth reporting, unlike a foreign file,
    /// which <see cref="Classify(string)"/> filters out beforehand.
    /// </summary>
    public static List<Ro3vSlice> ReadIndex(Stream stream, string label)
    {
        var length = stream.Length;
        if (length < HeaderLength)
            throw new UnexException($"{label}: RO3V container is only {length} bytes");

        stream.Position = 0;
        Span<byte> header = stackalloc byte[HeaderLength];
        stream.ReadExactly(header);

        if (BitConverter.ToUInt32(header[..4]) != MagicRo3v)
            throw new UnexException($"{label}: not an RO3V container");

        var indexOffset = (long)BitConverter.ToUInt64(header[8..16]);
        var indexLength = (long)BitConverter.ToUInt64(header[16..24]);

        if (indexOffset < HeaderLength || indexLength < IndexOverhead || indexOffset + indexLength != length)
            throw new UnexException(
                $"{label}: RO3V index [{indexOffset}, +{indexLength}) does not end at the file length {length}");

        var count32 = (indexLength - IndexOverhead) / EntryLength;
        if ((indexLength - IndexOverhead) % EntryLength != 0 || count32 > int.MaxValue)
            throw new UnexException($"{label}: RO3V index length {indexLength} is not 4 + n*16 + 8");

        var index = new byte[indexLength];
        stream.Position = indexOffset;
        stream.ReadExactly(index);

        var count = BitConverter.ToUInt32(index, 0);
        if (count != count32)
            throw new UnexException(
                $"{label}: RO3V index declares {count} entries but its length fits {count32}");

        var back = (long)BitConverter.ToUInt64(index, (int)indexLength - 8);
        if (back != indexOffset)
            throw new UnexException(
                $"{label}: RO3V back-pointer {back} does not match the index offset {indexOffset}");

        var slices = new List<Ro3vSlice>((int)count);
        var offsets = new long[count + 1];
        for (var i = 0; i < count; i++)
            offsets[i] = (long)BitConverter.ToUInt64(index, 4 + i * EntryLength + 8);
        offsets[count] = indexOffset;

        for (var i = 0; i < count; i++)
        {
            var id = BitConverter.ToUInt64(index, 4 + i * EntryLength);
            var start = offsets[i];
            var end = offsets[i + 1];
            if (start < HeaderLength || end > indexOffset || end < start)
                throw new UnexException(
                    $"{label}: RO3V sub-file {i} spans [{start}, {end}), outside the payload region");
            slices.Add(new Ro3vSlice(id, start, end - start));
        }

        return slices;
    }

    /// <summary>Open one sub-file as an independent, seekable stream over its own handle.</summary>
    public static Stream OpenSlice(string containerPath, Ro3vSlice slice)
    {
        var fs = new FileStream(
            containerPath, FileMode.Open, FileAccess.Read, FileShare.Read, 4096, FileOptions.RandomAccess);
        try
        {
            return new SubStream(fs, slice.Offset, slice.Length, ownsInner: true);
        }
        catch
        {
            fs.Dispose();
            throw;
        }
    }
}

/// <summary>
/// One loadable <c>UnityFS</c> bundle discovered under a bundle root: either the file itself, or
/// one sub-file of an <c>RO3V</c> container.
/// </summary>
/// <param name="Label">Identity for diagnostics and for the bundle's in-manager path.</param>
/// <param name="VfsSegment">Extra VFS path segment, empty for a bare bundle.</param>
/// <param name="Open">Opens the bundle's bytes. Callers own the returned stream.</param>
public readonly record struct BundleUnit(string Label, string VfsSegment, Func<Stream> Open);

/// <summary>
/// Expands a path under a bundle root into the <see cref="BundleUnit"/>s it actually contains, so
/// that callers never need to know whether a game wraps its bundles. Files that are neither a
/// bundle nor a container (RO3's <c>HPY\0</c> assets, audio, video) expand to nothing.
/// </summary>
public static class BundleSource
{
    public static IEnumerable<BundleUnit> Units(string path, Action<string>? onError = null)
    {
        var name = Path.GetFileName(path);
        switch (Ro3vContainer.Classify(path))
        {
            case BundleKind.Plain:
                yield return new BundleUnit(name, "", () => File.OpenRead(path));
                break;

            case BundleKind.Ro3v:
                List<Ro3vSlice> slices;
                try
                {
                    using var fs = File.OpenRead(path);
                    slices = Ro3vContainer.ReadIndex(fs, name);
                }
                catch (Exception ex)
                {
                    onError?.Invoke($"{name}: RO3V {ex.GetType().Name}: {ex.Message}");
                    yield break;
                }

                foreach (var slice in slices)
                {
                    // A container mixes UnityFS sub-files with other payloads; only the former
                    // are bundles, so classify each rather than assuming.
                    if (!SliceIsBundle(path, slice)) continue;
                    var captured = slice;
                    yield return new BundleUnit(
                        $"{name}/{captured.IdHex}",
                        captured.IdHex,
                        () => Ro3vContainer.OpenSlice(path, captured));
                }
                break;
        }
    }

    static bool SliceIsBundle(string path, Ro3vSlice slice)
    {
        if (slice.Length < Ro3vContainer.SniffLength) return false;
        try
        {
            using var stream = Ro3vContainer.OpenSlice(path, slice);
            Span<byte> head = stackalloc byte[Ro3vContainer.SniffLength];
            var read = stream.ReadAtLeast(head, Ro3vContainer.SniffLength, throwOnEndOfStream: false);
            return Ro3vContainer.Classify(head[..read]) == BundleKind.Plain;
        }
        catch (IOException) { return false; }
    }
}

/// <summary>
/// A read-only, seekable window onto part of another stream. Needed because the embedded bundles
/// are byte ranges of a container file, and AssetsTools.NET reads them lazily - so handing it a
/// slice must not copy the payload nor let the reader wander outside the window.
/// </summary>
public sealed class SubStream(Stream inner, long offset, long length, bool ownsInner) : Stream
{
    long _position;

    public override bool CanRead => true;
    public override bool CanSeek => true;
    public override bool CanWrite => false;
    public override long Length => length;

    public override long Position
    {
        get => _position;
        set => _position = value < 0
            ? throw new ArgumentOutOfRangeException(nameof(value))
            : value;
    }

    public override int Read(byte[] buffer, int offsetInBuffer, int count) =>
        Read(buffer.AsSpan(offsetInBuffer, count));

    public override int Read(Span<byte> buffer)
    {
        var remaining = length - _position;
        if (remaining <= 0) return 0;
        if (buffer.Length > remaining) buffer = buffer[..(int)remaining];

        inner.Position = offset + _position;
        var read = inner.Read(buffer);
        _position += read;
        return read;
    }

    public override int ReadByte()
    {
        Span<byte> one = stackalloc byte[1];
        return Read(one) == 0 ? -1 : one[0];
    }

    public override long Seek(long to, SeekOrigin origin)
    {
        _position = origin switch
        {
            SeekOrigin.Begin => to,
            SeekOrigin.Current => _position + to,
            SeekOrigin.End => length + to,
            _ => throw new ArgumentOutOfRangeException(nameof(origin)),
        };
        return _position;
    }

    public override void Flush() { }
    public override void SetLength(long value) => throw new NotSupportedException();
    public override void Write(ReadOnlySpan<byte> buffer) => throw new NotSupportedException();
    public override void Write(byte[] buffer, int offsetInBuffer, int count) =>
        throw new NotSupportedException();

    protected override void Dispose(bool disposing)
    {
        if (disposing && ownsInner) inner.Dispose();
        base.Dispose(disposing);
    }
}
