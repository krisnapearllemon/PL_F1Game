using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;

// One-off setup for the pregame flow and the two race scenes. Run the menu items in order.
public static class PreGameTracksSetup
{
    const string Track02Package = "C:/Users/Krisna/AppData/Local/Temp/claude/s/268015139102/scratchpad/Track02Copy/Track02Environment.unitypackage";
    const string EnvPrefabPath = "Assets/Track02Export/Track02_Environment.prefab";
    const string SkyboxPath = "Assets/Skybox/Skybox02/Skybox02.mat";
    const string CurrentRaceScene = "Assets/Scenes/ClientDemo_Akash_Scene.unity";
    const string OriginalRaceScene = "Assets/Scenes/ClientDemo_OriginalTrack_Scene.unity";
    const string OriginalSourceScene = "Assets/Scenes/Akash_Scene.unity"; // still has the original track's racing line and grid spot
    const string PreGameScene = "Assets/PreGame/Scenes/F1PreGameScene.unity";
    const string MenuScene = "Assets/Scenes/ClientDemo_Menu.unity";
    const string CarModelPath = "Assets/Basemodels/Car/BASECARPROT01.prefab";
    const string PaintDir = "Assets/Resources/CarPaints";
    const string EnvName = "Track02_Environment";
    const float DisplayCarScale = 0.5f;
    // Display car spot: as close to the garage camera as it fits without touching the UI.
    static readonly Vector3 DisplayCarPosition = new Vector3(-0.236f, 0.05f, -7.247f);
    const string LogPath = "Library/PreGameTracksSetup.txt";

    // ---------------------------------------------------------------- 1
    [MenuItem("Tools/PreGame/1 Import Track02 Environment")]
    public static void ImportTrack02()
    {
        AssetDatabase.ImportPackage(Track02Package, false);
        Debug.Log("[PreGame] Track02 package import started");
    }

    // ---------------------------------------------------------------- 2
    [MenuItem("Tools/PreGame/2 Generate Car Paints")]
    public static void GenerateCarPaints()
    {
        var log = new StringBuilder();
        Directory.CreateDirectory(PaintDir);
        var originals = CarPaintCatalog.PaintedMaterials
            .Select(n => AssetDatabase.LoadAssetAtPath<Material>("Assets/Basemodels/Car/" + n + ".mat")).ToArray();
        for (int p = 1; p < CarPaintCatalog.Paints.Length; p++)
        {
            var paint = CarPaintCatalog.Paints[p];
            string dir = PaintDir + "/" + paint.id;
            Directory.CreateDirectory(dir);
            for (int m = 0; m < originals.Length; m++)
            {
                var src = originals[m];
                if (src == null) { log.AppendLine("missing material " + CarPaintCatalog.PaintedMaterials[m]); continue; }
                var mat = new Material(src) { name = src.name };
                var tex = src.GetTexture("_BaseMap") as Texture2D;
                if (tex != null)
                {
                    string texOut = $"{dir}/{src.name}_livery.png";
                    File.WriteAllBytes(texOut, Recolour(AssetDatabase.GetAssetPath(tex), paint.body, paint.accent));
                    AssetDatabase.ImportAsset(texOut);
                    mat.SetTexture("_BaseMap", AssetDatabase.LoadAssetAtPath<Texture2D>(texOut));
                    mat.SetColor("_BaseColor", Color.white);
                }
                else mat.SetColor("_BaseColor", paint.body);
                string matOut = $"{dir}/{src.name}.mat";
                AssetDatabase.DeleteAsset(matOut);
                AssetDatabase.CreateAsset(mat, matOut);
                log.AppendLine($"{paint.id}: {matOut}");
            }
            // Plain glossy paint for the body shell and engine cover.
            var body = new Material(Shader.Find("Universal Render Pipeline/Lit")) { name = CarPaintCatalog.BodyMaterial };
            body.SetColor("_BaseColor", paint.body);
            body.SetFloat("_Smoothness", 0.72f);
            body.SetFloat("_Metallic", 0.25f);
            string bodyOut = $"{dir}/{CarPaintCatalog.BodyMaterial}.mat";
            AssetDatabase.DeleteAsset(bodyOut);
            AssetDatabase.CreateAsset(body, bodyOut);
            log.AppendLine($"{paint.id}: {bodyOut}");
        }
        AssetDatabase.SaveAssets();
        Debug.Log("[PreGame] car paints generated\n" + log);
    }

