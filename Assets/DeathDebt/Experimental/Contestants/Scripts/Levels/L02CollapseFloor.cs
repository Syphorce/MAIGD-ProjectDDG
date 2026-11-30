using System.Collections.Generic;
using UnityEngine;

namespace DeathDebt.Experimental.Contestants
{
    /// <summary>
    /// TNC-NPC-003 DR-01: one walkable piece that can collapse (floor tile, hold platform, beam, moving platform).
    /// Solid → Warning (flashes red/amber; visible to everyone, NPCs included) → Collapsed (colliders off, drops out of sight).
    /// <see cref="ResetNow"/> restores it exactly (attempt start / level transition). Driven by <see cref="L02Module"/>; never on a timer of its own.
    /// </summary>
    public class L02CollapseFloor : MonoBehaviour
    {
        public enum State { Solid, Warning, Collapsed }

        [Tooltip("Warning flash colour (HDR-safe on URP Lit _BaseColor).")]
        public Color warningColor = new Color(1f, 0.25f, 0.05f, 1f);
        [Tooltip("Flashes per second during the warning; speeds up in the last 40%.")]
        public float flashHz = 3f;
        [Tooltip("Metres the piece drops when it collapses (visual).")]
        public float dropDistance = 9f;
        [Tooltip("Seconds the drop takes (visual).")]
        public float dropSeconds = 1.1f;

        public State Current { get; private set; } = State.Solid;
        /// <summary>Paused outside live play (after an outcome, during intros): a warning countdown neither advances nor drops the floor.</summary>
        public bool Paused { get; set; }
        public bool IsWarning => Current == State.Warning;
        public bool IsCollapsed => Current == State.Collapsed;
        /// <summary>TNC-FINAL-001: seconds until this floor's drop window opens (∞ while solid, 0 once collapsed). Observable: the
        /// warning flash and the module countdown board show the same timing to every contestant.</summary>
        public float SecondsToDrop => Current == State.Solid ? float.PositiveInfinity : Current == State.Collapsed ? 0f : Mathf.Max(0f, warnStart + warnSeconds - Time.time);

        readonly List<Collider> colliders = new List<Collider>();
        readonly List<Renderer> renderers = new List<Renderer>();
        readonly List<Color> baseColors = new List<Color>();
        MaterialPropertyBlock block;
        Vector3 homeLocalPos;
        bool captured;
        float warnStart, warnSeconds, collapseStart;
        static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");
        static readonly int ColorId = Shader.PropertyToID("_Color");

        void Capture()
        {
            if (captured) return;
            captured = true;
            homeLocalPos = transform.localPosition;
            GetComponentsInChildren(true, colliders);
            colliders.RemoveAll(c => c == null || c.isTrigger);
            GetComponentsInChildren(true, renderers);
            baseColors.Clear();
            foreach (var r in renderers)
            {
                var m = r.sharedMaterial;
                baseColors.Add(m == null ? Color.white : m.HasProperty(BaseColorId) ? m.GetColor(BaseColorId) : m.HasProperty(ColorId) ? m.GetColor(ColorId) : Color.white);
            }
            block = new MaterialPropertyBlock();
        }

        void Awake() => Capture();

        /// <summary>Starts the visible warning; it lasts <paramref name="seconds"/> (the module then calls <see cref="Collapse"/>).</summary>
        public void BeginWarning(float seconds)
        {
            Capture();
            if (Current != State.Solid) return;
            Current = State.Warning;
            warnStart = Time.time;
            warnSeconds = Mathf.Max(0.1f, seconds);
        }

        public void Collapse()
        {
            Capture();
            if (Current == State.Collapsed) return;
            Current = State.Collapsed;
            collapseStart = Time.time;
            foreach (var c in colliders) if (c != null) c.enabled = false;
            Tint(warningColor);
        }

        public void ResetNow()
        {
            Capture();
            Current = State.Solid;
            Paused = false;
            transform.localPosition = homeLocalPos;
            foreach (var c in colliders) if (c != null) c.enabled = true;
            foreach (var r in renderers) if (r != null) { r.enabled = true; r.SetPropertyBlock(null); }
        }

        void Update()
        {
            if (Paused) { if (Current == State.Warning) warnStart += Time.deltaTime; return; }
            if (Current == State.Warning && Time.time - warnStart >= warnSeconds) Collapse();
            if (Current == State.Warning)
            {
                float t = (Time.time - warnStart) / warnSeconds;
                float hz = flashHz * (t > 0.6f ? 2.2f : 1f);
                bool on = Mathf.Repeat((Time.time - warnStart) * hz, 1f) < 0.5f;
                if (on) Tint(warningColor);
                else ClearTint();
            }
            else if (Current == State.Collapsed && renderers.Count > 0 && renderers[0] != null && renderers[0].enabled)
            {
                float t = Mathf.Clamp01((Time.time - collapseStart) / Mathf.Max(0.05f, dropSeconds));
                transform.localPosition = homeLocalPos + Vector3.down * dropDistance * t * t;
                if (t >= 1f) foreach (var r in renderers) if (r != null) r.enabled = false;
            }
        }

        void Tint(Color c)
        {
            foreach (var r in renderers)
            {
                if (r == null) continue;
                r.GetPropertyBlock(block);
                block.SetColor(BaseColorId, c);
                block.SetColor(ColorId, c);
                r.SetPropertyBlock(block);
            }
        }

        void ClearTint()
        {
            foreach (var r in renderers) if (r != null) r.SetPropertyBlock(null);
        }
    }
}
