using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEngine;

// Brings the TestRoads track + car models into the race scene. Run the menu items in order.
public static class TestRoadsTrackSetup
{
    const string PackagePath = "C:/Users/Krisna/AppData/Local/Temp/claude/s/909761598186/scratchpad/TestRoadsCopy/TestRoadsAssetsOnly.unitypackage";
    public const string TrackPrefabPath = "Assets/TrackExport/TestRoads_Track.prefab";
    const string ReportPath = "Library/TestRoadsAnalysis.txt";

    [MenuItem("Tools/TestRoads/1 Import Package")]
    public static void ImportPackage()
    {
        AssetDatabase.ImportPackage(PackagePath, false);
        Debug.Log("[TestRoads] package import started");
    }

    [MenuItem("Tools/TestRoads/2 Analyze Roads")]
    public static void Analyze()
    {
        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(TrackPrefabPath);
        var sb = new StringBuilder();
        foreach (var mf in prefab.GetComponentsInChildren<MeshFilter>(true))
        {
            var mesh = mf.sharedMesh;
            if (mesh == null) continue;
            var m = mf.transform.localToWorldMatrix;
            var v = mesh.vertices;
            sb.AppendLine($"== {mf.name} verts {v.Length} tris {mesh.triangles.Length / 3} sub {mesh.subMeshCount} bounds {mf.GetComponent<Renderer>()?.bounds}");
            for (int i = 0; i < Mathf.Min(8, v.Length); i++) sb.AppendLine($"   v{i} {m.MultiplyPoint3x4(v[i])}");
            var loops = BoundaryLoops(mesh);
            sb.AppendLine("   boundary loops: " + string.Join(", ", loops.Select(l => l.Count + "pts/" + PolyLength(l.Select(i => m.MultiplyPoint3x4(v[i])).ToList(), true).ToString("0") + "m")));
        }
        File.WriteAllText(ReportPath, sb.ToString());
        Debug.Log("[TestRoads] analysis written to " + ReportPath);
    }

    // ---------------- Scene setup ----------------

    const string RaceScenePath = "Assets/Scenes/ClientDemo_Akash_Scene.unity";
    const string CarModelPrefabPath = "Assets/Basemodels/Car/BASECARPROT01.prefab";
    const string MainRoadName = "road_0001";
    const string TrackInstanceName = "TestRoads_Track";
    const string CarModelName = "TestRoads_CarModel";
    static readonly Vector3 TestRoadsStartPosition = new Vector3(893.7f, 0f, 816.18f); // car spawn in TestRoads RaceScene
    static readonly float TestRoadsStartHeading = 345f;
    const float WaypointSpacing = 20f;
    const float StartLineAheadMeters = 60f;
    const float WaypointHeight = 0.45f;
    const float WaypointLaneHalfWidth = 6f;

    [MenuItem("Tools/TestRoads/3 Apply To Race Scene")]
    public static void ApplyToRaceScene()
    {
        var log = new StringBuilder();
        FixRoadMaterials(log);

        var scene = UnityEditor.SceneManagement.EditorSceneManager.OpenScene(RaceScenePath, UnityEditor.SceneManagement.OpenSceneMode.Single);
        GameObject Find(string name) => scene.GetRootGameObjects().FirstOrDefault(g => g.name == name);

        foreach (var oldName in new[] { "Ground", "StartupRoadSupport" })
        {
            var old = Find(oldName);
            if (old != null) { old.SetActive(false); log.AppendLine("disabled old " + oldName); }
        }

        var existing = Find(TrackInstanceName);
        if (existing != null) Object.DestroyImmediate(existing);
        var trackPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(TrackPrefabPath);
        var track = (GameObject)PrefabUtility.InstantiatePrefab(trackPrefab, scene);
        track.name = TrackInstanceName;
        var roadRef = track.transform.Find("Track02 road ref");
        if (roadRef != null) roadRef.gameObject.SetActive(false); // buried modelling reference, not part of the visible track
        var terrainData = BuildTerrainData(log);
        foreach (var terrain in track.GetComponentsInChildren<Terrain>(true))
        {
            terrain.terrainData = terrainData;
            var tc = terrain.GetComponent<TerrainCollider>();
            if (tc != null) tc.terrainData = terrainData;
            if (terrain.materialTemplate == null)
                terrain.materialTemplate = AssetDatabase.LoadAssetAtPath<Material>("Packages/com.unity.render-pipelines.universal/Runtime/Materials/TerrainLit.mat");
            terrain.drawTreesAndFoliage = true;
            terrain.treeBillboardDistance = 120f;
            terrain.treeDistance = 900f;
        }

        int groundLayer = LayerMask.NameToLayer("Ground"); // RaycastWheel only drives on this layer
        foreach (var t in track.GetComponentsInChildren<Transform>(true)) t.gameObject.layer = groundLayer;
        Physics.SyncTransforms();

        // Centre line of the main circuit: the road mesh is a strip of left/right vertex pairs.
        var road = track.GetComponentsInChildren<MeshFilter>(true).First(m => m.name == MainRoadName);
        var verts = road.sharedMesh.vertices;
        var centre = new List<Vector3>();
        float width = 0f;
        for (int i = 0; i + 1 < verts.Length; i += 2)
        {
            Vector3 a = road.transform.TransformPoint(verts[i]);
            Vector3 b = road.transform.TransformPoint(verts[i + 1]);
            centre.Add((a + b) * 0.5f);
            width += Vector3.Distance(a, b);
        }
        width /= Mathf.Max(1, centre.Count);
        var line = Resample(centre, WaypointSpacing);
        log.AppendLine($"centre points {centre.Count}, avg width {width:0.0} m, waypoints {line.Count}, lap {PolyLength(line, true):0} m");

        // Lap direction: the way the TestRoads car faced at its spawn.
        Vector3 startForward = Quaternion.Euler(0f, TestRoadsStartHeading, 0f) * Vector3.forward;
        int startIndex = Nearest(line, TestRoadsStartPosition);
        Vector3 lineDir = line[(startIndex + 1) % line.Count] - line[startIndex];
        if (Vector3.Dot(lineDir, startForward) < 0f)
        {
            line.Reverse();
            startIndex = Nearest(line, TestRoadsStartPosition);
        }

        // Waypoint 0 (start/finish) sits a little ahead of the grid.
        int ahead = Mathf.RoundToInt(StartLineAheadMeters / WaypointSpacing);
        int first = (startIndex + ahead) % line.Count;
        line = line.Skip(first).Concat(line.Take(first)).ToList();
        int gridIndex = (line.Count - ahead) % line.Count;

        RebuildRacingLine(Find("AI_RacingLine_F1"), line, log);

        // Player car and camera on the grid spot.
        var player = Find("F1_Body");
        Vector3 gridPoint = line[gridIndex];
        Vector3 gridForward = (line[(gridIndex + 1) % line.Count] - line[(gridIndex + line.Count - 1) % line.Count]);
        gridForward.y = 0f;
        Quaternion gridRotation = Quaternion.LookRotation(gridForward.normalized, Vector3.up);
        float groundY = GroundHeight(gridPoint, gridPoint.y);
        Vector3 oldPos = player.transform.position;
        Quaternion oldRot = player.transform.rotation;
        Vector3 newPos = new Vector3(gridPoint.x, groundY + oldPos.y, gridPoint.z); // old track ground was at y = 0
        Quaternion delta = gridRotation * Quaternion.Inverse(Quaternion.Euler(0f, oldRot.eulerAngles.y, 0f));
        foreach (var followerName in new[] { "F1_CameraTarget", "CinemachineCamera" })
        {
            var follower = Find(followerName);
            if (follower == null) continue;
            Vector3 offset = follower.transform.position - oldPos;
            follower.transform.SetPositionAndRotation(newPos + delta * offset, delta * follower.transform.rotation);
        }
        player.transform.SetPositionAndRotation(newPos, gridRotation);
        log.AppendLine($"player moved to {newPos} heading {gridRotation.eulerAngles.y:0}");

        SwapPlayerCarModel(player, log);

        UnityEditor.SceneManagement.EditorSceneManager.MarkSceneDirty(scene);
        UnityEditor.SceneManagement.EditorSceneManager.SaveScene(scene);
        File.WriteAllText("Library/TestRoadsApply.txt", log.ToString());
        Debug.Log("[TestRoads] applied to race scene\n" + log);
    }

