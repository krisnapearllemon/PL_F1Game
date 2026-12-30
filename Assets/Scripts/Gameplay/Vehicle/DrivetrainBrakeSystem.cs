using UnityEngine;
using UnityEngine.Serialization;

public class DrivetrainBrakeSystem : MonoBehaviour
{
    [Header("References")]
    public Rigidbody rb;
    public RaycastWheel[] wheels = new RaycastWheel[4];
    public AdvancedBrakingSystem advancedBraking;

    [Header("Motor")]
    public float motorForce = 85000f;
    public float throttleSpoolSpeed = 1.5f;
    [Range(0f, 1f)] public float rearDriveBias = 1f;
    [Range(0.5f, 2.5f)] public float tireForceLimitMultiplier = 1.6f;
    public AnimationCurve motorForceBySpeed = AnimationCurve.Linear(0f, 1f, 320f, 0.2f);

    [Header("Generation Performance (auto-acceleration balance)")]
    [Tooltip("Drive the car from CarGenerationSettings (top speed and the picked car's ratings) instead of Motor Force.")]
    public bool useGenerationPerformance = true;
    [Tooltip("Leave empty to use Assets/Resources/CarGenerationSettings.")]
    public CarGenerationSettings generationSettings;
    [Tooltip("-1 = the car picked in the pregame screen; 0 or higher = always use this car from the settings asset.")]
    [FormerlySerializedAs("generationOverride")] public int carOverride = -1;
    [Tooltip("Logs the measured 0-to-top-speed time to the Console (Editor and development builds only).")]
    public bool logTimeToTopSpeed = true;

    [Header("Brakes")]
    public float brakeForce = 90000f;
    public float brakeSpoolSpeed = 6f;
    [Range(0f, 1f)] public float frontBrakeBias = 0.68f;
    public AnimationCurve brakeForceBySpeed = AnimationCurve.Linear(0f, 0.65f, 320f, 1f);

    [Header("Brake Stability")]
    [Range(0f, 1f)] public float brakeSteerStability = 0.75f;
    [Range(0f, 1f)] public float brakeSteerFrontBias = 0.78f;
    [Range(0f, 250f)] public float brakeSteerBlendSpeedKmh = 80f;

    [Header("Reverse")]
    [Tooltip("Off = brake input only slows the car to a stop; it never drives backwards.")]
    public bool allowReverse = false;
    public float reverseMaxSpeedKmh = 12f;

    [HideInInspector] public float CurrentThrottle;
    [HideInInspector] public float CurrentBrake;
    [HideInInspector] public float CurrentReverse;
    [HideInInspector] public float LastMotorForce;
    [HideInInspector] public float LastBrakeForce;
    [HideInInspector] public float LastReverseForce;

    public bool UseExternalSimulation { get; set; }

    private VehiclePhysicsCoordinator _coordinator;
    private const float ReverseForceMultiplier = 0.45f;
    private const float LossFilterSeconds = 0.75f;

    private float _lossAccel;
    private float _prevForwardSpeedMs;
    private float _prevCommandedAccel;
    private bool _prevLossSampleEligible;
    private float _launchTime = -1f;
    private float _referenceSpeedMs;
    private const float ReferenceSpeedGain = 6f;      // 1/s: how hard speed is pulled onto the ideal curve
    private const float ReferenceMaxLeadKmh = 12f;    // ideal curve never runs further ahead than this

    // Ratings this car drives with; null = full performance (AI cars, or no settings asset).
    public CarGenerationSettings.Car ActiveCar =>
        GenerationModeActive ? generationSettings.GetCar(carOverride) : null;

    public bool GenerationModeActive
    {
        get
        {
            if (!useGenerationPerformance)
                return false;
            if (generationSettings == null)
                generationSettings = CarGenerationSettings.LoadDefault();
            if (generationSettings == null || generationSettings.GetCar(carOverride) == null)
                return false;
            bool isAICar = _coordinator != null && _coordinator.UseExternalInput;
            return !isAICar || generationSettings.applyToAICars;
        }
    }

    protected virtual void Awake()
    {
        ResolveReferences();
    }

    protected virtual void FixedUpdate()
    {
        if (UseExternalSimulation)
            return;

        Simulate(null);
    }