    // Livery textures are blue artwork on black: black becomes the body colour, blue becomes the accent.
    static byte[] Recolour(string texPath, Color body, Color accent)
    {
        var src = new Texture2D(2, 2);
        src.LoadImage(File.ReadAllBytes(texPath));
        var px = src.GetPixels32();
        for (int i = 0; i < px.Length; i++)
        {
            Color c = px[i];
            float t = Mathf.Clamp01(Mathf.Max(c.r, c.g, c.b));
            Color o = Color.Lerp(body, accent, t);
            o.a = c.a;
            px[i] = o;
        }
        var dst = new Texture2D(src.width, src.height, TextureFormat.RGBA32, false);
        dst.SetPixels32(px);
        dst.Apply();
        return dst.EncodeToPNG();
    }

    // ---------------------------------------------------------------- 3
    [MenuItem("Tools/PreGame/3 Apply Track02 Look To Current Race Scene")]
    public static void ApplyTrack02Look()
    {
        var log = new StringBuilder();
        var scene = EditorSceneManager.OpenScene(CurrentRaceScene, OpenSceneMode.Single);
        GameObject Find(string n) => scene.GetRootGameObjects().FirstOrDefault(g => g.name == n);

        var old = Find(EnvName);
        if (old != null) Object.DestroyImmediate(old);
        var env = (GameObject)PrefabUtility.InstantiatePrefab(AssetDatabase.LoadAssetAtPath<GameObject>(EnvPrefabPath), scene);
        env.name = EnvName;
        int ground = LayerMask.NameToLayer("Ground");
        foreach (var t in env.GetComponentsInChildren<Transform>(true)) t.gameObject.layer = ground;
        log.AppendLine("added " + EnvName + ", renderers " + env.GetComponentsInChildren<Renderer>(true).Length);

        // Keep only the terrain of the earlier TestRoads import; roads and splines now come from Track02.
        var testRoads = Find("TestRoads_Track");
        if (testRoads != null)
            foreach (Transform c in testRoads.transform)
            {
                bool keep = c.GetComponent<Terrain>() != null;
                c.gameObject.SetActive(keep);
                log.AppendLine($"TestRoads_Track/{c.name} active={keep}");
            }

        var sky = AssetDatabase.LoadAssetAtPath<Material>(SkyboxPath);
        if (sky != null) { RenderSettings.skybox = sky; log.AppendLine("skybox " + sky.name); }
        RenderSettings.ambientMode = AmbientMode.Skybox;
        DynamicGI.UpdateEnvironment();

        AddPaintToPlayer(Find("F1_Body"), log);

        EditorSceneManager.MarkSceneDirty(scene);
        EditorSceneManager.SaveScene(scene);
        File.WriteAllText(LogPath, log.ToString());
        Debug.Log("[PreGame] Track02 look applied\n" + log);
    }

    static void AddPaintToPlayer(GameObject player, StringBuilder log)
    {
        if (player == null) { log.AppendLine("F1_Body not found"); return; }
        var model = player.transform.Find("TestRoads_CarModel");
        if (model == null) { log.AppendLine("TestRoads_CarModel not found"); return; }
        if (model.GetComponent<CarPaintApplier>() == null) model.gameObject.AddComponent<CarPaintApplier>();
        log.AppendLine("CarPaintApplier on player car model");
    }

    // ---------------------------------------------------------------- 4
    class OriginalTrackData
    {
        public List<(Vector3 pos, Quaternion rot, float speed, float lane, float overtake, string name)> waypoints = new List<(Vector3, Quaternion, float, float, float, string)>();
        public bool loop;
        public Dictionary<string, (Vector3, Quaternion)> roots = new Dictionary<string, (Vector3, Quaternion)>();
        public Material skybox; public AmbientMode ambientMode; public Color ambientSky, ambientEquator, ambientGround; public float ambientIntensity;
        public bool fog; public Color fogColor; public float fogDensity;
        public string lightJson; public Quaternion lightRot;
        public VolumeProfile volume;
        public string gridJson;
    }

