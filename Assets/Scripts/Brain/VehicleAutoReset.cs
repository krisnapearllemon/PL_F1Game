using UnityEngine;

// Kart-style automatic reset: puts the car back on the racing line after a direct crash,
// when it is stuck or flipped, or after facing the wrong way for too long.
// Added to every car automatically by VehiclePhysicsCoordinator. Tune it in Assets/Resources/VehicleResetSettings.asset.
[DisallowMultipleComponent]
public class VehicleAutoReset : MonoBehaviour
{
    public enum ResetReason { None, Stuck, DirectCrash, Flipped, WrongWay }

    [Tooltip("Leave empty to use Assets/Resources/VehicleResetSettings.")]
    public VehicleResetSettings settings;

    public ResetReason LastResetReason { get; private set; }
    public int ResetCount { get; private set; }
    public bool IsWrongWay { get; private set; }
    public float WrongWayTimer => _wrongWayTimer;

    private const float ImpactWindowSeconds = 0.3f;
    private const float FlippedUpDot = 0.35f;
    private const float SafeUprightDot = 0.8f;
    private const float SafeMinSpeedKmh = 12f;
    private const float SafeMaxHeadingDegrees = 60f;
    private const float PostResetGraceSeconds = 1f;
    private static readonly Vector3 CarHalfExtents = new Vector3(1.1f, 0.6f, 2.6f);

    private Rigidbody _rb;
    private VehiclePhysicsCoordinator _coordinator;
    private AIDriverController _ai;
    private AIRacingLine _line;

    private int _segment = -1;
    private int _safeSegment = -1;
    private bool _hasSafePoint;
    private float _nextLineSearchTime;
    private float _safeT;
    private float _nextSafePointTime;
    private float _groundClearance = 0.5f;

    private float _stuckTimer;
    private float _flipTimer;
    private float _wrongWayTimer;
    private float _crashResetTime = -1f;
    private float _graceUntil;

    private float _prevForwardKmh;
    private float _impactSpeedKmh;
    private float _impactUntil = -1f;

    private string _message;
    private float _messageUntil;
    private GUIStyle _messageStyle;

    private VehicleResetSettings Settings
    {
        get
        {
            if (settings == null)
                settings = VehicleResetSettings.LoadDefault();
            return settings;
        }
    }

    private bool IsPlayer => _coordinator != null && !_coordinator.UseExternalInput;

    private bool IsActive => Settings.enableAutoReset && _rb != null && _line != null && _line.Count >= 2
                             && (IsPlayer || Settings.applyToAICars);

    private void Awake()
    {
        ResolveReferences();
        useGUILayout = false; // the message uses fixed positions; skips a layout pass per car every frame
    }

    private void Start()
    {
        ResolveReferences();
        MeasureGroundClearance();
    }

    private void FixedUpdate()
    {
        ResolveReferences();
        if (!IsActive)
        {
            ClearTimers();
            return;
        }

        VehicleResetSettings s = Settings;
        float dt = Time.fixedDeltaTime;
        Vector3 velocity = _rb.linearVelocity;
        float speedKmh = velocity.magnitude * 3.6f;
        float forwardKmh = Vector3.Dot(velocity, transform.forward) * 3.6f;

        _segment = FindNearestSegment(transform.position, _segment, out float segmentT);
        Vector3 trackForward = _line.GetSegmentForward(_segment);
        Vector3 carForward = Vector3.ProjectOnPlane(transform.forward, Vector3.up);
        float heading = carForward.sqrMagnitude > 0.001f ? Vector3.Angle(carForward, trackForward) : 0f;

        bool raceStarted = Time.timeSinceLevelLoad >= s.ignoreFirstSeconds;
        bool inGrace = !raceStarted || Time.time < _graceUntil;

        IsWrongWay = s.resetOnWrongWay && raceStarted && heading > s.wrongWayAngleDegrees;
        bool upright = transform.up.y >= SafeUprightDot;

        if (upright && !IsWrongWay && heading < SafeMaxHeadingDegrees && speedKmh > SafeMinSpeedKmh
            && GroundedWheelCount() >= 3 && Time.time >= _nextSafePointTime && IsOnTrack(_segment, segmentT))
        {
            _safeSegment = _segment;
            _safeT = segmentT;
            _hasSafePoint = true;
            _nextSafePointTime = Time.time + s.safePointInterval;
        }

        if (inGrace)
        {
            ClearTimers();
            _prevForwardKmh = forwardKmh;
            return;
        }

        // Direct crash: big loss of forward speed right after hitting a wall nose-first.
        if (_impactUntil > 0f)
        {
            if (_impactSpeedKmh - forwardKmh >= s.crashSpeedLossKmh && _crashResetTime < 0f)
                _crashResetTime = Time.time + s.crashResetDelay;
            if (Time.time > _impactUntil)
                _impactUntil = -1f;
        }

        _flipTimer = transform.up.y < FlippedUpDot ? _flipTimer + dt : 0f;

        bool braking = s.ignoreStuckWhileBraking && _coordinator != null && _coordinator.BrakeInput > 0.1f;
        _stuckTimer = speedKmh < s.stuckSpeedKmh && !braking ? _stuckTimer + dt : 0f;

        _wrongWayTimer = IsWrongWay ? _wrongWayTimer + dt : 0f;

        if (_crashResetTime >= 0f && Time.time >= _crashResetTime)
            ResetToTrack(ResetReason.DirectCrash);
        else if (_flipTimer >= s.flippedSeconds)
            ResetToTrack(ResetReason.Flipped);
        else if (_wrongWayTimer >= s.wrongWaySeconds)
            ResetToTrack(ResetReason.WrongWay);
        else if (_stuckTimer >= s.stuckSeconds)
            ResetToTrack(ResetReason.Stuck);

        _prevForwardKmh = Vector3.Dot(_rb.linearVelocity, transform.forward) * 3.6f;
    }

