using AssetsTools.NET;
using Unex.Core;
using Xunit;

namespace Unex.Tests;

public class FieldJsonTests
{
    static AssetTypeValueField Leaf(string name, AssetValueType valueType, AssetTypeValue value)
    {
        var field = new AssetTypeValueField();
        field.Read(value, new AssetTypeTemplateField { Name = name, Type = "float", ValueType = valueType }, []);
        return field;
    }

    /// <summary>Mesh bounds legitimately carry +/-Infinity, so a struct of them must serialize.</summary>
    static AssetTypeValueField NonFiniteStruct()
    {
        var parent = new AssetTypeValueField();
        parent.Read(
            new AssetTypeValue(AssetValueType.None, null!),
            new AssetTypeTemplateField { Name = "m_Extent", Type = "Vector3", ValueType = AssetValueType.None },
            [
                Leaf("x", AssetValueType.Float, new AssetTypeValue(float.PositiveInfinity)),
                Leaf("y", AssetValueType.Float, new AssetTypeValue(float.NegativeInfinity)),
                Leaf("z", AssetValueType.Float, new AssetTypeValue(float.NaN)),
            ]);
        return parent;
    }

    [Fact]
    public void Non_finite_floats_serialize_as_named_literals_on_the_export_path()
    {
        var json = FieldJson.ToJson(NonFiniteStruct())!.ToJsonString(FieldJson.SerializerOptions);

        Assert.Contains("\"x\":\"Infinity\"", json);
        Assert.Contains("\"y\":\"-Infinity\"", json);
        Assert.Contains("\"z\":\"NaN\"", json);
    }

    [Fact]
    public void Non_finite_floats_serialize_as_named_literals_on_the_preview_path()
    {
        var json = FieldJson.ToJson(NonFiniteStruct())!
            .ToJsonString(FieldJson.IndentedSerializerOptions);

        Assert.Contains("\"Infinity\"", json);
        Assert.Contains("\"-Infinity\"", json);
        Assert.Contains("\"NaN\"", json);
        Assert.Contains('\n', json); // still the indented variant
    }

    /// <summary>
    /// The defect this fix exists for: with the default options System.Text.Json aborts the
    /// whole object. 70 of 8,855 objects failed this way during the Task 10 export.
    /// </summary>
    [Fact]
    public void The_default_serializer_options_still_refuse_non_finite_floats()
    {
        var node = FieldJson.ToJson(NonFiniteStruct())!;
        var ex = Assert.Throws<ArgumentException>(() => node.ToJsonString());
        Assert.Contains("infinity", ex.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Finite_floats_are_unaffected()
    {
        var field = Leaf("x", AssetValueType.Float, new AssetTypeValue(1.5f));
        Assert.Equal("1.5", FieldJson.ToJson(field)!.ToJsonString(FieldJson.SerializerOptions));
    }
}