    [MenuItem("Tools/PreGame/4 Create Original Track Scene")]
    public static void CreateOriginalTrackScene()
    {
        var log = new StringBuilder();
        var data = new OriginalTrackData();

        var src = EditorSceneManager.OpenScene(OriginalSourceScene, OpenSceneMode.Single);
        GameObject FindIn(Scene s, string n) => s.GetRootGameObjects().FirstOrDefault(g => g.name == n);
        var srcLine = FindIn(src, "AI_RacingLine_F1").GetComponent<AIRacingLine>();
        data.loop = srcLine.loop;
        foreach (Transform w in srcLine.transform)
        {
            var wp = w.GetComponent<AIRacingWaypoint>();
            data.waypoints.Add((w.position, w.rotation, wp ? wp.targetSpeedKmh : 200f, wp ? wp.laneWidth : 6f, wp ? wp.overtakeWidth : 4f, w.name));
        }
        foreach (var n in new[] { "F1_Body", "F1_CameraTarget", "CinemachineCamera" })
        {
            var g = FindIn(src, n);
            if (g != null) data.roots[n] = (g.transform.position, g.transform.rotation);
        }
        data.skybox = RenderSettings.skybox; data.ambientMode = RenderSettings.ambientMode;
        data.ambientSky = RenderSettings.ambientSkyColor; data.ambientEquator = RenderSettings.ambientEquatorColor; data.ambientGround = RenderSettings.ambientGroundColor;
        data.ambientIntensity = RenderSettings.ambientIntensity;
        data.fog = RenderSettings.fog; data.fogColor = RenderSettings.fogColor; data.fogDensity = RenderSettings.fogDensity;
        var srcLight = FindIn(src, "Directional Light");
        if (srcLight != null) { data.lightJson = EditorJsonUtility.ToJson(srcLight.GetComponent<Light>()); data.lightRot = srcLight.transform.rotation; }
        var srcVol = FindIn(src, "Global Volume");
        if (srcVol != null) data.volume = srcVol.GetComponent<Volume>().sharedProfile;
        log.AppendLine($"source: {data.waypoints.Count} waypoints, player at {(data.roots.ContainsKey("F1_Body") ? data.roots["F1_Body"].Item1.ToString() : "?")}");

        // Start from the current race scene so every gameplay change made since carries over.
        AssetDatabase.DeleteAsset(OriginalRaceScene);
        AssetDatabase.CopyAsset(CurrentRaceScene, OriginalRaceScene);
        var scene = EditorSceneManager.OpenScene(OriginalRaceScene, OpenSceneMode.Single);
        GameObject Find(string n) => FindIn(scene, n);

        foreach (var n in new[] { "TestRoads_Track", EnvName }) { var g = Find(n); if (g != null) { g.SetActive(false); log.AppendLine("disabled " + n); } }
        var groundGo = Find("Ground"); if (groundGo != null) { groundGo.SetActive(true); log.AppendLine("enabled Ground"); }
        var raceTrack = Find("F1 RaceTrack"); if (raceTrack != null) { raceTrack.SetActive(true); log.AppendLine("F1 RaceTrack active"); }

        var lineGo = Find("AI_RacingLine_F1");
        for (int i = lineGo.transform.childCount - 1; i >= 0; i--) Object.DestroyImmediate(lineGo.transform.GetChild(i).gameObject);
        foreach (var w in data.waypoints)
        {
            var go = new GameObject(w.name);
            go.transform.SetParent(lineGo.transform, false);
            go.transform.SetPositionAndRotation(w.pos, w.rot);
            var wp = go.AddComponent<AIRacingWaypoint>();
            wp.targetSpeedKmh = w.speed; wp.laneWidth = w.lane; wp.overtakeWidth = w.overtake;
        }
        var line = lineGo.GetComponent<AIRacingLine>();
        line.loop = data.loop;
        line.RefreshWaypoints();
        EditorUtility.SetDirty(line);
        log.AppendLine("racing line restored: " + data.waypoints.Count);

        // Grid spot: same place as the original scene, keeping the current car's ride height.
        foreach (var kv in data.roots)
        {
            var g = Find(kv.Key);
            if (g == null) continue;
            g.transform.SetPositionAndRotation(kv.Value.Item1, kv.Value.Item2);
            log.AppendLine($"{kv.Key} -> {kv.Value.Item1}");
        }

        RenderSettings.skybox = data.skybox; RenderSettings.ambientMode = data.ambientMode;
        RenderSettings.ambientSkyColor = data.ambientSky; RenderSettings.ambientEquatorColor = data.ambientEquator; RenderSettings.ambientGroundColor = data.ambientGround;
        RenderSettings.ambientIntensity = data.ambientIntensity;
        RenderSettings.fog = data.fog; RenderSettings.fogColor = data.fogColor; RenderSettings.fogDensity = data.fogDensity;
        var light = Find("Directional Light");
        if (light != null && data.lightJson != null) { EditorJsonUtility.FromJsonOverwrite(data.lightJson, light.GetComponent<Light>()); light.transform.rotation = data.lightRot; }
        var vol = Find("Global Volume");
        if (vol != null && data.volume != null) vol.GetComponent<Volume>().sharedProfile = data.volume;
        DynamicGI.UpdateEnvironment();

        EditorSceneManager.MarkSceneDirty(scene);
        EditorSceneManager.SaveScene(scene);
        File.AppendAllText(LogPath, "\n--- original track\n" + log);
        Debug.Log("[PreGame] original track scene created\n" + log);
    }