    const string TerrainExportDir = "C:/Users/Krisna/AppData/Local/Temp/claude/s/909761598186/scratchpad/TestRoadsCopy/TerrainExport";
    const string TerrainDataPath = "Assets/TrackExport/TestRoads_TerrainData.asset";

    // The original TerrainData was saved by Unity 6.5 and can't be read here, so rebuild it from raw data.
    static TerrainData BuildTerrainData(StringBuilder log)
    {
        var existing = AssetDatabase.LoadAssetAtPath<TerrainData>(TerrainDataPath);
        if (existing != null) return existing;

        var ci = System.Globalization.CultureInfo.InvariantCulture;
        var info = File.ReadAllLines(TerrainExportDir + "/info.txt");
        string Line(string key) => info.First(l => l.StartsWith(key + " "));
        var size = Line("size").Split(' ');
        int hr = int.Parse(Line("heightmapResolution").Split(' ')[1]);
        var ap = Line("alphamapResolution").Split(' ');
        int ar = int.Parse(ap[1]), layerCount = int.Parse(ap[3]);

        var td = new TerrainData();
        td.heightmapResolution = hr;
        td.size = new Vector3(float.Parse(size[1], ci), float.Parse(size[2], ci), float.Parse(size[3], ci));

        var heights = new float[hr, hr];
        using (var r = new BinaryReader(File.OpenRead(TerrainExportDir + "/heights.bytes")))
            for (int y = 0; y < hr; y++) for (int x = 0; x < hr; x++) heights[y, x] = r.ReadSingle();
        td.SetHeights(0, 0, heights);

        td.terrainLayers = info.Where(l => l.StartsWith("layer ")).Select(l => AssetDatabase.LoadAssetAtPath<TerrainLayer>(AssetDatabase.GUIDToAssetPath(l.Split(' ')[1]))).ToArray();
        td.alphamapResolution = ar;
        var alpha = new float[ar, ar, layerCount];
        using (var r = new BinaryReader(File.OpenRead(TerrainExportDir + "/alphamaps.bytes")))
            for (int y = 0; y < ar; y++) for (int x = 0; x < ar; x++) for (int l = 0; l < layerCount; l++) alpha[y, x, l] = r.ReadSingle();
        td.SetAlphamaps(0, 0, alpha);

        var protos = info.Where(l => l.StartsWith("treeproto ")).Select(l => new TreePrototype { prefab = AssetDatabase.LoadAssetAtPath<GameObject>(AssetDatabase.GUIDToAssetPath(l.Split(' ')[1])) }).ToArray();
        if (protos.All(p => p.prefab != null))
        {
            td.treePrototypes = protos;
            using (var r = new BinaryReader(File.OpenRead(TerrainExportDir + "/trees.bytes")))
            {
                int count = r.ReadInt32();
                var trees = new TreeInstance[count];
                for (int i = 0; i < count; i++)
                {
                    trees[i] = new TreeInstance
                    {
                        position = new Vector3(r.ReadSingle(), r.ReadSingle(), r.ReadSingle()),
                        widthScale = r.ReadSingle(), heightScale = r.ReadSingle(), rotation = r.ReadSingle(),
                        prototypeIndex = r.ReadInt32(), color = Color.white, lightmapColor = Color.white
                    };
                }
                td.SetTreeInstances(trees, true);
                log.AppendLine("terrain trees: " + count);
            }
        }
        else log.AppendLine("terrain trees skipped: tree prefabs did not import");

        AssetDatabase.CreateAsset(td, TerrainDataPath);
        if (AssetDatabase.LoadMainAssetAtPath("Assets/New Terrain.asset") == null && File.Exists("Assets/New Terrain.asset"))
            AssetDatabase.DeleteAsset("Assets/New Terrain.asset"); // unreadable 6.5 copy
        AssetDatabase.SaveAssets();
        log.AppendLine($"terrain rebuilt: {td.size} heightmap {hr} layers {td.terrainLayers.Count(l => l != null)}/{layerCount}");
        return td;
    }

