using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEngine;

// Development test: drives the player car only through the touch-steering path (simulated finger on the
// left/right half and the brake button) and writes measurements to Library/SteeringFeelReport.txt.
// Part 1: taps and holds of fixed lengths on a straight at several speeds.
// Part 2: a full lap by a "touch-only" driver that can only tap, hold and brake, like a player.
public class SteeringFeelTest : MonoBehaviour
{
    public float[] testSpeedsKmh = { 120f, 200f, 260f };
    public float[] pressSeconds = { 0.06f, 0.15f, 0.3f, 0.6f, 1.0f };
    public bool runResponseTest = true;
    public bool runLapTest = true;
    public bool runDetailTrace = false;
    public float lapTimeoutSeconds = 150f;
    public string reportPath = "Library/SteeringFeelReport.txt";

    public bool Finished { get; private set; }

    private VehiclePhysicsCoordinator _car;
    private Rigidbody _rb;
    private SteeringSystem _steering;
    private AIRacingLine _line;
    private VehicleAutoReset _autoReset;
    private float _clearance = 0.5f;
    private readonly StringBuilder _report = new StringBuilder();
    private static readonly CultureInfo Ci = CultureInfo.InvariantCulture;

    private IEnumerator Start()
    {
        foreach (var c in FindObjectsByType<VehiclePhysicsCoordinator>(FindObjectsSortMode.None))
            if (!c.UseExternalInput) { _car = c; break; }
        _line = FindAnyObjectByType<AIRacingLine>();
        if (_car == null || _line == null || _line.Count < 4)
        {
            Debug.LogError("[SteeringFeelTest] player car or racing line missing");
            yield break;
        }
        _rb = _car.GetComponent<Rigidbody>();
        _steering = _car.GetComponent<SteeringSystem>() ?? _car.steering;
        _autoReset = _car.GetComponent<VehicleAutoReset>();

        _report.AppendLine($"Steering feel test {System.DateTime.Now:yyyy-MM-dd HH:mm}");
        _report.AppendLine($"tap={_car.tapSteerAmount} hold={_car.holdSteerAmount} holdDelay={_car.holdDelaySeconds} ramp={_car.holdRampSeconds} tapPulse={_car.minTapPulseSeconds} recovery={_car.holdSpeedSensitivityRecovery} smooth={_car.playerSteerSmoothTime} maxSteer={(_steering ? _steering.maxSteerAngle : 0f)}");

        yield return new WaitForSeconds(1.5f);
        if (TryGround(_rb.position, out RaycastHit startHit))
        {
            float c = _rb.position.y - startHit.point.y;
            if (c > 0.05f && c < 3f) _clearance = c;
        }
        _report.AppendLine($"ground clearance at start {_clearance:0.000} m");

        if (runDetailTrace)
            yield return DetailTrace(200f, 1.0f);
        if (runResponseTest)
            yield return ResponseTest();
        if (runLapTest)
            yield return LapTest();

        File.WriteAllText(reportPath, _report.ToString());
        Debug.Log("[SteeringFeelTest] done -> " + reportPath + "\n" + _report);
        _car.simulatedTouchDirection = 0;
        _car.simulatedBrakeTouch = false;
        Finished = true;
    }

    // ---------------- Part 1: response on a straight ----------------

    private IEnumerator ResponseTest()
    {
        int straightStart = FindLongestStraight(out float straightLength);
        _report.AppendLine();
        _report.AppendLine($"RESPONSE TEST (straight from waypoint {straightStart}, {straightLength:0} m)");
        _report.AppendLine("speed  press  dir | react_ms  steerPeak°  yawPeak°/s  heading@end°  heading@+1s°  lateral@+1s m  rearSlipMax°  wheelsMin  endKmh");
        if (_autoReset) _autoReset.enabled = false;

        foreach (float speed in testSpeedsKmh)
        {
            foreach (float press in pressSeconds)
            {
                for (int dir = -1; dir <= 1; dir += 2)
                {
                    yield return PlaceOnStraight(straightStart, speed);
                    yield return Maneuver(speed, press, dir);
                }
            }
        }

        if (_autoReset) _autoReset.enabled = true;
    }

