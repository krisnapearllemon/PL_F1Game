using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using Unity.Collections;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;

// Builds phone-friendly versions of the heavy art. Originals are never edited: everything new goes to Assets/MobileOptimized
// and the scenes point at it. "Restore Original Art" puts the originals back.
//   1 Track scenery: thousands of small pieces -> a few hundred chunks, simplified, with levels of detail
//   2 Player car: same parts and materials, lighter meshes
//   3 AI cars: 230 parts -> 5 meshes, compressed textures, levels of detail
public static class MobileOptimizer
{
    public const string OutDir = "Assets/MobileOptimized";
    public const string EnvName = "Track02_Environment", OptimizedName = "Track02_Optimized";
    const string ChinaScene = "Assets/Scenes/ClientDemo_Akash_Scene.unity", RussiaScene = "Assets/Scenes/ClientDemo_OriginalTrack_Scene.unity", PreGameScene = "Assets/PreGame/Scenes/F1PreGameScene.unity";
    const string PlayerModel = "Assets/Basemodels/Car/BASECARPROT01.prefab";
    const string AiPrefab = "Assets/Prefabs/AI_F1_Body.prefab", AiMobilePrefab = OutDir + "/Cars/AI_F1_Body_Mobile.prefab";
    static readonly ParallelOptions Threads = new ParallelOptions { MaxDegreeOfParallelism = Mathf.Max(1, SystemInfo.processorCount / 2) };

    static StringBuilder _log;
    static void Begin() { _log = new StringBuilder(); }
    static void End(string file) { File.WriteAllText("Library/" + file, _log.ToString()); Debug.Log("[Mobile] " + file + " done\n" + _log); }
    static bool Ready()
    {
        if (EditorApplication.isPlayingOrWillChangePlaymode) { Debug.LogWarning("Stop Play mode first."); return false; }
        return EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo();
    }

    // ================================================================= 1 track scenery
    class Level { public float error; public int floor, cap; public float ratio; }
    class Kind { public string name; public Level[] levels; public float[] distance; public bool shadows; public float cell; }

    // distance: how far (m, at quality "Medium") each level is used; past the last one the chunk isn't drawn.
    static readonly Kind Kerb = new Kind { name = "Kerb", cell = 100, distance = new[] { 110f, 420f }, levels = new[] { new Level { error = 0.008f, floor = 8, cap = 48 }, new Level { error = 0.05f, floor = 4, cap = 14 } } };
    static readonly Kind Barrier = new Kind { name = "Barrier", cell = 100, shadows = true, distance = new[] { 120f, 280f, 900f }, levels = new[] { new Level { error = 0.01f, floor = 12, cap = 200 }, new Level { error = 0.04f, floor = 8, cap = 70 }, new Level { error = 0.12f, floor = 4, cap = 26 } } };
    static readonly Kind Structure = new Kind { name = "Structure", cell = 140, shadows = true, distance = new[] { 130f, 340f, 2500f }, levels = new[] { new Level { error = 0.004f, floor = 12, cap = 300, ratio = 1f }, new Level { error = 0.02f, floor = 12, cap = 100, ratio = 0.15f }, new Level { error = 0.2f, floor = 8, cap = 30, ratio = 0.05f } } };

    static Kind KindOf(string group) => group.StartsWith("Curb") ? Kerb : group.StartsWith("Spline") ? Barrier : Structure;

