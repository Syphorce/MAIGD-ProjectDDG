using UnityEngine;
using UnityEngine.UIElements;

namespace DeathDebt
{
    /// <summary>
    /// UI Toolkit view for the static crosshair, the first-run controls prompt, and the pause/comfort menu.
    /// Holds no game state: it reads and writes <see cref="ComfortSettingsService"/> and <see cref="PauseController"/>.
    /// </summary>
    [RequireComponent(typeof(UIDocument))]
    public class ExperimentHudView : MonoBehaviour
    {
        public PauseController pause;
        public ComfortSettingsService comfort;
        [Min(0f)] public float promptSeconds = 6f;

        VisualElement pauseOverlay, prompt;
        Slider fovSlider, sensitivitySlider, minimapSlider, mapOpacitySlider;
        Toggle invertToggle, smoothingToggle, hitFeedbackToggle, arrowsToggle;
        Label fovValue, sensitivityValue, minimapValue, mapOpacityValue;

        // Start, not OnEnable: UIDocument builds its tree in its own OnEnable, whose order relative to ours is not guaranteed.
        void Start()
        {
            var root = GetComponent<UIDocument>().rootVisualElement;
            pauseOverlay = root.Q("pause-overlay");
            prompt = root.Q("first-run-prompt");
            fovSlider = root.Q<Slider>("fov-slider");
            sensitivitySlider = root.Q<Slider>("sensitivity-slider");
            minimapSlider = root.Q<Slider>("minimap-slider");
            invertToggle = root.Q<Toggle>("invert-toggle");
            smoothingToggle = root.Q<Toggle>("smoothing-toggle");
            hitFeedbackToggle = root.Q<Toggle>("hit-feedback-toggle");
            arrowsToggle = root.Q<Toggle>("arrows-toggle");
            fovValue = root.Q<Label>("fov-value");
            sensitivityValue = root.Q<Label>("sensitivity-value");
            minimapValue = root.Q<Label>("minimap-value");
            mapOpacitySlider = root.Q<Slider>("map-opacity-slider");
            mapOpacityValue = root.Q<Label>("map-opacity-value");

            var d = comfort.defaults;
            fovSlider.lowValue = d.fieldOfViewMin; fovSlider.highValue = d.fieldOfViewMax;
            sensitivitySlider.lowValue = d.mouseSensitivityMin; sensitivitySlider.highValue = d.mouseSensitivityMax;
            minimapSlider.lowValue = d.minimapScaleMin; minimapSlider.highValue = d.minimapScaleMax;
            mapOpacitySlider.lowValue = d.mapOpacityMin; mapOpacitySlider.highValue = d.mapOpacityMax;

            fovSlider.RegisterValueChangedCallback(e => comfort.SetFieldOfView(Mathf.Round(e.newValue)));
            sensitivitySlider.RegisterValueChangedCallback(e => comfort.SetMouseSensitivity(e.newValue));
            minimapSlider.RegisterValueChangedCallback(e => comfort.SetMinimapScale(e.newValue));
            mapOpacitySlider.RegisterValueChangedCallback(e => comfort.SetMapOpacity(e.newValue));
            invertToggle.RegisterValueChangedCallback(e => comfort.SetInvertY(e.newValue));
            smoothingToggle.RegisterValueChangedCallback(e => comfort.SetLookSmoothing(e.newValue));
            hitFeedbackToggle.RegisterValueChangedCallback(e => comfort.SetHitEdgeFeedback(e.newValue));
            arrowsToggle.RegisterValueChangedCallback(e => comfort.SetThreatArrows(e.newValue));
            root.Q<Button>("preset-button").clicked += comfort.ApplyComfortPreset;
            root.Q<Button>("resume-button").clicked += () => pause.SetPaused(false);
            root.Q<Button>("restart-button").clicked += pause.RestartFromMenu;
            if (LevelLaunch.IsPreview) // Level Editor Preview Game only (Gate G, D5); normal runs and builds never get it
            {
                var back = new Button(LevelLaunch.RequestReturn) { name = "return-to-editor-button", text = "Return to Editor (F10)" };
                back.AddToClassList("pause-button");
                root.Q<Button>("resume-button").parent.Add(back); // the pause menu's own row; other overlays reuse .pause-actions
            }

            comfort.Changed += RefreshSettings;
            pause.PausedChanged += ShowPause;
            RefreshSettings();
            ShowPause(pause.IsPaused);

            prompt.RemoveFromClassList("hud-hidden");
            prompt.schedule.Execute(() => prompt.AddToClassList("hud-hidden")).StartingIn((long)(promptSeconds * 1000f));
        }

        void OnDestroy()
        {
            if (comfort != null) comfort.Changed -= RefreshSettings;
            if (pause != null) pause.PausedChanged -= ShowPause;
        }

        void ShowPause(bool paused) =>
            pauseOverlay.style.display = paused ? DisplayStyle.Flex : DisplayStyle.None;

        void RefreshSettings()
        {
            fovSlider.SetValueWithoutNotify(comfort.FieldOfView);
            sensitivitySlider.SetValueWithoutNotify(comfort.MouseSensitivity);
            minimapSlider.SetValueWithoutNotify(comfort.MinimapScale);
            mapOpacitySlider.SetValueWithoutNotify(comfort.MapOpacity);
            mapOpacityValue.text = $"{comfort.MapOpacity * 100f:0}%";
            invertToggle.SetValueWithoutNotify(comfort.InvertY);
            smoothingToggle.SetValueWithoutNotify(comfort.LookSmoothing);
            hitFeedbackToggle.SetValueWithoutNotify(comfort.HitEdgeFeedback);
            arrowsToggle.SetValueWithoutNotify(comfort.ThreatArrows);
            fovValue.text = $"{comfort.FieldOfView:0}°";
            sensitivityValue.text = $"{comfort.MouseSensitivity:0.00}";
            minimapValue.text = $"{comfort.MinimapScale:0.00}×";
        }
    }
}
