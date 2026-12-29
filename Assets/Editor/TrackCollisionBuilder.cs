using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

// The Track02 scenery came without colliders. This builds them for the current race scene:
//  - railings, walls and barriers: one smooth continuous wall per run (no seams for the car to snag on)
//  - buildings, stands, tents, gantry: the parts a car can reach
//  - trees: a trunk collider on each terrain tree prefab
// Kerbs stay collision-free so they can be driven over. Everything sits on the "TrackBarrier" layer, which wheels
// don't drive on and AI cars don't mistake for traffic.
public static class TrackCollisionBuilder
{
    const string ScenePath = "Assets/Scenes/ClientDemo_Akash_Scene.unity";
    const string EnvName = "Track02_Environment";
    const string RootName = "Track02_Collision";
    const string OutDir = "Assets/Track02Export/Collision";
    const string TreeDir = OutDir + "/Trees";
    const string AiPrefab = "Assets/Prefabs/AI_F1_Body.prefab";
    const string LayerName = "TrackBarrier";
    const string LogPath = "Library/TrackCollision.txt";

    const float MinWallHeight = 2.5f;   // taller than the low railings so cars can't hop over
    const float ReachHeight = 4f;       // structures higher than this above ground can't be hit
    const float TrunkRadius = 0.35f;
    const int MaxPieceTriangles = 300;

    static readonly string[] BarrierNames = { "Fence", "1WALL", "Concrete_barrier" };

    [MenuItem("Tools/PreGame/7 Build Track Collision (China track)")]
    public static void Build()
    {
        if (EditorApplication.isPlayingOrWillChangePlaymode) { Debug.LogWarning("Stop Play mode first."); return; }
        if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
        var log = new StringBuilder();
        var scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
        var roots = scene.GetRootGameObjects();
        var env = roots.First(g => g.name == EnvName);
        var old = roots.FirstOrDefault(g => g.name == RootName);
        if (old != null) Object.DestroyImmediate(old);

        AssetDatabase.DeleteAsset(OutDir + "/Meshes");
        Directory.CreateDirectory(OutDir + "/Meshes");
        Directory.CreateDirectory(TreeDir);
        AssetDatabase.Refresh();

        int layer = EnsureLayer();
        ExcludeFromAiSensor(layer, log);
        var material = WallMaterial();
        var terrain = roots.SelectMany(g => g.GetComponentsInChildren<Terrain>()).First();

        var root = new GameObject(RootName) { layer = layer };
        int walls = 0, structures = 0;
        foreach (Transform group in env.transform)
        {
            if (!group.gameObject.activeSelf || group.name == "Road Network" || group.name.StartsWith("Curb")) continue;
            var filters = group.GetComponentsInChildren<MeshFilter>().Where(f => f.sharedMesh != null).ToArray();
            if (filters.Length == 0 || filters.All(f => f.name.ToLowerInvariant().StartsWith("curb"))) continue;

            Mesh mesh;
            if (filters.All(f => BarrierNames.Any(b => f.name.StartsWith(b)))) { mesh = WallMesh(group, log); walls++; }
            else { mesh = StructureMesh(filters, terrain); structures++; }
            if (mesh == null || mesh.vertexCount == 0) { log.AppendLine(group.name + ": nothing reachable"); continue; }

            mesh.name = group.name;
            AssetDatabase.CreateAsset(mesh, AssetDatabase.GenerateUniqueAssetPath($"{OutDir}/Meshes/{group.name}.asset"));
            var go = new GameObject(group.name) { layer = layer, isStatic = true };
            go.transform.SetParent(root.transform, false);
            var mc = go.AddComponent<MeshCollider>();
            mc.sharedMesh = mesh;
            mc.sharedMaterial = material;
            log.AppendLine($"{group.name}: {mesh.triangles.Length / 3} triangles");
        }
        log.AppendLine($"walls {walls}, structures {structures}");

        AddTreeColliders(terrain, log);
        CheckRacingLine(scene.GetRootGameObjects(), layer, log);

        EditorSceneManager.MarkSceneDirty(scene);
        EditorSceneManager.SaveScene(scene);
        AssetDatabase.SaveAssets();
        File.WriteAllText(LogPath, log.ToString());
        Debug.Log("[TrackCollision] done\n" + log);
    }

