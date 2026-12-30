using UnityEngine;
using UnityEngine.UI;

// Round boost button with the gauge as a ring around it. Same shape and panel colour as the brake button, with the
// light blue of the SPEED / POSITION labels. Only the visual: BoostSystem reads the touches inside ScreenRect.
public class TouchBoostButtonView : MonoBehaviour
{
    public const string IconResource = "UI/BoostIcon";

    private static readonly Color Panel = new Color(0.01f, 0.015f, 0.018f, 0.68f);
    private static readonly Color PanelActive = new Color(0.1f, 0.36f, 0.56f, 0.88f);
    private static readonly Color Track = new Color(1f, 1f, 1f, 0.16f);
    private static readonly Color Blue = new Color(0.46f, 0.75f, 0.94f, 1f);
    private static readonly Color BlueCharging = new Color(0.46f, 0.75f, 0.94f, 0.6f);
    private static readonly Color IconReady = Color.white;
    private static readonly Color IconCharging = new Color(1f, 1f, 1f, 0.4f);
    private static Sprite _gaugeSprite;
    private static Sprite _iconSprite;
    private static readonly Vector3[] Corners = new Vector3[4];

    private Canvas _canvas;
    private RectTransform _panel;
    private Image _panelImage;
    private Image _gauge;
    private Image _icon;

    // Button rectangle in screen pixels (bottom-left origin), for touch hit-testing.
    public Rect ScreenRect { get; private set; }

    public static TouchBoostButtonView Create()
    {
        var view = new GameObject("TouchBoostButton").AddComponent<TouchBoostButtonView>();
        view.Build();
        return view;
    }

    private void Build()
    {
        _canvas = TouchBrakeButtonView.AddHudCanvas(gameObject);

        _panel = TouchBrakeButtonView.NewImage("BoostPanel", transform, out _panelImage);
        _panelImage.sprite = TouchBrakeButtonView.GetDiscSprite();
        _panelImage.color = Panel;
        _panel.anchorMin = _panel.anchorMax = _panel.pivot = Vector2.zero;

        if (_gaugeSprite == null)
            _gaugeSprite = TouchBrakeButtonView.MakeSdfSprite("BoostGauge", r => Mathf.Abs(r - 0.9f) - 0.075f);

        RectTransform track = TouchBrakeButtonView.NewImage("GaugeTrack", _panel, out Image trackImage);
        Fill(track, 0f);
        trackImage.sprite = _gaugeSprite;
        trackImage.color = Track;

        RectTransform gauge = TouchBrakeButtonView.NewImage("Gauge", _panel, out _gauge);
        Fill(gauge, 0f);
        _gauge.sprite = _gaugeSprite;
        _gauge.type = Image.Type.Filled;
        _gauge.fillMethod = Image.FillMethod.Radial360;
        _gauge.fillOrigin = (int)Image.Origin360.Top;
        _gauge.fillClockwise = true;
        _gauge.fillAmount = 0f;

        RectTransform icon = TouchBrakeButtonView.NewImage("BoostIcon", _panel, out _icon);
        Fill(icon, 0.17f);
        _icon.sprite = LoadIcon();
        _icon.enabled = _icon.sprite != null;
        _icon.preserveAspect = true;
    }

    private static void Fill(RectTransform rect, float inset)
    {
        rect.anchorMin = new Vector2(inset, inset);
        rect.anchorMax = new Vector2(1f - inset, 1f - inset);
        rect.offsetMin = rect.offsetMax = Vector2.zero;
    }

    private static Sprite LoadIcon()
    {
        if (_iconSprite != null)
            return _iconSprite;
        var tex = Resources.Load<Texture2D>(IconResource);
        if (tex != null)
            _iconSprite = Sprite.Create(tex, new Rect(0, 0, tex.width, tex.height), new Vector2(0.5f, 0.5f), 100f);
        return _iconSprite;
    }

    public void SetVisible(bool visible)
    {
        if (_canvas != null && _canvas.enabled != visible)
            _canvas.enabled = visible;
    }

    public void Refresh(float size, float left, float bottom, float charge, bool ready, bool boosting, bool pressed)
    {
        _panel.sizeDelta = new Vector2(size, size);
        _panel.anchoredPosition = new Vector2(left, bottom);

        // Unchanged values don't cause a redraw.
        _gauge.fillAmount = Mathf.Round(charge * 200f) / 200f;
        _gauge.color = ready || boosting ? Blue : BlueCharging;
        _icon.color = ready || boosting ? IconReady : IconCharging;
        _panelImage.color = boosting ? PanelActive : Panel;
        _panel.localScale = pressed ? new Vector3(0.95f, 0.95f, 1f) : Vector3.one;

        _panel.GetWorldCorners(Corners); // screen-space overlay: world == screen pixels
        ScreenRect = Rect.MinMaxRect(Corners[0].x, Corners[0].y, Corners[2].x, Corners[2].y);
    }
}
