using AssetsTools.NET;
using AssetsTools.NET.Extra;
using AssetsTools.NET.Texture;

namespace Unex.Core;

public sealed record TextureInfo(
    string Name, int Width, int Height, string Format, int RawBytes, long PngBytes, string OutPath);

public static class TextureExport
{
    public static bool IsTextureType(string typeName) =>
        typeName is "Texture2D" or "Sprite" or "Cubemap";

    /// <summary>
    /// Core writer, used both by preview-texture and by the streaming export (Task 10), which
    /// already holds an open bundle and must not re-open it per object.
    /// </summary>
    public static TextureInfo WritePng(
        AssetsManager am, AssetsFileInstance inst, AssetFileInfo info,
        BundleFileInstance? bundle, string outPath, string label)
    {
        var baseField = am.GetBaseField(inst, info)
            ?? throw new UnexException($"{label}: no type template for class {info.TypeId}");

        // Sprites do not own pixels; hop to the Texture2D in m_RD.texture.
        if (UnityVfs.TypeName(info.TypeId) == "Sprite")
        {
            var pathIdField = baseField["m_RD"]["texture"]["m_PathID"];
            if (pathIdField == null || pathIdField.IsDummy)
                throw new UnexException($"{label}: Sprite has no m_RD.texture PPtr");
            var texturePathId = pathIdField.AsLong;
            if (texturePathId == 0)
                throw new UnexException($"{label}: Sprite's m_RD.texture is null");
            var textureInfo = inst.file.Metadata.GetAssetInfo(texturePathId)
                ?? throw new UnexException(
                    $"{label}: Sprite references texture pathId {texturePathId}, which is not in " +
                    $"the same file (cross-file sprite atlases are not supported)");
            baseField = am.GetBaseField(inst, textureInfo)
                ?? throw new UnexException($"{label}: no type template for the backing Texture2D");
        }

        var texture = TextureFile.ReadTextureFile(baseField);
        var format = ((TextureFormat)texture.m_TextureFormat).ToString();

        // m_StreamData is a struct - `?.` will not compile here.
        if (!string.IsNullOrEmpty(texture.m_StreamData.path))
        {
            if (bundle is null)
            {
                // Classic serialized files stream from a sibling .resS, which FillPictureData
                // resolves itself; only bundle-hosted textures need the explicit hand-off.
            }
            else
            {
                texture.SetPictureDataFromBundle(bundle);
            }
        }

        var data = texture.FillPictureData(inst);
        if (data is null || data.Length == 0)
            throw new UnexException(
                $"{label}: 0 raw pixel bytes (format {format}, streamData path " +
                $"'{texture.m_StreamData.path}'). For a bundle-hosted texture this means " +
                "SetPictureDataFromBundle was not called; for a classic file it means the " +
                "sibling .resS is missing.");

        var fullOut = Path.GetFullPath(outPath);
        Directory.CreateDirectory(Path.GetDirectoryName(fullOut)!);
        if (!texture.DecodeTextureImage(data, fullOut, ImageExportType.Png, 100))
            throw new UnexException($"{label}: decode failed for texture format {format}");

        var pngBytes = File.Exists(fullOut) ? new FileInfo(fullOut).Length : 0;
        if (pngBytes == 0)
            throw new UnexException(
                $"{label}: wrote a 0-byte PNG from {data.Length} raw bytes (format {format})");

        return new TextureInfo(
            texture.m_Name ?? "", texture.m_Width, texture.m_Height, format,
            data.Length, pngBytes, fullOut);
    }

    public static TextureInfo SavePng(UnityProvider p, VfsEntry entry, string outPath)
    {
        if (!IsTextureType(entry.TypeName))
            throw new UnexException(
                $"{entry.VfsPath} is a {entry.TypeName}; preview-texture handles " +
                "Texture2D, Sprite and Cubemap.");

        return AssetOps.WithLoadedBundle(p, entry,
            (inst, info, bundle) =>
                WritePng(p.Manager, inst, info, bundle, outPath, entry.VfsPath));
    }
}