    // Per-physics-step trace of one held turn, to see where steering force goes.
    private IEnumerator DetailTrace(float speedKmh, float press)
    {
        int start = FindLongestStraight(out _);
        if (_autoReset) _autoReset.enabled = false;
        yield return PlaceOnStraight(start, speedKmh);
        var tr = _car.traction;
        var sb = new StringBuilder();
        sb.AppendLine($"mass={_rb.mass} inertia={_rb.inertiaTensor} com={_rb.centerOfMass} angDamp={_rb.angularDamping} maxAngVel={_rb.maxAngularVelocity} constraints={_rb.constraints} kinematic={_rb.isKinematic}");
        float gy = TryGround(_rb.position, out RaycastHit gh) ? gh.point.y : 0f;
        foreach (var col in _car.GetComponentsInChildren<Collider>(true))
            sb.AppendLine($"collider {col.name} ({col.GetType().Name}) enabled={col.enabled && col.gameObject.activeInHierarchy} trigger={col.isTrigger} layer={LayerMask.LayerToName(col.gameObject.layer)} minY-ground={col.bounds.min.y - gy:0.000} size={col.bounds.size}");
        for (int i = 0; i < _car.wheels.Length; i++)
            sb.AppendLine($"wheel{i} travel={_car.wheels[i].SuspensionTravel:0.00} N={_car.wheels[i].NormalForce:0} y-ground={_car.wheels[i].transform.position.y - gy:0.000} radius={_car.wheels[i].wheelRadius} susp={_car.wheels[i].suspensionLength}");
        float sumN = 0f; foreach (var w in _car.wheels) sumN += w.NormalForce;
        sb.AppendLine($"downforce={(_car.downforce ? _car.downforce.DownforceTotal : 0f):0} weight={_rb.mass * 9.81f:0} wheelsTotal={sumN:0} groundHit={(gh.collider ? gh.collider.name : "none")} gy={gy:0.000}");
        sb.AppendLine("t steerIn steerAngle | FL.slipX FL.N FL.latF | FR.slipX FR.N | RL.slipX RL.N RL.latF | yaw°/s kmh vLat");
        _car.simulatedTouchDirection = 1;
        float t = 0f;
        while (t < press + 0.5f)
        {
            yield return new WaitForFixedUpdate();
            t += Time.fixedDeltaTime;
            if (t >= press) _car.simulatedTouchDirection = 0;
            var w = _car.wheels;
            Vector3 f0 = tr != null ? tr.WheelGripForces[0] : Vector3.zero;
            Vector3 f2 = tr != null ? tr.WheelGripForces[2] : Vector3.zero;
            float vLat = Vector3.Dot(_rb.linearVelocity, _car.transform.right);
            sb.AppendLine(string.Format(Ci, "{0:0.00} {1:0.00} {2:0.0} | {3:0.0} {4:0} {5:0} | {6:0.0} {7:0} | {8:0.0} {9:0} {10:0} | {11:0.0} {12:0} {13:0.00}",
                t, _car.SteeringInput, _steering.CurrentSteerAngle,
                w[0].LocalSlipVector.x, w[0].NormalForce, Vector3.Dot(f0, _car.transform.right),
                w[1].LocalSlipVector.x, w[1].NormalForce,
                w[2].LocalSlipVector.x, w[2].NormalForce, Vector3.Dot(f2, _car.transform.right),
                _rb.angularVelocity.y * Mathf.Rad2Deg, _car.SpeedKmh, vLat));
        }
        File.WriteAllText("Library/SteeringTrace.txt", sb.ToString());
        if (_autoReset) _autoReset.enabled = true;
    }