    [MenuItem("Tools/Mobile/1 Optimize Track Scenery (China track)")]
    public static void OptimizeScenery()
    {
        if (!Ready()) return;
        Begin(); var timer = System.Diagnostics.Stopwatch.StartNew();
        var scene = EditorSceneManager.OpenScene(ChinaScene, OpenSceneMode.Single);
        var env = scene.GetRootGameObjects().First(g => g.name == EnvName);
        var old = scene.GetRootGameObjects().FirstOrDefault(g => g.name == OptimizedName);
        if (old != null) Object.DestroyImmediate(old);
        env.SetActive(true);
        AssetDatabase.DeleteAsset(OutDir + "/Track"); Directory.CreateDirectory(OutDir + "/Track/Materials"); AssetDatabase.Refresh();

        // Roads keep their objects and colliders exactly as they are.
        var root = new GameObject(OptimizedName);
        var road = env.transform.Find("Road Network");
        var roadCopy = Object.Instantiate(road.gameObject, road.position, road.rotation, root.transform); roadCopy.name = road.name;

        // Every unique mesh is simplified once per level, at the size it has in the scene.
        var pieces = new List<(MeshRenderer r, Mesh mesh, Kind kind, Transform group)>();
        foreach (Transform group in env.transform)
        {
            if (group == road || !group.gameObject.activeSelf) continue;
            foreach (var r in group.GetComponentsInChildren<MeshRenderer>())
            {
                var f = r.GetComponent<MeshFilter>();
                if (r.enabled && f != null && f.sharedMesh != null) pieces.Add((r, f.sharedMesh, KindOf(group.name), group));
            }
        }
        var jobs = pieces.GroupBy(p => (p.mesh, p.kind)).Select(g => (g.Key.mesh, g.Key.kind, scale: Abs(g.First().r.transform.lossyScale), src: Read(g.Key.mesh))).OrderByDescending(j => j.src.Triangles).ToArray();
        // Flat wire lattices become one textured panel per piece.
        var panels = new Dictionary<Mesh, Panel>(); for (int i = 0; i < jobs.Length; i++) { var j = jobs[i]; if (j.kind != Barrier) continue; var panel = Panel.Extract(j.src, j.scale, out var rest); if (panel != null) { panels[j.mesh] = panel; jobs[i] = (j.mesh, j.kind, j.scale, rest); } }
        var simplified = new System.Collections.Concurrent.ConcurrentDictionary<(Mesh, Kind), MeshSoup[]>();
        Parallel.ForEach(jobs, Threads, j =>
        {
            var levels = new MeshSoup[j.kind.levels.Length]; var s = Scaled(j.src, j.scale); int full = s.Triangles;
            for (int i = 0; i < levels.Length; i++) { var l = j.kind.levels[i]; s = MeshDecimator.Decimate(s, l.error, l.floor, Mathf.Max(l.cap, (int)(full * l.ratio))); levels[i] = Scaled(s, new Vector3(1 / j.scale.x, 1 / j.scale.y, 1 / j.scale.z)); }
            simplified[(j.mesh, j.kind)] = levels;
        });
        foreach (var j in jobs.Take(24)) _log.AppendLine($"    {j.mesh.name}: {j.src.Triangles} -> {string.Join(" / ", simplified[(j.mesh, j.kind)].Select(l => l.Triangles))}");
        _log.AppendLine($"{pieces.Count} pieces, {jobs.Length} unique meshes, simplified in {timer.Elapsed.TotalSeconds:0}s");

        var mats = new MaterialSet(OutDir + "/Track/Materials"); int chunks = 0, renderers = 0; var totals = new long[3]; long before = 0; var byKind = new Dictionary<(string, int), (long, long)>();
        // Railings and kerbs are grouped by area. Structures are grouped by object, so identical stands share one set of meshes.
        var cells = pieces.GroupBy(p => { var c = p.r.bounds.center; return p.kind == Structure ? (p.kind, 0, 0, p.group) : (p.kind, x: Mathf.FloorToInt(c.x / p.kind.cell), z: Mathf.FloorToInt(c.z / p.kind.cell), (Transform)null); }).ToArray();
        var shared3 = new Dictionary<string, List<(Mesh mesh, Material mat)>[]>(); int reused = 0;
        AssetDatabase.StartAssetEditing();
        try
        {
            foreach (var cell in cells)
            {
                var kind = cell.Key.kind; var bounds = cell.First().r.bounds; foreach (var p in cell) bounds.Encapsulate(p.r.bounds);
                var own = cell.Key.Item4; string id = own != null ? own.name.Replace('/', '_') : $"{cell.Key.Item2}_{cell.Key.Item3}"; string signature = null;
                var go = new GameObject($"{kind.name} {id}"); go.transform.SetParent(root.transform, false); go.transform.position = bounds.center;
                var center = Vector3.zero; float unit = 1f; var toChunk = Matrix4x4.Translate(-bounds.center);
                if (own != null)
                {
                    go.transform.SetPositionAndRotation(own.position, own.rotation); go.transform.localScale = own.lossyScale; toChunk = go.transform.worldToLocalMatrix; center = go.transform.InverseTransformPoint(bounds.center);
                    var ls = Abs(own.lossyScale); unit = Mathf.Max(ls.x, ls.y, ls.z); var sig = new StringBuilder(ls.ToString("F2"));
                    foreach (var p in cell) { var m = toChunk * p.r.transform.localToWorldMatrix; sig.Append(p.mesh.GetInstanceID()); foreach (var sm in p.r.sharedMaterials) sig.Append(sm ? sm.GetInstanceID() : 0); for (int q = 0; q < 12; q++) sig.Append((m[q / 4, q % 4] * unit).ToString("F1")); }
                    signature = sig.ToString();
                }
                bool known = signature != null && shared3.ContainsKey(signature); if (known) reused++;
                var built = known ? shared3[signature] : new List<(Mesh, Material)>[kind.levels.Length]; if (signature != null) shared3[signature] = built;
                var lods = new LOD[kind.levels.Length];
                for (int l = 0; l < lods.Length; l++)
                {
                    var list = new List<Renderer>(); var b = new Dictionary<Material, Builder>();
                    if (!known) foreach (var p in cell)
                    {
                        var src = simplified[(p.mesh, kind)][l]; if (l == 0) before += Count(p.mesh);
                        var shared = p.r.sharedMaterials; var m = toChunk * p.r.transform.localToWorldMatrix;
                        foreach (int sub in src.sub.Distinct())
                        {
                            var mat = mats.Get(shared[Mathf.Min(sub, shared.Length - 1)]); if (mat == null) continue;
                            if (!b.TryGetValue(mat, out var builder)) b[mat] = builder = new Builder();
                            builder.Add(src, sub, m);
                        }
                    }
                    foreach (var p in cell)
                        if (panels.TryGetValue(p.mesh, out var panel))
                        {
                            var mat = panel.MaterialFor(p.r.sharedMaterial, OutDir + "/Track/Materials"); if (!b.TryGetValue(mat, out var builder)) b[mat] = builder = new Builder();
                            var soup = panel.Soup(p.r.transform); builder.Add(soup, 0, toChunk * p.r.transform.localToWorldMatrix);
                        }
                    if (!known)
                    {
                        built[l] = new List<(Mesh, Material)>();
                        foreach (var kv in b)
                        {
                            var mesh = kv.Value.ToMesh($"{go.name} L{l} {kv.Key.name}"); totals[l] += kv.Value.Triangles; var bk = (kind.name, l); byKind.TryGetValue(bk, out var bv); byKind[bk] = (bv.Item1 + kv.Value.Triangles, bv.Item2 + mesh.vertexCount);
                            built[l].Add((SaveMesh(mesh, $"{OutDir}/Track/{kind.name}_{id}_L{l}_{kv.Key.name}.asset"), kv.Key));
                        }
                    }
                    foreach (var (mesh, mat) in built[l])
                    {
                        var c = new GameObject($"L{l} {mat.name}"); c.transform.SetParent(go.transform, false);
                        c.AddComponent<MeshFilter>().sharedMesh = mesh; var r = c.AddComponent<MeshRenderer>(); r.sharedMaterial = mat;
                        r.shadowCastingMode = kind.shadows && l == 0 && mat.renderQueue <= 2500 ? ShadowCastingMode.On : ShadowCastingMode.Off;
                        r.lightProbeUsage = LightProbeUsage.Off; r.motionVectorGenerationMode = MotionVectorGenerationMode.ForceNoMotion; list.Add(r); renderers++;
                    }
                    lods[l] = new LOD(HeightAt(kind.distance[l]), list.ToArray());
                }
                var lg = go.AddComponent<LODGroup>(); lg.SetLODs(lods); lg.localReferencePoint = center; lg.size = LodSize / unit; chunks++;
            }
        }
        finally { AssetDatabase.StopAssetEditing(); }

        env.SetActive(false);
        foreach (var t in scene.GetRootGameObjects().SelectMany(g => g.GetComponentsInChildren<Terrain>())) t.drawInstanced = true;
        EditorSceneManager.MarkSceneDirty(scene); EditorSceneManager.SaveScene(scene); AssetDatabase.SaveAssets();
        _log.AppendLine($"{chunks} chunks ({reused} reuse another's meshes), {renderers} renderers, {mats.Count} materials; stored triangles {before / 1000}k -> near {totals[0] / 1000}k, mid {totals[1] / 1000}k, far {totals[2] / 1000}k; {timer.Elapsed.TotalSeconds:0}s");
        foreach (var kv in byKind.OrderBy(k => k.Key)) _log.AppendLine($"  {kv.Key.Item1} level {kv.Key.Item2}: {kv.Value.Item1 / 1000}k triangles, {kv.Value.Item2 / 1000}k vertices");
        End("MobileScenery.txt");
    }

