using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using AssetsTools.NET;

namespace Unex.Core;

/// <summary>Recursive AssetTypeValueField -> JsonNode. No I/O; pure shape translation.</summary>
public static class FieldJson
{
    /// <summary>
    /// The options every field-tree writer must use. Unity data legitimately contains
    /// non-finite floats - a Mesh whose bounds are +/-Infinity is normal - and
    /// System.Text.Json refuses to write those by default, throwing
    /// <c>ArgumentException</c> mid-object. <c>AllowNamedFloatingPointLiterals</c> emits them
    /// as the JSON strings "Infinity", "-Infinity" and "NaN" instead. Both the preview path
    /// and the export path share these so the two agree byte for byte apart from indentation.
    /// </summary>
    public static readonly JsonSerializerOptions SerializerOptions = new()
    {
        NumberHandling = JsonNumberHandling.AllowNamedFloatingPointLiterals,
    };

    /// <summary><see cref="SerializerOptions"/> with indentation, for human-facing output.</summary>
    public static readonly JsonSerializerOptions IndentedSerializerOptions = new()
    {
        WriteIndented = true,
        NumberHandling = JsonNumberHandling.AllowNamedFloatingPointLiterals,
    };

    public static JsonNode? ToJson(AssetTypeValueField field)
    {
        var valueType = field.Value?.ValueType ?? AssetValueType.None;

        // 1. Array template: Unity wraps lists in a synthetic "Array" child. Collapse it.
        if (valueType == AssetValueType.None &&
            field.Children.Count == 1 &&
            field.Children[0].FieldName == "Array" &&
            (field.Children[0].Value?.ValueType ?? AssetValueType.None) == AssetValueType.Array)
            return ToJson(field.Children[0]);

        if (valueType == AssetValueType.Array)
        {
            var array = new JsonArray();
            foreach (var child in field.Children) array.Add(ToJson(child));
            return array;
        }

        // 2. Leaf value. Checked before the children test because a string field also has
        //    children (its char array) and must not serialize as an object.
        switch (valueType)
        {
            case AssetValueType.String:
                return JsonValue.Create(field.AsString ?? "");
            case AssetValueType.Bool:
                return JsonValue.Create(field.AsBool);
            case AssetValueType.Int8:
            case AssetValueType.UInt8:
            case AssetValueType.Int16:
            case AssetValueType.UInt16:
            case AssetValueType.Int32:
                return JsonValue.Create(field.AsInt);
            case AssetValueType.UInt32:
                return JsonValue.Create(field.AsLong); // widened so values > int.MaxValue stay positive
            case AssetValueType.Int64:
            case AssetValueType.UInt64:
                // If AsULong exists (confirm once via Spike/ApiDump.cs, filter
                // AssetTypeValueField), switch the UInt64 case to it. With AsLong, u64
                // values above long.MaxValue render negative. No such field is known in
                // V Rising's data, so this is documented rather than worked around.
                return JsonValue.Create(field.AsLong);
            case AssetValueType.Float:
                return JsonValue.Create(field.AsFloat);
            case AssetValueType.Double:
                return JsonValue.Create(field.AsDouble);
            case AssetValueType.ByteArray:
                return JsonValue.Create(Convert.ToHexStringLower(field.AsByteArray ?? []));
        }

        // 3. Has children: a struct / class node.
        if (field.Children.Count > 0)
        {
            var obj = new JsonObject();
            foreach (var child in field.Children)
            {
                var key = child.FieldName;
                if (string.IsNullOrEmpty(key)) continue;
                obj[key] = ToJson(child); // duplicate field names cannot occur in a type tree
            }
            return obj;
        }

        return null;
    }
}
