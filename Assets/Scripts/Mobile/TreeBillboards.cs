using UnityEngine;

// Tells the distant tree cards the current LOD bias, so they take over exactly where the real trees stop being drawn.
[ExecuteAlways]
public class TreeBillboards : MonoBehaviour
{
    static readonly int LodBias = Shader.PropertyToID("_TreeLodBias");
    public Terrain terrain;

    void OnEnable() { Shader.SetGlobalFloat(LodBias, QualitySettings.lodBias); }
    void Update() { Shader.SetGlobalFloat(LodBias, QualitySettings.lodBias); }
}
