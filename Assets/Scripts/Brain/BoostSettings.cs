using UnityEngine;

/// <summary>Boost balance for the player car, shared by every track. Edit Assets/Resources/BoostSettings.asset.</summary>
[CreateAssetMenu(fileName = "BoostSettings", menuName = "Vehicle/Boost Settings")]
public class BoostSettings : ScriptableObject
{
    public const string ResourcePath = "BoostSettings";

    public bool enableBoost = true;

    [Header("Effect")]
    [Tooltip("How much harder the car accelerates while boosting (2.5 = two and a half times). Top speed stays the same.")]
    [Range(1f, 6f)] public float accelerationMultiplier = 2.5f;
    [Tooltip("Seconds a full gauge lasts. A half-full gauge lasts half as long.")]
    [Range(0.5f, 10f)] public float fullGaugeSeconds = 3f;
    [Tooltip("How full the gauge must be before the button works (0.25 = a quarter).")]
    [Range(0.01f, 1f)] public float minimumToTrigger = 0.25f;

    [Header("Refill")]
    [Tooltip("Gauge at the start of a race (0 = empty, 1 = full).")]
    [Range(0f, 1f)] public float startAmount = 0f;
    [Tooltip("Gauge gained per second at full steering. Gentler steering fills more slowly.")]
    [Range(0f, 2f)] public float refillPerSecondTurning = 0.22f;
    [Tooltip("Gauge gained per second at full brake.")]
    [Range(0f, 2f)] public float refillPerSecondBraking = 0.35f;
    [Tooltip("Below this speed nothing refills, so standing on the brake doesn't fill the gauge.")]
    [Min(0f)] public float minimumRefillSpeedKmh = 40f;

    [Header("Button (1920x1080 reference pixels, like the rest of the HUD)")]
    [Range(80f, 320f)] public float buttonSize = 170f;
    [Tooltip("Gap from the left edge. The SPEED panel uses 36.")]
    [Range(0f, 600f)] public float buttonLeftMargin = 36f;
    [Tooltip("Gap from the bottom edge. The SPEED panel ends at 116.")]
    [Range(0f, 900f)] public float buttonBottomMargin = 134f;
    [Tooltip("Extra touch area around the button.")]
    [Range(0f, 80f)] public float buttonTouchPadding = 16f;
    [Tooltip("Keyboard key for testing on a computer.")]
    public KeyCode keyboardKey = KeyCode.Space;

    private static BoostSettings _cached;

    public static BoostSettings LoadDefault()
    {
        if (_cached == null) _cached = Resources.Load<BoostSettings>(ResourcePath);
        if (_cached == null) _cached = CreateInstance<BoostSettings>();
        return _cached;
    }
}
