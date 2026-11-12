using System;
using UnityEngine;

namespace DeathDebt.Experimental
{
    /// <summary>
    /// MOVE-V1-P06 compact greybox route (Movement Lab only). Watches the player's position after it moves; it never moves the
    /// player itself except through the lab's restart point.
    /// - Timer: starts when the player crosses the START line, stops at the FINISH line. Best time is kept for this play
    ///   session only (until the scene is reloaded or Play Mode stops); nothing is saved to disk.
    /// - Any restart (R, F8, F10, a fall) cancels the run in progress, so a best time is always one uninterrupted run.
    /// - Checkpoints: entering a station's area makes it the lab's current station, so R retries the station you are on.
    /// - Labels: station names drawn on screen at their world positions (greybox; no 3D text assets).
    /// Gate and checkpoint volumes are world-space boxes written by the route builder (TEMP layout values).
    /// </summary>
    [DefaultExecutionOrder(250)] // after the motor and lab controller have moved/teleported the player this frame
    public class MovementLabRoute : MonoBehaviour
    {
        [Serializable]
        public struct Volume
        {
            public string name;
            public Vector3 center, size;
            public Bounds Bounds => new Bounds(center, size);
        }

        [Serializable]
        public struct Checkpoint
        {
            public Volume volume;
            [Tooltip("Index into MovementLabController.stations that this area selects.")]
            public int stationIndex;
        }

        [Serializable]
        public struct Label
        {
            public string text;
            public Vector3 position;
        }

        public MovementLabController lab;
        public FirstPersonPlayerMotor motor;
        public RestartController restart;
        [Tooltip("Index into MovementLabController.stations of the route start (F8 restarts here).")]
        public int startStationIndex = 2;
        public Volume startGate, finishGate;
        public Checkpoint[] checkpoints = Array.Empty<Checkpoint>();
        public Label[] labels = Array.Empty<Label>();
        [Tooltip("Labels further than this are not drawn (m).")]
        public float labelRange = 45f;
        public bool showLabels = true;

        public enum RunState { Idle, Running, Finished }
        public RunState State { get; private set; }
        /// <summary>Seconds since the START line in the current run (frozen at the finish).</summary>
        public float Elapsed { get; private set; }
        /// <summary>Last finished time (s), or NaN.</summary>
        public float LastTime { get; private set; } = float.NaN;
        /// <summary>Best finished time this session (s), or NaN.</summary>
        public float BestTime { get; private set; } = float.NaN;
        public int Finishes { get; private set; }
        public int CancelledRuns { get; private set; }
        public event Action<float> Finished;

        Vector3 lastPos;
        bool skipCrossing = true;

        void OnEnable() { if (restart != null) restart.Restarted += OnRestarted; }
        void OnDisable() { if (restart != null) restart.Restarted -= OnRestarted; }

        void OnRestarted()
        {
            if (State == RunState.Running) CancelledRuns++;
            State = RunState.Idle;
            Elapsed = 0f;
            skipCrossing = true; // a teleport is not a crossing
        }

        /// <summary>Whole-route retry (F8): back to the START station; the timer starts again at the START line.</summary>
        public void RestartRoute() => lab.SelectStation(startStationIndex, teleport: true);

        void LateUpdate()
        {
            if (motor == null) return;
            Vector3 pos = motor.transform.position;
            if (skipCrossing) { lastPos = pos; skipCrossing = false; return; }
            if (State == RunState.Running) Elapsed += Time.deltaTime;

            if (Crossed(startGate, lastPos, pos) && State != RunState.Running)
            {
                State = RunState.Running;
                Elapsed = 0f;
            }
            else if (State == RunState.Running && Crossed(finishGate, lastPos, pos))
            {
                State = RunState.Finished;
                LastTime = Elapsed;
                Finishes++;
                if (float.IsNaN(BestTime) || Elapsed < BestTime) BestTime = Elapsed;
                Finished?.Invoke(Elapsed);
            }

            for (int i = 0; i < checkpoints.Length; i++)
            {
                var c = checkpoints[i];
                if (c.stationIndex != lab.StationIndex && c.volume.Bounds.Contains(pos)) lab.SelectStation(c.stationIndex, teleport: false);
            }
            lastPos = pos;
        }

        /// <summary>The player's path this frame touched the volume (works at any speed and frame rate).</summary>
        static bool Crossed(in Volume v, Vector3 from, Vector3 to)
        {
            var b = v.Bounds;
            if (b.Contains(to)) return true;
            Vector3 d = to - from;
            float len = d.magnitude;
            if (len < 1e-5f) return false;
            return b.IntersectRay(new Ray(from, d / len), out float t) && t <= len;
        }

        public string StatusLine()
        {
            string Fmt(float s) => float.IsNaN(s) ? "--" : $"{s:0.00} s";
            string state = State == RunState.Running ? $"RUNNING {Elapsed:0.00} s" : State == RunState.Finished ? $"FINISHED {LastTime:0.00} s" : "ready: cross START";
            return $"ROUTE  {state}  best {Fmt(BestTime)} (this session)  |  R retry station  F8 restart route";
        }

        void OnGUI()
        {
            if (!showLabels || labels == null) return;
            var cam = Camera.main;
            if (cam == null) return;
            var style = GUI.skin.label;
            foreach (var l in labels)
            {
                Vector3 sp = cam.WorldToScreenPoint(l.position);
                if (sp.z <= 0.5f || sp.z > labelRange) continue;
                var size = style.CalcSize(new GUIContent(l.text));
                var r = new Rect(sp.x - size.x * 0.5f, Screen.height - sp.y - size.y * 0.5f, size.x + 8f, size.y);
                GUI.Box(r, GUIContent.none);
                GUI.Label(new Rect(r.x + 4f, r.y, size.x, size.y), l.text);
            }
        }
    }
}