    public void Simulate(VehiclePhysicsCoordinator coordinator)
    {
        _coordinator = coordinator;
        ResolveReferences();

        float targetThrottle;
        float targetBrakeInput;

        if (coordinator != null)
        {
            targetThrottle = coordinator.ThrottleInput;
            targetBrakeInput = coordinator.BrakeInput;
        }
        else
        {
            float vertical = Input.GetAxisRaw("Vertical");
            targetThrottle = Mathf.Max(0f, vertical);
            targetBrakeInput = Mathf.Max(0f, -vertical);
        }

        DetermineBrakeAndReverseTargets(targetThrottle, targetBrakeInput, out float targetBrake, out float targetReverse);

        bool useAdvancedBrake = advancedBraking != null && targetBrake > 0.01f && targetReverse <= 0.01f;
        if (useAdvancedBrake)
            targetBrake = advancedBraking.EffectiveBrakePressure;

        float spool = throttleSpoolSpeed;
        if (GenerationModeActive)
            spool = generationSettings.throttleRampSeconds > 0.0001f ? 1f / generationSettings.throttleRampSeconds : float.PositiveInfinity;

        CurrentThrottle = Mathf.MoveTowards(CurrentThrottle, targetThrottle, spool * Time.fixedDeltaTime);
        CurrentBrake = useAdvancedBrake
            ? targetBrake
            : Mathf.MoveTowards(CurrentBrake, targetBrake, brakeSpoolSpeed * Time.fixedDeltaTime);
        CurrentReverse = Mathf.MoveTowards(CurrentReverse, targetReverse, throttleSpoolSpeed * Time.fixedDeltaTime);

        ApplyDrive(CurrentThrottle);
        ApplyReverse(CurrentReverse);
        ApplyBrake(CurrentBrake);
    }

    public void ApplyProfile(DrivetrainBrakeProfile profile)
    {
        if (profile == null)
            return;

        motorForce = profile.motorForce;
        brakeForce = profile.brakeForce;
        throttleSpoolSpeed = profile.throttleSpoolSpeed;
        brakeSpoolSpeed = profile.brakeSpoolSpeed;
        rearDriveBias = profile.rearDriveBias;
        frontBrakeBias = profile.frontBrakeBias;
        brakeSteerStability = profile.brakeSteerStability;
        brakeSteerFrontBias = profile.brakeSteerFrontBias;
        brakeSteerBlendSpeedKmh = profile.brakeSteerBlendSpeedKmh;
        reverseMaxSpeedKmh = profile.reverseMaxSpeedKmh;
        motorForceBySpeed = profile.motorForceBySpeed;
        brakeForceBySpeed = profile.brakeForceBySpeed;
    }

    private void ApplyDrive(float throttle)
    {
        LastMotorForce = 0f;

        if (rb != null && GenerationModeActive)
        {
            ApplyGenerationDrive(throttle);
            return;
        }

        if (throttle <= 0.01f || rb == null)
            return;

        float speedKmh = GetSpeedKmh();
        float speedScale = motorForceBySpeed != null ? motorForceBySpeed.Evaluate(speedKmh) : 1f;
        float totalForce = throttle * motorForce * Mathf.Max(0f, speedScale) * BoostMultiplier;
        LastMotorForce = totalForce;

        Vector3 force = transform.forward * totalForce;
        ApplyAxleDistributedForce(force, rearDriveBias, true);
    }

    private float BoostMultiplier => _coordinator != null ? _coordinator.BoostMultiplier : 1f;