    private IEnumerator PlaceOnStraight(int index, float speedKmh)
    {
        _car.simulatedTouchDirection = 0;
        _car.simulatedBrakeTouch = false;
        Vector3 a = _line.GetPosition(index);
        Vector3 b = _line.GetPosition(index + 1);
        Vector3 fwd = Vector3.ProjectOnPlane(b - a, Vector3.up).normalized;
        float groundY = a.y;
        if (TryGround(a, out RaycastHit hit))
            groundY = hit.point.y;
        Vector3 p = new Vector3(a.x, groundY + _clearance, a.z);
        Quaternion r = Quaternion.LookRotation(fwd, Vector3.up);
        _rb.linearVelocity = Vector3.zero;
        _rb.angularVelocity = Vector3.zero;
        _rb.position = p;
        _rb.rotation = r;
        _car.transform.SetPositionAndRotation(p, r);
        Physics.SyncTransforms();
        _rb.linearVelocity = fwd * (speedKmh / 3.6f);
        // settle with no input
        float t = 0f;
        while (t < 0.7f)
        {
            yield return new WaitForFixedUpdate();
            t += Time.fixedDeltaTime;
            // keep the requested speed while settling
            Vector3 v = _rb.linearVelocity;
            Vector3 flat = Vector3.ProjectOnPlane(v, Vector3.up);
            _rb.linearVelocity = flat.normalized * (speedKmh / 3.6f) + Vector3.up * v.y;
        }
    }

    private IEnumerator Maneuver(float speedKmh, float press, int dir)
    {
        Vector3 startPos = _rb.position;
        Vector3 startFwd = Vector3.ProjectOnPlane(_car.transform.forward, Vector3.up).normalized;
        Vector3 startRight = Vector3.Cross(Vector3.up, startFwd);
        float t = 0f;
        float react = -1f, steerPeak = 0f, yawPeak = 0f, rearSlipMax = 0f, headingAtEnd = 0f;
        int groundedMin = 4;
        float duration = press + 1.0f;
        _car.simulatedTouchDirection = dir;
        bool released = false;
        while (t < duration)
        {
            yield return new WaitForFixedUpdate();
            t += Time.fixedDeltaTime;
            if (!released && t >= press)
            {
                _car.simulatedTouchDirection = 0;
                released = true;
                headingAtEnd = Heading(startFwd);
            }
            float steerAngle = _steering ? _steering.CurrentSteerAngle : 0f;
            if (react < 0f && Mathf.Abs(steerAngle) > 0.5f) react = t;
            steerPeak = Mathf.Max(steerPeak, Mathf.Abs(steerAngle));
            yawPeak = Mathf.Max(yawPeak, Mathf.Abs(_rb.angularVelocity.y * Mathf.Rad2Deg));
            rearSlipMax = Mathf.Max(rearSlipMax, Mathf.Abs(_car.AverageRearSlipAngle));
            groundedMin = Mathf.Min(groundedMin, GroundedWheels());
        }
        float headingAfter = Heading(startFwd);
        float lateral = Vector3.Dot(_rb.position - startPos, startRight);
        _report.AppendLine(string.Format(Ci, "{0,5:0} {1,6:0.00} {2,4} | {3,8:0} {4,11:0.0} {5,11:0.0} {6,13:0.0} {7,13:0.0} {8,14:0.0} {9,13:0.0} {10,9} {11,6:0}",
            speedKmh, press, dir < 0 ? "L" : "R", react * 1000f, steerPeak, yawPeak, headingAtEnd, headingAfter, lateral, rearSlipMax, groundedMin, _car.SpeedKmh));
    }