    const float LodSize = 10f;
    static float HeightAt(float distance) => LodSize / (2f * distance * Mathf.Tan(30f * Mathf.Deg2Rad)); // at a 60 degree view

    // ================================================================= 2 player car
    [MenuItem("Tools/Mobile/2 Optimize Player Car")]
    public static void OptimizePlayerCar()
    {
        if (!Ready()) return;
        Begin(); string dir = OutDir + "/Cars/Player"; Directory.CreateDirectory(dir); AssetDatabase.Refresh();
        var model = AssetDatabase.LoadAssetAtPath<GameObject>(PlayerModel); var map = new Dictionary<Mesh, Mesh>(); long a = 0, z = 0;
        var filters = model.GetComponentsInChildren<MeshFilter>(true).Where(f => f.sharedMesh != null).ToArray();
        var soups = filters.Select(f => (f.sharedMesh, scale: Abs(f.transform.lossyScale), src: Read(f.sharedMesh))).ToArray(); var result = new MeshSoup[soups.Length];
        Parallel.For(0, soups.Length, Threads, i =>
        {
            var s = Scaled(soups[i].src, soups[i].scale);
            s = MeshDecimator.Decimate(s, 0.0006f, 60, Mathf.Clamp(s.Triangles / 4, 2500, 9000));
            result[i] = Scaled(s, new Vector3(1 / soups[i].scale.x, 1 / soups[i].scale.y, 1 / soups[i].scale.z));
        });
        for (int i = 0; i < soups.Length; i++)
        {
            var src = soups[i].sharedMesh; if (map.ContainsKey(src)) continue;
            var mesh = ToMesh(result[i], src.name, src.subMeshCount); a += soups[i].src.Triangles; z += result[i].Triangles;
            map[src] = SaveMesh(mesh, $"{dir}/{src.name}.asset"); _log.AppendLine($"  {src.name}: {soups[i].src.Triangles} -> {result[i].Triangles}");
        }
        AssetDatabase.SaveAssets(); _log.AppendLine($"player car triangles {a} -> {z}");
        foreach (var path in new[] { ChinaScene, RussiaScene, PreGameScene }) SwapMeshes(path, map);
        End("MobilePlayerCar.txt");
    }

    static void SwapMeshes(string scenePath, Dictionary<Mesh, Mesh> map)
    {
        var scene = EditorSceneManager.OpenScene(scenePath, OpenSceneMode.Single); int n = 0;
        foreach (var f in scene.GetRootGameObjects().SelectMany(g => g.GetComponentsInChildren<MeshFilter>(true)))
            if (f.sharedMesh != null && map.TryGetValue(f.sharedMesh, out var m)) { f.sharedMesh = m; EditorUtility.SetDirty(f); PrefabUtility.RecordPrefabInstancePropertyModifications(f); n++; }
        if (n > 0) { EditorSceneManager.MarkSceneDirty(scene); EditorSceneManager.SaveScene(scene); }
        _log.AppendLine($"{scenePath}: {n} meshes swapped");
    }

    // ================================================================= 3 AI cars
    static readonly string[] Trim = { "DECAL", "LED", "STEERING", "LCD", "REVS", "DISCS", "MIRROR", "GENERIC" };

