using UnityEditor;
using UnityEngine;

/// Import rules for everything under Assets/Levels/Zone1/Models: baked static MeshRenderer meshes with
/// Read/Write disabled, no generated colliders, material slots kept so Upper has 2 submeshes; instances override with URP Lit.
public class Zone1ModelPostprocessor : AssetPostprocessor
{
    const string Root = "Assets/Levels/Zone1/Models/";

    void OnPreprocessModel()
    {
        if (!assetPath.StartsWith(Root)) return;
        var mi = (ModelImporter)assetImporter;
        mi.isReadable = false;
        mi.addCollider = false;
        mi.importCameras = false;
        mi.importLights = false;
        mi.importBlendShapes = false;
        mi.importVisibility = false;
        mi.generateSecondaryUV = false;
        mi.animationType = ModelImporterAnimationType.None;
        mi.importAnimation = false;
        mi.materialImportMode = ModelImporterMaterialImportMode.ImportStandard;
        mi.materialLocation = ModelImporterMaterialLocation.InPrefab;
        mi.meshCompression = ModelImporterMeshCompression.Off;
        mi.optimizeMeshPolygons = true;
        mi.optimizeMeshVertices = true;
        mi.weldVertices = true;
        mi.globalScale = 1f;
        mi.useFileScale = true;
    }

    void OnPreprocessTexture()
    {
        if (!assetPath.StartsWith("Assets/Levels/Zone1/Textures/")) return;
        var ti = (TextureImporter)assetImporter;
        string n = System.IO.Path.GetFileNameWithoutExtension(assetPath);
        if (n.EndsWith("_Normal")) ti.textureType = TextureImporterType.NormalMap;
        else { ti.textureType = TextureImporterType.Default; ti.sRGBTexture = !n.EndsWith("_MetSmoothAO"); }
        ti.alphaSource = n.EndsWith("_MetSmoothAO") ? TextureImporterAlphaSource.FromInput : TextureImporterAlphaSource.None;
        ti.isReadable = false;
        ti.mipmapEnabled = true;
        ti.filterMode = FilterMode.Trilinear;
        ti.anisoLevel = 8;
        ti.wrapMode = TextureWrapMode.Repeat;
        ti.maxTextureSize = 512;
        ti.textureCompression = TextureImporterCompression.CompressedHQ;
    }
}