    // ---------------- Look: grass, terrain, light, sky, post-processing, quality ----------------

    const string VolumeProfilePath = "Assets/TrackExport/TestRoads_VolumeProfile.asset";

    [MenuItem("Tools/TestRoads/4 Match TestRoads Look")]
    public static void MatchTestRoadsLook()
    {
        var log = new StringBuilder();
        var scene = UnityEditor.SceneManagement.EditorSceneManager.OpenScene(RaceScenePath, UnityEditor.SceneManagement.OpenSceneMode.Single);
        var ci = System.Globalization.CultureInfo.InvariantCulture;
        var look = File.ReadAllLines(TerrainExportDir + "/look.txt");
        string Val(string key) => look.First(l => l.StartsWith(key + " ")).Substring(key.Length + 1).Trim();
        float Fl(string key) => float.Parse(Val(key).Split(' ')[0], ci);

        // Grass / bush detail layers.
        var td = AssetDatabase.LoadAssetAtPath<TerrainData>(TerrainDataPath);
        var detailLines = look.Where(l => l.StartsWith("detail ")).ToList();
        var protos = new List<DetailPrototype>();
        foreach (var line in detailLines)
        {
            var kv = line.Split(' ').Skip(2).Select(t => t.Split('=')).Where(p => p.Length == 2).ToDictionary(p => p[0], p => p[1]);
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(AssetDatabase.GUIDToAssetPath(kv["guid"]));
            ColorUtility.TryParseHtmlString("#" + kv["healthy"], out var healthy);
            ColorUtility.TryParseHtmlString("#" + kv["dry"], out var dry);
            protos.Add(new DetailPrototype
            {
                usePrototypeMesh = true, prototype = prefab, renderMode = (DetailRenderMode)int.Parse(kv["renderMode"]),
                useInstancing = bool.Parse(kv["useInstancing"]),
                minWidth = float.Parse(kv["minW"], ci), maxWidth = float.Parse(kv["maxW"], ci),
                minHeight = float.Parse(kv["minH"], ci), maxHeight = float.Parse(kv["maxH"], ci),
                noiseSeed = int.Parse(kv["noiseSeed"]), noiseSpread = float.Parse(kv["noiseSpread"], ci),
                density = float.Parse(kv["density"], ci), holeEdgePadding = float.Parse(kv["holeEdge"], ci),
                healthyColor = healthy, dryColor = dry,
                alignToGround = float.Parse(kv["alignToGround"], ci), positionJitter = float.Parse(kv["posJitter"], ci),
                useDensityScaling = bool.Parse(kv["useDensityScaling"]), targetCoverage = float.Parse(kv["targetCoverage"], ci)
            });
            log.AppendLine("detail prototype: " + (prefab ? AssetDatabase.GetAssetPath(prefab) : "MISSING " + kv["guid"]));
        }
        var res = Val("td.detailResolution").Split(' ');
        td.SetDetailResolution(int.Parse(res[0]), int.Parse(res[1]));
        td.SetDetailScatterMode((DetailScatterMode)int.Parse(Val("td.detailScatterMode")));
        td.detailPrototypes = protos.ToArray();
        for (int i = 0; i < protos.Count; i++)
        {
            using (var r = new BinaryReader(File.OpenRead($"{TerrainExportDir}/detail{i}.bytes")))
            {
                int w = r.ReadInt32(), h = r.ReadInt32();
                var layer = new int[h, w];
                for (int y = 0; y < h; y++) for (int x = 0; x < w; x++) layer[y, x] = r.ReadUInt16();
                td.SetDetailLayer(0, 0, i, layer);
            }
        }
        td.wavingGrassStrength = Fl("td.wavingGrassStrength");
        td.wavingGrassAmount = Fl("td.wavingGrassAmount");
        td.wavingGrassSpeed = Fl("td.wavingGrassSpeed");
        ColorUtility.TryParseHtmlString("#" + Val("td.wavingGrassTint"), out var tint);
        td.wavingGrassTint = tint;
        td.baseMapResolution = int.Parse(Val("td.baseMapResolution"));
        EditorUtility.SetDirty(td);
        log.AppendLine($"grass layers added: {protos.Count}");

        // Texture painting (splat weights) exactly as exported from TestRoads.
        {
            var infoLine = File.ReadAllLines(TerrainExportDir + "/info.txt").First(l => l.StartsWith("alphamapResolution "));
            var parts = infoLine.Split(' ');
            int ar = int.Parse(parts[1]), layerCount = int.Parse(parts[3]);
            if (td.alphamapResolution != ar) td.alphamapResolution = ar;
            if (td.terrainLayers.Length != layerCount) throw new System.Exception($"terrain has {td.terrainLayers.Length} layers, export has {layerCount}");
            var alpha = new float[ar, ar, layerCount];
            using (var r = new BinaryReader(File.OpenRead(TerrainExportDir + "/alphamaps.bytes")))
                for (int y = 0; y < ar; y++) for (int x = 0; x < ar; x++) for (int l = 0; l < layerCount; l++) alpha[y, x, l] = r.ReadSingle();
            td.SetAlphamaps(0, 0, alpha);
            td.SetBaseMapDirty();
            var check = td.GetAlphamaps(653, 599, 1, 1);
            log.AppendLine($"splat weights applied ({ar}x{ar}x{layerCount}); at start: layer4={check[0, 0, 4]:0.00}");
        }

        // Terrain layers without a mask map: on Android (ASTC, always has alpha) URP 17.0 TerrainLit takes smoothness from
        // the albedo alpha (=1), so the ground turns mirror-like. TestRoads (Unity 6.5) uses the layer's constant smoothness
        // (0). A flat mask map (metallic 0, AO 1, height 0, smoothness 0) gives the same matte result on every platform.
        var flatMask = GetFlatMaskTexture();
        foreach (var layer in td.terrainLayers)
        {
            if (layer == null || layer.maskMapTexture != null) continue;
            layer.maskMapTexture = flatMask;
            layer.maskMapRemapMin = Vector4.zero;
            layer.maskMapRemapMax = Vector4.one;
            EditorUtility.SetDirty(layer);
            log.AppendLine("matte mask map added to terrain layer " + layer.name);
        }

        // Terrain component settings (per instance in the scene).
        var terrain = Object.FindAnyObjectByType<Terrain>();
        terrain.terrainData = td;
        // TestRoads' terrain is flat at y=0, level with the road; the EasyRoads shader drew the road on top with a depth
        // offset. Our road uses URP/Lit, so sink the terrain slightly instead to keep the road visible.
        var tp = terrain.transform.position;
        terrain.transform.position = new Vector3(tp.x, -0.1f, tp.z);
        PrefabUtility.RecordPrefabInstancePropertyModifications(terrain.transform);
        var terrainCollider = terrain.GetComponent<TerrainCollider>();
        if (terrainCollider != null) terrainCollider.terrainData = td;
        PrefabUtility.RecordPrefabInstancePropertyModifications(terrain);
        if (terrainCollider != null) PrefabUtility.RecordPrefabInstancePropertyModifications(terrainCollider);
        terrain.heightmapPixelError = Fl("terrain.heightmapPixelError");
        terrain.basemapDistance = Fl("terrain.basemapDistance");
        terrain.shadowCastingMode = (UnityEngine.Rendering.ShadowCastingMode)int.Parse(Val("terrain.shadowCastingMode"));
        terrain.drawInstanced = bool.Parse(Val("terrain.drawInstanced"));
        terrain.detailObjectDistance = Fl("terrain.detailObjectDistance");
        terrain.detailObjectDensity = Fl("terrain.detailObjectDensity");
        terrain.treeDistance = Fl("terrain.treeDistance");
        terrain.treeBillboardDistance = Fl("terrain.treeBillboardDistance");
        terrain.treeCrossFadeLength = Fl("terrain.treeCrossFadeLength");
        terrain.treeMaximumFullLODCount = int.Parse(Val("terrain.treeMaximumFullLODCount"));
        terrain.treeLODBiasMultiplier = Fl("terrain.treeLODBiasMultiplier");
        terrain.drawTreesAndFoliage = true;
        terrain.reflectionProbeUsage = (UnityEngine.Rendering.ReflectionProbeUsage)int.Parse(Val("terrain.reflectionProbeUsage"));
        PrefabUtility.RecordPrefabInstancePropertyModifications(terrain);
        log.AppendLine("terrain settings copied, terrainData=" + (terrain.terrainData ? terrain.terrainData.name : "NONE"));

        // Sun.
        var lightLine = look.First(l => l.StartsWith("light "));
        var lkv = lightLine.Split(' ').Select(t => t.Split('=')).Where(p => p.Length == 2).ToDictionary(p => p[0], p => p[1]);
        var sun = Object.FindObjectsByType<Light>(FindObjectsInactive.Exclude, FindObjectsSortMode.None).FirstOrDefault(l => l.type == LightType.Directional);
        if (sun != null)
        {
            var rot = lkv["rot"].Split(',').Select(v => float.Parse(v, ci)).ToArray();
            sun.transform.rotation = Quaternion.Euler(rot[0], rot[1], rot[2]);
            sun.intensity = float.Parse(lkv["intensity"], ci);
            ColorUtility.TryParseHtmlString("#" + lkv["color"], out var lc); sun.color = lc;
            sun.useColorTemperature = bool.Parse(lkv["useTemp"]);
            sun.colorTemperature = float.Parse(lkv["temp"], ci);
            sun.shadows = (LightShadows)int.Parse(lkv["shadows"]);
            sun.shadowStrength = float.Parse(lkv["strength"], ci);
            sun.shadowBias = float.Parse(lkv["bias"], ci);
            sun.shadowNormalBias = float.Parse(lkv["normalBias"], ci);
            sun.bounceIntensity = float.Parse(lkv["indirect"], ci);
            log.AppendLine("sun copied onto " + sun.name);
        }

        // Sky and ambient light: default procedural skybox, skybox ambient, no fog.
        RenderSettings.skybox = AssetDatabase.GetBuiltinExtraResource<Material>("Default-Skybox.mat");
        RenderSettings.ambientMode = UnityEngine.Rendering.AmbientMode.Skybox;
        RenderSettings.ambientIntensity = 1f;
        RenderSettings.fog = false;
        RenderSettings.reflectionIntensity = 1f;
        RenderSettings.sun = sun;
        DynamicGI.UpdateEnvironment();

        // Post-processing profile identical to TestRoads' SampleSceneProfile.
        var profile = AssetDatabase.LoadAssetAtPath<UnityEngine.Rendering.VolumeProfile>(VolumeProfilePath);
        if (profile == null)
        {
            profile = ScriptableObject.CreateInstance<UnityEngine.Rendering.VolumeProfile>();
            AssetDatabase.CreateAsset(profile, VolumeProfilePath);
        }
        foreach (var c in profile.components.ToList()) { profile.Remove(c.GetType()); Object.DestroyImmediate(c, true); }
        var tone = profile.Add<UnityEngine.Rendering.Universal.Tonemapping>(true);
        tone.mode.Override(UnityEngine.Rendering.Universal.TonemappingMode.Neutral);
        var bloom = profile.Add<UnityEngine.Rendering.Universal.Bloom>(true);
        bloom.threshold.Override(1f); bloom.intensity.Override(0.25f); bloom.scatter.Override(0.5f); bloom.highQualityFiltering.Override(true);
        var vignette = profile.Add<UnityEngine.Rendering.Universal.Vignette>(true);
        vignette.intensity.Override(0.2f);
        var motion = profile.Add<UnityEngine.Rendering.Universal.MotionBlur>(true);
        motion.active = false; motion.intensity.Override(0.6f); motion.quality.Override(UnityEngine.Rendering.Universal.MotionBlurQuality.High);
        foreach (var c in profile.components) { c.name = c.GetType().Name; if (!AssetDatabase.Contains(c)) AssetDatabase.AddObjectToAsset(c, profile); }
        EditorUtility.SetDirty(profile);
        var volume = Object.FindObjectsByType<UnityEngine.Rendering.Volume>(FindObjectsInactive.Exclude, FindObjectsSortMode.None).FirstOrDefault(v => v.isGlobal);
        if (volume != null) { volume.sharedProfile = profile; volume.weight = 1f; log.AppendLine("post-processing profile set on " + volume.name); }

        // Cameras: post-processing on, HDR, same far clip; field of view stays with our chase camera.
        foreach (var cam in Object.FindObjectsByType<Camera>(FindObjectsInactive.Include, FindObjectsSortMode.None))
        {
            cam.allowHDR = true;
            cam.farClipPlane = Mathf.Max(cam.farClipPlane, 1000f);
            cam.clearFlags = CameraClearFlags.Skybox;
            var data = cam.GetComponent<UnityEngine.Rendering.Universal.UniversalAdditionalCameraData>();
            if (data != null) { data.renderPostProcessing = true; data.antialiasing = UnityEngine.Rendering.Universal.AntialiasingMode.None; }
            log.AppendLine("camera " + cam.name + " post-processing on");
        }

        // Quality: TestRoads renders with its "PC" level; use ours (identical URP settings) in the Editor and on Android for now.
        int pc = System.Array.IndexOf(QualitySettings.names, "PC");
        if (pc >= 0)
        {
            var qs = new SerializedObject(AssetDatabase.LoadAllAssetsAtPath("ProjectSettings/QualitySettings.asset")[0]);
            var map = qs.FindProperty("m_PerPlatformDefaultQuality");
            for (int i = 0; i < map.arraySize; i++)
            {
                var entry = map.GetArrayElementAtIndex(i);
                if (entry.FindPropertyRelative("first").stringValue == "Android")
                    entry.FindPropertyRelative("second").intValue = pc;
            }
            qs.FindProperty("m_CurrentQuality").intValue = pc;
            qs.ApplyModifiedPropertiesWithoutUndo();
            QualitySettings.SetQualityLevel(pc, true);
            log.AppendLine("quality: PC (Android default + Editor)");
        }

        UnityEditor.SceneManagement.EditorSceneManager.MarkSceneDirty(scene);
        UnityEditor.SceneManagement.EditorSceneManager.SaveScene(scene);
        AssetDatabase.SaveAssets();
        File.WriteAllText("Library/TestRoadsLook.txt", log.ToString());
        Debug.Log("[TestRoads] look matched\n" + log);
    }