    // ---------------------------------------------------------------- 5
    [MenuItem("Tools/PreGame/5 Setup PreGame Scene")]
    public static void SetupPreGameScene()
    {
        var log = new StringBuilder();
        var scene = EditorSceneManager.OpenScene(PreGameScene, OpenSceneMode.Single);
        var roots = scene.GetRootGameObjects();
        GameObject Find(string n) => scene.GetRootGameObjects().FirstOrDefault(g => g.name == n);

        // Replace the three McLaren display cars (their model is not in this project) with our car.
        Transform anchor = null;
        foreach (var g in roots.Where(g => g.name.StartsWith("F1 Gen 1 - ")).ToList())
        {
            if (anchor == null || g.name.EndsWith("White")) anchor = g.transform;
        }
        // Spot of the original display car (also used when re-running after the McLarens are gone).
        Vector3 pos = DisplayCarPosition;
        Quaternion rot = anchor != null ? anchor.rotation : Quaternion.Euler(0f, 160f, 0f);
        foreach (var g in roots.Where(g => g.name.StartsWith("F1 Gen 1 - "))) { log.AppendLine("removed " + g.name + " at " + g.transform.position + " rot " + g.transform.eulerAngles); Object.DestroyImmediate(g); }
        var existing = Find("PlayerCar_Display"); if (existing != null) Object.DestroyImmediate(existing);
        var car = (GameObject)PrefabUtility.InstantiatePrefab(AssetDatabase.LoadAssetAtPath<GameObject>(CarModelPath), scene);
        PrefabUtility.UnpackPrefabInstance(car, PrefabUnpackMode.Completely, InteractionMode.AutomatedAction);
        car.name = "PlayerCar_Display";
        car.transform.SetPositionAndRotation(pos, rot);
        car.transform.localScale = Vector3.one * DisplayCarScale; // the garage camera framed the 0.75-scale McLaren
        foreach (var c in car.GetComponentsInChildren<Component>(true))
            if (!(c is Transform || c is MeshFilter || c is Renderer)) Object.DestroyImmediate(c);
        var paint = car.AddComponent<CarPaintApplier>();
        paint.applySelectionOnAwake = false;
        var b = Bounds(car.transform);
        log.AppendLine($"display car at {pos} rot {rot.eulerAngles} bounds {b.center} size {b.size}");

        // Selection logic.
        var handlerGo = Find("PreGameHandler");
        var selection = handlerGo.GetComponent<CarSelection>();
        var handler = handlerGo.GetComponent<PreGameHandler>();
        var canvas = Find("Canvas").transform;
        var panel = canvas.Find("CarSelectionPanel");
        var track3 = panel.Find("Track3"); if (track3 != null) { Object.DestroyImmediate(track3.gameObject); log.AppendLine("removed Track3"); }
        var so = new SerializedObject(selection);
        so.FindProperty("carPaint").objectReferenceValue = paint;
        var tracks = so.FindProperty("tracks");
        tracks.arraySize = 2;
        tracks.GetArrayElementAtIndex(0).objectReferenceValue = panel.Find("Track1").gameObject;
        tracks.GetArrayElementAtIndex(1).objectReferenceValue = panel.Find("Track2").gameObject;
        var names = so.FindProperty("trackSceneNames");
        names.arraySize = 2;
        names.GetArrayElementAtIndex(0).stringValue = Path.GetFileNameWithoutExtension(CurrentRaceScene);
        names.GetArrayElementAtIndex(1).stringValue = Path.GetFileNameWithoutExtension(OriginalRaceScene);
        so.FindProperty("loadingBarPanel").objectReferenceValue = canvas.Find("LoadingPanel").gameObject;
        so.FindProperty("preGameHandler").objectReferenceValue = handler;
        so.ApplyModifiedPropertiesWithoutUndo();
        log.AppendLine("CarSelection wired: Track1 -> current track, Track2 -> original track");

        // Project uses the old Input Manager only.
        var es = Find("EventSystem");
        foreach (var mb in es.GetComponents<MonoBehaviour>())
            if (mb != null && mb.GetType().Name == "InputSystemUIInputModule") Object.DestroyImmediate(mb);
        GameObjectUtility.RemoveMonoBehavioursWithMissingScript(es);
        if (es.GetComponent<StandaloneInputModule>() == null) es.AddComponent<StandaloneInputModule>();
        foreach (var g in scene.GetRootGameObjects()) foreach (var t in g.GetComponentsInChildren<Transform>(true)) GameObjectUtility.RemoveMonoBehavioursWithMissingScript(t.gameObject);

        EditorSceneManager.MarkSceneDirty(scene);
        EditorSceneManager.SaveScene(scene);

        // Menu Start -> pregame scene.
        var menu = EditorSceneManager.OpenScene(MenuScene, OpenSceneMode.Single);
        foreach (var mc in Object.FindObjectsByType<ClientDemoMenuController>(FindObjectsInactive.Include, FindObjectsSortMode.None))
        {
            var mso = new SerializedObject(mc);
            mso.FindProperty("gameplaySceneName").stringValue = Path.GetFileNameWithoutExtension(PreGameScene);
            mso.ApplyModifiedPropertiesWithoutUndo();
        }
        EditorSceneManager.MarkSceneDirty(menu);
        EditorSceneManager.SaveScene(menu);

        EditorBuildSettings.scenes = new[] { MenuScene, PreGameScene, CurrentRaceScene, OriginalRaceScene }
            .Select(p => new EditorBuildSettingsScene(p, true)).ToArray();
        log.AppendLine("build scenes: menu, pregame, current track, original track");

        File.AppendAllText(LogPath, "\n--- pregame\n" + log);
        Debug.Log("[PreGame] pregame scene set up\n" + log);
    }


