using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEngine;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;

// Quality levels, texture compression and Android settings for phones.
public static class MobileSettings
{
    struct T
    {
        public string level, asset; public int msaa, shadowMap, cascades, lights; public float shadowDistance, lodBias; public bool softShadows, hdr, normalBlend;
        public float pixelError, basemap, grassDensity, grassDistance; public int mipLimit, aniso; public string from;
    }

    static readonly T[] Tiers =
    {
        new T { level = "Mobile", asset = "Assets/Settings/Mobile_RPAsset.asset", msaa = 2, shadowMap = 1024, cascades = 1, lights = 3, shadowDistance = 45, lodBias = 1f, hdr = true, pixelError = 8, basemap = 200, grassDensity = 0.7f, grassDistance = 55, mipLimit = 0, aniso = 1 },
        new T { level = "Mobile Low", asset = "Assets/Settings/Mobile_Low_RPAsset.asset", msaa = 2, shadowMap = 512, cascades = 1, lights = 2, shadowDistance = 22, lodBias = 0.7f, hdr = false, pixelError = 14, basemap = 70, grassDensity = 0.35f, grassDistance = 32, mipLimit = 0, aniso = 1 },
        new T { level = "Mobile High", asset = "Assets/Settings/Mobile_High_RPAsset.asset", msaa = 4, shadowMap = 2048, cascades = 2, lights = 4, shadowDistance = 80, lodBias = 1.4f, softShadows = true, hdr = true, pixelError = 5, basemap = 500, grassDensity = 1f, grassDistance = 80, mipLimit = 0, aniso = 1 },
    };