    // ---- walls ----

    struct Segment { public Vector3 a, b; public float thickness, bottom, top; }

    static Mesh WallMesh(Transform group, StringBuilder log)
    {
        var chains = new List<List<Segment>>();
        // The pieces can sit inside a generated container object.
        Transform holder = group;
        while (holder.childCount == 1 && holder.GetChild(0).childCount > 0 && holder.GetChild(0).GetComponent<MeshFilter>() == null) holder = holder.GetChild(0);
        foreach (Transform child in holder)
        {
            var filters = child.GetComponentsInChildren<MeshFilter>().Where(f => f.sharedMesh != null).ToArray();
            if (filters.Length == 0) continue;
            var s = MeasureSegment(child, filters);
            var chain = chains.LastOrDefault();
            if (chain != null)
            {
                var prev = chain[chain.Count - 1];
                float join = Mathf.Max(1.5f, Vector3.Distance(s.a, s.b) * 0.6f);
                float best = new[] { Dist(prev.a, s.a), Dist(prev.a, s.b), Dist(prev.b, s.a), Dist(prev.b, s.b) }.Min();
                if (best <= join) { chain.Add(s); continue; }
            }
            chains.Add(new List<Segment> { s });
        }

        var verts = new List<Vector3>();
        var tris = new List<int>();
        float length = 0f;
        foreach (var chain in chains)
        {
            // Point every segment the same way along the run.
            for (int i = 0; i < chain.Count; i++)
            {
                var s = chain[i];
                bool flip = false;
                if (i > 0) flip = Dist(chain[i - 1].b, s.b) < Dist(chain[i - 1].b, s.a);
                else if (chain.Count > 1) flip = Mathf.Min(Dist(s.a, chain[1].a), Dist(s.a, chain[1].b)) < Mathf.Min(Dist(s.b, chain[1].a), Dist(s.b, chain[1].b));
                if (flip) { var t = s.a; s.a = s.b; s.b = t; chain[i] = s; }
            }
            int n = chain.Count;
            int first = verts.Count;
            var pts = new Vector3[n + 1];
            pts[0] = chain[0].a; pts[n] = chain[n - 1].b;
            for (int i = 1; i < n; i++) pts[i] = (chain[i - 1].b + chain[i].a) * 0.5f;
            for (int i = 0; i <= n; i++)
            {
                var before = chain[Mathf.Max(0, i - 1)]; var after = chain[Mathf.Min(n - 1, i)];
                Vector3 dir = pts[Mathf.Min(n, i + 1)] - pts[Mathf.Max(0, i - 1)]; dir.y = 0f; dir.Normalize();
                Vector3 side = Vector3.Cross(Vector3.up, dir) * (Mathf.Max(before.thickness, after.thickness) * 0.5f);
                float bottom = Mathf.Min(before.bottom, after.bottom) - 0.3f;
                float top = Mathf.Max(before.top, after.top, bottom + 0.3f + MinWallHeight);
                Vector3 p = pts[i];
                verts.Add(new Vector3(p.x - side.x, bottom, p.z - side.z)); // left bottom
                verts.Add(new Vector3(p.x - side.x, top, p.z - side.z));    // left top
                verts.Add(new Vector3(p.x + side.x, top, p.z + side.z));    // right top
                verts.Add(new Vector3(p.x + side.x, bottom, p.z + side.z)); // right bottom
                if (i > 0) length += Dist(pts[i - 1], p);
            }
            for (int i = 0; i < n; i++)
            {
                int k = first + i * 4;
                for (int f = 0; f < 3; f++) Quad(tris, k + f, k + f + 1, k + f + 5, k + f + 4);
            }
            Quad(tris, first + 3, first + 2, first + 1, first);
            int e = first + n * 4;
            Quad(tris, e, e + 1, e + 2, e + 3);
        }
        log.AppendLine($"  {group.name}: {holder.childCount} pieces, {chains.Count} run(s), {length:0} m");
        var mesh = new Mesh { indexFormat = UnityEngine.Rendering.IndexFormat.UInt32 };
        mesh.SetVertices(verts); mesh.SetTriangles(tris, 0); mesh.RecalculateBounds();
        return mesh;
    }