    private void OnCollisionEnter(Collision collision)
    {
        if (!IsActive || !Settings.resetOnDirectCrash || _crashResetTime >= 0f || Time.time < _graceUntil)
            return;

        bool otherIsCar = collision.rigidbody != null && collision.rigidbody.GetComponentInParent<VehiclePhysicsCoordinator>() != null;
        if (otherIsCar && !Settings.crashIncludesOtherCars)
            return;

        Vector3 nose = Vector3.ProjectOnPlane(transform.forward, Vector3.up).normalized;
        int contactCount = collision.contactCount;
        for (int i = 0; i < contactCount; i++)
        {
            Vector3 normal = collision.GetContact(i).normal;
            if (Mathf.Abs(normal.y) > 0.6f) // track surface / kerbs, not a wall
                continue;

            Vector3 wall = Vector3.ProjectOnPlane(normal, Vector3.up).normalized;
            float angle = Mathf.Min(Vector3.Angle(nose, wall), Vector3.Angle(nose, -wall));
            if (angle <= Settings.crashMaxAngleDegrees)
            {
                _impactSpeedKmh = Mathf.Max(_prevForwardKmh, _impactUntil > 0f ? _impactSpeedKmh : 0f);
                _impactUntil = Time.time + ImpactWindowSeconds;
                return;
            }
        }
    }

    // Puts the car back on the racing line behind the last point it was driving correctly.
    public void ResetToTrack(ResetReason reason)
    {
        ResolveReferences();
        if (_rb == null || _line == null || _line.Count < 2)
            return;

        VehicleResetSettings s = Settings;
        int fromSegment = _safeSegment;
        float fromT = _safeT;
        if (!_hasSafePoint)
            fromSegment = FindNearestSegment(transform.position, -1, out fromT);

        Vector3 position = transform.position;
        Quaternion rotation = transform.rotation;
        int placedSegment = fromSegment;

        for (int attempt = 0; attempt < 6; attempt++)
        {
            float back = s.placeBackMeters + attempt * s.clearSpaceStepMeters;
            Vector3 linePoint = GetPointBehind(fromSegment, fromT, back, out placedSegment);
            Vector3 forward = _line.GetSegmentForward(placedSegment);

            Vector3 groundPoint = linePoint;
            Vector3 groundNormal = Vector3.up;
            if (TryFindGround(linePoint, out RaycastHit hit))
            {
                groundPoint = hit.point;
                groundNormal = hit.normal.y > 0.5f ? hit.normal : Vector3.up;
            }

            rotation = Quaternion.LookRotation(Vector3.ProjectOnPlane(forward, groundNormal).normalized, groundNormal);
            position = groundPoint + groundNormal * _groundClearance;

            if (!IsOccupiedByAnotherCar(position, rotation))
                break;
        }

        _rb.linearVelocity = Vector3.zero;
        _rb.angularVelocity = Vector3.zero;
        _rb.position = position;
        _rb.rotation = rotation;
        transform.SetPositionAndRotation(position, rotation);
        Physics.SyncTransforms();

        if (_coordinator != null)
            _coordinator.HoldThrottle(s.throttleHoldSeconds);
        if (_ai != null)
            _ai.ResetProgress();

        _segment = placedSegment;
        _safeSegment = placedSegment;
        _safeT = 0f;
        _hasSafePoint = true;
        _graceUntil = Time.time + s.throttleHoldSeconds + PostResetGraceSeconds;
        _prevForwardKmh = 0f;
        ClearTimers();

        LastResetReason = reason;
        ResetCount++;
        if (IsPlayer)
            ShowMessage(reason == ResetReason.WrongWay ? "WRONG WAY - RESET" : "RESET", 1.5f);

        if (Debug.isDebugBuild)
            Debug.Log($"[AutoReset] {name}: {reason} -> reset to racing line segment {placedSegment}", this);
    }