    // Steering, auto-acceleration and brake button values live in Assets/Resources/PlayerControlSettings.asset (shared by both tracks).

    [MenuItem("Tools/TestRoads/Run Steering Test (Play mode)")]
    public static void RunSteeringTest()
    {
        if (!EditorApplication.isPlaying) { Debug.LogWarning("Enter Play mode first"); return; }
        var existing = Object.FindAnyObjectByType<SteeringFeelTest>();
        if (existing) Object.Destroy(existing.gameObject);
        new GameObject("SteeringFeelTest").AddComponent<SteeringFeelTest>();
    }

    [MenuItem("Tools/TestRoads/Run Steering Trace (Play mode)")]
    public static void RunSteeringTrace()
    {
        if (!EditorApplication.isPlaying) { Debug.LogWarning("Enter Play mode first"); return; }
        var t = new GameObject("SteeringFeelTest").AddComponent<SteeringFeelTest>();
        t.runDetailTrace = true; t.runResponseTest = false; t.runLapTest = false;
        t.reportPath = "Library/SteeringTraceHeader.txt";
    }

    [MenuItem("Tools/TestRoads/Run Steering Lap Only (Play mode)")]
    public static void RunSteeringLapOnly()
    {
        if (!EditorApplication.isPlaying) { Debug.LogWarning("Enter Play mode first"); return; }
        var t = new GameObject("SteeringFeelTest").AddComponent<SteeringFeelTest>();
        t.runResponseTest = false;
    }