    static void Quad(List<int> t, int a, int b, int c, int d) { t.Add(a); t.Add(b); t.Add(c); t.Add(a); t.Add(c); t.Add(d); }

    static float Dist(Vector3 a, Vector3 b) { a.y = b.y = 0f; return Vector3.Distance(a, b); }

    static Segment MeasureSegment(Transform t, MeshFilter[] filters)
    {
        // Footprint in the piece's own axes: the longer horizontal axis runs along the wall.
        Quaternion yaw = Quaternion.identity;
        var forward = filters[0].transform.forward;
        if (Mathf.Abs(forward.y) > 0.7f) forward = filters[0].transform.right;
        forward.y = 0f; yaw = Quaternion.LookRotation(forward.normalized);
        var inv = Quaternion.Inverse(yaw);
        Vector3 min = Vector3.one * float.MaxValue, max = -min;
        foreach (var f in filters)
        {
            var b = f.sharedMesh.bounds;
            for (int i = 0; i < 8; i++)
            {
                var corner = b.center + Vector3.Scale(b.extents, new Vector3((i & 1) * 2 - 1, (i & 2) - 1, ((i & 4) >> 1) - 1));
                var p = inv * f.transform.TransformPoint(corner);
                min = Vector3.Min(min, p); max = Vector3.Max(max, p);
            }
        }
        var c = (min + max) * 0.5f; var size = max - min;
        bool alongZ = size.z >= size.x;
        var half = alongZ ? new Vector3(0, 0, size.z * 0.5f) : new Vector3(size.x * 0.5f, 0, 0);
        return new Segment { a = yaw * (c - half), b = yaw * (c + half), thickness = Mathf.Clamp(alongZ ? size.x : size.z, 0.3f, 1.2f), bottom = min.y, top = max.y };
    }

    // ---- structures ----

    static Mesh StructureMesh(MeshFilter[] filters, Terrain terrain)
    {
        var verts = new List<Vector3>();
        var tris = new List<int>();
        foreach (var f in filters)
        {
            var v = f.sharedMesh.vertices; var t = f.sharedMesh.triangles;
            var m = f.transform.localToWorldMatrix;
            var map = new int[v.Length];
            int firstVert = verts.Count, firstTri = tris.Count;
            for (int i = 0; i < v.Length; i++) { v[i] = m.MultiplyPoint3x4(v[i]); map[i] = -1; }
            for (int i = 0; i < t.Length; i += 3)
            {
                Vector3 a = v[t[i]], b = v[t[i + 1]], c = v[t[i + 2]];
                float ground = terrain.transform.position.y + terrain.SampleHeight((a + b + c) / 3f);
                if (Mathf.Min(a.y, b.y, c.y) > ground + ReachHeight) continue;
                if (Vector3.Cross(b - a, c - a).sqrMagnitude < 1e-8f) continue;
                for (int k = 0; k < 3; k++)
                {
                    int src = t[i + k];
                    if (map[src] < 0) { map[src] = verts.Count; verts.Add(v[src]); }
                    tris.Add(map[src]);
                }
            }
            if ((tris.Count - firstTri) / 3 > MaxPieceTriangles) ReplaceWithBox(verts, tris, firstVert, firstTri, f.transform);
        }
        var mesh = new Mesh { indexFormat = UnityEngine.Rendering.IndexFormat.UInt32 };
        mesh.SetVertices(verts); mesh.SetTriangles(tris, 0); mesh.RecalculateBounds();
        return mesh;
    }

