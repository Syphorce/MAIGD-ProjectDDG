using System;
using UnityEngine;

namespace DeathDebt
{
    /// <summary>
    /// The player's current comfort options (GDD v1.1 §4.2, §8). Values start from
    /// <see cref="ComfortDefaults"/>, persist in PlayerPrefs, and are never touched by
    /// death or restart.
    /// </summary>
    [DefaultExecutionOrder(-100)] // loaded before any camera/UI reads it
    public class ComfortSettingsService : MonoBehaviour
    {
        const string Prefix = "DeathDebt.Comfort.";

        public ComfortDefaults defaults;
        [Tooltip("Off in automated tests so they never overwrite a tester's saved settings.")]
        public bool persist = true;

        public event Action Changed;

        public float FieldOfView { get; private set; }
        public float MouseSensitivity { get; private set; }
        public float StickSensitivity { get; private set; }
        public bool InvertY { get; private set; }
        public bool LookSmoothing { get; private set; }
        public bool ReduceMotion { get; private set; }
        public float MinimapScale { get; private set; }
        public float MapOpacity { get; private set; }
        /// <summary>Short, low-intensity screen-edge tint on hit (GDD §8). Never a full-screen flash.</summary>
        public bool HitEdgeFeedback { get; private set; }
        /// <summary>Screen-edge arrows toward off-screen warnings/hazards (GDD §3.1).</summary>
        public bool ThreatArrows { get; private set; }

        void Awake() => Load();

        public void Load()
        {
            var d = defaults;
            FieldOfView = d.ClampFov(Read("Fov", d.fieldOfView));
            MouseSensitivity = d.ClampMouseSensitivity(Read("MouseSensitivity", d.mouseSensitivity));
            StickSensitivity = Read("StickSensitivity", d.stickSensitivity);
            InvertY = Read("InvertY", d.invertY ? 1f : 0f) > 0.5f;
            LookSmoothing = Read("LookSmoothing", d.lookSmoothing ? 1f : 0f) > 0.5f;
            ReduceMotion = Read("ReduceMotion", d.reduceMotion ? 1f : 0f) > 0.5f;
            MinimapScale = d.ClampMinimapScale(Read("MinimapScale", d.minimapScale));
            MapOpacity = d.ClampMapOpacity(Read("MapOpacity", d.mapOpacity));
            HitEdgeFeedback = Read("HitEdgeFeedback", 1f) > 0.5f;
            ThreatArrows = Read("ThreatArrows", 1f) > 0.5f;
            Changed?.Invoke();
        }

        public void SetFieldOfView(float fov) { FieldOfView = defaults.ClampFov(fov); Commit(); }
        public void SetMouseSensitivity(float s) { MouseSensitivity = defaults.ClampMouseSensitivity(s); Commit(); }
        public void SetInvertY(bool on) { InvertY = on; Commit(); }
        public void SetLookSmoothing(bool on) { LookSmoothing = on; Commit(); }
        public void SetReduceMotion(bool on) { ReduceMotion = on; Commit(); }
        public void SetMinimapScale(float s) { MinimapScale = defaults.ClampMinimapScale(s); Commit(); }
        public void SetMapOpacity(float o) { MapOpacity = defaults.ClampMapOpacity(o); Commit(); }
        public void SetHitEdgeFeedback(bool on) { HitEdgeFeedback = on; Commit(); }
        public void SetThreatArrows(bool on) { ThreatArrows = on; Commit(); }

        /// <summary>Comfortable-camera preset: GDD default FOV and sensitivity, smoothing off.</summary>
        public void ApplyComfortPreset()
        {
            FieldOfView = defaults.fieldOfView;
            MouseSensitivity = defaults.mouseSensitivity;
            LookSmoothing = false;
            ReduceMotion = true;
            Commit();
        }

        float Read(string key, float fallback) => persist ? PlayerPrefs.GetFloat(Prefix + key, fallback) : fallback;

        void Commit()
        {
            if (persist)
            {
                PlayerPrefs.SetFloat(Prefix + "Fov", FieldOfView);
                PlayerPrefs.SetFloat(Prefix + "MouseSensitivity", MouseSensitivity);
                PlayerPrefs.SetFloat(Prefix + "StickSensitivity", StickSensitivity);
                PlayerPrefs.SetFloat(Prefix + "InvertY", InvertY ? 1f : 0f);
                PlayerPrefs.SetFloat(Prefix + "LookSmoothing", LookSmoothing ? 1f : 0f);
                PlayerPrefs.SetFloat(Prefix + "ReduceMotion", ReduceMotion ? 1f : 0f);
                PlayerPrefs.SetFloat(Prefix + "MinimapScale", MinimapScale);
                PlayerPrefs.SetFloat(Prefix + "MapOpacity", MapOpacity);
                PlayerPrefs.SetFloat(Prefix + "HitEdgeFeedback", HitEdgeFeedback ? 1f : 0f);
                PlayerPrefs.SetFloat(Prefix + "ThreatArrows", ThreatArrows ? 1f : 0f);
                PlayerPrefs.Save();
            }
            Changed?.Invoke();
        }
    }
}