    [MenuItem("Tools/Mobile/3 Optimize AI Cars")]
    public static void OptimizeAiCars()
    {
        if (!Ready()) return;
        Begin(); string dir = OutDir + "/Cars/AI"; AssetDatabase.DeleteAsset(dir); Directory.CreateDirectory(dir + "/Textures"); AssetDatabase.Refresh();
        var car = (GameObject)Object.Instantiate(AssetDatabase.LoadAssetAtPath<GameObject>(AiPrefab)); car.name = "AI_F1_Body_Mobile"; car.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
        try
        {
            var renderers = car.GetComponentsInChildren<MeshRenderer>().Where(r => r.enabled && r.GetComponent<MeshFilter>()?.sharedMesh != null).ToArray();
            string[] wheels = { "WHEEL_LF", "WHEEL_RF", "WHEEL_LR", "WHEEL_RR" };
            Transform Holder(Transform t) { for (; t != null && t != car.transform; t = t.parent) if (wheels.Any(w => t.name.StartsWith(w, System.StringComparison.OrdinalIgnoreCase))) return t; return car.transform; }
            var converted = new Dictionary<Material, Material>(); var textures = new Dictionary<(Texture, string), Texture2D>();
            Material Convert(Material m) { if (m == null) return null; if (!converted.TryGetValue(m, out var o)) converted[m] = o = ToMobileLit(m, dir, textures); return o; }

            var groups = renderers.GroupBy(r => Holder(r.transform)).ToArray(); _log.AppendLine($"{renderers.Length} parts in {groups.Length} groups: {string.Join(", ", groups.Select(g => g.Key.name + " x" + g.Count()))}");
            var parts = new List<(Transform holder, bool body, MeshSoup[] levels, List<Material> mats)>();
            foreach (var g in groups)
            {
                bool body = g.Key == car.transform; var mats = new List<Material>(); var all = new Builder(); var detail = new List<bool>();
                foreach (var r in g)
                {
                    var src = Read(r.GetComponent<MeshFilter>().sharedMesh); var shared = r.sharedMaterials; var m = g.Key.worldToLocalMatrix * r.transform.localToWorldMatrix;
                    foreach (int sub in src.sub.Distinct())
                    {
                        var sm = shared[Mathf.Min(sub, shared.Length - 1)]; if (sm == null) continue; var mat = Convert(sm);
                        int idx = mats.IndexOf(mat); if (idx < 0) { idx = mats.Count; mats.Add(mat); detail.Add(Trim.Any(t => sm.name.Contains(t)) && sm.name != "FERRARI_PAINT_DECAL"); }
                        all.Add(src, sub, m, idx);
                    }
                }
                var l0 = all.ToSoup(); float s = Mathf.Max(1e-4f, Abs(g.Key.lossyScale).x); var levels = new MeshSoup[3];
                l0 = Scaled(l0, Vector3.one * s);
                levels[0] = MeshDecimator.Decimate(l0, 0.0015f, 200, body ? 26000 : 2600);
                var plain = Without(levels[0], detail);
                levels[1] = MeshDecimator.Decimate(plain, 0.008f, 100, body ? 7000 : 600);
                levels[2] = MeshDecimator.Decimate(levels[1], 0.04f, 40, body ? 1500 : 90);
                for (int i = 0; i < 3; i++) levels[i] = Scaled(levels[i], Vector3.one / s);
                parts.Add((g.Key, body, levels, mats));
            }
            foreach (var r in renderers) { var f = r.GetComponent<MeshFilter>(); Object.DestroyImmediate(r); Object.DestroyImmediate(f); }

            var lods = new List<Renderer>[] { new List<Renderer>(), new List<Renderer>(), new List<Renderer>() }; var tris = new int[3]; int n = 0;
            foreach (var p in parts)
            {
                for (int l = 0; l < 3; l++)
                {
                    var used = p.levels[l].sub.Distinct().OrderBy(x => x).ToList(); if (used.Count == 0) continue;
                    var soup = p.levels[l]; soup.sub = soup.sub.Select(x => used.IndexOf(x)).ToArray(); tris[l] += soup.Triangles;
                    var mesh = SaveMesh(ToMesh(soup, $"AI part{n} L{l}", used.Count), $"{dir}/AI_part{n}_L{l}.asset");
                    var go = new GameObject($"Mobile part{n} L{l}") { layer = p.holder.gameObject.layer }; go.transform.SetParent(p.holder, false);
                    go.AddComponent<MeshFilter>().sharedMesh = mesh; var r = go.AddComponent<MeshRenderer>(); r.sharedMaterials = used.Select(i => p.mats[i]).ToArray();
                    r.shadowCastingMode = l < 2 ? ShadowCastingMode.On : ShadowCastingMode.Off; r.motionVectorGenerationMode = MotionVectorGenerationMode.ForceNoMotion; lods[l].Add(r);
                }
                n++;
            }
            var group = car.AddComponent<LODGroup>();
            group.SetLODs(new[] { new LOD(HeightAt(16f), lods[0].ToArray()), new LOD(HeightAt(55f), lods[1].ToArray()), new LOD(HeightAt(650f), lods[2].ToArray()) });
            var c = lods[0][0].bounds; foreach (var r in lods[0]) c.Encapsulate(r.bounds); group.localReferencePoint = car.transform.InverseTransformPoint(c.center); group.size = LodSize / Mathf.Max(1e-4f, Abs(car.transform.lossyScale).x);
            PrefabUtility.SaveAsPrefabAsset(car, AiMobilePrefab);
            _log.AppendLine($"triangles near {tris[0]}, mid {tris[1]}, far {tris[2]}; draw calls near {lods[0].Sum(r => r.sharedMaterials.Length)}, mid {lods[1].Sum(r => r.sharedMaterials.Length)}, far {lods[2].Sum(r => r.sharedMaterials.Length)}; textures {textures.Count}");
        }
        finally { Object.DestroyImmediate(car); }
        ReplaceReference(AssetDatabase.LoadAssetAtPath<GameObject>(AiPrefab), AssetDatabase.LoadAssetAtPath<GameObject>(AiMobilePrefab));
        End("MobileAiCars.txt");
    }

    static void ReplaceReference(GameObject from, GameObject to)
    {
        foreach (var path in new[] { ChinaScene, RussiaScene })
        {
            var scene = EditorSceneManager.OpenScene(path, OpenSceneMode.Single); int n = 0;
            foreach (var grid in scene.GetRootGameObjects().SelectMany(g => g.GetComponentsInChildren<RaceGridManager>(true)))
            {
                var so = new SerializedObject(grid); var p = so.GetIterator();
                while (p.Next(true)) if (p.propertyType == SerializedPropertyType.ObjectReference && p.objectReferenceValue == from) { p.objectReferenceValue = to; n++; }
                so.ApplyModifiedPropertiesWithoutUndo();
            }
            if (n > 0) { EditorSceneManager.MarkSceneDirty(scene); EditorSceneManager.SaveScene(scene); }
            _log.AppendLine($"{path}: {n} AI prefab references -> {to.name}");
        }
    }