    // Detailed pieces (seat rows, railings on stands) become the box around their reachable part.
    static void ReplaceWithBox(List<Vector3> verts, List<int> tris, int firstVert, int firstTri, Transform t)
    {
        var forward = t.forward; if (Mathf.Abs(forward.y) > 0.7f) forward = t.right;
        forward.y = 0f;
        var yaw = Quaternion.LookRotation(forward.normalized); var inv = Quaternion.Inverse(yaw);
        Vector3 min = Vector3.one * float.MaxValue, max = -min;
        for (int i = firstVert; i < verts.Count; i++) { var p = inv * verts[i]; min = Vector3.Min(min, p); max = Vector3.Max(max, p); }
        verts.RemoveRange(firstVert, verts.Count - firstVert); tris.RemoveRange(firstTri, tris.Count - firstTri);
        for (int i = 0; i < 8; i++) verts.Add(yaw * new Vector3((i & 1) == 0 ? min.x : max.x, (i & 2) == 0 ? min.y : max.y, (i & 4) == 0 ? min.z : max.z));
        int k = firstVert;
        Quad(tris, k, k + 2, k + 3, k + 1); Quad(tris, k + 4, k + 5, k + 7, k + 6); Quad(tris, k, k + 4, k + 6, k + 2);
        Quad(tris, k + 1, k + 3, k + 7, k + 5); Quad(tris, k + 2, k + 6, k + 7, k + 3); Quad(tris, k, k + 1, k + 5, k + 4);
    }

    // ---- trees ----

    static void AddTreeColliders(Terrain terrain, StringBuilder log)
    {
        var td = terrain.terrainData;
        var protos = td.treePrototypes;
        var counts = new int[protos.Length];
        foreach (var t in td.treeInstances) counts[t.prototypeIndex]++;
        for (int i = 0; i < protos.Length; i++)
        {
            var prefab = protos[i].prefab;
            string path = AssetDatabase.GetAssetPath(prefab);
            if (prefab.GetComponentInChildren<Collider>(true) != null) { log.AppendLine($"tree {prefab.name} x{counts[i]}: already has a collider ({path})"); continue; }
            var rs = prefab.GetComponentsInChildren<Renderer>(true);
            var b = rs[0].bounds; foreach (var r in rs) b.Encapsulate(r.bounds);

            // Work on a copy so the vendor asset stays untouched.
            var copy = (GameObject)Object.Instantiate(prefab);
            copy.name = prefab.name;
            var capsule = copy.AddComponent<CapsuleCollider>();
            float scale = Mathf.Max(0.0001f, copy.transform.localScale.x);
            capsule.radius = TrunkRadius / scale;
            capsule.height = Mathf.Min(b.size.y, 6f) / scale;
            capsule.center = new Vector3(0f, capsule.height * 0.5f, 0f);
            var saved = PrefabUtility.SaveAsPrefabAsset(copy, $"{TreeDir}/{prefab.name}_Solid.prefab");
            Object.DestroyImmediate(copy);
            protos[i].prefab = saved;
            log.AppendLine($"tree {prefab.name} x{counts[i]}: trunk collider added, size {b.size} ({path})");
        }
        td.treePrototypes = protos;
        td.RefreshPrototypes();
        EditorUtility.SetDirty(td);

        var tc = terrain.GetComponent<TerrainCollider>();
        tc.enabled = false; tc.terrainData = td; tc.enabled = true;
        log.AppendLine("trees " + td.treeInstanceCount);
    }

    // ---- setup ----