    // The car's body box reached below the wheels' fully-compressed height, so with downforce it rested on the road and its
    // friction stopped the car from turning at speed. Raise the box bottom to sit just above the road at full suspension bump.
    [MenuItem("Tools/TestRoads/7 Fix Car Body Collider")]
    public static void FixCarBodyCollider()
    {
        const string prefabPath = "Assets/Prefabs/F1_Body.prefab";
        const float clearanceAtFullBump = 0.12f;
        var root = PrefabUtility.LoadPrefabContents(prefabPath);
        try
        {
            var box = root.GetComponent<BoxCollider>();
            var wheels = root.GetComponentsInChildren<RaycastWheel>(true);
            if (box == null || wheels.Length == 0) { Debug.LogError("F1_Body: box collider or wheels missing"); return; }
            float lowestAllowed = float.MaxValue;
            foreach (var w in wheels)
            {
                // wheel anchor height in the root's local space; at full bump the anchor sits wheelRadius above the road
                float anchorY = root.transform.InverseTransformPoint(w.transform.position).y;
                lowestAllowed = Mathf.Min(lowestAllowed, anchorY - w.wheelRadius + clearanceAtFullBump);
            }
            float top = box.center.y + box.size.y * 0.5f;
            float bottom = box.center.y - box.size.y * 0.5f;
            if (bottom >= lowestAllowed - 0.001f) { Debug.Log($"F1_Body box already clear (bottom {bottom:0.000}, allowed {lowestAllowed:0.000})"); return; }
            box.size = new Vector3(box.size.x, top - lowestAllowed, box.size.z);
            box.center = new Vector3(box.center.x, (top + lowestAllowed) * 0.5f, box.center.z);
            PrefabUtility.SaveAsPrefabAsset(root, prefabPath);
            Debug.Log($"[TestRoads] F1_Body box bottom raised from {bottom:0.000} to {lowestAllowed:0.000} (local), size {box.size}, center {box.center}");
        }
        finally { PrefabUtility.UnloadPrefabContents(root); }
    }

