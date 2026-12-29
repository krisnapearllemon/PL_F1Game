using System;
using UnityEngine;

/// <summary>
/// The cars the player can pick, in selection order, with their generation and 1-10 ratings.
/// 10 = 100% of the full performance; every rating point below that takes 10% off.
/// Shared by the pregame screen and every track. Edit the asset in Assets/Resources to rebalance.
/// </summary>
[CreateAssetMenu(fileName = "CarGenerationSettings", menuName = "Vehicle/Car Generation Settings")]
public class CarGenerationSettings : ScriptableObject
{
    public const string ResourcePath = "CarGenerationSettings";
    public const float MaxRating = 10f;

    [Serializable]
    public class Car
    {
        public string colourName = "Black";
        [Min(1)] public int generation = 1;
        [Tooltip("Paint from CarPaintCatalog.")]
        public string paintId = "Azure";

        [Tooltip("How fast the car turns while braking.")]
        [Range(1f, 10f)] public float traction = 10f;
        [Tooltip("How quickly the car reaches top speed.")]
        [Range(1f, 10f)] public float acceleration = 10f;
        [Tooltip("How hard the car stops.")]
        [Range(1f, 10f)] public float braking = 10f;
        [Tooltip("How fast the car turns without braking.")]
        [Range(1f, 10f)] public float handling = 10f;

        public string DisplayName => $"F1 Gen {generation} - {colourName}";
    }

    [Header("Full Performance (a rating of 10)")]
    [Tooltip("Speed every car accelerates up to, in km/h.")]
    [Min(10f)] public float topSpeedKmh = 360f;
    [Tooltip("Seconds from 0 km/h to top speed for an acceleration rating of 10. A rating of 5 takes twice as long.")]
    [Min(0.5f)] public float secondsToTopSpeed = 5f;

    [Tooltip("Front wheel angle (Y) that gives a share of the full turning speed (X). The tyres don't turn the car in " +
             "proportion to the wheel angle, so a straight line here would make low ratings turn faster than their number.")]
    public AnimationCurve steeringForTurnShare = AnimationCurve.Linear(0f, 0f, 1f, 1f);
    [Tooltip("The same for turning with the brakes on, where the tyres respond differently.")]
    public AnimationCurve steeringForBrakingTurnShare = AnimationCurve.Linear(0f, 0f, 1f, 1f);
    [Tooltip("From this speed up, turning follows the handling and traction ratings exactly.")]
    [Min(1f)] public float ratedTurningFromKmh = 120f;
    [Tooltip("Below this speed every car can use its full steering. Without this, low-rated cars physically can't get round tight corners.")]
    [Min(0f)] public float fullSteeringBelowKmh = 40f;

    [Header("Cars (left to right in the selection screen)")]
    public Car[] cars = new Car[0];

    [Tooltip("Off: only the player car uses these numbers and AI cars keep their own tuning. " +
             "On: AI cars drive like the car the player picked.")]
    public bool applyToAICars = false;

    [Header("Acceleration Feel")]
    [Tooltip("Relative push across the speed range (X: 0 = standstill, 1 = top speed). " +
             "Only the shape matters: it is rescaled so the time to top speed stays exact.")]
    public AnimationCurve accelerationShape = new AnimationCurve(
        new Keyframe(0f, 1.35f),
        new Keyframe(1f, 0.65f));

    [Tooltip("Seconds for the throttle to go from 0 to full. Kept short so the timing above stays accurate.")]
    [Range(0f, 1f)] public float throttleRampSeconds = 0.15f;

    [Header("Drag Compensation")]
    [Tooltip("Cancels out rolling/air losses measured on straights so the time to top speed is met.")]
    public bool compensateLosses = true;
    [Range(0f, 15f)] public float maxLossCompensation = 6f;

    private float _shapeScale = -1f;

    private static CarGenerationSettings _cached;

    public static CarGenerationSettings LoadDefault()
    {
        if (_cached == null)
            _cached = Resources.Load<CarGenerationSettings>(ResourcePath);
        return _cached;
    }

    /// <summary>The car the player picked, or the one at overrideIndex when that is 0 or higher.</summary>
    public Car GetCar(int overrideIndex = -1)
    {
        if (cars == null || cars.Length == 0)
            return null;

        int index = overrideIndex >= 0 ? overrideIndex : RaceSelection.CarIndex;
        return cars[Mathf.Clamp(index, 0, cars.Length - 1)];
    }

    /// <summary>Rating as a share of full performance: 10 -> 1, 3 -> 0.3.</summary>
    public static float Share(float rating) => Mathf.Clamp(rating / MaxRating, 0.05f, 1f);

    public float GetSecondsToTopSpeed(Car car) => secondsToTopSpeed / Share(car.acceleration);

    /// <summary>Target forward acceleration (m/s²) at the given speed for full throttle.</summary>
    public float GetAcceleration(Car car, float speedKmh)
    {
        if (car == null || speedKmh >= topSpeedKmh)
            return 0f;

        float topMs = topSpeedKmh / 3.6f;
        float baseAccel = topMs / Mathf.Max(0.1f, GetSecondsToTopSpeed(car));
        float u = Mathf.Clamp01(speedKmh / topSpeedKmh);
        return baseAccel * GetShapeScale() * Mathf.Max(0.05f, EvaluateShape(u));
    }

    private float EvaluateShape(float u)
    {
        return accelerationShape != null && accelerationShape.length > 0 ? accelerationShape.Evaluate(u) : 1f;
    }

    // Time to top = (top / base) * ∫ du / (scale * shape(u)). Choosing scale = ∫ du / shape(u) keeps it exact.
    private float GetShapeScale()
    {
        if (_shapeScale > 0f)
            return _shapeScale;

        const int Samples = 64;
        float integral = 0f;
        for (int i = 0; i < Samples; i++)
        {
            float u = (i + 0.5f) / Samples;
            integral += 1f / Mathf.Max(0.05f, EvaluateShape(u));
        }

        _shapeScale = integral / Samples;
        return _shapeScale;
    }

    private void OnValidate()
    {
        _shapeScale = -1f;
    }

    private void OnEnable()
    {
        _shapeScale = -1f;
    }
}
