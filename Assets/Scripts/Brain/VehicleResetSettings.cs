using UnityEngine;

// Balance values for the automatic (kart-style) reset. Edit Assets/Resources/VehicleResetSettings.asset.
[CreateAssetMenu(menuName = "Vehicle/Vehicle Reset Settings", fileName = "VehicleResetSettings")]
public class VehicleResetSettings : ScriptableObject
{
    public const string ResourcePath = "VehicleResetSettings";

    [Header("General")]
    public bool enableAutoReset = true;
    [Tooltip("Also reset AI cars when they crash, get stuck or face the wrong way.")]
    public bool applyToAICars = true;
    [Tooltip("No resets during the first seconds of the race (grid start).")]
    [Min(0f)] public float ignoreFirstSeconds = 3f;

    [Header("Stuck")]
    [Tooltip("The car counts as stuck while slower than this.")]
    [Min(0f)] public float stuckSpeedKmh = 5f;
    [Tooltip("Seconds stuck before the car is reset.")]
    [Min(0.1f)] public float stuckSeconds = 3f;
    [Tooltip("Holding the brake on purpose does not count as stuck.")]
    public bool ignoreStuckWhileBraking = true;

    [Header("Direct Crash")]
    public bool resetOnDirectCrash = true;
    [Tooltip("Forward speed lost in one hit against a wall/barrier that counts as a direct crash.")]
    [Min(1f)] public float crashSpeedLossKmh = 70f;
    [Tooltip("Only hits roughly head-on count: maximum angle between the car's nose and the wall it hit.")]
    [Range(0f, 90f)] public float crashMaxAngleDegrees = 50f;
    [Tooltip("Count hard hits into other cars as crashes too.")]
    public bool crashIncludesOtherCars = false;
    [Tooltip("Seconds between the crash and the reset.")]
    [Min(0f)] public float crashResetDelay = 1f;

    [Header("Flipped")]
    [Tooltip("Seconds upside down / on its side before the car is reset.")]
    [Min(0.1f)] public float flippedSeconds = 1.5f;

    [Header("Wrong Way")]
    public bool resetOnWrongWay = true;
    [Tooltip("Seconds facing the wrong way before the car is reset.")]
    [Min(0.1f)] public float wrongWaySeconds = 5f;
    [Tooltip("Angle between the car's nose and the track direction that counts as wrong way.")]
    [Range(90f, 180f)] public float wrongWayAngleDegrees = 110f;

    [Header("Placement")]
    [Tooltip("The car comes back at the last point it was driving correctly, moved back along the track by this much.")]
    [Min(0f)] public float placeBackMeters = 5f;
    [Tooltip("If another car is in the way, try again this much further back (up to 6 tries).")]
    [Min(1f)] public float clearSpaceStepMeters = 7f;
    [Tooltip("Engine is cut for this long after a reset (like a kart being dropped back on track).")]
    [Min(0f)] public float throttleHoldSeconds = 0.75f;
    [Tooltip("Seconds between saving the car's last good position on track.")]
    [Min(0.05f)] public float safePointInterval = 0.25f;

    [Header("Player Messages")]
    public bool showMessages = true;

    private static VehicleResetSettings _default;

    public static VehicleResetSettings LoadDefault()
    {
        if (_default == null)
            _default = Resources.Load<VehicleResetSettings>(ResourcePath);
        if (_default == null)
        {
            _default = CreateInstance<VehicleResetSettings>();
            _default.name = "VehicleResetSettings (code defaults)";
        }
        return _default;
    }
}