    const string FlatMaskPath = "Assets/TrackExport/TerrainMask_Matte.png";

    static Texture2D GetFlatMaskTexture()
    {
        if (!File.Exists(FlatMaskPath))
        {
            var tex = new Texture2D(4, 4, TextureFormat.RGBA32, false);
            var px = new Color32[16];
            for (int i = 0; i < px.Length; i++) px[i] = new Color32(0, 255, 0, 0); // R metallic, G AO, B height, A smoothness
            tex.SetPixels32(px);
            tex.Apply();
            File.WriteAllBytes(FlatMaskPath, tex.EncodeToPNG());
            Object.DestroyImmediate(tex);
            AssetDatabase.ImportAsset(FlatMaskPath);
        }
        var importer = (TextureImporter)AssetImporter.GetAtPath(FlatMaskPath);
        if (importer.sRGBTexture || importer.textureCompression != TextureImporterCompression.Uncompressed || importer.mipmapEnabled)
        {
            importer.sRGBTexture = false;
            importer.mipmapEnabled = false;
            importer.alphaSource = TextureImporterAlphaSource.FromInput;
            importer.textureCompression = TextureImporterCompression.Uncompressed;
            importer.SaveAndReimport();
        }
        return AssetDatabase.LoadAssetAtPath<Texture2D>(FlatMaskPath);
    }

    [MenuItem("Tools/TestRoads/Diagnose Terrain")]
    public static void DiagnoseTerrain()
    {
        var sb = new StringBuilder();
        foreach (var t in Object.FindObjectsByType<Terrain>(FindObjectsInactive.Include, FindObjectsSortMode.None))
        {
            var d = t.terrainData;
            sb.AppendLine($"terrain {t.name} active={t.gameObject.activeInHierarchy} pos={t.transform.position} data={(d ? AssetDatabase.GetAssetPath(d) : "NONE")}");
            if (!d) continue;
            var h = d.GetHeights(0, 0, d.heightmapResolution, d.heightmapResolution);
            float mn = 1, mx = 0; foreach (var v in h) { mn = Mathf.Min(mn, v); mx = Mathf.Max(mx, v); }
            sb.AppendLine($"  size={d.size} res={d.heightmapResolution} heights {mn}..{mx} (world {mn * d.size.y}..{mx * d.size.y})");
            sb.AppendLine($"  trees={d.treeInstanceCount} protos={d.treePrototypes.Length} layers={d.terrainLayers.Length} details={d.detailPrototypes.Length} detailRes={d.detailResolution}");
            sb.AppendLine($"  treeDistance={t.treeDistance} drawTrees={t.drawTreesAndFoliage} detailDist={t.detailObjectDistance}");
            foreach (var tp in d.treePrototypes)
            {
                sb.AppendLine("  treeProto " + (tp.prefab ? AssetDatabase.GetAssetPath(tp.prefab) : "NULL"));
                if (tp.prefab) foreach (var r in tp.prefab.GetComponentsInChildren<Renderer>(true))
                    sb.AppendLine("    renderer " + r.name + " mats " + string.Join(",", r.sharedMaterials.Select(m => m ? m.name + "[" + m.shader.name + (m.shader.isSupported ? "" : " UNSUPPORTED") + "]" : "null")));
            }
            for (int x = 620; x < 700; x += 12)
            {
                var w = d.GetAlphamaps(x, 599, 1, 1);
                var vals = new List<string>();
                for (int l = 0; l < w.GetLength(2); l++) vals.Add(w[0, 0, l].ToString("0.00"));
                sb.AppendLine($"  alpha x={x} y=599: " + string.Join(" ", vals));
            }
            for (int l = 0; l < d.terrainLayers.Length; l++)
            {
                var tl = d.terrainLayers[l];
                sb.AppendLine($"  layer{l} {(tl ? tl.name : "null")} diffuse={(tl && tl.diffuseTexture ? tl.diffuseTexture.name + " " + tl.diffuseTexture.graphicsFormat : "none")} tile={(tl ? tl.tileSize.ToString() : "")}");
            }
            sb.AppendLine($"  alphamapTextures={d.alphamapTextureCount} material={(t.materialTemplate ? t.materialTemplate.shader.name : "none")}");
            for (int i = 0; i < Mathf.Min(3, d.treeInstanceCount); i++)
            {
                var ti = d.GetTreeInstance(i);
                sb.AppendLine($"  tree{i} pos={ti.position} w={ti.widthScale} h={ti.heightScale} proto={ti.prototypeIndex}");
            }
            var road = GameObject.Find(MainRoadName);
            if (road)
            {
                var r = road.GetComponentInChildren<Renderer>();
                sb.AppendLine($"  road active={road.activeInHierarchy} bounds={(r ? r.bounds.ToString() : "no renderer")}");
                if (r) sb.AppendLine($"  terrain height at road centre={t.SampleHeight(r.bounds.center) + t.transform.position.y}");
            }
        }
        File.WriteAllText("Library/TestRoadsDiag.txt", sb.ToString());
        Debug.Log(sb.ToString());
    }

