using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

// Pregame flow: car -> wing -> track -> race.
// Left/Right browse the options of the current stage, Proceed moves to the next stage.
// Every stage starts at option 1; Left does nothing on option 1 and Right does nothing on the last option.
public class CarSelection : MonoBehaviour
{
    enum Stage { Car, Wing, Track }

    [Header("Car")]
    [SerializeField] private CarPaintApplier carPaint;
    [SerializeField] private CarSpecificationsView carSpecifications;
    [SerializeField] private GameObject playerCarData;

    [Header("Wing (one option for now)")]
    [Tooltip("Number of wing options. Only the car's own wing exists for now.")]
    [SerializeField] private int wingCount = 1;
    [Tooltip("Renderer name of the part the wing camera looks at (the rear wing of the car model).")]
    [SerializeField] private string wingPartName = "Cube.023";
    [Tooltip("Wing camera angle. Keep it facing the back wall: the garage has no front wall, so other directions can show the sky.")]
    [SerializeField] private Vector3 wingViewAngles = new Vector3(10f, 0f, 0f);
    [Tooltip("Wing camera position relative to the wing in world space.")]
    [SerializeField] private Vector3 wingViewOffset = new Vector3(0f, 0.36f, -1.477f);
    [Tooltip("Wing camera zoom: a smaller field of view is closer.")]
    [SerializeField, Range(5f, 60f)] private float wingViewFieldOfView = 21f;
    [Tooltip("Where the car stands during wing selection.")]
    [SerializeField] private Vector3 wingViewCarPosition = new Vector3(-0.3f, 0.05f, -6.5f);
    [Tooltip("Which way the car is turned during wing selection. Change this to see the wing from another side.")]
    [SerializeField] private float wingViewCarYaw = 245f;
    [SerializeField] private Transform cameraTransform;

    [Header("Tracks (image i opens scene i)")]
    [SerializeField] private GameObject[] tracks;
    [SerializeField] private string[] trackSceneNames = { "ClientDemo_Akash_Scene", "ClientDemo_OriginalTrack_Scene" };

    [Header("Panels")]
    [SerializeField] private GameObject carSelectionPanel;
    [SerializeField] private GameObject loadingBarPanel;
    [SerializeField] private PreGameHandler preGameHandler;

    private Stage stage = Stage.Car;
    private int car;
    private int wing;
    private int track;
    private bool loading;
    private Vector3 garageCameraPosition;
    private Quaternion garageCameraRotation;
    private float garageFieldOfView;
    private Vector3 garageCarPosition;
    private Quaternion garageCarRotation;
    private Camera viewCamera;

    void Start()
    {
        if (cameraTransform == null && Camera.main != null) cameraTransform = Camera.main.transform;
        if (cameraTransform != null)
        {
            garageCameraPosition = cameraTransform.position;
            garageCameraRotation = cameraTransform.rotation;
            viewCamera = cameraTransform.GetComponent<Camera>();
            if (viewCamera != null) garageFieldOfView = viewCamera.fieldOfView;
        }
        if (carPaint != null)
        {
            garageCarPosition = carPaint.transform.position;
            garageCarRotation = carPaint.transform.rotation;
        }
        foreach (var t in tracks) if (t != null) t.SetActive(false);
        car = 0;
        wing = 0;
        track = 0;
        ShowCar();
    }

    public void LeftButton()
    {
        if (loading) return;
        switch (stage)
        {
            case Stage.Car: if (car > 0) { car--; ShowCar(); } break;
            case Stage.Wing: if (wing > 0) wing--; break;
            case Stage.Track: if (track > 0) ShowTrack(track - 1); break;
        }
    }

    public void RightButton()
    {
        if (loading) return;
        switch (stage)
        {
            case Stage.Car: if (car < CarCount - 1) { car++; ShowCar(); } break;
            case Stage.Wing: if (wing < wingCount - 1) wing++; break;
            case Stage.Track: if (track < tracks.Length - 1) ShowTrack(track + 1); break;
        }
    }

    public void carSelected()
    {
        if (loading) return;
        switch (stage)
        {
            case Stage.Car:
                RaceSelection.CarIndex = car;
                stage = Stage.Wing;
                if (playerCarData != null) playerCarData.SetActive(false);
                ShowWingView();
                break;

            case Stage.Wing:
                stage = Stage.Track;
                ShowGarageView();
                SetPanelAlpha(1f);
                ShowTrack(0);
                break;

            case Stage.Track:
                RaceSelection.TrackIndex = track;
                loading = true;
                // The loading screen already ran when the pregame opened, so the race loads straight from the track screen.
                if (loadingBarPanel != null) loadingBarPanel.SetActive(false);
                SceneManager.LoadSceneAsync(trackSceneNames[Mathf.Clamp(track, 0, trackSceneNames.Length - 1)]);
                break;
        }
    }

    void ShowCar()
    {
        if (carPaint != null) carPaint.Apply(car);
        if (carSpecifications != null && CarCount > 0) carSpecifications.Show(CarGenerationSettings.LoadDefault().cars[car]);
    }

    static int CarCount
    {
        get
        {
            var settings = CarGenerationSettings.LoadDefault();
            return settings != null && settings.cars != null ? settings.cars.Length : 0;
        }
    }

    void ShowWingView()
    {
        if (cameraTransform == null || carPaint == null) return;
        carPaint.transform.SetPositionAndRotation(wingViewCarPosition, Quaternion.Euler(0f, wingViewCarYaw, 0f));
        Vector3 wingCenter = wingViewCarPosition;
        foreach (var r in carPaint.GetComponentsInChildren<Renderer>())
            if (r.name == wingPartName) { wingCenter = r.bounds.center; break; }
        cameraTransform.SetPositionAndRotation(wingCenter + wingViewOffset, Quaternion.Euler(wingViewAngles));
        if (viewCamera != null) viewCamera.fieldOfView = wingViewFieldOfView;
    }

    void ShowGarageView()
    {
        if (cameraTransform != null) cameraTransform.SetPositionAndRotation(garageCameraPosition, garageCameraRotation);
        if (viewCamera != null) viewCamera.fieldOfView = garageFieldOfView;
        if (carPaint != null) carPaint.transform.SetPositionAndRotation(garageCarPosition, garageCarRotation);
    }

    void ShowTrack(int index)
    {
        if (track >= 0 && track < tracks.Length && tracks[track] != null) tracks[track].SetActive(false);
        track = index;
        if (tracks[track] != null) tracks[track].SetActive(true);
    }

    void SetPanelAlpha(float a)
    {
        if (carSelectionPanel == null) return;
        var panelImage = carSelectionPanel.GetComponent<Image>();
        if (panelImage == null) return;
        Color c = panelImage.color; c.a = a; panelImage.color = c;
    }
}
