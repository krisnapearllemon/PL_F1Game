using UnityEngine;
using UnityEngine.UI;

// On-screen brake button for the player car, styled like the race HUD (round dark translucent button with a red rim,
// 1920x1080 reference canvas) with a drawn brake-warning symbol. Input is read by
// VehiclePhysicsCoordinator from raw touches inside ScreenRect, so this component is only the visual.
public class TouchBrakeButtonView : MonoBehaviour
{
    private static readonly Color PanelIdle = new Color(0.01f, 0.015f, 0.018f, 0.68f);   // same as SPEED / POSITION panels
    private static readonly Color PanelPressed = new Color(0.78f, 0.06f, 0.05f, 0.88f);
    private static readonly Color AccentIdle = new Color(0.9f, 0.12f, 0.1f, 1f);
    private static readonly Color IconIdle = new Color(1f, 1f, 1f, 0.92f);
    private static readonly Color IconPressed = Color.white;
    private static Sprite _iconSprite;
    private static Sprite _discSprite;
    private static Sprite _ringSprite;

    private Canvas _canvas;
    private RectTransform _panel;
    private Image _panelImage;
    private Image _accent;
    private Image _icon;
    private bool _pressed;

    // Button rectangle in screen pixels (bottom-left origin), for touch hit-testing.
    public Rect ScreenRect { get; private set; }

    public static TouchBrakeButtonView Create()
    {
        var root = new GameObject("TouchBrakeButton");
        var view = root.AddComponent<TouchBrakeButtonView>();
        view.Build();
        return view;
    }

    private void Build()
    {
        _canvas = AddHudCanvas(gameObject);

        _panel = NewImage("BrakePanel", transform, out _panelImage);
        _panelImage.sprite = GetDiscSprite();
        _panelImage.color = PanelIdle;
        _panel.anchorMin = _panel.anchorMax = new Vector2(0.5f, 0f);
        _panel.pivot = new Vector2(0.5f, 0f);

        RectTransform accent = NewImage("Rim", _panel, out _accent);
        accent.anchorMin = Vector2.zero;
        accent.anchorMax = Vector2.one;
        accent.offsetMin = accent.offsetMax = Vector2.zero;
        _accent.sprite = GetRingSprite();
        _accent.color = AccentIdle;

        RectTransform icon = NewImage("BrakeIcon", _panel, out _icon);
        icon.anchorMin = new Vector2(0.16f, 0.16f);
        icon.anchorMax = new Vector2(0.84f, 0.84f);
        icon.offsetMin = icon.offsetMax = Vector2.zero;
        _icon.sprite = LoadPedalSprite() ?? GetIconSprite();
        _icon.preserveAspect = true;
        _icon.color = IconIdle;
    }