    static void FixRoadMaterials(StringBuilder log)
    {
        var lit = Shader.Find("Universal Render Pipeline/Lit");
        foreach (var guid in AssetDatabase.FindAssets("t:Material", new[] { "Assets/EasyRoads3D" }))
        {
            string path = AssetDatabase.GUIDToAssetPath(guid);
            var mat = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (mat == null || mat.shader == lit) continue;
            var albedo = mat.HasProperty("_MainTex") ? mat.GetTexture("_MainTex") : null;
            var normal = mat.HasProperty("_BumpMap") ? mat.GetTexture("_BumpMap") : null;
            Color color = mat.HasProperty("_Color") ? mat.GetColor("_Color") : Color.white;
            mat.shader = lit;
            if (albedo != null) { mat.SetTexture("_BaseMap", albedo); mat.SetTextureScale("_BaseMap", Vector2.one); }
            mat.SetColor("_BaseColor", color);
            if (normal != null) { mat.SetTexture("_BumpMap", normal); mat.EnableKeyword("_NORMALMAP"); }
            mat.SetFloat("_Metallic", 0f);
            mat.SetFloat("_Smoothness", 0.2f);
            EditorUtility.SetDirty(mat);
            log.AppendLine("material -> URP Lit: " + path);
        }
        AssetDatabase.SaveAssets();
    }

    static void RebuildRacingLine(GameObject racingLineGo, List<Vector3> line, StringBuilder log)
    {
        for (int i = racingLineGo.transform.childCount - 1; i >= 0; i--)
            Object.DestroyImmediate(racingLineGo.transform.GetChild(i).gameObject);

        int n = line.Count;
        for (int i = 0; i < n; i++)
        {
            Vector3 p = line[i];
            p.y = GroundHeight(p, p.y) + WaypointHeight;
            var wpGo = new GameObject($"AI_Waypoint_{i:000}");
            wpGo.transform.SetParent(racingLineGo.transform, false);
            wpGo.transform.position = p;
            Vector3 fwd = line[(i + 1) % n] - line[(i + n - 1) % n]; fwd.y = 0f;
            wpGo.transform.rotation = Quaternion.LookRotation(fwd.normalized, Vector3.up);

            // Corner sharpness over the next ~80 m sets the target speed.
            float maxTurn = 0f;
            Vector3 d0 = line[(i + 1) % n] - line[i]; d0.y = 0f;
            for (int k = 2; k <= 4; k++)
            {
                Vector3 dk = line[(i + k + 1) % n] - line[(i + k) % n]; dk.y = 0f;
                maxTurn = Mathf.Max(maxTurn, Vector3.Angle(d0, dk));
            }
            var wp = wpGo.AddComponent<AIRacingWaypoint>();
            wp.targetSpeedKmh = Mathf.Round(Mathf.Lerp(300f, 85f, Mathf.InverseLerp(4f, 55f, maxTurn)));
            wp.laneWidth = WaypointLaneHalfWidth;
            wp.overtakeWidth = 4f;
        }

        var racingLine = racingLineGo.GetComponent<AIRacingLine>();
        racingLine.loop = true;
        racingLine.RefreshWaypoints();
        EditorUtility.SetDirty(racingLine);
        log.AppendLine($"racing line rebuilt: {n} waypoints");
    }

    static void SwapPlayerCarModel(GameObject player, StringBuilder log)
    {
        var coordinator = player.GetComponent<VehiclePhysicsCoordinator>();
        var old = player.transform.Find(CarModelName);
        if (old != null) Object.DestroyImmediate(old.gameObject);

        Transform oldVisual = player.transform.Find("Car_Model");
        var oldRenderers = oldVisual != null ? oldVisual.GetComponentsInChildren<Renderer>(true) : new Renderer[0];
        float oldBottom = float.MaxValue;
        foreach (var r in oldRenderers) if (r.enabled && r.gameObject.activeInHierarchy && !(r is ParticleSystemRenderer)) oldBottom = Mathf.Min(oldBottom, r.bounds.min.y);

        var modelPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(CarModelPrefabPath);
        var model = (GameObject)PrefabUtility.InstantiatePrefab(modelPrefab, player.transform);
        PrefabUtility.UnpackPrefabInstance(model, PrefabUnpackMode.Completely, InteractionMode.AutomatedAction);
        model.name = CarModelName;
        model.transform.localPosition = Vector3.zero;
        model.transform.localRotation = Quaternion.identity;
        foreach (var c in model.GetComponentsInChildren<Component>(true))
        {
            if (c is Transform || c is MeshFilter || c is Renderer) continue;
            Object.DestroyImmediate(c);
        }

        // Scale so the model's wheelbase matches the physics wheels, then line up axles and ground.
        var fl = player.transform.Find("FL"); var rl = player.transform.Find("RL");
        var frontAxle = FindDeep(model.transform, "front_tire.010");
        var rearAxle = FindDeep(model.transform, "front_tire.009");
        if (fl != null && rl != null && frontAxle != null && rearAxle != null)
        {
            float ourWheelbase = Vector3.Distance(fl.position, rl.position);
            Bounds fb = RenderBounds(frontAxle), rb = RenderBounds(rearAxle);
            float theirWheelbase = Vector3.Distance(fb.center, rb.center);
            model.transform.localScale *= ourWheelbase / Mathf.Max(0.01f, theirWheelbase);

            fb = RenderBounds(frontAxle); rb = RenderBounds(rearAxle);
            Vector3 theirMid = (fb.center + rb.center) * 0.5f;
            Vector3 ourMid = (fl.position + rl.position) * 0.5f;
            Vector3 shift = player.transform.forward * Vector3.Dot(ourMid - theirMid, player.transform.forward);
            model.transform.position += shift;
            log.AppendLine($"car model scaled by {ourWheelbase / theirWheelbase:0.000} (wheelbase {ourWheelbase:0.00} m)");
        }
        else log.AppendLine("car model: axle meshes or wheels not found, kept default scale");

        Bounds all = RenderBounds(model.transform);
        if (oldBottom < float.MaxValue)
            model.transform.position += Vector3.up * (oldBottom - all.min.y);

        foreach (var r in oldRenderers) r.enabled = false;
        if (coordinator != null)
        {
            var so = new SerializedObject(coordinator);
            so.FindProperty("visualBody").objectReferenceValue = model.transform;
            so.ApplyModifiedPropertiesWithoutUndo();
        }
        log.AppendLine($"player car model swapped; old visual renderers hidden: {oldRenderers.Length}");
    }

