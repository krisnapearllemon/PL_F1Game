using System.Collections.Generic;
using UnityEngine;

// Paints the bodywork around the driver (CarPaintCatalog.PaintedParts) in the paint of a car from CarGenerationSettings.
// Every other part of the car keeps its original materials.
public class CarPaintApplier : MonoBehaviour
{
    [Tooltip("Apply the paint picked in the pregame screen when the scene starts.")]
    public bool applySelectionOnAwake = true;

    readonly Dictionary<Renderer, Material[]> _original = new Dictionary<Renderer, Material[]>();

    void Awake()
    {
        CacheOriginals();
        if (applySelectionOnAwake) Apply(RaceSelection.CarIndex);
    }

    void CacheOriginals()
    {
        if (_original.Count > 0) return;
        foreach (var r in GetComponentsInChildren<Renderer>(true)) _original[r] = r.sharedMaterials;
    }

    public void Apply(int carIndex)
    {
        CacheOriginals();
        var settings = CarGenerationSettings.LoadDefault();
        var car = settings != null ? settings.GetCar(carIndex) : null;
        string paintId = car != null ? car.paintId : CarPaintCatalog.OriginalPaint;
        foreach (var pair in _original)
        {
            if (pair.Key == null) continue;
            var mats = (Material[])pair.Value.Clone();
            if (paintId != CarPaintCatalog.OriginalPaint)
                foreach (var part in CarPaintCatalog.PaintedParts)
                {
                    if (part.renderer != pair.Key.name || part.slot < 0 || part.slot >= mats.Length || mats[part.slot] == null) continue;
                    string materialName = part.bodyColour ? CarPaintCatalog.BodyMaterial : BaseName(mats[part.slot].name);
                    var paint = Resources.Load<Material>(CarPaintCatalog.ResourcePath(paintId, materialName));
                    if (paint != null) mats[part.slot] = paint;
                }
            pair.Key.sharedMaterials = mats;
        }
    }

    static string BaseName(string name) => name.Replace(" (Instance)", "").Trim();
}