    // Ground under a point, ignoring the car itself; picks the surface nearest the point's height.
    private bool TryGround(Vector3 around, out RaycastHit best)
    {
        best = default;
        bool found = false;
        float bestD = float.MaxValue;
        foreach (var h in Physics.RaycastAll(around + Vector3.up * 10f, Vector3.down, 40f, ~0, QueryTriggerInteraction.Ignore))
        {
            if (h.collider.attachedRigidbody != null) continue; // cars
            float d = Mathf.Abs(h.point.y - around.y);
            if (d < bestD) { bestD = d; best = h; found = true; }
        }
        return found;
    }

    private int GroundedWheels()
    {
        int n = 0;
        if (_car.wheels != null)
            foreach (var w in _car.wheels) if (w != null && w.IsGrounded) n++;
        return n;
    }

    private float Heading(Vector3 startFwd)
    {
        Vector3 f = Vector3.ProjectOnPlane(_car.transform.forward, Vector3.up).normalized;
        return Vector3.SignedAngle(startFwd, f, Vector3.up);
    }

    private int FindLongestStraight(out float bestLength)
    {
        int n = _line.Count, best = 0;
        bestLength = 0f;
        for (int i = 0; i < n; i++)
        {
            Vector3 d0 = Vector3.ProjectOnPlane(_line.GetPosition(i + 1) - _line.GetPosition(i), Vector3.up).normalized;
            float length = 0f;
            for (int k = 0; k < n; k++)
            {
                Vector3 p = _line.GetPosition(i + k), q = _line.GetPosition(i + k + 1);
                Vector3 d = Vector3.ProjectOnPlane(q - p, Vector3.up).normalized;
                if (Vector3.Angle(d0, d) > 4f) break;
                length += Vector3.Distance(p, q);
            }
            if (length > bestLength) { bestLength = length; best = i; }
        }
        return best;
    }

    // ---------------- Part 2: lap with touch-only driving ----------------