    // ---------------------------------------------------------------- 6
    // Track02 materials put textures in the normal slot without flagging them as normal maps.
    // Our Android target decodes unflagged normals differently from Track02's PC target (surfaces turn blue),
    // so flag the real normal maps and drop colour textures that were put in the normal slot by mistake.
    [MenuItem("Tools/PreGame/6 Fix Track02 Normal Maps")]
    public static void FixTrack02NormalMaps()
    {
        var log = new StringBuilder();
        foreach (var guid in AssetDatabase.FindAssets("t:Material", new[] { "Assets/Materials/Concrete", "Assets/Materials/Glass", "Assets/Materials/Metal", "Assets/Materials/Plastic", "Assets/Materials/Roof", "Assets/Materials/Structure" }))
        {
            var mat = AssetDatabase.LoadAssetAtPath<Material>(AssetDatabase.GUIDToAssetPath(guid));
            if (mat == null || !mat.HasProperty("_BumpMap")) continue;
            var tex = mat.GetTexture("_BumpMap");
            if (tex == null) continue;
            string texPath = AssetDatabase.GetAssetPath(tex);
            bool realNormal = Path.GetFileNameWithoutExtension(texPath).ToLowerInvariant().Contains("normal");
            if (realNormal)
            {
                var imp = AssetImporter.GetAtPath(texPath) as TextureImporter;
                if (imp != null && imp.textureType != TextureImporterType.NormalMap)
                {
                    imp.textureType = TextureImporterType.NormalMap;
                    imp.SaveAndReimport();
                    log.AppendLine("normal map flag: " + texPath);
                }
            }
            else
            {
                // A colour texture in the normal slot of a material with no base map was meant as the base map.
                if (mat.GetTexture("_BaseMap") == null && Path.GetFileNameWithoutExtension(texPath).ToLowerInvariant().Contains("color"))
                    mat.SetTexture("_BaseMap", tex);
                mat.SetTexture("_BumpMap", null);
                mat.DisableKeyword("_NORMALMAP");
                EditorUtility.SetDirty(mat);
                log.AppendLine("removed non-normal texture from normal slot: " + AssetDatabase.GetAssetPath(mat) + " (" + Path.GetFileName(texPath) + ")");
            }
        }
        AssetDatabase.SaveAssets();
        File.AppendAllText(LogPath, "\n--- normal maps\n" + log);
        Debug.Log("[PreGame] Track02 normal maps fixed\n" + log);
    }