    private void ClearTimers()
    {
        _stuckTimer = 0f;
        _flipTimer = 0f;
        _wrongWayTimer = 0f;
        _crashResetTime = -1f;
        _impactUntil = -1f;
    }

    private void ShowMessage(string text, float seconds)
    {
        _message = text;
        _messageUntil = Time.unscaledTime + seconds;
    }

    private void OnGUI()
    {
        if (!IsPlayer || !Settings.showMessages || !IsActive)
            return;

        string text = null;
        if (_wrongWayTimer > 0.4f)
            text = $"WRONG WAY  {Mathf.CeilToInt(Settings.wrongWaySeconds - _wrongWayTimer)}";
        else if (_crashResetTime >= 0f || _flipTimer > 0.5f || _stuckTimer > Settings.stuckSeconds * 0.5f)
            text = "RESETTING...";
        else if (Time.unscaledTime < _messageUntil)
            text = _message;

        if (string.IsNullOrEmpty(text))
            return;

        if (_messageStyle == null)
        {
            _messageStyle = new GUIStyle(GUI.skin.label)
            {
                alignment = TextAnchor.MiddleCenter,
                fontStyle = FontStyle.Bold
            };
        }

        _messageStyle.fontSize = Mathf.Max(18, Screen.height / 14);
        Rect rect = new Rect(0f, Screen.height * 0.18f, Screen.width, Screen.height * 0.12f);

        _messageStyle.normal.textColor = new Color(0f, 0f, 0f, 0.75f);
        GUI.Label(new Rect(rect.x + 3f, rect.y + 3f, rect.width, rect.height), text, _messageStyle);
        _messageStyle.normal.textColor = text.StartsWith("WRONG") ? new Color(1f, 0.25f, 0.2f) : new Color(1f, 0.85f, 0.2f);
        GUI.Label(rect, text, _messageStyle);
    }

    // ---- Racing line helpers ----

    private int SegmentCount => _line.loop ? _line.Count : _line.Count - 1;

    private int FindNearestSegment(Vector3 position, int hint, out float bestT)
    {
        bestT = 0f;
        int count = SegmentCount;
        if (count <= 0)
            return 0;

        int best = -1;
        float bestDistanceSq = float.MaxValue;

        if (hint >= 0)
        {
            for (int offset = -3; offset <= 6; offset++)
            {
                int i = _line.loop ? _line.WrapIndex(hint + offset) : Mathf.Clamp(hint + offset, 0, count - 1);
                EvaluateSegment(i, position, ref best, ref bestDistanceSq, ref bestT);
            }

            if (bestDistanceSq <= 40f * 40f)
                return best;

            best = -1;
            bestDistanceSq = float.MaxValue;
        }

        for (int i = 0; i < count; i++)
            EvaluateSegment(i, position, ref best, ref bestDistanceSq, ref bestT);

        return Mathf.Max(0, best);
    }

    private void EvaluateSegment(int index, Vector3 position, ref int best, ref float bestDistanceSq, ref float bestT)
    {
        Vector3 from = _line.GetPosition(index);
        Vector3 to = _line.GetPosition(index + 1);
        Vector3 segment = to - from;
        float lengthSq = segment.sqrMagnitude;
        float t = lengthSq > 0.001f ? Mathf.Clamp01(Vector3.Dot(position - from, segment) / lengthSq) : 0f;
        float distanceSq = (position - Vector3.Lerp(from, to, t)).sqrMagnitude;
        if (distanceSq < bestDistanceSq)
        {
            bestDistanceSq = distanceSq;
            best = index;
            bestT = t;
        }
    }