    // Pushes the car with the acceleration needed to reach top speed in the time its acceleration rating asks for.
    // Force is applied at the centre of mass so the timing does not depend on tyre load.
    private void ApplyGenerationDrive(float throttle)
    {
        CarGenerationSettings.Car car = generationSettings.GetCar(carOverride);
        float topSpeedKmh = generationSettings.topSpeedKmh;
        float forwardSpeedMs = GetSignedForwardSpeedKmh() / 3.6f;
        float forwardSpeedKmh = forwardSpeedMs * 3.6f;
        float dt = Time.fixedDeltaTime;
        float boost = BoostMultiplier;
        if (boost > 1f)
            _launchTime = -1f; // a boosted run says nothing about the car's own time to top speed

        UpdateLossEstimate(forwardSpeedMs, dt);

        bool driveGrounded = IsWheelGrounded(2) || IsWheelGrounded(3);
        float commandedAccel = 0f;

        float topMs = topSpeedKmh / 3.6f;
        bool fullDrive = throttle > 0.9f && CurrentBrake < 0.01f && driveGrounded;

        // Ideal speed curve: advances at exactly the car's rated acceleration, never far ahead of the real car.
        if (fullDrive)
        {
            float referenceKmh = _referenceSpeedMs * 3.6f;
            _referenceSpeedMs += generationSettings.GetAcceleration(car, referenceKmh) * boost * dt;
            _referenceSpeedMs = Mathf.Clamp(_referenceSpeedMs, Mathf.Max(0f, forwardSpeedMs), forwardSpeedMs + ReferenceMaxLeadKmh / 3.6f);
            _referenceSpeedMs = Mathf.Min(_referenceSpeedMs, topMs);
        }
        else
        {
            _referenceSpeedMs = Mathf.Max(0f, forwardSpeedMs);
        }

        if (throttle > 0.01f && driveGrounded)
        {
            float targetAccel = generationSettings.GetAcceleration(car, Mathf.Max(0f, forwardSpeedKmh)) * boost;
            float compensation = generationSettings.compensateLosses ? _lossAccel : 0f;
            float correction = fullDrive ? ReferenceSpeedGain * (_referenceSpeedMs - forwardSpeedMs) : 0f;

            if (forwardSpeedKmh < topSpeedKmh)
                commandedAccel = Mathf.Max(0f, targetAccel + compensation + correction);
            else if (forwardSpeedKmh < topSpeedKmh + 2f)
                commandedAccel = compensation; // hold top speed against drag

            commandedAccel *= throttle;
        }

        float totalForce = commandedAccel * rb.mass;
        LastMotorForce = totalForce;

        if (totalForce > 0.01f)
        {
            Vector3 force = transform.forward * totalForce;
            if (_coordinator != null)
                _coordinator.QueueForce(force);
            else
                rb.AddForce(force);
        }

        TrackTimeToTopSpeed(forwardSpeedKmh, car);

        _prevForwardSpeedMs = forwardSpeedMs;
        _prevCommandedAccel = commandedAccel;
        _prevLossSampleEligible = throttle > 0.9f
            && CurrentBrake < 0.01f
            && GetSteeringAmount() < 0.15f
            && forwardSpeedKmh > 5f
            && forwardSpeedKmh < topSpeedKmh - 3f
            && CountGroundedWheels(0, 1) == 2
            && CountGroundedWheels(2, 3) == 2;
    }

    private void TrackTimeToTopSpeed(float forwardSpeedKmh, CarGenerationSettings.Car car)
    {
        if (!logTimeToTopSpeed || !Debug.isDebugBuild || (_coordinator != null && _coordinator.UseExternalInput))
            return;

        if (forwardSpeedKmh < 1f)
        {
            _launchTime = Time.time;
            return;
        }

        if (_launchTime >= 0f && forwardSpeedKmh >= generationSettings.topSpeedKmh - 1f)
        {
            Debug.Log($"[Drivetrain] {car.DisplayName}: 0-{generationSettings.topSpeedKmh:0} km/h in {Time.time - _launchTime:0.00}s " +
                      $"(target {generationSettings.GetSecondsToTopSpeed(car):0.00}s)", this);
            _launchTime = -1f;
        }
    }

    // Measures how much acceleration is lost to drag/tyres on straights so it can be added back.
    private void UpdateLossEstimate(float forwardSpeedMs, float dt)
    {
        if (!_prevLossSampleEligible || dt <= 0f)
            return;

        float measuredAccel = (forwardSpeedMs - _prevForwardSpeedMs) / dt;
        float loss = Mathf.Clamp(_prevCommandedAccel - measuredAccel, 0f, generationSettings.maxLossCompensation);
        _lossAccel = Mathf.Lerp(_lossAccel, loss, Mathf.Clamp01(dt / LossFilterSeconds));
    }

