using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;

// Picks Low, Medium or High for the phone the game runs on, then keeps the frame rate steady by adjusting the
// resolution. If a phone still can't keep up it drops a level for the next scene, and at the lowest level it settles
// on an even 30 fps instead of a stuttering 60. The level it ends up with is remembered.
public class MobileQuality : MonoBehaviour
{
    public enum Tier { Low, Medium, High }
    static readonly string[] LevelNames = { "Mobile Low", "Mobile", "Mobile High" };

    // Lines the picture is rendered with on the short side of the screen (UI always stays at full resolution).
    static readonly int[] RenderLines = { 576, 756, 1080 };
    const float MinScale = 0.45f, Lowest = 0.7f; // never below 70% of the level's normal resolution
    const string TierKey = "MobileQuality.Tier.v1", SlowKey = "MobileQuality.30fps.v1";

    public static Tier Current { get; private set; }
    static MobileQuality _instance;

    UniversalRenderPipelineAsset _pipeline;
    float _base, _factor = 1f, _windowTime, _msBeforeDrop, _settleUntil, _goodTime, _slowTime, _retryAfter = 12f;
    int _frames, _uselessDrops;
    bool _limitedByCpu, _tierLowered;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
    static void Begin()
    {
        if (!Application.isMobilePlatform || _instance != null) return;
        var go = new GameObject("MobileQuality"); DontDestroyOnLoad(go); _instance = go.AddComponent<MobileQuality>();
    }

    void Awake()
    {
        Screen.sleepTimeout = SleepTimeout.NeverSleep;
        QualitySettings.vSyncCount = 0;
        Application.targetFrameRate = PlayerPrefs.GetInt(SlowKey, 0) == 1 ? 30 : 60;
        Apply((Tier)Mathf.Clamp(PlayerPrefs.GetInt(TierKey, (int)Detect()), 0, 2));
        SceneManager.sceneLoaded += OnSceneLoaded;
        Debug.Log($"[MobileQuality] {Current} on {SystemInfo.deviceModel}, {SystemInfo.graphicsDeviceName} ({SystemInfo.graphicsDeviceType}), {SystemInfo.systemMemorySize} MB, {Screen.width}x{Screen.height}, scale {_base:0.00}");
    }

    void OnDestroy() { SceneManager.sceneLoaded -= OnSceneLoaded; }

    void OnSceneLoaded(Scene scene, LoadSceneMode mode)
    {
        // A level change waits for a scene change, where nobody sees the switch.
        var saved = (Tier)PlayerPrefs.GetInt(TierKey, (int)Current);
        if (saved != Current) { Apply(saved); }
        _settleUntil = Time.unscaledTime + 3f; _slowTime = _goodTime = 0f; _uselessDrops = 0; _limitedByCpu = _tierLowered = false; ResetWindow();
        TrimEffects(Current);
    }

    public static void TrimEffects(Tier tier)
    {
        // Low keeps colour grading but skips the glow, which needs several extra full-screen passes.
        if (tier != Tier.Low) return;
        foreach (var volume in FindObjectsByType<Volume>(FindObjectsSortMode.None))
            if (volume.sharedProfile != null && volume.profile.TryGet(out Bloom bloom)) bloom.active = false;
    }

    void Apply(Tier tier)
    {
        Current = tier;
        int level = System.Array.IndexOf(QualitySettings.names, LevelNames[(int)tier]);
        if (level >= 0) QualitySettings.SetQualityLevel(level, true);
        QualitySettings.vSyncCount = 0;
        _pipeline = GraphicsSettings.currentRenderPipeline as UniversalRenderPipelineAsset;
        _base = Mathf.Clamp((float)RenderLines[(int)tier] / Mathf.Max(1, Mathf.Min(Screen.width, Screen.height)), 0.4f, 1f);
        SetFactor(1f);
    }

    void SetFactor(float factor)
    {
        _factor = Mathf.Clamp(factor, Lowest, 1f);
        if (_pipeline != null) _pipeline.renderScale = Mathf.Max(Mathf.Min(MinScale, _base), _base * _factor);
    }