    // Canvas with the same scaling as the race HUD, shared by the on-screen race buttons.
    internal static Canvas AddHudCanvas(GameObject root)
    {
        var canvas = root.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 40;
        var scaler = root.AddComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920f, 1080f);
        scaler.matchWidthOrHeight = 0.5f;
        return canvas;
    }

    internal static RectTransform NewImage(string name, Transform parent, out Image image)
    {
        var go = new GameObject(name, typeof(RectTransform), typeof(Image));
        go.transform.SetParent(parent, false);
        image = go.GetComponent<Image>();
        image.raycastTarget = false;
        return (RectTransform)go.transform;
    }

    public void SetVisible(bool visible)
    {
        if (_canvas != null && _canvas.enabled != visible)
            _canvas.enabled = visible;
    }

    // size / bottomMargin are in 1920x1080 reference pixels, like the rest of the HUD.
    // anchorX: 0 = left edge, 0.5 = centre, 1 = right edge of the screen.
    public void Refresh(float size, float bottomMargin, float anchorX, bool pressed)
    {
        if (_panel == null)
            return;

        anchorX = Mathf.Clamp01(anchorX);
        _panel.anchorMin = _panel.anchorMax = new Vector2(anchorX, 0f);
        _panel.pivot = new Vector2(anchorX, 0f);
        _panel.sizeDelta = new Vector2(size, size);
        // Keep the same side gap as the HUD panels when pinned to a screen edge.
        float sideGap = anchorX <= 0.001f ? 36f : anchorX >= 0.999f ? -36f : 0f;
        _panel.anchoredPosition = new Vector2(sideGap, bottomMargin);

        if (pressed != _pressed)
        {
            _pressed = pressed;
            _panelImage.color = pressed ? PanelPressed : PanelIdle;
            _accent.color = pressed ? Color.white : AccentIdle;
            _icon.color = pressed ? IconPressed : IconIdle;
            _panel.localScale = pressed ? Vector3.one * 0.95f : Vector3.one;
        }

        var corners = new Vector3[4];
        _panel.GetWorldCorners(corners); // screen-space overlay: world == screen pixels
        ScreenRect = Rect.MinMaxRect(corners[0].x, corners[0].y, corners[2].x, corners[2].y);
    }

    // Brake pedal artwork (white on transparent) from Resources/UI/BrakePedalIcon.png.
    public const string PedalIconResource = "UI/BrakePedalIcon";
    private static Sprite _pedalSprite;

    private static Sprite LoadPedalSprite()
    {
        if (_pedalSprite != null)
            return _pedalSprite;
        var tex = Resources.Load<Texture2D>(PedalIconResource);
        if (tex == null)
            return null;
        tex.wrapMode = TextureWrapMode.Clamp;
        _pedalSprite = Sprite.Create(tex, new Rect(0, 0, tex.width, tex.height), new Vector2(0.5f, 0.5f), 100f);
        return _pedalSprite;
    }

    // Fallback brake warning symbol: a ring with "!" inside and an arc on each side.
    private static Sprite GetIconSprite()
    {
        if (_iconSprite != null)
            return _iconSprite;

        const int size = 256;
        var tex = new Texture2D(size, size, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear, name = "BrakeIcon" };
        var pixels = new Color32[size * size];
        float aa = 1.5f / size; // anti-aliasing width in normalised units

        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                // Normalised coords: -1..1, y up.
                float px = (x + 0.5f) / size * 2f - 1f;
                float py = (y + 0.5f) / size * 2f - 1f;
                float r = Mathf.Sqrt(px * px + py * py);

                float d = float.MaxValue;
                d = Mathf.Min(d, Mathf.Abs(r - 0.48f) - 0.075f);                         // ring
                float arc = Mathf.Abs(r - 0.78f) - 0.075f;                                // side arcs
                float angle = Mathf.Abs(Mathf.Atan2(py, Mathf.Abs(px))) * Mathf.Rad2Deg;   // 0 = horizontal
                if (angle > 42f)
                {
                    float limit = 42f * Mathf.Deg2Rad;
                    Vector2 end = new Vector2(Mathf.Cos(limit), Mathf.Sin(limit) * Mathf.Sign(py)) * 0.78f;
                    arc = Vector2.Distance(new Vector2(Mathf.Abs(px), py), end) - 0.075f;  // rounded arc ends
                }
                d = Mathf.Min(d, arc);
                d = Mathf.Min(d, Capsule(px, py, 0.29f, 0.0f, 0.07f));                    // "!" bar
                d = Mathf.Min(d, Vector2.Distance(new Vector2(px, py), new Vector2(0f, -0.2f)) - 0.075f); // "!" dot

                float alpha = Mathf.Clamp01(0.5f - d / aa);
                pixels[y * size + x] = new Color32(255, 255, 255, (byte)(alpha * 255f));
            }
        }

        tex.SetPixels32(pixels);
        tex.Apply(false, true);
        _iconSprite = Sprite.Create(tex, new Rect(0, 0, size, size), new Vector2(0.5f, 0.5f), 100f);
        return _iconSprite;
    }

    internal static Sprite GetDiscSprite()
    {
        if (_discSprite == null)
            _discSprite = MakeSdfSprite("BrakeDisc", r => r - 0.97f);
        return _discSprite;
    }

    private static Sprite GetRingSprite()
    {
        if (_ringSprite == null)
            _ringSprite = MakeSdfSprite("BrakeRim", r => Mathf.Abs(r - 0.94f) - 0.035f);
        return _ringSprite;
    }

    // White sprite from a radial distance function (r: 0 centre .. 1 edge), anti-aliased.
    internal static Sprite MakeSdfSprite(string name, System.Func<float, float> distance)
    {
        const int size = 256;
        var tex = new Texture2D(size, size, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear, name = name };
        var pixels = new Color32[size * size];
        float aa = 1.5f / size;
        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                float px = (x + 0.5f) / size * 2f - 1f;
                float py = (y + 0.5f) / size * 2f - 1f;
                float alpha = Mathf.Clamp01(0.5f - distance(Mathf.Sqrt(px * px + py * py)) / aa);
                pixels[y * size + x] = new Color32(255, 255, 255, (byte)(alpha * 255f));
            }
        }
        tex.SetPixels32(pixels);
        tex.Apply(false, true);
        return Sprite.Create(tex, new Rect(0, 0, size, size), new Vector2(0.5f, 0.5f), 100f);
    }

    // Vertical capsule from y = bottom to y = top at x = 0 with the given radius.
    private static float Capsule(float px, float py, float top, float bottom, float radius)
    {
        float cy = Mathf.Clamp(py, bottom, top);
        return Vector2.Distance(new Vector2(px, py), new Vector2(0f, cy)) - radius;
    }
}