    // The model file embeds its textures uncompressed and uses a heavy glTF shader. Same look with URP Lit and compressed copies.
    static Material ToMobileLit(Material src, string dir, Dictionary<(Texture, string), Texture2D> cache)
    {
        if (!src.shader.name.Contains("glTF")) return src;
        Texture T(string p) => src.HasProperty(p) ? src.GetTexture(p) : null; float F(string p, float d) => src.HasProperty(p) ? src.GetFloat(p) : d;
        var m = new Material(Shader.Find("Universal Render Pipeline/Lit")) { name = src.name };
        m.SetColor("_BaseColor", src.HasProperty("baseColorFactor") ? src.GetColor("baseColorFactor") : Color.white);
        var baseMap = T("baseColorTexture");
        if (baseMap != null) { m.SetTexture("_BaseMap", Copy(baseMap, "color", dir, cache, 1024)); m.SetTextureScale("_BaseMap", src.GetTextureScale("baseColorTexture")); m.SetTextureOffset("_BaseMap", src.GetTextureOffset("baseColorTexture")); }
        float metal = F("metallicFactor", 1f), rough = F("roughnessFactor", 1f); var mr = T("metallicRoughnessTexture");
        if (mr != null) { m.SetTexture("_MetallicGlossMap", Copy(mr, "metal", dir, cache, 512)); m.EnableKeyword("_METALLICSPECGLOSSMAP"); m.SetFloat("_Smoothness", 1f); }
        else { m.SetFloat("_Metallic", metal); m.SetFloat("_Smoothness", 1f - rough); }
        var n = T("normalTexture"); if (n != null) { m.SetTexture("_BumpMap", Copy(n, "normal", dir, cache, 512)); m.EnableKeyword("_NORMALMAP"); m.SetFloat("_BumpScale", F("normalTexture_scale", 1f)); }
        if (src.HasProperty("emissiveFactor") && src.GetColor("emissiveFactor").maxColorComponent > 0.01f)
        {
            m.SetColor("_EmissionColor", src.GetColor("emissiveFactor")); m.EnableKeyword("_EMISSION"); m.globalIlluminationFlags = MaterialGlobalIlluminationFlags.None;
            var e = T("emissiveTexture"); if (e != null) m.SetTexture("_EmissionMap", Copy(e, "color", dir, cache, 256));
        }
        if (src.IsKeywordEnabled("_ALPHATEST_ON")) { m.SetFloat("_AlphaClip", 1f); m.EnableKeyword("_ALPHATEST_ON"); m.SetFloat("_Cutoff", F("alphaCutoff", 0.5f)); m.renderQueue = 2450; }
        else if (src.renderQueue > 2500)
        {
            m.SetFloat("_Surface", 1f); m.SetFloat("_ZWrite", 0f); m.SetFloat("_SrcBlend", (float)BlendMode.SrcAlpha); m.SetFloat("_DstBlend", (float)BlendMode.OneMinusSrcAlpha);
            m.SetFloat("_SrcBlendAlpha", 1f); m.SetFloat("_DstBlendAlpha", (float)BlendMode.OneMinusSrcAlpha); m.EnableKeyword("_SURFACE_TYPE_TRANSPARENT"); m.SetOverrideTag("RenderType", "Transparent"); m.renderQueue = 3000; m.SetShaderPassEnabled("DepthOnly", false); m.SetShaderPassEnabled("ShadowCaster", false);
        }
        if (F("_Cull", 2f) < 0.5f) m.SetFloat("_Cull", 0f);
        _log.AppendLine($"  {src.name}: queue {m.renderQueue}, metal {metal}, rough {rough}, maps {(baseMap ? "c" : "")}{(mr ? "m" : "")}{(n ? "n" : "")}");
        string path = AssetDatabase.GenerateUniqueAssetPath($"{dir}/{src.name}.mat"); AssetDatabase.CreateAsset(m, path); return m;
    }

    static Texture2D Copy(Texture src, string use, string dir, Dictionary<(Texture, string), Texture2D> cache, int max)
    {
        if (cache.TryGetValue((src, use), out var done)) return done;
        bool srgb = use == "color"; int w = Mathf.Min(src.width, max), h = Mathf.Min(src.height, max);
        var rt = RenderTexture.GetTemporary(src.width, src.height, 0, RenderTextureFormat.ARGB32, srgb ? RenderTextureReadWrite.sRGB : RenderTextureReadWrite.Linear);
        Graphics.Blit(src, rt); var prev = RenderTexture.active; RenderTexture.active = rt;
        var t = new Texture2D(src.width, src.height, TextureFormat.RGBA32, false, !srgb); t.ReadPixels(new Rect(0, 0, src.width, src.height), 0, 0); RenderTexture.active = prev; RenderTexture.ReleaseTemporary(rt);
        bool alpha = false;
        if (use == "metal") { var px = t.GetPixels32(); for (int i = 0; i < px.Length; i++) px[i] = new Color32(px[i].b, 0, 0, (byte)(255 - px[i].g)); t.SetPixels32(px); alpha = true; } // glTF: G rough, B metal. URP: R metal, A smooth.
        else if (srgb) { foreach (var c in t.GetPixels32()) if (c.a < 250) { alpha = true; break; } }
        string path = $"{dir}/Textures/{cache.Count:00}_{use}.png"; File.WriteAllBytes(path, t.EncodeToPNG()); Object.DestroyImmediate(t); AssetDatabase.ImportAsset(path);
        var ti = (TextureImporter)AssetImporter.GetAtPath(path); ti.textureType = use == "normal" ? TextureImporterType.NormalMap : TextureImporterType.Default; ti.sRGBTexture = srgb; ti.alphaSource = alpha ? TextureImporterAlphaSource.FromInput : TextureImporterAlphaSource.None; ti.alphaIsTransparency = srgb && alpha;
        ti.mipmapEnabled = true; ti.maxTextureSize = Mathf.Max(w, h); ti.wrapMode = src.wrapMode; ti.SaveAndReimport();
        return cache[(src, use)] = AssetDatabase.LoadAssetAtPath<Texture2D>(path);
    }

    // ================================================================= restore
    [MenuItem("Tools/Mobile/Restore Original Art")]
    public static void Restore()
    {
        if (!Ready()) return;
        Begin(); var map = new Dictionary<Mesh, Mesh>();
        foreach (var f in AssetDatabase.LoadAssetAtPath<GameObject>(PlayerModel).GetComponentsInChildren<MeshFilter>(true))
        { var o = f.sharedMesh ? AssetDatabase.LoadAssetAtPath<Mesh>($"{OutDir}/Cars/Player/{f.sharedMesh.name}.asset") : null; if (o != null) map[o] = f.sharedMesh; }
        foreach (var path in new[] { ChinaScene, RussiaScene, PreGameScene }) SwapMeshes(path, map);
        var mobile = AssetDatabase.LoadAssetAtPath<GameObject>(AiMobilePrefab); if (mobile != null) ReplaceReference(mobile, AssetDatabase.LoadAssetAtPath<GameObject>(AiPrefab));
        var scene = EditorSceneManager.OpenScene(ChinaScene, OpenSceneMode.Single);
        foreach (var g in scene.GetRootGameObjects()) { if (g.name == EnvName) g.SetActive(true); else if (g.name == OptimizedName) Object.DestroyImmediate(g); }
        MobileTrees.Restore(scene); EditorSceneManager.MarkSceneDirty(scene); EditorSceneManager.SaveScene(scene); AssetDatabase.SaveAssets(); End("MobileRestore.txt");
    }

    // ================================================================= helpers
    static Vector3 Abs(Vector3 v) => new Vector3(Mathf.Max(1e-5f, Mathf.Abs(v.x)), Mathf.Max(1e-5f, Mathf.Abs(v.y)), Mathf.Max(1e-5f, Mathf.Abs(v.z)));
    static long Count(Mesh m) { long c = 0; for (int i = 0; i < m.subMeshCount; i++) c += m.GetIndexCount(i) / 3; return c; }