    private IEnumerator LapTest()
    {
        _report.AppendLine();
        _report.AppendLine("LAP TEST (touch-only driver: tap / hold left-right halves, brake button)");
        if (_autoReset) _autoReset.enabled = true;
        int startResets = _autoReset ? _autoReset.ResetCount : 0;

        // Start from the grid line position, standing.
        int startIndex = 0;
        yield return PlaceOnStraight(startIndex, 0.1f);
        _rb.linearVelocity = Vector3.zero;

        int n = _line.Count;
        int lastIndex = _line.FindNearestIndex(_rb.position);
        int progressed = 0;
        float t = 0f, offTrack = 0f, maxCross = 0f, sumCross = 0f, maxSpeed = 0f, sumSpeed = 0f;
        int samples = 0, holdFrames = 0, tapCount = 0, switches = 0, brakeFrames = 0, frames = 0;
        int lastDir = 0;
        float tapTimer = 0f, pressTimer = 0f;
        int worstCrossIndex = 0;
        var lapLog = new StringBuilder("t idx kmh targetKmh cross err dir brake\n");
        float logTimer = 0f;

        while (t < lapTimeoutSeconds && progressed < n)
        {
            yield return null;
            float dt = Time.deltaTime;
            t += dt;
            frames++;

            int idx = NearestAround(lastIndex, 6);
            int step = (idx - lastIndex + n) % n;
            if (step < n / 2) progressed += step;
            lastIndex = idx;

            float speed = _car.SpeedKmh;
            Vector3 pos = _rb.position;
            Vector3 fwd = Vector3.ProjectOnPlane(_car.transform.forward, Vector3.up).normalized;

            // cross-track error to the segment idx..idx+1
            Vector3 a = _line.GetPosition(idx), b = _line.GetPosition(idx + 1);
            Vector3 seg = Vector3.ProjectOnPlane(b - a, Vector3.up);
            Vector3 segN = Vector3.Cross(Vector3.up, seg.normalized);
            float cross = Vector3.Dot(Vector3.ProjectOnPlane(pos - a, Vector3.up), segN);
            if (Mathf.Abs(cross) > 7.5f) offTrack += dt;
            if (Mathf.Abs(cross) > maxCross) { maxCross = Mathf.Abs(cross); worstCrossIndex = idx; }
            sumCross += Mathf.Abs(cross); sumSpeed += speed; samples++;
            maxSpeed = Mathf.Max(maxSpeed, speed);

            // aim point ahead on the line
            float lookAhead = Mathf.Clamp(speed / 3.6f * 0.8f, 12f, 55f);
            int ahead = idx + Mathf.Max(1, Mathf.CeilToInt(lookAhead / 20f));
            Vector3 target = _line.GetPosition(ahead);
            float err = Vector3.SignedAngle(fwd, Vector3.ProjectOnPlane(target - pos, Vector3.up), Vector3.up);

            // decide like a player: big error -> hold, small error -> tap
            int dir = 0;
            if (Mathf.Abs(err) > 5f)
            {
                dir = err > 0f ? 1 : -1;
                holdFrames++;
            }
            else if (Mathf.Abs(err) > 1.5f)
            {
                tapTimer -= dt;
                if (pressTimer > 0f) { pressTimer -= dt; dir = err > 0f ? 1 : -1; }
                else if (tapTimer <= 0f) { pressTimer = 0.07f; tapTimer = 0.3f; dir = err > 0f ? 1 : -1; tapCount++; }
            }
            if (dir != 0 && lastDir != 0 && dir != lastDir) switches++;
            if (dir != 0) lastDir = dir;
            _car.simulatedTouchDirection = dir;

            // brake button for slow corners ahead
            float targetSpeed = 400f;
            for (int k = 0; k < 7; k++)
            {
                var wp = _line.GetWaypoint(idx + k);
                if (wp) targetSpeed = Mathf.Min(targetSpeed, wp.targetSpeedKmh + k * 9f);
            }
            bool brake = speed > targetSpeed + 12f;
            _car.simulatedBrakeTouch = brake;
            if (brake) brakeFrames++;
            logTimer -= dt;
            if (logTimer <= 0f)
            {
                logTimer = 0.2f;
                lapLog.AppendLine(string.Format(Ci, "{0:0.0} {1} {2:0} {3:0} {4:0.0} {5:0.0} {6} {7}", t, idx, speed, targetSpeed, cross, err, dir, brake ? 1 : 0));
            }
        }

        File.WriteAllText("Library/SteeringLapLog.txt", lapLog.ToString());
        _car.simulatedTouchDirection = 0;
        _car.simulatedBrakeTouch = false;
        int resets = (_autoReset ? _autoReset.ResetCount : 0) - startResets;
        bool completed = progressed >= n;
        _report.AppendLine(string.Format(Ci, "completed={0} time={1:0.0}s resets={2} offTrack={3:0.0}s avgCross={4:0.00}m maxCross={5:0.0}m (near wp {6}) avgSpeed={7:0} maxSpeed={8:0}",
            completed, t, resets, offTrack, sumCross / Mathf.Max(1, samples), maxCross, worstCrossIndex, sumSpeed / Mathf.Max(1, samples), maxSpeed));
        _report.AppendLine(string.Format(Ci, "holding {0:0}% of time, taps={1}, direction switches={2} ({3:0.00}/s), braking {4:0}% of time",
            100f * holdFrames / Mathf.Max(1, frames), tapCount, switches, switches / Mathf.Max(0.1f, t), 100f * brakeFrames / Mathf.Max(1, frames)));
    }

    private int NearestAround(int around, int window)
    {
        int n = _line.Count, best = around;
        float bestD = float.MaxValue;
        for (int k = -2; k <= window; k++)
        {
            int i = ((around + k) % n + n) % n;
            float d = (_line.GetPosition(i) - _rb.position).sqrMagnitude;
            if (d < bestD) { bestD = d; best = i; }
        }
        // fall back to a global search if far away (e.g. after an auto reset)
        if (bestD > 60f * 60f) best = _line.FindNearestIndex(_rb.position);
        return best;
    }
}