    private bool IsOnTrack(int segment, float t)
    {
        AIRacingWaypoint waypoint = _line.GetWaypoint(segment);
        float halfWidth = waypoint != null ? waypoint.laneWidth : 8f;
        Vector3 point = Vector3.Lerp(_line.GetPosition(segment), _line.GetPosition(segment + 1), t);
        Vector3 offset = Vector3.ProjectOnPlane(transform.position - point, Vector3.up);
        return offset.magnitude <= halfWidth;
    }

    private Vector3 GetPointBehind(int segment, float t, float meters, out int resultSegment)
    {
        int index = segment;
        Vector3 from = _line.GetPosition(index);
        Vector3 to = _line.GetPosition(index + 1);
        float available = Vector3.Distance(from, to) * t;
        float remaining = Mathf.Max(0f, meters);

        for (int guard = 0; guard < _line.Count; guard++)
        {
            if (remaining <= available)
            {
                float length = Vector3.Distance(from, to);
                resultSegment = index;
                return length > 0.001f ? Vector3.Lerp(from, to, (available - remaining) / length) : from;
            }

            remaining -= available;
            if (!_line.loop && index <= 0)
                break;

            index = _line.WrapIndex(index - 1);
            from = _line.GetPosition(index);
            to = _line.GetPosition(index + 1);
            available = Vector3.Distance(from, to);
        }

        resultSegment = index;
        return _line.GetPosition(index);
    }

    // ---- Physics helpers ----

    private bool TryFindGround(Vector3 around, out RaycastHit groundHit)
    {
        groundHit = default;
        RaycastHit[] hits = Physics.RaycastAll(around + Vector3.up * 10f, Vector3.down, 40f, ~0, QueryTriggerInteraction.Ignore);
        // Pick the surface closest in height to the reference point (ignores bridges/gantries overhead).
        float bestDistance = float.MaxValue;
        bool found = false;
        for (int i = 0; i < hits.Length; i++)
        {
            Rigidbody body = hits[i].rigidbody;
            if (body != null && body.GetComponentInParent<VehiclePhysicsCoordinator>() != null)
                continue;

            float heightDifference = Mathf.Abs(hits[i].point.y - around.y);
            if (heightDifference < bestDistance)
            {
                bestDistance = heightDifference;
                groundHit = hits[i];
                found = true;
            }
        }

        return found;
    }

    private bool IsOccupiedByAnotherCar(Vector3 position, Quaternion rotation)
    {
        Collider[] overlaps = Physics.OverlapBox(position + rotation * Vector3.up * 0.4f, CarHalfExtents, rotation, ~0, QueryTriggerInteraction.Ignore);
        for (int i = 0; i < overlaps.Length; i++)
        {
            Rigidbody body = overlaps[i].attachedRigidbody;
            if (body != null && body != _rb && body.GetComponentInParent<VehiclePhysicsCoordinator>() != null)
                return true;
        }

        return false;
    }

    private void MeasureGroundClearance()
    {
        if (TryFindGround(transform.position, out RaycastHit hit))
        {
            float clearance = Vector3.Dot(transform.position - hit.point, Vector3.up);
            if (clearance > 0.05f && clearance < 3f)
                _groundClearance = clearance;
        }
    }

    private int GroundedWheelCount()
    {
        if (_coordinator == null || _coordinator.wheels == null)
            return 4;

        int count = 0;
        for (int i = 0; i < _coordinator.wheels.Length; i++)
        {
            if (_coordinator.wheels[i] != null && _coordinator.wheels[i].IsGrounded)
                count++;
        }

        return count;
    }

    private void ResolveReferences()
    {
        if (_rb == null) _rb = GetComponent<Rigidbody>();
        if (_coordinator == null) _coordinator = GetComponent<VehiclePhysicsCoordinator>();
        if (_ai == null) _ai = GetComponent<AIDriverController>();
        if (_line == null && Time.unscaledTime >= _nextLineSearchTime)
        {
            _line = FindAnyObjectByType<AIRacingLine>();
            _nextLineSearchTime = Time.unscaledTime + 1f;
        }
    }
}