    static MeshSoup Scaled(MeshSoup s, Vector3 k)
    {
        var p = new Vector3[s.pos.Length]; for (int i = 0; i < p.Length; i++) p[i] = Vector3.Scale(s.pos[i], k);
        return new MeshSoup { pos = p, nrm = s.nrm, tan = s.tan, uv = s.uv, tri = s.tri, sub = s.sub };
    }

    static MeshSoup Without(MeshSoup s, List<bool> drop)
    {
        var t = new List<int>(); var u = new List<int>();
        for (int i = 0; i < s.Triangles; i++) if (!drop[s.sub[i]]) { u.Add(s.sub[i]); t.Add(s.tri[3 * i]); t.Add(s.tri[3 * i + 1]); t.Add(s.tri[3 * i + 2]); }
        return new MeshSoup { pos = s.pos, nrm = s.nrm, tan = s.tan, uv = s.uv, tri = t.ToArray(), sub = u.ToArray() };
    }

    // Lighter copy of a mesh with every vertex attribute kept (colours and extra UVs drive the grass sway).
    public static Mesh Lighter(Mesh src, float error, int cap, string path)
    {
        using var array = MeshUtility.AcquireReadOnlyMeshData(src); var d = array[0]; var soup = Read(src); int stream = d.GetVertexBufferStride(0); var raw = d.GetVertexData<byte>(0).ToArray();
        if (src.vertexBufferCount != 1) throw new System.Exception("unexpected vertex layout in " + src.name);
        var index = new Vector4[soup.pos.Length]; for (int i = 0; i < index.Length; i++) index[i] = new Vector4(i, 0, 0, 0); soup.tan = index; // remember where each vertex came from
        var r = MeshDecimator.Decimate(soup, error, 20, cap); var data = new byte[r.pos.Length * stream];
        for (int i = 0; i < r.pos.Length; i++) System.Array.Copy(raw, (int)r.tan[i].x * stream, data, i * stream, stream);
        var m = new Mesh { name = src.name + "_Mobile" }; m.SetVertexBufferParams(r.pos.Length, src.GetVertexAttributes()); m.SetVertexBufferData(data, 0, 0, data.Length); m.SetTriangles(r.tri, 0); m.bounds = src.bounds;
        return SaveMesh(m, path);
    }

    static MeshSoup Read(Mesh mesh)
    {
        using var array = MeshUtility.AcquireReadOnlyMeshData(mesh); var d = array[0]; int n = d.vertexCount; var s = new MeshSoup();
        using (var v = new NativeArray<Vector3>(n, Allocator.TempJob)) { d.GetVertices(v); s.pos = v.ToArray(); }
        s.nrm = new Vector3[n]; if (d.HasVertexAttribute(VertexAttribute.Normal)) using (var v = new NativeArray<Vector3>(n, Allocator.TempJob)) { d.GetNormals(v); s.nrm = v.ToArray(); }
        s.tan = new Vector4[n]; if (d.HasVertexAttribute(VertexAttribute.Tangent)) using (var v = new NativeArray<Vector4>(n, Allocator.TempJob)) { d.GetTangents(v); s.tan = v.ToArray(); } else for (int i = 0; i < n; i++) s.tan[i] = new Vector4(1, 0, 0, 1);
        s.uv = new Vector2[n]; if (d.HasVertexAttribute(VertexAttribute.TexCoord0)) using (var v = new NativeArray<Vector2>(n, Allocator.TempJob)) { d.GetUVs(0, v); s.uv = v.ToArray(); }
        var tri = new List<int>(); var sub = new List<int>();
        for (int i = 0; i < d.subMeshCount; i++)
        {
            var sm = d.GetSubMesh(i); if (sm.topology != MeshTopology.Triangles) continue;
            using var idx = new NativeArray<int>(sm.indexCount, Allocator.TempJob); d.GetIndices(idx, i, true);
            for (int k = 0; k + 2 < sm.indexCount; k += 3) { tri.Add(idx[k]); tri.Add(idx[k + 1]); tri.Add(idx[k + 2]); sub.Add(i); }
        }
        s.tri = tri.ToArray(); s.sub = sub.ToArray(); return s;
    }

    class Builder
    {
        readonly List<Vector3> _p = new List<Vector3>(), _n = new List<Vector3>(); readonly List<Vector4> _t = new List<Vector4>(); readonly List<Vector2> _u = new List<Vector2>(); readonly List<int> _i = new List<int>(), _s = new List<int>();
        public int Triangles => _s.Count;
        public void Add(MeshSoup s, int sub, Matrix4x4 m, int outSub = 0)
        {
            // Tiled UVs far from zero lose precision when packed; whole-number shifts don't change the look.
            Vector2 shift = Vector2.zero; if (s.uv.Length > 0) shift = new Vector2(Mathf.Floor(s.uv[0].x), Mathf.Floor(s.uv[0].y));
            var map = new Dictionary<int, int>(); bool flip = m.determinant < 0; var nm = m.inverse.transpose;
            for (int t = 0; t < s.Triangles; t++)
            {
                if (s.sub[t] != sub) continue;
                for (int k = 0; k < 3; k++)
                {
                    int w = s.tri[3 * t + (flip ? 2 - k : k)];
                    if (!map.TryGetValue(w, out int o)) { map[w] = o = _p.Count; _p.Add(m.MultiplyPoint3x4(s.pos[w])); _n.Add(nm.MultiplyVector(s.nrm[w]).normalized); Vector3 tv = m.MultiplyVector(s.tan[w]).normalized; _t.Add(new Vector4(tv.x, tv.y, tv.z, flip ? -s.tan[w].w : s.tan[w].w)); _u.Add(s.uv[w] - shift); }
                    _i.Add(o);
                }
                _s.Add(outSub);
            }
        }
        public MeshSoup ToSoup() => new MeshSoup { pos = _p.ToArray(), nrm = _n.ToArray(), tan = _t.ToArray(), uv = _u.ToArray(), tri = _i.ToArray(), sub = _s.ToArray() };
        public Mesh ToMesh(string name) => MobileOptimizer.ToMesh(ToSoup(), name, 1);
    }

    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
    struct Packed { public Vector3 p; public uint n, t; public ushort u, v; }
    static uint Snorm(float x, float y, float z, float w)
    {
        uint B(float f) => (byte)(sbyte)Mathf.RoundToInt(Mathf.Clamp(f, -1f, 1f) * 127f);
        return B(x) | B(y) << 8 | B(z) << 16 | B(w) << 24;
    }