    static Transform FindDeep(Transform root, string name)
    {
        foreach (var t in root.GetComponentsInChildren<Transform>(true)) if (t.name == name) return t;
        return null;
    }

    static Bounds RenderBounds(Transform root)
    {
        var rs = root.GetComponentsInChildren<Renderer>(true);
        var b = rs.Length > 0 ? rs[0].bounds : new Bounds(root.position, Vector3.zero);
        foreach (var r in rs) b.Encapsulate(r.bounds);
        return b;
    }

    static float GroundHeight(Vector3 around, float fallback)
    {
        var hits = Physics.RaycastAll(around + Vector3.up * 30f, Vector3.down, 80f, ~0, QueryTriggerInteraction.Ignore);
        float best = float.MaxValue, y = fallback;
        foreach (var h in hits)
        {
            if (h.rigidbody != null) continue;
            float d = Mathf.Abs(h.point.y - around.y);
            if (d < best) { best = d; y = h.point.y; }
        }
        return y;
    }

    static int Nearest(List<Vector3> pts, Vector3 p)
    {
        int best = 0; float bd = float.MaxValue;
        for (int i = 0; i < pts.Count; i++)
        {
            Vector3 d = pts[i] - p; d.y = 0f;
            if (d.sqrMagnitude < bd) { bd = d.sqrMagnitude; best = i; }
        }
        return best;
    }

    static List<Vector3> Resample(List<Vector3> pts, float spacing)
    {
        var result = new List<Vector3> { pts[0] };
        float carry = 0f;
        int n = pts.Count;
        for (int i = 0; i < n; i++)
        {
            Vector3 a = pts[i], b = pts[(i + 1) % n];
            float seg = Vector3.Distance(a, b);
            float t = spacing - carry;
            while (t <= seg)
            {
                result.Add(Vector3.Lerp(a, b, t / seg));
                t += spacing;
            }
            carry = seg - (t - spacing);
        }
        if (result.Count > 1 && Vector3.Distance(result[result.Count - 1], result[0]) < spacing * 0.5f)
            result.RemoveAt(result.Count - 1);
        return result;
    }

    public static List<List<int>> BoundaryLoops(Mesh mesh)
    {
        var verts = mesh.vertices;
        // Weld vertices by position so seams don't count as boundaries.
        var weld = new int[verts.Length];
        var map = new Dictionary<Vector3Int, int>();
        for (int i = 0; i < verts.Length; i++)
        {
            var key = Vector3Int.RoundToInt(verts[i] * 100f);
            if (!map.TryGetValue(key, out int w)) { w = i; map[key] = i; }
            weld[i] = w;
        }

        var tris = mesh.triangles;
        var edgeCount = new Dictionary<(int, int), int>();
        for (int t = 0; t < tris.Length; t += 3)
        {
            for (int e = 0; e < 3; e++)
            {
                int a = weld[tris[t + e]], b = weld[tris[t + (e + 1) % 3]];
                if (a == b) continue;
                var key = a < b ? (a, b) : (b, a);
                edgeCount[key] = edgeCount.TryGetValue(key, out int c) ? c + 1 : 1;
            }
        }

        var adj = new Dictionary<int, List<int>>();
        foreach (var kv in edgeCount)
        {
            if (kv.Value != 1) continue;
            (int a, int b) = kv.Key;
            if (!adj.ContainsKey(a)) adj[a] = new List<int>();
            if (!adj.ContainsKey(b)) adj[b] = new List<int>();
            adj[a].Add(b); adj[b].Add(a);
        }

        var loops = new List<List<int>>();
        var visited = new HashSet<int>();
        foreach (int start in adj.Keys)
        {
            if (visited.Contains(start)) continue;
            var loop = new List<int>();
            int prev = -1, cur = start;
            while (cur != -1 && !visited.Contains(cur))
            {
                visited.Add(cur);
                loop.Add(cur);
                int next = -1;
                foreach (int n in adj[cur]) if (n != prev && !visited.Contains(n)) { next = n; break; }
                prev = cur; cur = next;
            }
            loops.Add(loop);
        }
        loops.Sort((x, y) => y.Count.CompareTo(x.Count));
        return loops;
    }

    public static float PolyLength(List<Vector3> pts, bool closed)
    {
        float len = 0f;
        for (int i = 1; i < pts.Count; i++) len += Vector3.Distance(pts[i - 1], pts[i]);
        if (closed && pts.Count > 1) len += Vector3.Distance(pts[pts.Count - 1], pts[0]);
        return len;
    }
}