    private void ApplyReverse(float reverse)
    {
        LastReverseForce = 0f;

        if (reverse <= 0.01f || rb == null)
            return;

        float forwardSpeedKmh = GetSignedForwardSpeedKmh();
        if (forwardSpeedKmh <= -Mathf.Abs(reverseMaxSpeedKmh))
            return;

        float speedScale = motorForceBySpeed != null ? motorForceBySpeed.Evaluate(Mathf.Abs(forwardSpeedKmh)) : 1f;
        float totalForce = reverse * motorForce * Mathf.Max(0f, speedScale) * ReverseForceMultiplier;
        LastReverseForce = totalForce;

        Vector3 force = -transform.forward * totalForce;
        ApplyAxleDistributedForce(force, rearDriveBias, true);
    }

    private void ApplyBrake(float brake)
    {
        LastBrakeForce = 0f;

        if (brake <= 0.01f || rb == null)
            return;

        float speedKmh = GetSpeedKmh();
        float speedScale = brakeForceBySpeed != null ? brakeForceBySpeed.Evaluate(speedKmh) : 1f;
        float totalForce = brake * brakeForce * Mathf.Max(0f, speedScale);
        float steeringAmount = GetSteeringAmount();
        float stabilityBlend = Mathf.Clamp01(steeringAmount * Mathf.InverseLerp(0f, brakeSteerBlendSpeedKmh, speedKmh));
        if (advancedBraking != null)
            stabilityBlend = Mathf.Max(stabilityBlend, advancedBraking.TrailBrakeBlend);

        totalForce *= 1f - (brakeSteerStability * stabilityBlend);
        // Applied after the tyre limit; scaling the demand instead would barely show, as the tyres cap a full stop.
        CarGenerationSettings.Car car = ActiveCar;
        float brakingShare = car != null ? CarGenerationSettings.Share(car.braking) : 1f;
        LastBrakeForce = totalForce * brakingShare;

#if UNITY_6000_0_OR_NEWER
        Vector3 velocity = rb.linearVelocity;
#else
        Vector3 velocity = rb.velocity;
#endif
        Vector3 planarVelocity = Vector3.ProjectOnPlane(velocity, transform.up);
        if (planarVelocity.sqrMagnitude < 0.05f)
            return;

        Vector3 brakeForceVector = CalculateBrakeForceVector(planarVelocity, totalForce);
        if (brakeForceVector.sqrMagnitude <= 0.0001f)
            return;

        float stableFrontBias = advancedBraking != null
            ? advancedBraking.DynamicFrontBrakeBias
            : Mathf.Lerp(frontBrakeBias, brakeSteerFrontBias, stabilityBlend);
        ApplyAxleDistributedForce(brakeForceVector, 1f - stableFrontBias, false, brakingShare);
        ApplyRearInstabilityYaw();
    }

    private Vector3 CalculateBrakeForceVector(Vector3 planarVelocity, float totalForce)
    {
        float forwardSpeed = Vector3.Dot(planarVelocity, transform.forward);
        if (Mathf.Abs(forwardSpeed) < 0.1f)
            return Vector3.zero;

        return -Mathf.Sign(forwardSpeed) * transform.forward * totalForce;
    }

    private void ApplyAxleDistributedForce(Vector3 force, float rearBias, bool rearDriveOnly, float shareAfterTyreLimit = 1f)
    {
        Vector3 frontForce = force * (1f - rearBias);
        Vector3 rearForce = force * rearBias;

        if (rearDriveOnly)
            frontForce = Vector3.zero;

        ApplyForceAtWheelPair(0, 1, frontForce, shareAfterTyreLimit);
        ApplyForceAtWheelPair(2, 3, rearForce, shareAfterTyreLimit);
    }

    private void ApplyForceAtWheelPair(int leftIndex, int rightIndex, Vector3 force, float shareAfterTyreLimit)
    {
        if (force.sqrMagnitude <= 0.0001f)
            return;

        int groundedCount = CountGroundedWheels(leftIndex, rightIndex);
        if (groundedCount == 0)
            return;

        Vector3 perWheel = force / groundedCount;
        ApplyForceAtWheel(leftIndex, perWheel, shareAfterTyreLimit);
        ApplyForceAtWheel(rightIndex, perWheel, shareAfterTyreLimit);
    }

    private void ApplyForceAtWheel(int index, Vector3 force, float shareAfterTyreLimit)
    {
        if (wheels == null || index < 0 || index >= wheels.Length || wheels[index] == null || !wheels[index].IsGrounded)
            return;

        RaycastWheel wheel = wheels[index];
        float maxForce = wheel.NormalForce * tireForceLimitMultiplier;
        if (maxForce <= 0f)
            return;

        if (force.magnitude > maxForce)
            force = force.normalized * maxForce;
        force *= shareAfterTyreLimit;

        Vector3 position = wheel.ContactPoint;

        if (_coordinator != null)
            _coordinator.QueueForceAtPosition(force, position);
        else
            rb.AddForceAtPosition(force, position);
    }