    // ---------------------------------------------------------------- 7
    // Adds the four rating rows to the CarSpecifications panel and connects it to the car selection.
    [MenuItem("Tools/PreGame/7 Setup Car Specifications Panel")]
    public static void SetupCarSpecifications()
    {
        var scene = SceneManager.GetActiveScene().path == PreGameScene ? SceneManager.GetActiveScene() : EditorSceneManager.OpenScene(PreGameScene, OpenSceneMode.Single);
        GameObject Find(string n) => scene.GetRootGameObjects().First(g => g.name == n);
        var panel = (RectTransform)Find("Canvas").transform.Find("CarSelectionPanel/PlayerCarData/CarSpecifications");
        var name = panel.Find("CarName").GetComponent<TMPro.TMP_Text>();
        var level = panel.Find("Level").GetComponent<TMPro.TMP_Text>();
        var label = panel.Find("CarSpecifications").GetComponent<TMPro.TMP_Text>();
        const float Height = 262f, Top = -170f, FirstRow = -122f, RowStep = 33f;
        panel.sizeDelta = new Vector2(panel.sizeDelta.x, Height);
        panel.anchoredPosition = new Vector2(panel.anchoredPosition.x, Top - Height * 0.5f);
        var nameRect = name.rectTransform; // was centred vertically; pin it under the title now the panel is taller
        nameRect.anchorMin = nameRect.anchorMax = new Vector2(0f, 1f);
        nameRect.anchoredPosition = new Vector2(200f, -80f);
        name.textWrappingMode = TMPro.TextWrappingModes.NoWrap; // longer names shrink to fit on one line
        name.fontSizeMax = name.fontSize;
        name.fontSizeMin = 18f;
        name.enableAutoSizing = true;

        var view = panel.GetComponent<CarSpecificationsView>();
        if (view == null) view = panel.gameObject.AddComponent<CarSpecificationsView>();
        var so = new SerializedObject(view);
        so.FindProperty("carName").objectReferenceValue = name;
        so.FindProperty("generation").objectReferenceValue = level;
        string[] rows = { "Traction", "Acceleration", "Braking", "Handling" };
        for (int i = 0; i < rows.Length; i++)
        {
            var old = panel.Find(rows[i]);
            if (old != null) Object.DestroyImmediate(old.gameObject);
            var row = Rect(new GameObject(rows[i], typeof(RectTransform)), panel, new Vector2(0f, 1f), new Vector2(1f, 1f));
            row.pivot = new Vector2(0.5f, 0.5f);
            row.sizeDelta = new Vector2(-24f, 30f);
            row.anchoredPosition = new Vector2(0f, FirstRow - i * RowStep);
            RowText(label, row, "Label", rows[i].ToUpperInvariant(), 0f, 0.42f, TMPro.TextAlignmentOptions.MidlineLeft);
            var value = RowText(label, row, "Value", "10", 0.9f, 1f, TMPro.TextAlignmentOptions.MidlineRight);
            var bar = Rect(new GameObject("Bar", typeof(RectTransform), typeof(UnityEngine.UI.Image)), row, new Vector2(0.43f, 0.5f), new Vector2(0.89f, 0.5f));
            bar.sizeDelta = new Vector2(0f, 10f);
            bar.GetComponent<UnityEngine.UI.Image>().color = new Color(1f, 1f, 1f, 0.18f);
            var fill = Rect(new GameObject("Fill", typeof(RectTransform), typeof(UnityEngine.UI.Image)), bar, Vector2.zero, Vector2.one);
            fill.sizeDelta = Vector2.zero;
            fill.GetComponent<UnityEngine.UI.Image>().color = new Color(0.9f, 0.1f, 0.12f, 1f);
            foreach (var image in row.GetComponentsInChildren<UnityEngine.UI.Image>()) image.raycastTarget = false;
            var property = so.FindProperty(rows[i].ToLowerInvariant());
            property.FindPropertyRelative("value").objectReferenceValue = value;
            property.FindPropertyRelative("fill").objectReferenceValue = fill;
        }
        so.ApplyModifiedPropertiesWithoutUndo();

        var selection = new SerializedObject(Find("PreGameHandler").GetComponent<CarSelection>());
        selection.FindProperty("carSpecifications").objectReferenceValue = view;
        selection.ApplyModifiedPropertiesWithoutUndo();
        EditorSceneManager.MarkSceneDirty(scene);
        EditorSceneManager.SaveScene(scene);
    }

