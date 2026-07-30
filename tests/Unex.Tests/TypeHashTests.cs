using System.Text;
using Unex.Dots;
using Xunit;

namespace Unex.Tests;

public class TypeHashTests
{
    /// <summary>Textbook FNV-1a 64 over UTF-8 bytes - what a naive implementation would write.</summary>
    static ulong Utf8Reference(string text)
    {
        var hash = TypeHash.Fnv1A64Basis;
        foreach (var b in Encoding.UTF8.GetBytes(text))
            hash = (hash ^ b) * TypeHash.Fnv1A64Prime;
        return hash;
    }

    [Fact]
    public void Empty_string_hashes_to_the_offset_basis()
    {
        Assert.Equal(TypeHash.Fnv1A64Basis, TypeHash.FNV1A64(""));
        Assert.Equal(14695981039346656037UL, TypeHash.Fnv1A64Basis);
        Assert.Equal(1099511628211UL, TypeHash.Fnv1A64Prime);
    }

    [Fact]
    public void The_utf8_reference_matches_the_published_fnv1a64_vectors()
    {
        Assert.Equal(0xcbf29ce484222325UL, Utf8Reference(""));
        Assert.Equal(0xaf63dc4c8601ec8cUL, Utf8Reference("a"));
    }

    [Fact]
    public void Unity_feeds_two_bytes_per_utf16_char_so_it_differs_from_a_utf8_feed()
    {
        // non-ASCII: UTF-8 emits 2-3 bytes per char, Unity emits exactly 2 per UTF-16 unit
        Assert.NotEqual(Utf8Reference("Ünïty"), TypeHash.FNV1A64("Ünïty"));
        // even pure ASCII differs, because Unity still feeds the zero high byte
        Assert.NotEqual(Utf8Reference("a"), TypeHash.FNV1A64("a"));
    }

    [Fact]
    public void The_high_byte_of_each_char_contributes()
    {
        // U+0141 and U+0041 share a low byte; only the high byte distinguishes them
        Assert.NotEqual(TypeHash.FNV1A64("Ł"), TypeHash.FNV1A64("A"));
    }

    [Fact]
    public void Combine_with_no_values_is_the_identity()
    {
        Assert.Equal(TypeHash.Fnv1A64Basis, TypeHash.CombineFNV1A64(TypeHash.Fnv1A64Basis));
    }

    [Fact]
    public void Combine_is_order_sensitive()
    {
        Assert.NotEqual(
            TypeHash.CombineFNV1A64(TypeHash.Fnv1A64Basis, 1, 2),
            TypeHash.CombineFNV1A64(TypeHash.Fnv1A64Basis, 2, 1));
    }

    [Fact]
    public void The_int_overload_feeds_four_little_endian_bytes()
    {
        // Four zero bytes: identical to feeding two UTF-16 NUL chars through the string overload.
        Assert.Equal(TypeHash.FNV1A64("\0\0"), TypeHash.FNV1A64(0));
        // Byte order is load-bearing, so a byte-reversed value must not collide.
        Assert.NotEqual(TypeHash.FNV1A64(0x01020304), TypeHash.FNV1A64(0x04030201));
    }

    // ---- StableTypeHash over synthetic type descriptors --------------------------------

    static TypeDescriptor Float3() => new("Unity.Mathematics", [], "float3", "Unity.Mathematics",
        [], [new("System", [], "Single", "mscorlib", [], [])]);

    static TypeDescriptor Translation() => new("ProjectM", [], "Translation", "ProjectM",
        [], [Float3()]);

    [Fact]
    public void The_same_descriptor_always_hashes_the_same()
    {
        Assert.Equal(TypeHash.StableTypeHash(Translation()), TypeHash.StableTypeHash(Translation()));
    }

    [Fact]
    public void The_assembly_name_participates()
    {
        var other = Translation() with { AssemblyName = "Stunlock.Core" };
        Assert.NotEqual(TypeHash.StableTypeHash(Translation()), TypeHash.StableTypeHash(other));
    }

    [Fact]
    public void The_namespace_participates()
    {
        var other = Translation() with { Namespace = "Unity.Transforms" };
        Assert.NotEqual(TypeHash.StableTypeHash(Translation()), TypeHash.StableTypeHash(other));
    }

    [Fact]
    public void Field_types_participate_but_field_names_do_not()
    {
        var withInt = Translation() with { Fields = [new("System", [], "Int32", "mscorlib", [], [])] };
        Assert.NotEqual(TypeHash.StableTypeHash(Translation()), TypeHash.StableTypeHash(withInt));
    }

    [Fact]
    public void Generic_arguments_participate()
    {
        var open = new TypeDescriptor("ProjectM", [], "Buffer`1", "ProjectM", [], []);
        var closed = open with { GenericArguments = [Float3()] };
        Assert.NotEqual(TypeHash.StableTypeHash(open), TypeHash.StableTypeHash(closed));
    }

    [Fact]
    public void Nested_declaring_types_participate()
    {
        var nested = Translation() with { DeclaringTypeNames = ["Outer"] };
        Assert.NotEqual(TypeHash.StableTypeHash(Translation()), TypeHash.StableTypeHash(nested));
    }
}