    static int EnsureLayer()
    {
        int existing = LayerMask.NameToLayer(LayerName);
        if (existing >= 0) return existing;
        var tags = new SerializedObject(AssetDatabase.LoadAllAssetsAtPath("ProjectSettings/TagManager.asset")[0]);
        var layers = tags.FindProperty("layers");
        for (int i = 6; i < 32; i++)
        {
            var p = layers.GetArrayElementAtIndex(i);
            if (!string.IsNullOrEmpty(p.stringValue)) continue;
            p.stringValue = LayerName;
            tags.ApplyModifiedPropertiesWithoutUndo();
            return i;
        }
        throw new System.Exception("No free layer for " + LayerName);
    }

    static void ExcludeFromAiSensor(int layer, StringBuilder log)
    {
        var prefab = PrefabUtility.LoadPrefabContents(AiPrefab);
        foreach (var s in prefab.GetComponentsInChildren<AIPerceptionSensor>(true)) s.obstacleLayers &= ~(1 << layer);
        PrefabUtility.SaveAsPrefabAsset(prefab, AiPrefab);
        PrefabUtility.UnloadPrefabContents(prefab);
        log.AppendLine("AI traffic sensor ignores layer " + layer);
    }

    static PhysicsMaterial WallMaterial()
    {
        string path = OutDir + "/Barrier.physicMaterial";
        var m = AssetDatabase.LoadAssetAtPath<PhysicsMaterial>(path);
        if (m != null) return m;
        // Slippery so glancing hits slide along the wall instead of grabbing the car.
        m = new PhysicsMaterial("Barrier") { dynamicFriction = 0.1f, staticFriction = 0.1f, bounciness = 0f, frictionCombine = PhysicsMaterialCombine.Minimum, bounceCombine = PhysicsMaterialCombine.Minimum };
        AssetDatabase.CreateAsset(m, path);
        return m;
    }

    // The racing line must stay clear, or AI cars and resets would end up inside a wall.
    static void CheckRacingLine(GameObject[] roots, int layer, StringBuilder log)
    {
        Physics.SyncTransforms();
        var line = roots.SelectMany(g => g.GetComponentsInChildren<AIRacingLine>()).First();
        int samples = 0, blocked = 0;
        float closest = float.MaxValue;
        for (int i = 0; i < line.Count; i++)
        {
            Vector3 a = line.GetPosition(i), b = line.GetPosition(i + 1);
            var rot = Quaternion.LookRotation(b - a);
            for (float d = 0f; d < Vector3.Distance(a, b); d += 2f)
            {
                samples++;
                var p = Vector3.MoveTowards(a, b, d) + Vector3.up * 0.8f;
                var hits = Physics.OverlapBox(p, new Vector3(1.3f, 0.5f, 2.7f), rot, 1 << layer, QueryTriggerInteraction.Ignore);
                if (hits.Length > 0) { blocked++; if (blocked <= 20) log.AppendLine($"BLOCKED near waypoint {i} {p}: {string.Join(", ", hits.Select(h => h.name))}"); }
                foreach (var side in new[] { rot * Vector3.right, rot * Vector3.left })
                    if (Physics.Raycast(p, side, out var hit, 60f, 1 << layer)) closest = Mathf.Min(closest, hit.distance);
            }
        }
        var terrain = roots.SelectMany(g => g.GetComponentsInChildren<Terrain>()).First();
        float nearestTree = float.MaxValue;
        foreach (var t in terrain.terrainData.treeInstances)
        {
            var p = terrain.transform.position + Vector3.Scale(t.position, terrain.terrainData.size);
            for (int i = 0; i < line.Count; i++)
            {
                Vector3 a = line.GetPosition(i), ab = line.GetPosition(i + 1) - a, ap = p - a; ab.y = ap.y = 0f;
                nearestTree = Mathf.Min(nearestTree, (ap - ab * Mathf.Clamp01(Vector3.Dot(ap, ab) / Mathf.Max(0.01f, ab.sqrMagnitude))).magnitude);
            }
        }
        log.AppendLine($"nearest tree {nearestTree:0.0} m from the racing line");
        log.AppendLine($"racing line: {samples} samples, {blocked} blocked, nearest wall {closest:0.0} m from the line");
    }
}