    static Mesh ToMesh(MeshSoup s, string name, int subMeshes)
    {
        var m = new Mesh { name = name, indexFormat = s.pos.Length > 65535 ? IndexFormat.UInt32 : IndexFormat.UInt16 };
        // 24 bytes per vertex: full-precision position, 8-bit normal and tangent, half-precision UV.
        var v = new Packed[s.pos.Length];
        for (int i = 0; i < v.Length; i++) v[i] = new Packed { p = s.pos[i], n = Snorm(s.nrm[i].x, s.nrm[i].y, s.nrm[i].z, 0), t = Snorm(s.tan[i].x, s.tan[i].y, s.tan[i].z, s.tan[i].w), u = Mathf.FloatToHalf(s.uv[i].x), v = Mathf.FloatToHalf(s.uv[i].y) };
        m.SetVertexBufferParams(v.Length, new VertexAttributeDescriptor(VertexAttribute.Position, VertexAttributeFormat.Float32, 3), new VertexAttributeDescriptor(VertexAttribute.Normal, VertexAttributeFormat.SNorm8, 4), new VertexAttributeDescriptor(VertexAttribute.Tangent, VertexAttributeFormat.SNorm8, 4), new VertexAttributeDescriptor(VertexAttribute.TexCoord0, VertexAttributeFormat.Float16, 2));
        m.SetVertexBufferData(v, 0, 0, v.Length); m.subMeshCount = subMeshes;
        for (int i = 0; i < subMeshes; i++) { var t = new List<int>(); for (int k = 0; k < s.Triangles; k++) if (s.sub[k] == i) { t.Add(s.tri[3 * k]); t.Add(s.tri[3 * k + 1]); t.Add(s.tri[3 * k + 2]); } m.SetTriangles(t, i); }
        m.RecalculateBounds(); MeshUtility.Optimize(m); return m;
    }

    static Mesh SaveMesh(Mesh m, string path)
    {
        var so = new SerializedObject(m); so.FindProperty("m_IsReadable").boolValue = false; so.ApplyModifiedPropertiesWithoutUndo();
        var old = AssetDatabase.LoadAssetAtPath<Mesh>(path);
        if (old != null) { EditorUtility.CopySerialized(m, old); EditorUtility.SetDirty(old); return old; }
        AssetDatabase.CreateAsset(m, path); return m;
    }

    // A see-through panel standing in for thousands of thin wires: the lattice is drawn once into a texture.
    class Panel
    {
        Vector3 _min, _max; int _thin; Texture2D _tex; static readonly Dictionary<Material, Material> Mats = new Dictionary<Material, Material>();

        public static Panel Extract(MeshSoup s, Vector3 scale, out MeshSoup rest)
        {
            rest = s; var comp = MeshDecimator.Components(s, out int n); var lo = new Vector3[n]; var hi = new Vector3[n]; var count = new int[n];
            for (int i = 0; i < n; i++) { lo[i] = Vector3.one * 1e9f; hi[i] = -lo[i]; }
            for (int t = 0; t < s.Triangles; t++) { count[comp[t]]++; for (int k = 0; k < 3; k++) { var q = s.pos[s.tri[3 * t + k]]; lo[comp[t]] = Vector3.Min(lo[comp[t]], q); hi[comp[t]] = Vector3.Max(hi[comp[t]], q); } }
            int pick = -1, axis = 0;
            for (int i = 0; i < n; i++) { var d = Vector3.Scale(hi[i] - lo[i], scale); int a = d.x < d.y && d.x < d.z ? 0 : d.y < d.z ? 1 : 2; if (count[i] > 500 && d[a] < 0.05f && d[(a + 1) % 3] > 1f && d[(a + 2) % 3] > 1f) { pick = i; axis = a; } }
            if (pick < 0) return null;
            var p = new Panel { _min = lo[pick], _max = hi[pick], _thin = axis }; const int W = 2048, H = 1024; int U = (axis + 1) % 3, V = (axis + 2) % 3; var sz = p._max - p._min; if (sz[U] * scale[U] < sz[V] * scale[V]) (U, V) = (V, U); p._u = U; p._v = V;
            var hit = new byte[W * H]; var tl = new List<int>(); var sl = new List<int>();
            for (int t = 0; t < s.Triangles; t++)
            {
                if (comp[t] != pick) { sl.Add(s.sub[t]); for (int k = 0; k < 3; k++) tl.Add(s.tri[3 * t + k]); continue; }
                Vector2 Q(int k) { var q = s.pos[s.tri[3 * t + k]] - p._min; return new Vector2(q[U] / sz[U] * W, q[V] / sz[V] * H); }
                Vector2 a = Q(0), b = Q(1), c = Q(2); float area = (b.x - a.x) * (c.y - a.y) - (b.y - a.y) * (c.x - a.x); if (Mathf.Abs(area) < 1e-3f) continue;
                for (int y = Mathf.Max(0, (int)Mathf.Min(a.y, b.y, c.y)); y <= Mathf.Min(H - 1, Mathf.Max(a.y, b.y, c.y)); y++)
                    for (int x = Mathf.Max(0, (int)Mathf.Min(a.x, b.x, c.x)); x <= Mathf.Min(W - 1, Mathf.Max(a.x, b.x, c.x)); x++)
                    {
                        var q = new Vector2(x + 0.5f, y + 0.5f); float E(Vector2 m, Vector2 o) => ((o.x - m.x) * (q.y - m.y) - (o.y - m.y) * (q.x - m.x)) / area;
                        if (E(a, b) >= 0 && E(b, c) >= 0 && E(c, a) >= 0) hit[y * W + x] = 255;
                    }
            }
            rest = new MeshSoup { pos = s.pos, nrm = s.nrm, tan = s.tan, uv = s.uv, tri = tl.ToArray(), sub = sl.ToArray() };
            uint hash = 17; foreach (var x in hit) hash = hash * 31 + x; string path = $"{OutDir}/Track/Materials/Lattice_{hash:x}.png";
            p._tex = AssetDatabase.LoadAssetAtPath<Texture2D>(path);
            if (p._tex == null)
            {
                var tex = new Texture2D(W, H, TextureFormat.RGBA32, false); tex.SetPixels32(hit.Select(x => new Color32(255, 255, 255, x)).ToArray()); File.WriteAllBytes(path, tex.EncodeToPNG()); Object.DestroyImmediate(tex); AssetDatabase.ImportAsset(path);
                var ti = (TextureImporter)AssetImporter.GetAtPath(path); ti.maxTextureSize = 1024; ti.mipmapEnabled = true; ti.wrapMode = TextureWrapMode.Clamp; ti.anisoLevel = 4; ti.alphaSource = TextureImporterAlphaSource.FromInput;
                ti.SetPlatformTextureSettings(new TextureImporterPlatformSettings { name = "Android", overridden = true, maxTextureSize = 1024, format = TextureImporterFormat.ASTC_6x6 }); ti.SaveAndReimport(); p._tex = AssetDatabase.LoadAssetAtPath<Texture2D>(path);
            }
            Mats.Clear(); return p;
        }
        int _u, _v;

