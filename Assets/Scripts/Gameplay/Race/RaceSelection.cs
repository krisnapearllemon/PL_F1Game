using UnityEngine;

// What the player picked in the pregame screen. Kept in PlayerPrefs so it survives scene loads and restarts.
public static class RaceSelection
{
    const string CarKey = "RaceSelection.Car";
    const string TrackKey = "RaceSelection.Track";
    static int _car = -1; // read every physics step, so PlayerPrefs is only asked once

    /// <summary>Index into the car list in Assets/Resources/CarGenerationSettings.asset.</summary>
    public static int CarIndex
    {
        get
        {
            if (_car < 0) _car = Mathf.Max(0, PlayerPrefs.GetInt(CarKey, 0));
            return _car;
        }
        set { _car = Mathf.Max(0, value); PlayerPrefs.SetInt(CarKey, _car); PlayerPrefs.Save(); }
    }

    public static int TrackIndex
    {
        get => PlayerPrefs.GetInt(TrackKey, 0);
        set { PlayerPrefs.SetInt(TrackKey, value); PlayerPrefs.Save(); }
    }
}
