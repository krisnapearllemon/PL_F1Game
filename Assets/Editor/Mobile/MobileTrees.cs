using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

// Trees near the car stay real 3D trees (starting one detail level lower); all others become camera-facing cards in a few chunks.
public static class MobileTrees
{
    const string Dir = MobileOptimizer.OutDir + "/Trees", RootName = "Track02_FarTrees", OriginalsFile = Dir + "/original_prefabs.txt", GrassFile = Dir + "/original_grass.txt";
    const int Views = 8, Cell = 256; const float ChunkSize = 250f; public const float RealTreeDistance = 90f;

    [MenuItem("Tools/Mobile/4 Optimize Trees (China track)")]
    public static void Build()
    {
        if (EditorApplication.isPlayingOrWillChangePlaymode || !EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
        var scene = EditorSceneManager.OpenScene("Assets/Scenes/ClientDemo_Akash_Scene.unity", OpenSceneMode.Single); Directory.CreateDirectory(Dir); AssetDatabase.Refresh();
        var terrain = scene.GetRootGameObjects().SelectMany(g => g.GetComponentsInChildren<Terrain>()).First(); var td = terrain.terrainData;
        var old = scene.GetRootGameObjects().FirstOrDefault(g => g.name == RootName); if (old != null) Object.DestroyImmediate(old);

        // Remember the original prefabs so everything can be put back.
        var protos = td.treePrototypes;
        if (!File.Exists(OriginalsFile)) File.WriteAllLines(OriginalsFile, protos.Select(p => AssetDatabase.GetAssetPath(p.prefab)));
        var originals = File.ReadAllLines(OriginalsFile).Select(AssetDatabase.LoadAssetAtPath<GameObject>).ToArray();

        var sizes = new Vector2[originals.Length]; var atlas = Capture(originals, sizes);
        var mat = AssetDatabase.LoadAssetAtPath<Material>(Dir + "/FarTrees.mat"); if (mat == null) { mat = new Material(Shader.Find("F1/TreeBillboard")); AssetDatabase.CreateAsset(mat, Dir + "/FarTrees.mat"); }
        mat.SetTexture("_MainTex", atlas); mat.SetFloat("_Types", originals.Length); EditorUtility.SetDirty(mat);

        for (int i = 0; i < protos.Length; i++) protos[i].prefab = NearPrefab(originals[i]);
        td.treePrototypes = protos; td.RefreshPrototypes(); EditorUtility.SetDirty(td);

        // Grass tufts: same shape and shader, about a fifth of the triangles.
        var details = td.detailPrototypes; if (!File.Exists(GrassFile)) File.WriteAllLines(GrassFile, details.Select(d => AssetDatabase.GetAssetPath(d.prototype))); var grass = File.ReadAllLines(GrassFile); string grassLog = "";
        for (int i = 0; i < details.Length; i++)
        {
            var src = AssetDatabase.LoadAssetAtPath<GameObject>(grass[i]); var f = src ? src.GetComponent<MeshFilter>() : null; if (f == null) continue;
            var go = Object.Instantiate(src); go.name = src.name + "_Mobile"; var light = MobileOptimizer.Lighter(f.sharedMesh, 0.006f, Mathf.Max(60, (int)(f.sharedMesh.GetIndexCount(0) / 3 / 5)), $"{Dir}/{src.name}_Mobile.asset"); go.GetComponent<MeshFilter>().sharedMesh = light;
            details[i].prototype = PrefabUtility.SaveAsPrefabAsset(go, $"{Dir}/{src.name}_Mobile.prefab"); Object.DestroyImmediate(go); grassLog += $"\n{src.name}: {f.sharedMesh.GetIndexCount(0) / 3} -> {light.GetIndexCount(0) / 3}";
        }
        td.detailPrototypes = details; EditorUtility.SetDirty(td);

        var root = new GameObject(RootName); root.AddComponent<TreeBillboards>().terrain = terrain; terrain.treeDistance = 500f; terrain.drawInstanced = true; int chunks = 0;
        foreach (var g in td.treeInstances.Select(t => (t, p: Vector3.Scale(t.position, td.size) + terrain.transform.position)).GroupBy(x => (Mathf.FloorToInt(x.p.x / ChunkSize), Mathf.FloorToInt(x.p.z / ChunkSize))))
        {
            var pos = new List<Vector3>(); var corner = new List<Vector2>(); var size = new List<Vector4>(); var tri = new List<int>(); var b = new Bounds(g.First().p, Vector3.zero);
            foreach (var (t, p) in g)
            {
                int k = pos.Count; var s = sizes[t.prototypeIndex]; var v = new Vector4(s.x * t.widthScale, s.y * t.heightScale, t.prototypeIndex, RealTreeDistance * Mathf.Max(t.widthScale, t.heightScale)); b.Encapsulate(new Bounds(p + Vector3.up * v.y / 2, new Vector3(v.x, v.y, v.x)));
                for (int c = 0; c < 4; c++) { pos.Add(p); corner.Add(new Vector2((c & 1) - 0.5f, c >> 1)); size.Add(v); }
                tri.AddRange(new[] { k, k + 2, k + 1, k + 1, k + 2, k + 3 });
            }
            var mesh = new Mesh { name = $"FarTrees {g.Key.Item1},{g.Key.Item2}" }; mesh.SetVertices(pos); mesh.SetUVs(0, corner); mesh.SetUVs(1, size); mesh.SetTriangles(tri, 0); mesh.bounds = b;
            string path = $"{Dir}/FarTrees_{g.Key.Item1}_{g.Key.Item2}.asset"; AssetDatabase.DeleteAsset(path); AssetDatabase.CreateAsset(mesh, path);
            var go = new GameObject(mesh.name); go.transform.SetParent(root.transform, false); go.AddComponent<MeshFilter>().sharedMesh = mesh; var r = go.AddComponent<MeshRenderer>(); r.sharedMaterial = mat;
            r.shadowCastingMode = ShadowCastingMode.Off; r.receiveShadows = false; r.lightProbeUsage = LightProbeUsage.Off; r.reflectionProbeUsage = ReflectionProbeUsage.Off; chunks++;
        }
        EditorSceneManager.MarkSceneDirty(scene); EditorSceneManager.SaveScene(scene); AssetDatabase.SaveAssets();
        string log = $"{td.treeInstanceCount} trees in {chunks} chunks, sizes {string.Join(" ", sizes)}{grassLog}"; File.WriteAllText("Library/MobileTrees.txt", log); Debug.Log("[Mobile] " + log);
    }

    public static void Restore(UnityEngine.SceneManagement.Scene scene)
    {
        var root = scene.GetRootGameObjects().FirstOrDefault(g => g.name == RootName); if (root == null) return;
        var terrain = root.GetComponent<TreeBillboards>().terrain; var protos = terrain.terrainData.treePrototypes; var paths = File.ReadAllLines(OriginalsFile);
        for (int i = 0; i < protos.Length; i++) protos[i].prefab = AssetDatabase.LoadAssetAtPath<GameObject>(paths[i]);
        terrain.terrainData.treePrototypes = protos; terrain.terrainData.RefreshPrototypes(); terrain.treeDistance = 5000f;
        var details = terrain.terrainData.detailPrototypes; var grass = File.ReadAllLines(GrassFile); for (int i = 0; i < details.Length; i++) details[i].prototype = AssetDatabase.LoadAssetAtPath<GameObject>(grass[i]); terrain.terrainData.detailPrototypes = details; Object.DestroyImmediate(root);
    }

    // The original tree without its heaviest level and without its own far card; collider and materials unchanged.
    static GameObject NearPrefab(GameObject original)
    {
        var go = Object.Instantiate(original); go.name = original.name + "_Mobile";
        var lg = go.GetComponent<LODGroup>(); var l = lg.GetLODs();
        if (l.Length >= 4)
        {
            foreach (var r in l[0].renderers.Concat(l[3].renderers)) if (r != null) Object.DestroyImmediate(r.gameObject);
            lg.SetLODs(new[] { new LOD(HeightAt(lg.size, 32f), l[1].renderers), new LOD(HeightAt(lg.size, RealTreeDistance), l[2].renderers) });
        }
        var saved = PrefabUtility.SaveAsPrefabAsset(go, $"{Dir}/{go.name}.prefab"); Object.DestroyImmediate(go); return saved;
    }

    static float HeightAt(float size, float distance) => size / (2f * distance * Mathf.Tan(30f * Mathf.Deg2Rad)); // at a 60 degree view

    static Texture2D Capture(GameObject[] prefabs, Vector2[] sizes)
    {
        const int layer = 31; int w = Views * Cell, h = prefabs.Length * Cell; var result = new Color[w * h]; var origin = new Vector3(0, 5000, 0);
        var camGo = new GameObject("capture"); var cam = camGo.AddComponent<Camera>(); cam.cullingMask = 1 << layer; cam.orthographic = true; cam.allowHDR = false; cam.allowMSAA = true; cam.nearClipPlane = 0.1f; cam.farClipPlane = 200f; cam.clearFlags = CameraClearFlags.SolidColor; cam.enabled = false;
        var data = cam.GetUniversalAdditionalCameraData(); data.renderPostProcessing = false; data.renderShadows = false;
        const int SS = 2; var rt = new RenderTexture(Cell * SS, Cell * SS, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB); cam.targetTexture = rt; var shot = new Texture2D(rt.width, rt.height, TextureFormat.RGBA32, false);
        float bias = QualitySettings.lodBias; QualitySettings.lodBias = 1000f;
        try
        {
            for (int p = 0; p < prefabs.Length; p++)
            {
                var tree = Object.Instantiate(prefabs[p], origin, Quaternion.identity); foreach (var t in tree.GetComponentsInChildren<Transform>()) t.gameObject.layer = layer;
                var b = tree.GetComponent<LODGroup>().GetLODs()[0].renderers[0].bounds; float half = Mathf.Max(Mathf.Abs(b.min.x), Mathf.Abs(b.max.x), Mathf.Abs(b.min.z), Mathf.Abs(b.max.z)), height = b.max.y - origin.y;
                sizes[p] = new Vector2(half * 2, height); cam.orthographicSize = height / 2; cam.aspect = half * 2 / height;
                for (int v = 0; v < Views; v++)
                {
                    float a = v * Mathf.PI * 2 / Views; var dir = new Vector3(Mathf.Sin(a), 0, Mathf.Cos(a)); var c = origin + Vector3.up * height / 2; cam.transform.SetPositionAndRotation(c + dir * 100f, Quaternion.LookRotation(-dir));
                    Color[] Shoot(Color bg) { cam.backgroundColor = bg; cam.Render(); RenderTexture.active = rt; shot.ReadPixels(new Rect(0, 0, rt.width, rt.height), 0, 0); RenderTexture.active = null; return shot.GetPixels(); }
                    var black = Shoot(Color.black); var white = Shoot(Color.white); var sum = Vector3.zero; float n = 0;
                    for (int y = 0; y < Cell; y++) for (int x = 0; x < Cell; x++)
                    {
                        Color o = Color.clear;
                        for (int s = 0; s < SS * SS; s++) { int i = (y * SS + s / SS) * rt.width + x * SS + s % SS; float al = Mathf.Clamp01(1 - (white[i].g - black[i].g)); o += new Color(black[i].r, black[i].g, black[i].b, 0) ; o.a += al; }
                        if (o.a > 0.01f) { sum += new Vector3(o.r, o.g, o.b); n += o.a; o = new Color(o.r / o.a, o.g / o.a, o.b / o.a, o.a / (SS * SS)); } else o = Color.clear;
                        result[(p * Cell + y) * w + v * Cell + x] = o;
                    }
                    sum /= Mathf.Max(1, n); // empty texels take the tree's average colour so edges don't darken
                    for (int y = 0; y < Cell; y++) for (int x = 0; x < Cell; x++) { int i = (p * Cell + y) * w + v * Cell + x; if (result[i].a <= 0.01f) result[i] = new Color(sum.x, sum.y, sum.z, 0); if (x == 0 || x == Cell - 1 || y == Cell - 1) result[i].a = 0; }
                }
                Object.DestroyImmediate(tree);
            }
        }
        finally { QualitySettings.lodBias = bias; cam.targetTexture = null; Object.DestroyImmediate(camGo); Object.DestroyImmediate(rt); }
        var tex = new Texture2D(w, h, TextureFormat.RGBA32, false); tex.SetPixels(result); string path = Dir + "/FarTrees_Atlas.png"; File.WriteAllBytes(path, tex.EncodeToPNG()); AssetDatabase.ImportAsset(path);
        var ti = (TextureImporter)AssetImporter.GetAtPath(path); ti.alphaIsTransparency = false; ti.alphaSource = TextureImporterAlphaSource.FromInput; ti.npotScale = TextureImporterNPOTScale.None; ti.wrapMode = TextureWrapMode.Clamp; ti.mipmapEnabled = true; ti.mipMapsPreserveCoverage = true; ti.alphaTestReferenceValue = 0.4f; ti.maxTextureSize = 2048;
        ti.SetPlatformTextureSettings(new TextureImporterPlatformSettings { name = "Android", overridden = true, maxTextureSize = 2048, format = TextureImporterFormat.ASTC_5x5 }); ti.SaveAndReimport();
        return AssetDatabase.LoadAssetAtPath<Texture2D>(path);
    }
}