    private int CountGroundedWheels(int leftIndex, int rightIndex)
    {
        int count = 0;
        if (IsWheelGrounded(leftIndex)) count++;
        if (IsWheelGrounded(rightIndex)) count++;
        return count;
    }

    private bool IsWheelGrounded(int index)
    {
        return wheels != null
            && index >= 0
            && index < wheels.Length
            && wheels[index] != null
            && wheels[index].IsGrounded;
    }

    private float GetSpeedKmh()
    {
        if (_coordinator != null)
            return _coordinator.SpeedKmh;

        if (rb == null)
            return 0f;

#if UNITY_6000_0_OR_NEWER
        return rb.linearVelocity.magnitude * 3.6f;
#else
        return rb.velocity.magnitude * 3.6f;
#endif
    }

    private float GetSteeringAmount()
    {
        if (_coordinator != null)
            return Mathf.Abs(_coordinator.SteeringInput);

        return Mathf.Abs(Input.GetAxisRaw("Horizontal"));
    }

    private void DetermineBrakeAndReverseTargets(float throttleInput, float brakeInput, out float brakeTarget, out float reverseTarget)
    {
        brakeTarget = 0f;
        reverseTarget = 0f;

        if (!ShouldUseReverse(brakeInput, throttleInput, GetSignedForwardSpeedKmh()))
        {
            brakeTarget = brakeInput;
            return;
        }

        reverseTarget = brakeInput;
    }

    private bool ShouldUseReverse(float brakeInput, float throttleInput, float forwardSpeedKmh)
    {
        if (!allowReverse || reverseMaxSpeedKmh <= 0.01f)
            return false;

        if (brakeInput <= 0.01f || throttleInput > 0.01f)
            return false;

        return forwardSpeedKmh <= 2f;
    }

    private float GetSignedForwardSpeedKmh()
    {
        if (rb == null)
            return 0f;

#if UNITY_6000_0_OR_NEWER
        Vector3 velocity = rb.linearVelocity;
#else
        Vector3 velocity = rb.velocity;
#endif
        return Vector3.Dot(velocity, transform.forward) * 3.6f;
    }

    private void ResolveReferences()
    {
        if (rb == null) rb = GetComponent<Rigidbody>();
        if (advancedBraking == null) advancedBraking = GetComponent<AdvancedBrakingSystem>();

        // This runs every physics step, so search the car again only if a wheel is missing.
        if (_wheelsResolved && wheels.Length >= 4 && wheels[0] != null && wheels[1] != null && wheels[2] != null && wheels[3] != null)
            return;

        RaycastWheel[] found = GetComponentsInChildren<RaycastWheel>();
        AssignWheelByName(found, "FL", 0);
        AssignWheelByName(found, "FR", 1);
        AssignWheelByName(found, "RL", 2);
        AssignWheelByName(found, "RR", 3);

        for (int i = 0; i < Mathf.Min(wheels.Length, found.Length); i++)
        {
            if (wheels[i] == null)
                wheels[i] = found[i];
        }

        _wheelsResolved = true;
    }

    private bool _wheelsResolved;

    private void AssignWheelByName(RaycastWheel[] found, string wheelName, int index)
    {
        if (found == null || index < 0 || index >= wheels.Length)
            return;

        for (int i = 0; i < found.Length; i++)
        {
            RaycastWheel wheel = found[i];
            if (wheel != null && wheel.name == wheelName)
            {
                wheels[index] = wheel;
                return;
            }
        }
    }

    private void ApplyRearInstabilityYaw()
    {
        if (advancedBraking == null || rb == null || Mathf.Abs(advancedBraking.RearInstabilityYawTorque) <= 0.001f)
            return;

        Vector3 yawTorque = transform.up * advancedBraking.RearInstabilityYawTorque;
        if (_coordinator != null)
            _coordinator.QueueTorque(yawTorque);
        else
            rb.AddTorque(yawTorque, ForceMode.Force);
    }
}
