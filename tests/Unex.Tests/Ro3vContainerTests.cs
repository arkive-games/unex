using Unex.Core;
using Xunit;

namespace Unex.Tests;

public class Ro3vContainerTests
{
    /// <summary>
    /// Build a synthetic RO3V container from the given sub-file payloads, laid out exactly as the
    /// shipped game files are: header, payloads back to back from 0x18, then the trailing index.
    /// </summary>
    static byte[] Build(params byte[][] payloads)
    {
        using var ms = new MemoryStream();
        using var w = new BinaryWriter(ms);

        w.Write("RO3V"u8.ToArray());
        w.Write(1u);
        w.Write(0ul); // indexOffset, patched below
        w.Write(0ul); // indexLength, patched below

        var offsets = new long[payloads.Length];
        for (var i = 0; i < payloads.Length; i++)
        {
            offsets[i] = ms.Position;
            w.Write(payloads[i]);
        }

        var indexOffset = ms.Position;
        w.Write((uint)payloads.Length);
        for (var i = 0; i < payloads.Length; i++)
        {
            w.Write(0xA000_0000_0000_0000ul | (uint)i);
            w.Write((ulong)offsets[i]);
        }
        w.Write((ulong)indexOffset);
        var indexLength = ms.Position - indexOffset;

        w.Flush();
        var bytes = ms.ToArray();
        BitConverter.GetBytes((ulong)indexOffset).CopyTo(bytes, 8);
        BitConverter.GetBytes((ulong)indexLength).CopyTo(bytes, 16);
        return bytes;
    }

    static byte[] FakeUnityFs(int size)
    {
        var payload = new byte[size];
        "UnityFS\0"u8.CopyTo(payload);
        return payload;
    }

    [Fact]
    public void Index_recovers_every_sub_file_extent()
    {
        var bytes = Build(FakeUnityFs(3175), FakeUnityFs(2104));
        using var stream = new MemoryStream(bytes);

        var slices = Ro3vContainer.ReadIndex(stream, "synthetic");

        Assert.Equal(2, slices.Count);
        Assert.Equal(24, slices[0].Offset);
        Assert.Equal(3175, slices[0].Length);
        Assert.Equal(24 + 3175, slices[1].Offset);
        Assert.Equal(2104, slices[1].Length);
    }

    [Fact]
    public void Index_length_matches_the_shipped_formula()
    {
        // 4 + n*16 + 8 is what the real files satisfy; a single sub-file therefore costs 28 bytes.
        var bytes = Build(FakeUnityFs(16));
        var indexOffset = (long)BitConverter.ToUInt64(bytes, 8);
        var indexLength = (long)BitConverter.ToUInt64(bytes, 16);

        Assert.Equal(4 + 1 * 16 + 8, indexLength);
        Assert.Equal(bytes.Length, indexOffset + indexLength);
    }

    [Fact]
    public void Classify_separates_ro3v_plain_and_foreign_files()
    {
        Assert.Equal(BundleKind.Ro3v, Ro3vContainer.Classify(Build(FakeUnityFs(16))));
        Assert.Equal(BundleKind.Plain, Ro3vContainer.Classify(FakeUnityFs(64)));
        // HPY\0 is the other format in RO3's VFS and is not a Unity bundle.
        Assert.Equal(BundleKind.Unknown, Ro3vContainer.Classify("HPY\0____________________"u8));
    }

    [Fact]
    public void Corrupt_back_pointer_is_rejected()
    {
        var bytes = Build(FakeUnityFs(32));
        var indexOffset = (long)BitConverter.ToUInt64(bytes, 8);
        BitConverter.GetBytes(indexOffset + 1).CopyTo(bytes, bytes.Length - 8);

        using var stream = new MemoryStream(bytes);
        var ex = Assert.Throws<UnexException>(() => Ro3vContainer.ReadIndex(stream, "synthetic"));
        Assert.Contains("back-pointer", ex.Message);
    }

    [Fact]
    public void Truncated_container_is_rejected_rather_than_read_past_the_end()
    {
        var bytes = Build(FakeUnityFs(64));
        using var stream = new MemoryStream(bytes[..^4]);
        Assert.Throws<UnexException>(() => Ro3vContainer.ReadIndex(stream, "synthetic"));
    }

    [Fact]
    public void Slice_stream_reads_only_its_own_window()
    {
        var first = FakeUnityFs(3175);
        var second = FakeUnityFs(2104);
        first[100] = 0x11;
        second[100] = 0x22;

        var path = Path.Combine(Path.GetTempPath(), $"unex-ro3v-{Guid.NewGuid():N}.bundle");
        File.WriteAllBytes(path, Build(first, second));
        try
        {
            using var fs = File.OpenRead(path);
            var slices = Ro3vContainer.ReadIndex(fs, path);
            fs.Dispose();

            using var slice = Ro3vContainer.OpenSlice(path, slices[1]);
            Assert.Equal(2104, slice.Length);

            var buffer = new byte[8];
            slice.ReadExactly(buffer);
            Assert.Equal("UnityFS\0"u8.ToArray(), buffer);

            slice.Position = 100;
            Assert.Equal(0x22, slice.ReadByte());

            // Reading past the window end stops, rather than spilling into the index.
            slice.Position = slice.Length - 2;
            var tail = new byte[16];
            Assert.Equal(2, slice.Read(tail, 0, tail.Length));
            Assert.Equal(0, slice.Read(tail, 0, tail.Length));
        }
        finally { File.Delete(path); }
    }
}
