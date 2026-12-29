using UnityEngine;

// Boost gauge for the player car: turning and braking fill it, one press of the button burns all of it for extra acceleration.
// Added automatically by VehiclePhysicsCoordinator in every race scene, so there is nothing to set up per track.
// Tune it in Assets/Resources/BoostSettings.asset.
[DisallowMultipleComponent]
public class BoostSystem : MonoBehaviour
{
    private VehiclePhysicsCoordinator _car;
    private TouchBoostButtonView _view;
    private int _finger = NoFinger;
    private bool _mouseOnButton;
    private const int NoFinger = -1;

    public float Charge { get; private set; }
    public bool IsBoosting { get; private set; }
    public bool IsReady => IsAvailable && !IsBoosting && Charge >= Settings.minimumToTrigger;
    public float AccelerationMultiplier => IsBoosting ? Settings.accelerationMultiplier : 1f;

    private static BoostSettings Settings => BoostSettings.LoadDefault();
    private bool IsAvailable => Settings.enableBoost && _car != null && !_car.UseExternalInput; // AI cars have no boost

    private void Awake()
    {
        _car = GetComponent<VehiclePhysicsCoordinator>();
        Charge = Settings.startAmount;
    }

    // Uses up the whole gauge. Returns false when it isn't full enough yet.
    public bool Trigger()
    {
        if (!IsReady)
            return false;
        IsBoosting = true;
        return true;
    }

    // Stops a running boost and keeps what is left, e.g. when the car is put back on the track.
    public void Cancel()
    {
        IsBoosting = false;
    }

    private void FixedUpdate()
    {
        if (!IsAvailable)
        {
            IsBoosting = false;
            return;
        }

        BoostSettings s = Settings;
        if (IsBoosting)
        {
            Charge -= Time.fixedDeltaTime / s.fullGaugeSeconds;
            if (Charge <= 0f)
            {
                Charge = 0f;
                IsBoosting = false;
            }
            return;
        }

        if (_car.SpeedKmh < s.minimumRefillSpeedKmh)
            return;

        float rate = Mathf.Abs(_car.SteeringInput) * s.refillPerSecondTurning + _car.BrakeInput * s.refillPerSecondBraking;
        Charge = Mathf.Clamp01(Charge + rate * Time.fixedDeltaTime);
    }

    // Called by VehiclePhysicsCoordinator before it reads the steering touches.
    public void UpdateButton(bool touchPlatform)
    {
        if (!IsAvailable)
        {
            if (_view != null) _view.SetVisible(false);
            _finger = NoFinger;
            return;
        }

        if (_view == null)
            _view = TouchBoostButtonView.Create();

        ReadPresses(touchPlatform);
        BoostSettings s = Settings;
        _view.SetVisible(true);
        _view.Refresh(s.buttonSize, s.buttonLeftMargin, s.buttonBottomMargin, Charge, IsReady, IsBoosting, _finger != NoFinger || _mouseOnButton);
    }

    private void ReadPresses(bool touchPlatform)
    {
        if (Input.GetKeyDown(Settings.keyboardKey))
            Trigger();
        if (!touchPlatform)
            return;

        bool fingerStillDown = false;
        for (int i = 0; i < Input.touchCount; i++)
        {
            Touch touch = Input.GetTouch(i);
            // Only a new press counts, so a steering finger that slides over the button neither boosts nor stops steering.
            if (touch.phase == TouchPhase.Began && IsOnButton(touch.position))
            {
                _finger = touch.fingerId;
                Trigger();
            }
            if (touch.fingerId == _finger && touch.phase != TouchPhase.Ended && touch.phase != TouchPhase.Canceled)
                fingerStillDown = true;
        }
        if (!fingerStillDown)
            _finger = NoFinger;

#if UNITY_EDITOR
        if (Input.GetMouseButtonDown(0) && Input.touchCount == 0 && IsOnButton(Input.mousePosition))
        {
            _mouseOnButton = true;
            Trigger();
        }
        if (!Input.GetMouseButton(0))
            _mouseOnButton = false;
#endif
    }

    // True while this finger is the one holding the boost button; it must not steer.
    public bool OwnsFinger(int fingerId) => _finger != NoFinger && fingerId == _finger;
    public bool OwnsMouse => _mouseOnButton;

    public bool IsOnButton(Vector2 screenPosition)
    {
        if (_view == null)
            return false;
        Rect rect = _view.ScreenRect;
        float pad = Settings.buttonTouchPadding * rect.width / Mathf.Max(1f, Settings.buttonSize);
        return new Rect(rect.x - pad, rect.y - pad, rect.width + pad * 2f, rect.height + pad * 2f).Contains(screenPosition);
    }

    private void OnDestroy()
    {
        if (_view != null)
            Destroy(_view.gameObject);
    }
}
