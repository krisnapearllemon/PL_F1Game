using UnityEngine;

/// <summary>
/// Touch steering, auto-acceleration and brake button values for the player car, shared by every track.
/// Edit Assets/Resources/PlayerControlSettings.asset; VehiclePhysicsCoordinator uses it in every race scene.
/// </summary>
[CreateAssetMenu(fileName = "PlayerControlSettings", menuName = "Vehicle/Player Control Settings")]
public class PlayerControlSettings : ScriptableObject
{
    public const string ResourcePath = "PlayerControlSettings";

    [Header("Auto Acceleration")]
    [Tooltip("Throttle is applied automatically; how fast the car gets to top speed is set per car in CarGenerationSettings.")]
    public bool autoAccelerate = true;
    [Range(0f, 1f)] public float autoThrottleAmount = 1f;
    [Tooltip("Seconds after the race scene loads before auto-acceleration kicks in.")]
    [Min(0f)] public float autoAccelerateStartDelay = 1f;

    [Header("Touch Steering")]
    [Tooltip("Touch and hold the left half of the screen to steer left, the right half to steer right.")]
    public bool halfScreenTouchSteering = true;
    [Tooltip("Steering applied by a quick tap (1 = full lock). Small value = slight turn.")]
    [Range(0.05f, 1f)] public float tapSteerAmount = 0.35f;
    [Tooltip("Steering reached when the touch is held (1 = full lock).")]
    [Range(0.1f, 1f)] public float holdSteerAmount = 1f;
    [Tooltip("Seconds a touch is treated as a tap before it starts building into a held turn.")]
    [Min(0f)] public float holdDelaySeconds = 0.08f;
    [Tooltip("Seconds to build from the tap amount to the hold amount.")]
    [Min(0.01f)] public float holdRampSeconds = 0.3f;
    [Tooltip("A tap shorter than this still steers for this long.")]
    [Range(0f, 0.5f)] public float minTapPulseSeconds = 0.15f;
    [Tooltip("At full hold, how much of the high-speed steering reduction is removed.")]
    [Range(0f, 1f)] public float holdSpeedSensitivityRecovery = 0.65f;
    [Tooltip("Steering smoothing (seconds). Lower = the wheels follow the finger faster.")]
    [Range(0.02f, 0.3f)] public float playerSteerSmoothTime = 0.07f;

    [Header("Brake Button (1920x1080 reference pixels)")]
    public bool showBrakeButton = true;
    [Range(80f, 320f)] public float brakeButtonSize = 170f;
    [Tooltip("0 = bottom-left corner, 0.5 = bottom centre, 1 = bottom-right corner.")]
    [Range(0f, 1f)] public float brakeButtonHorizontal = 1f;
    [Range(0f, 300f)] public float brakeButtonBottomMargin = 34f;
    [Range(0f, 80f)] public float brakeButtonTouchPadding = 20f;
    [Tooltip("Brake strength while the button is held (1 = full).")]
    [Range(0.1f, 1f)] public float touchBrakeAmount = 1f;

    private static PlayerControlSettings _cached;

    public static PlayerControlSettings LoadDefault()
    {
        if (_cached == null) _cached = Resources.Load<PlayerControlSettings>(ResourcePath);
        return _cached;
    }

    public void CopyTo(VehiclePhysicsCoordinator car)
    {
        car.autoAccelerate = autoAccelerate;
        car.autoThrottleAmount = autoThrottleAmount;
        car.autoAccelerateStartDelay = autoAccelerateStartDelay;
        car.halfScreenTouchSteering = halfScreenTouchSteering;
        car.tapSteerAmount = tapSteerAmount;
        car.holdSteerAmount = holdSteerAmount;
        car.holdDelaySeconds = holdDelaySeconds;
        car.holdRampSeconds = holdRampSeconds;
        car.minTapPulseSeconds = minTapPulseSeconds;
        car.holdSpeedSensitivityRecovery = holdSpeedSensitivityRecovery;
        car.playerSteerSmoothTime = playerSteerSmoothTime;
        car.showBrakeButton = showBrakeButton;
        car.brakeButtonSize = brakeButtonSize;
        car.brakeButtonHorizontal = brakeButtonHorizontal;
        car.brakeButtonBottomMargin = brakeButtonBottomMargin;
        car.brakeButtonTouchPadding = brakeButtonTouchPadding;
        car.touchBrakeAmount = touchBrakeAmount;
    }
}