    static RectTransform Rect(GameObject go, Transform parent, Vector2 anchorMin, Vector2 anchorMax)
    {
        var rect = (RectTransform)go.transform;
        rect.SetParent(parent, false);
        go.layer = parent.gameObject.layer;
        rect.anchorMin = anchorMin;
        rect.anchorMax = anchorMax;
        rect.anchoredPosition = Vector2.zero;
        return rect;
    }

    static TMPro.TMP_Text RowText(TMPro.TMP_Text style, Transform row, string name, string text, float left, float right, TMPro.TextAlignmentOptions alignment)
    {
        var copy = Object.Instantiate(style, row);
        copy.name = name;
        copy.text = text;
        copy.alignment = alignment;
        copy.enableAutoSizing = false;
        copy.fontSize = 18f;
        copy.textWrappingMode = TMPro.TextWrappingModes.NoWrap;
        var rect = copy.rectTransform;
        rect.anchorMin = new Vector2(left, 0f);
        rect.anchorMax = new Vector2(right, 1f);
        rect.sizeDelta = Vector2.zero;
        rect.anchoredPosition = Vector2.zero;
        return copy;
    }

    static Bounds Bounds(Transform root)
    {
        var rs = root.GetComponentsInChildren<Renderer>(true);
        var b = rs.Length > 0 ? rs[0].bounds : new Bounds(root.position, Vector3.zero);
        foreach (var r in rs) b.Encapsulate(r.bounds);
        return b;
    }

    [MenuItem("Tools/PreGame/Run Steps 2-5")]
    public static void RunAll()
    {
        GenerateCarPaints();
        ApplyTrack02Look();
        CreateOriginalTrackScene();
        SetupPreGameScene();
        EditorSceneManager.OpenScene(PreGameScene, OpenSceneMode.Single);
    }
}
