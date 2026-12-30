using UnityEngine;

// Turns the visible front tyres with the player's steering: steer right and both front tyres point right.
// Looks only; how the car drives is decided by SteeringSystem. The rear tyres never turn.
// The car model has both front tyres in one part, so that part is hidden and shown as a separate left and right tyre.
public class FrontTyreSteering : MonoBehaviour
{
    [Header("Tyres")]
    [Tooltip("Name of the car model part that holds both front tyres.")]
    [SerializeField] private string frontTyresPart = "front_tire.010";
    [SerializeField] private Mesh leftTyre;
    [SerializeField] private Mesh rightTyre;
    [Tooltip("Tyre centres inside that part.")]
    [SerializeField] private Vector3 leftCentre;
    [SerializeField] private Vector3 rightCentre;

    [Header("Angle")]
    [Tooltip("How far the tyres turn at full steering when the car is slow (degrees).")]
    [SerializeField, Range(0f, 35f)] private float slowAngle = 24f;
    [Tooltip("How far the tyres turn at full steering at high speed (degrees).")]
    [SerializeField, Range(0f, 35f)] private float fastAngle = 14f;
    [SerializeField] private float fastSpeedKmh = 250f;
    [Tooltip("How quickly the tyres follow the steering. Higher is faster.")]
    [SerializeField] private float followSpeed = 25f;

    public float CurrentAngle { get; private set; }

    private SteeringSystem _steering;
    private VehiclePhysicsCoordinator _car;
    private Transform _left;
    private Transform _right;
    private Vector3 _upAxis;

    private void Awake()
    {
        _steering = GetComponent<SteeringSystem>();
        _car = GetComponent<VehiclePhysicsCoordinator>();
        MeshRenderer part = FindPart();
        if (_steering == null || part == null || leftTyre == null || rightTyre == null)
        {
            enabled = false; // keep the original part visible
            return;
        }

        _left = CreateTyre("FrontTyre_Left", leftTyre, leftCentre, part);
        _right = CreateTyre("FrontTyre_Right", rightTyre, rightCentre, part);
        _upAxis = part.transform.InverseTransformDirection(transform.up);
        part.enabled = false;
    }

    private void LateUpdate()
    {
        float speed = _car != null ? _car.SpeedKmh : 0f;
        float target = _steering.SmoothedInput * Mathf.Lerp(slowAngle, fastAngle, speed / Mathf.Max(1f, fastSpeedKmh));
        CurrentAngle = Mathf.Lerp(CurrentAngle, target, 1f - Mathf.Exp(-followSpeed * Time.deltaTime));
        Quaternion turn = Quaternion.AngleAxis(CurrentAngle, _upAxis);
        _left.localRotation = turn;
        _right.localRotation = turn;
    }

    private MeshRenderer FindPart()
    {
        foreach (MeshRenderer r in GetComponentsInChildren<MeshRenderer>(true))
            if (r.name == frontTyresPart) return r;
        return null;
    }

    private static Transform CreateTyre(string tyreName, Mesh mesh, Vector3 centre, MeshRenderer part)
    {
        var tyre = new GameObject(tyreName) { layer = part.gameObject.layer };
        tyre.transform.SetParent(part.transform, false);
        tyre.transform.localPosition = centre;
        tyre.AddComponent<MeshFilter>().sharedMesh = mesh;
        var r = tyre.AddComponent<MeshRenderer>();
        r.sharedMaterials = part.sharedMaterials;
        r.shadowCastingMode = part.shadowCastingMode;
        r.receiveShadows = part.receiveShadows;
        r.lightProbeUsage = part.lightProbeUsage;
        r.reflectionProbeUsage = part.reflectionProbeUsage;
        r.renderingLayerMask = part.renderingLayerMask;
        return tyre.transform;
    }
}