    void ResetWindow() { _frames = 0; _windowTime = 0f; }

    void Update()
    {
        float dt = Time.unscaledDeltaTime;
        if (Time.unscaledTime < _settleUntil || Time.timeScale == 0f || dt > 0.25f) { ResetWindow(); return; }
        _frames++; _windowTime += dt;
        if (_windowTime < 1.5f) return;
        float ms = _windowTime * 1000f / _frames, target = 1000f / Mathf.Max(1, Application.targetFrameRate);
        ResetWindow();

        if (ms > target * 1.12f)
        {
            _goodTime = 0f; _slowTime += 1.5f;
            // If two resolution drops in a row didn't help, the processor is the limit: go back to a sharp picture.
            if (_msBeforeDrop > 0f) { _uselessDrops = ms > _msBeforeDrop * 0.94f ? _uselessDrops + 1 : 0; _msBeforeDrop = 0f; if (_uselessDrops >= 2 && !_limitedByCpu) { _limitedByCpu = true; SetFactor(1f); } }
            if (!_limitedByCpu && _factor > Lowest + 0.01f) { _msBeforeDrop = ms; SetFactor(_factor - 0.1f); _settleUntil = Time.unscaledTime + 0.5f; _retryAfter = Mathf.Min(60f, _retryAfter * 1.5f); }
            else if (_slowTime > 9f) CannotKeepUp();
        }
        else
        {
            _slowTime = 0f; _msBeforeDrop = 0f; _goodTime += 1.5f;
            if (_factor < 1f && _goodTime > _retryAfter) { _goodTime = 0f; SetFactor(_factor + 0.1f); }
        }
    }

    void CannotKeepUp()
    {
        _slowTime = 0f;
        if (Current > Tier.Low) { if (!_tierLowered) { _tierLowered = true; PlayerPrefs.SetInt(TierKey, (int)Current - 1); PlayerPrefs.Save(); } }
        else if (Application.targetFrameRate > 30) { Application.targetFrameRate = 30; PlayerPrefs.SetInt(SlowKey, 1); PlayerPrefs.Save(); }
    }

    static Tier Detect() => Detect(SystemInfo.graphicsDeviceName, SystemInfo.systemMemorySize, SystemInfo.processorCount, SystemInfo.graphicsShaderLevel);

    // First guess from the graphics chip, limited by memory. Phones report a bit less memory than advertised.
    public static Tier Detect(string gpu, int memoryMB, int cores, int shaderLevel)
    {
        string g = (gpu ?? "").ToLowerInvariant(); Tier tier; int n = Number(g);
        if (g.Contains("adreno")) tier = n >= 800 || n >= 730 || n == 690 || n == 660 || n == 650 ? Tier.High : n >= 616 || (n >= 530 && n < 600) ? Tier.Medium : Tier.Low;
        else if (g.Contains("immortalis") || g.Contains("xclipse") && n >= 530) tier = Tier.High;
        else if (g.Contains("xclipse")) tier = Tier.Medium;
        else if (g.Contains("mali-g")) tier = n >= 710 || n == 78 || n == 77 ? Tier.High : n >= 600 || n == 76 || n == 72 || n == 71 || n == 68 || n == 57 ? Tier.Medium : Tier.Low;
        else if (g.Contains("mali") || g.Contains("powervr") || g.Contains("intel") || g.Contains("tegra")) tier = Tier.Low;
        else tier = memoryMB >= 7000 && cores >= 8 ? Tier.High : memoryMB >= 3600 ? Tier.Medium : Tier.Low;
        if (memoryMB < 2800 || shaderLevel < 45 || cores < 4) return Tier.Low;
        return memoryMB < 5000 && tier > Tier.Medium ? Tier.Medium : tier;
    }

    // The model number in a chip name, e.g. "Adreno (TM) 730" -> 730, "Mali-G57 MC2" -> 57.
    static int Number(string s)
    {
        int i = 0; while (i < s.Length && !char.IsDigit(s[i])) i++;
        int n = 0; while (i < s.Length && char.IsDigit(s[i])) n = n * 10 + (s[i++] - '0');
        return n;
    }
}