        public MeshSoup Soup(Transform t)
        {
            var pos = new Vector3[4]; var uv = new Vector2[4]; float mid = (_min[_thin] + _max[_thin]) / 2; var up = t.InverseTransformDirection(Vector3.up); var tangent = Vector3.zero; tangent[_u] = 1;
            for (int i = 0; i < 4; i++) { var q = Vector3.zero; q[_thin] = mid; q[_u] = (i & 1) == 0 ? _min[_u] : _max[_u]; q[_v] = i < 2 ? _min[_v] : _max[_v]; pos[i] = q; uv[i] = new Vector2(i & 1, i >> 1); }
            return new MeshSoup { pos = pos, uv = uv, nrm = Enumerable.Repeat(up, 4).ToArray(), tan = Enumerable.Repeat(new Vector4(tangent.x, tangent.y, tangent.z, 1), 4).ToArray(), tri = new[] { 0, 2, 1, 1, 2, 3 }, sub = new[] { 0, 0 } };
        }

        public Material MaterialFor(Material src, string dir)
        {
            if (Mats.TryGetValue(src, out var m)) return m;
            // Wires take the average colour of the original material.
            var c = src.GetColor("_BaseColor"); var bm = src.GetTexture("_BaseMap");
            if (bm != null) { var rt = RenderTexture.GetTemporary(64, 64, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB); rt.useMipMap = false; Graphics.Blit(bm, rt); var prev = RenderTexture.active; RenderTexture.active = rt; var t = new Texture2D(64, 64); t.ReadPixels(new Rect(0, 0, 64, 64), 0, 0); RenderTexture.active = prev; RenderTexture.ReleaseTemporary(rt); var px = t.GetPixels(); c *= new Color(px.Average(q => q.r), px.Average(q => q.g), px.Average(q => q.b), 1); Object.DestroyImmediate(t); }
            c *= 0.4f; c.a = 1; // the real wires are mostly seen from their shaded side
            m = new Material(Shader.Find("Universal Render Pipeline/Simple Lit")) { name = "Lattice " + src.name };
            m.SetTexture("_BaseMap", _tex); m.SetColor("_BaseColor", c); m.SetFloat("_Surface", 1); m.SetFloat("_ZWrite", 0); m.SetFloat("_Cull", 0); m.SetFloat("_SrcBlend", (float)BlendMode.SrcAlpha); m.SetFloat("_DstBlend", (float)BlendMode.OneMinusSrcAlpha); m.SetFloat("_SrcBlendAlpha", 1f); m.SetFloat("_DstBlendAlpha", (float)BlendMode.OneMinusSrcAlpha);
            m.EnableKeyword("_SURFACE_TYPE_TRANSPARENT"); m.EnableKeyword("_SPECULARHIGHLIGHTS_OFF"); m.SetFloat("_SpecularHighlights", 0); m.SetOverrideTag("RenderType", "Transparent"); m.renderQueue = 3000; m.SetShaderPassEnabled("ShadowCaster", false); m.SetShaderPassEnabled("DepthOnly", false);
            AssetDatabase.CreateAsset(m, $"{dir}/{m.name}.mat"); return Mats[src] = m;
        }
    }

    // Copies of the scenery materials without parallax (costly, invisible at racing distance); identical ones are shared.
    class MaterialSet
    {
        readonly string _dir; readonly Dictionary<Material, Material> _map = new Dictionary<Material, Material>(); readonly Dictionary<string, Material> _byLook = new Dictionary<string, Material>();
        public MaterialSet(string dir) { _dir = dir; }
        public int Count => _byLook.Count;
        public Material Get(Material src)
        {
            if (src == null) return null; if (_map.TryGetValue(src, out var m)) return m;
            m = new Material(src) { name = src.name };
            if (m.HasProperty("_ParallaxMap")) { m.SetTexture("_ParallaxMap", null); m.DisableKeyword("_PARALLAXMAP"); }
            var key = new StringBuilder(m.shader.name + m.renderQueue + string.Join(" ", m.shaderKeywords.OrderBy(k => k)));
            for (int i = 0; i < m.shader.GetPropertyCount(); i++)
            {
                string p = m.shader.GetPropertyName(i);
                switch (m.shader.GetPropertyType(i))
                {
                    case ShaderPropertyType.Texture: var t = m.GetTexture(p); key.Append(t ? t.GetInstanceID().ToString() + m.GetTextureScale(p) + m.GetTextureOffset(p) : "-"); break;
                    case ShaderPropertyType.Color: key.Append(m.GetColor(p).ToString("F2")); break;
                    case ShaderPropertyType.Vector: key.Append(m.GetVector(p).ToString("F2")); break;
                    default: key.Append(m.GetFloat(p).ToString("F2")); break;
                }
            }
            if (!_byLook.TryGetValue(key.ToString(), out var same)) { m.name = $"{src.name.Replace('/', '_')}_{_byLook.Count}"; AssetDatabase.CreateAsset(m, $"{_dir}/{m.name}.mat"); _byLook[key.ToString()] = same = m; }
            return _map[src] = same;
        }
    }
}