    [MenuItem("Tools/Mobile/5 Apply Quality Levels And Android Settings")]
    public static void Apply()
    {
        var log = new StringBuilder(); var qs = new SerializedObject(AssetDatabase.LoadAllAssetsAtPath("ProjectSettings/QualitySettings.asset")[0]); var levels = qs.FindProperty("m_QualitySettings");
        int Find(string n) { for (int i = 0; i < levels.arraySize; i++) if (levels.GetArrayElementAtIndex(i).FindPropertyRelative("name").stringValue == n) return i; return -1; }
        foreach (var t in Tiers)
        {
            if (!File.Exists(t.asset)) AssetDatabase.CopyAsset(Tiers[0].asset, t.asset);
            var rp = AssetDatabase.LoadAssetAtPath<UniversalRenderPipelineAsset>(t.asset); var so = new SerializedObject(rp);
            void I(string p, int v) => so.FindProperty(p).intValue = v; void F(string p, float v) => so.FindProperty(p).floatValue = v; void B(string p, bool v) => so.FindProperty(p).boolValue = v;
            I("m_MSAA", t.msaa); I("m_MainLightShadowmapResolution", t.shadowMap); I("m_ShadowCascadeCount", t.cascades); F("m_ShadowDistance", t.shadowDistance); F("m_Cascade2Split", 0.25f); B("m_SoftShadowsSupported", t.softShadows); I("m_SoftShadowQuality", 1);
            I("m_AdditionalLightsPerObjectLimit", t.lights); B("m_SupportsHDR", t.hdr); I("m_HDRColorBufferPrecision", 0); B("m_RequireDepthTexture", false); B("m_RequireOpaqueTexture", false); B("m_UseSRPBatcher", true); I("m_ColorGradingLutSize", t.level == "Mobile Low" ? 16 : 32); B("m_ReflectionProbeBlending", false); B("m_ReflectionProbeBoxProjection", false); F("m_RenderScale", 1f); I("m_UpscalingFilter", 1);
            so.ApplyModifiedPropertiesWithoutUndo(); EditorUtility.SetDirty(rp);

            int idx = Find(t.level); if (idx < 0) { levels.InsertArrayElementAtIndex(levels.arraySize - 1); idx = levels.arraySize - 1; CopyLevel(levels.GetArrayElementAtIndex(Find("Mobile")), levels.GetArrayElementAtIndex(idx)); }
            var q = levels.GetArrayElementAtIndex(idx); SerializedProperty P(string n) => q.FindPropertyRelative(n);
            P("name").stringValue = t.level; P("customRenderPipeline").objectReferenceValue = rp; P("lodBias").floatValue = t.lodBias; P("globalTextureMipmapLimit").intValue = t.mipLimit; P("anisotropicTextures").intValue = t.aniso; P("antiAliasing").intValue = t.msaa == 1 ? 0 : t.msaa; P("vSyncCount").intValue = 0; P("skinWeights").intValue = 2;
            // Terrain: ground accuracy, texture blending distance, grass amount and distance.
            P("terrainQualityOverrides").intValue = (int)(TerrainQualityOverrides.PixelError | TerrainQualityOverrides.BasemapDistance | TerrainQualityOverrides.DetailDensity | TerrainQualityOverrides.DetailDistance);
            P("terrainPixelError").floatValue = t.pixelError; P("terrainBasemapDistance").floatValue = t.basemap; P("terrainDetailDensityScale").floatValue = t.grassDensity; P("terrainDetailDistance").floatValue = t.grassDistance;
            log.AppendLine($"{t.level} (index {idx}): {t.asset}");
        }
        var map = qs.FindProperty("m_PerPlatformDefaultQuality"); for (int i = 0; i < map.arraySize; i++) { var e = map.GetArrayElementAtIndex(i); if (e.FindPropertyRelative("first").stringValue == "Android") e.FindPropertyRelative("second").intValue = Find("Mobile"); }
        qs.ApplyModifiedPropertiesWithoutUndo();

        // Android player.
        PlayerSettings.Android.optimizedFramePacing = true;                                             // even frame spacing
        PlayerSettings.Android.targetArchitectures = AndroidArchitecture.ARM64 | AndroidArchitecture.ARMv7; // older 32-bit phones too
        PlayerSettings.SetIl2CppCodeGeneration(NamedBuildTarget.Android, Il2CppCodeGeneration.OptimizeSpeed);
        PlayerSettings.SetManagedStrippingLevel(NamedBuildTarget.Android, ManagedStrippingLevel.Low); PlayerSettings.stripEngineCode = true; PlayerSettings.bakeCollisionMeshes = true;
        EditorUserBuildSettings.androidBuildSubtarget = MobileTextureSubtarget.ASTC;
        // After a hitch, catch up at most 0.1 s of physics instead of 0.33 s, so slow phones don't spiral. Normal handling is unchanged.
        var time = new SerializedObject(AssetDatabase.LoadAllAssetsAtPath("ProjectSettings/TimeManager.asset")[0]); time.FindProperty("Maximum Allowed Timestep").floatValue = 0.1f; time.ApplyModifiedPropertiesWithoutUndo();
        AssetDatabase.SaveAssets(); File.WriteAllText("Library/MobileSettings.txt", log.ToString()); Debug.Log("[Mobile] settings applied\n" + log);
    }

    static void CopyLevel(SerializedProperty from, SerializedProperty to)
    {
        var a = from.Copy(); var end = a.GetEndProperty(); bool enter = true;
        while (a.Next(enter) && !SerializedProperty.EqualContents(a, end))
        {
            enter = false; var b = to.FindPropertyRelative(a.name); if (b == null) continue;
            switch (a.propertyType)
            {
                case SerializedPropertyType.Integer: b.intValue = a.intValue; break; case SerializedPropertyType.Boolean: b.boolValue = a.boolValue; break; case SerializedPropertyType.Float: b.floatValue = a.floatValue; break;
                case SerializedPropertyType.Enum: b.intValue = a.intValue; break; case SerializedPropertyType.ObjectReference: b.objectReferenceValue = a.objectReferenceValue; break; case SerializedPropertyType.Vector3: b.vector3Value = a.vector3Value; break;
                case SerializedPropertyType.Generic: if (a.isArray) b.arraySize = 0; break;
            }
        }
    }

