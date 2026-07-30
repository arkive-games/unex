using Unex.Core;
using Xunit;

namespace Unex.Tests;

public class ClassDatabaseTests
{
    [Fact]
    public void Cache_path_sits_next_to_the_executable()
    {
        var path = ClassDatabase.CachePath();
        Assert.Contains(".unex-cache", path);
        Assert.EndsWith("lz4.tpk", path);
    }

    [Fact]
    public void Sha256_of_known_bytes_is_lowercase_hex()
    {
        var hash = ClassDatabase.Sha256Hex("abc"u8.ToArray());
        Assert.Equal("ba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ad", hash);
    }

    [Fact]
    public void Brotli_tpk_is_rejected_with_an_actionable_message()
    {
        var ex = Assert.Throws<UnexException>(() => ClassDatabase.EnsureNotBrotli("brotli_file.tpk"));
        Assert.Contains("Brotli", ex.Message);
        Assert.Contains("lz4", ex.Message);
    }

    [Fact]
    public void Non_brotli_names_pass_the_check()
    {
        ClassDatabase.EnsureNotBrotli("lz4.tpk");
        ClassDatabase.EnsureNotBrotli("uncompressed.tpk");
    }
}
