using TMPro;
using UnityEngine;

// The CAR SPECIFICATIONS panel: name, generation and ratings of the car on screen.
// The numbers come from Assets/Resources/CarGenerationSettings.asset, the same ones the race uses.
public class CarSpecificationsView : MonoBehaviour
{
    [System.Serializable]
    public struct Rating
    {
        public TMP_Text value;
        [Tooltip("Coloured part of the bar; its width is set to the rating.")]
        public RectTransform fill;
    }

    [SerializeField] private TMP_Text carName;
    [SerializeField] private TMP_Text generation;
    [SerializeField] private Rating traction;
    [SerializeField] private Rating acceleration;
    [SerializeField] private Rating braking;
    [SerializeField] private Rating handling;

    public void Show(CarGenerationSettings.Car car)
    {
        if (car == null) return;
        if (carName != null) carName.text = car.DisplayName;
        if (generation != null) generation.text = "GEN " + car.generation;
        Set(traction, car.traction);
        Set(acceleration, car.acceleration);
        Set(braking, car.braking);
        Set(handling, car.handling);
    }

    static void Set(Rating row, float rating)
    {
        if (row.value != null) row.value.text = rating.ToString("0.#");
        if (row.fill != null) row.fill.anchorMax = new Vector2(CarGenerationSettings.Share(rating), row.fill.anchorMax.y);
    }
}