    [MenuItem("Tools/Mobile/6 Compress Textures For Android")]
    public static void CompressTextures()
    {
        var log = new StringBuilder(); var roots = EditorBuildSettings.scenes.Where(s => s.enabled).Select(s => s.path).Concat(Directory.GetFiles("Assets", "*", SearchOption.AllDirectories).Select(f => f.Replace('\\', '/')).Where(f => f.Contains("/Resources/") && !f.EndsWith(".meta"))).ToArray();
        int n = 0; AssetDatabase.StartAssetEditing();
        try
        {
            foreach (var path in AssetDatabase.GetDependencies(roots, true).Where(p => p.StartsWith("Assets/")).Distinct())
            {
                if (!(AssetImporter.GetAtPath(path) is TextureImporter ti) || path.Contains("/FarTrees_") || path.Contains("/Lattice_")) continue;
                string name = Path.GetFileNameWithoutExtension(path).ToLowerInvariant();
                bool normal = ti.textureType == TextureImporterType.NormalMap || name.Contains("normal"), sprite = ti.textureType == TextureImporterType.Sprite || path.Contains("/UI/") || path.Contains("Fonts"), sky = path.Contains("Skybox") || ti.textureShape == TextureImporterShape.TextureCube;
                bool data = new[] { "maskmap", "ambientocclusion", "displacement", "roughness", "metal", "extra", "subsurface", "height" }.Any(name.Contains) && !name.Contains("color");
                bool car = path.Contains("/Car/") || path.Contains("CarPaints");
                int max = sprite || sky ? 2048 : car && !normal && !data ? 2048 : 1024;
                var format = sprite || sky ? TextureImporterFormat.ASTC_5x5 : normal ? TextureImporterFormat.ASTC_5x5 : data ? TextureImporterFormat.ASTC_8x8 : TextureImporterFormat.ASTC_6x6;
                var a = ti.GetPlatformTextureSettings("Android"); if (a.overridden && a.maxTextureSize == Mathf.Min(max, ti.maxTextureSize) && a.format == format && (!path.Contains("/roads/") || ti.anisoLevel == 4)) continue;
                a.overridden = true; a.maxTextureSize = Mathf.Min(max, ti.maxTextureSize); a.format = format; a.compressionQuality = 50; if (path.Contains("/roads/")) ti.anisoLevel = 4; ti.SetPlatformTextureSettings(a); AssetDatabase.WriteImportSettingsIfDirty(path); AssetDatabase.ImportAsset(path); n++; log.AppendLine($"{path} -> max {a.maxTextureSize} {format}");
            }
        }
        finally { AssetDatabase.StopAssetEditing(); }
        File.WriteAllText("Library/MobileTextures.txt", n + " textures\n" + log); Debug.Log("[Mobile] textures set: " + n);
    }
}

// Leaves objects out of the build that are switched off for good in the race scenes. The scene files keep them.
class StripUnusedArt : IProcessSceneWithReport
{
    public int callbackOrder => 0;
    static readonly HashSet<string> Roots = new HashSet<string> { "Track02_Environment", "TestRoads_Track", "Ground", "F1 RaceTrack" };

    public void OnProcessScene(Scene scene, BuildReport report)
    {
        if (report == null) return; // Play mode in the Editor stays untouched
        int removed = 0, hidden = 0;
        foreach (var go in scene.GetRootGameObjects())
        {
            if (Roots.Contains(go.name) && !go.activeSelf) { Object.DestroyImmediate(go); removed++; continue; }
            if (go.name == "TestRoads_Track") for (int i = go.transform.childCount - 1; i >= 0; i--) if (!go.transform.GetChild(i).gameObject.activeSelf) { Object.DestroyImmediate(go.transform.GetChild(i).gameObject); removed++; }
            // The previous car body is hidden under the player car; only its wheel positions are still used.
            foreach (var r in go.GetComponentsInChildren<MeshRenderer>(true))
                if (!r.enabled && r.sharedMaterials.Any(m => m != null && m.shader.name.Contains("glTF"))) { var f = r.GetComponent<MeshFilter>(); Object.DestroyImmediate(r); if (f != null) Object.DestroyImmediate(f); hidden++; }
        }
        if (removed + hidden > 0) Debug.Log($"[Mobile] {scene.name}: left {removed} unused objects and {hidden} hidden car parts out of the build");
    }
}
