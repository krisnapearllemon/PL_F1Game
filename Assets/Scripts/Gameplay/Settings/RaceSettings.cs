using UnityEngine;

/// <summary>
/// Race options shared by every track.
/// Edit Assets/Resources/RaceSettings.asset; RaceGridManager uses it in every race scene.
/// </summary>
[CreateAssetMenu(fileName = "RaceSettings", menuName = "Vehicle/Race Settings")]
public class RaceSettings : ScriptableObject
{
    public const string ResourcePath = "RaceSettings";

    [Tooltip("On: AI cars line up on the grid and race on every track. Off: the player drives alone.")]
    public bool enableAICars = false;

    private static RaceSettings _cached;

    /// <summary>True when AI cars should race (also when the settings asset is missing).</summary>
    public static bool AICarsEnabled
    {
        get
        {
            if (_cached == null) _cached = Resources.Load<RaceSettings>(ResourcePath);
            return _cached == null || _cached.enableAICars;
        }
    }
}
