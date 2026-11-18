using System.Collections.Generic;
using UnityEngine;

namespace DeathDebt.Experimental.CourseKit
{
    /// <summary>
    /// GP-TUMBLER-SPAWNER: releases pooled cubes down a ramp, one lane per spawner, each after a visible warning.
    /// Timing runs on the course clock (<see cref="CoursePiece.PieceTime"/>), so it pauses with the course and
    /// restarts cleanly on every reset. A release is postponed while the player (or another cube) is in the way.
    /// PT-04: with Drop From Height &gt; 0 a visual-only box comes down from an overhead dispenser during the warning; the
    /// physics release itself is unchanged (see <see cref="CourseDispenserDescent"/>).
    /// PT-04b: the same component is the engine of the reusable GP_BoxDispenser prefab. On its own it releases on its own
    /// interval; when a <see cref="CourseDispenserSequencer"/> lists it, the sequencer decides when its warning starts (turns)
    /// and the spawner's own First Spawn Delay / Interval are not used.
    /// </summary>
    public sealed class CourseTumblerSpawner : CoursePiece
    {
        [Header("Cube")]
        [Tooltip("Prefab root with CourseTumbleCube, Rigidbody and BoxCollider; a child trigger holds a speed-rated CourseImpactSource.")]
        public CourseTumbleCube cubePrefab;

        [Header("Release slots")]
        [Tooltip("Cube CENTRE and orientation at release. +Z points downhill along the slope. Empty = this transform.")]
        public Transform[] spawnSlots;
        [Tooltip("Optional, same order as the slots. Blinked during the warning, hidden otherwise.")]
        public GameObject[] slotWarnings;

        [Header("Timing - TEMP")]
        [Tooltip("Seconds after the course clock (re)starts before the first warning. Safe range 0-10.")]
        public float firstSpawnDelay = 2f;
        [Tooltip("Seconds from one release to the next warning-due time. Safe range 3-15.")]
        public float interval = 7f;
        [Tooltip("Seconds the warning shows before the release. Safe range 0.5-3.")]
        public float warningSeconds = 1.5f;
        [Tooltip("Warning blinks per second. 0 = steady.")]
        public float warningBlinkHz = 6f;
        [Tooltip("Seconds to wait before testing a blocked release volume again.")]
        public float postponeSeconds = 0.5f;

        [Header("Limits")]
        [Tooltip("Most cubes from this spawner rolling at once.")]
        public int maxAlive = 2;
        [Tooltip("Most cubes ever instantiated by this spawner. Must be >= Max Alive.")]
        public int poolSize = 3;
        [Tooltip("Seconds before a rolling cube is recycled. TEMP.")]
        public float cubeLifetime = 14f;

        [Header("Cube physics - TEMP")]
        [Tooltip("Cube mass in kg.")]
        public float cubeMass = 150f;
        [Tooltip("Release speed in m/s along the slot's +Z (downhill). Safe range 0-5.")]
        public float initialSpeed = 2f;
        [Tooltip("Release spin in degrees/s about the slot's +X, tumbling forward. Safe range 0-300.")]
        public float initialSpinDegreesPerSecond = 120f;
        [Tooltip("Speed cap in m/s. Keeps a long ramp from producing an unfair hit. Safe range 4-14.")]
        public float maxCubeSpeed = 9f;

        [Header("Safety")]
        [Tooltip("Extra metres around the cube when testing that nothing (player or cube) is in the release volume.")]
        public float playerClearance = 0.75f;
        [Tooltip("Optional trigger volume. A cube whose centre leaves it is recycled.")]
        public BoxCollider keepInside;
        [Tooltip("Optional spawner on the same incline. The two never use the same slot index within Partner Exclusion Seconds, so they cannot close the full width together.")]
        public CourseTumblerSpawner partner;
        [Tooltip("Seconds after the partner released a cube during which this spawner will not use that slot index. TEMP. Safe range 1-6.")]
        public float partnerExclusionSeconds = 3f;
        [Tooltip("Added to the run seed for slot choice, so spawners differ.")]
        public int seedOffset = 0;

        [Header("Overhead dispenser (PT-04) - TEMP")]
        [Tooltip("Metres straight above each slot where the box appears, inside the dispenser, at the start of the warning. It comes down " +
                 "during the warning and the real cube is released at the slot exactly as before (same pose, speed, spin). " +
                 "0 = off: the cube appears on the slope (pre-PT-04). Safe range 0 or 4-10.")]
        public float dropFromHeight = 0f;
        [Tooltip("While the player (or a cube) is in the release volume, the box waits this many metres above the slot. Safe range 2.5-5.")]
        public float holdHeight = 3.5f;
        [Tooltip("Descent speed in m/s after a wait (faster if needed to reach the slot by the next scheduled release check). The release itself never waits for the box. Safe range 4-12.")]
        public float catchUpSpeed = 8f;

        [Header("QA (read only)")]
        [Tooltip("Shown for information: set at run time when a Course Dispenser Sequencer drives this spawner's turns.")]
        [SerializeField] string drivenBy = "";

        enum Phase { Unscheduled, Waiting, Warning }

        const int OverlapBufferSize = 64;

        readonly List<CourseTumbleCube> pool = new List<CourseTumbleCube>();
        readonly List<int> candidates = new List<int>();
        readonly Collider[] overlap = new Collider[OverlapBufferSize];
        Transform holder;
        DeterministicRng rng;
        Phase phase = Phase.Unscheduled;
        float nextTime;
        float releaseTime;
        float warningStart;
        float lastClock;
        int pendingSlot = -1;
        int shownWarning = -1;
        bool warnedPoolEmpty;
        Transform descendingBox;     // visual-only copy of the cube (renderers, no colliders, no physics)
        float descent = 1f;          // CourseDispenserDescent progress of the pending box
        bool volumeOccupied;
        CourseDispenserSequencer sequencer;   // PT-04b: set while a sequencer owns this spawner's cadence
        bool turnRequested;
        bool capWaitCounted;

        // ---- QA ------------------------------------------------------------------------------------
        public int Spawned { get; private set; }
        public int Despawned { get; private set; }
        public int Alive
        {
            get
            {
                int n = 0;
                for (int i = 0; i < pool.Count; i++) if (pool[i] != null && pool[i].Alive) n++;
                return n;
            }
        }
        public int PoolCount { get { return pool.Count; } }
        public int Postponed { get; private set; }
        /// <summary>Slot index of the most recent release, -1 = none since the last reset.</summary>
        public int LastSlot { get; private set; } = -1;
        /// <summary>Course-clock time of the most recent release.</summary>
        public float LastSpawnTime { get; private set; } = float.NegativeInfinity;
        public bool WarningActive { get { return phase == Phase.Warning; } }
        /// <summary>Slot being warned right now, -1 = none.</summary>
        public int PendingSlot { get { return phase == Phase.Warning ? pendingSlot : -1; } }
        /// <summary>True when the overhead dispenser presentation is on (Drop From Height &gt; 0).</summary>
        public bool UsesDispenser { get { return dropFromHeight > 0f; } }
        /// <summary>Descent progress of the pending box: 0 = in the dispenser, 1 = at the slot. 1 when no box is descending.</summary>
        public float DescentProgress { get { return phase == Phase.Warning ? descent : 1f; } }
        /// <summary>World position of the descending box; null when none is shown.</summary>
        public Vector3? DescendingBoxPosition { get { return descendingBox != null && descendingBox.gameObject.activeSelf ? descendingBox.position : (Vector3?)null; } }
        /// <summary>Releases made before the box had come all the way down (the volume cleared on the release frame): the box
        /// jumps to the slot instead of delaying the release.</summary>
        public int DescentSnaps { get; private set; }
        /// <summary>PT-04b: true while a <see cref="CourseDispenserSequencer"/> owns this spawner's cadence.</summary>
        public bool Sequenced { get { return sequencer != null; } }
        /// <summary>PT-04b: the sequencer gave this spawner the turn and its warning has not started yet.</summary>
        public bool TurnRequested { get { return turnRequested; } }
        /// <summary>PT-04b: turns that had to wait because Max Alive cubes from this spawner were still rolling.</summary>
        public int CapWaits { get; private set; }

        int SlotCount { get { return spawnSlots != null && spawnSlots.Length > 0 ? spawnSlots.Length : 1; } }

        void Awake()
        {
            // Seed() and not seedOffset alone: a spawner that starts inactive is initialised/reset by the CourseRun
            // BEFORE its Awake runs, and must not lose the run seed here.
            rng = new DeterministicRng(Seed());
            HideWarnings();
        }

        protected override void OnCourseInitialize()
        {
            rng = new DeterministicRng(Seed());
        }

        protected override void OnCourseReset(CourseResetScope scope)
        {
            StopAll();
            rng = new DeterministicRng(Seed());
            LastSlot = -1;
            LastSpawnTime = float.NegativeInfinity;
            lastClock = PieceTime;
            if (scope == CourseResetScope.FullRestart) { Spawned = 0; Despawned = 0; Postponed = 0; DescentSnaps = 0; }
        }

        protected override void OnCourseActiveChanged(bool active)
        {
            if (!active) StopAll();
        }

        int Seed() { return (Run != null ? Run.RunSeed : 0) + seedOffset; }

        /// <summary>Despawns every cube, hides warnings, clears the schedule (it restarts from First Spawn Delay).</summary>
        void StopAll()
        {
            for (int i = 0; i < pool.Count; i++) if (pool[i] != null) pool[i].Despawn();
            HideWarnings();
            HideDescendingBox();
            phase = Phase.Unscheduled;
            pendingSlot = -1;
            turnRequested = false;
        }

        // ---- PT-04b: turns from a CourseDispenserSequencer ------------------------------------------------------------
        /// <summary>Called by the sequencer when it takes over (or gives back, with null) this spawner's cadence.</summary>
        internal void SetSequencer(CourseDispenserSequencer owner)
        {
            if (sequencer == owner) return;
            sequencer = owner;
            turnRequested = false;
            drivenBy = owner != null ? owner.name : "";
            // Whatever was scheduled under the other owner is dropped; a warning in progress is cancelled (no release).
            if (phase == Phase.Warning) { HideWarnings(); HideDescendingBox(); pendingSlot = -1; }
            phase = Phase.Unscheduled;
        }

        /// <summary>The sequencer gives this spawner the turn: its warning starts now (or as soon as a cube is free).</summary>
        internal void RequestTurn()
        {
            turnRequested = true;
            capWaitCounted = false;
        }

        /// <summary>The sequencer cancels a turn (reset, deactivation): a warning in progress ends without a release.</summary>
        internal void CancelTurn()
        {
            turnRequested = false;
            if (phase == Phase.Warning) { HideWarnings(); HideDescendingBox(); pendingSlot = -1; phase = Phase.Waiting; }
        }

        void Update()
        {
            if (!PieceActive || cubePrefab == null) return;
            float t = PieceTime;

            // The clock went backwards (a reset this piece did not see): start the schedule over.
            if (t < lastClock - 1e-4f)
            {
                HideWarnings();
                HideDescendingBox();
                phase = Phase.Unscheduled;
                turnRequested = false;
            }
            float dt = Mathf.Max(0f, t - lastClock);
            lastClock = t;

            switch (phase)
            {
                case Phase.Unscheduled:
                    nextTime = t + Mathf.Max(0f, firstSpawnDelay);
                    phase = Phase.Waiting;
                    break;

                case Phase.Waiting:
                    if (Sequenced)
                    {
                        // PT-04b: only on the sequencer's turn. With Max Alive cubes still rolling the turn waits (the whole pair's
                        // schedule slides later, exactly like an obstruction); it never skips to the other dispenser.
                        if (!turnRequested) break;
                        if (Alive >= maxAlive)
                        {
                            if (!capWaitCounted) { CapWaits++; capWaitCounted = true; }
                            break;
                        }
                        turnRequested = false;
                        BeginWarning(t);
                        break;
                    }
                    // Overdue while maxAlive cubes are rolling: the warning starts as soon as one is recycled.
                    if (t >= nextTime && Alive < maxAlive) BeginWarning(t);
                    break;

                case Phase.Warning:
                    UpdateBlink(t);
                    UpdateDescent(t, dt);
                    if (t >= releaseTime) TryRelease(t);
                    break;
            }
        }

        void BeginWarning(float t)
        {
            pendingSlot = ChooseSlot();
            warningStart = t;
            releaseTime = t + Mathf.Max(0f, warningSeconds);
            phase = Phase.Warning;
            descent = UsesDispenser && warningSeconds > 0f ? 0f : 1f;
            UpdateBlink(t);
            UpdateDescent(t, 0f);
        }

        // ---- Overhead dispenser (PT-04): presentation only -------------------------------------------------
        void UpdateDescent(float t, float dt)
        {
            if (!UsesDispenser) return;
            Transform slot = SlotTransform(pendingSlot);
            volumeOccupied = ReleaseBlocked(slot);
            descent = CourseDispenserDescent.Step(descent, t - warningStart, warningSeconds, releaseTime - t, volumeOccupied,
                dropFromHeight, holdHeight, catchUpSpeed, dt);
            var box = DescendingBox();
            if (box == null) return;
            // Straight down from the dispenser; the box turns from level to the slope pose on the way.
            Vector3 flatForward = Vector3.ProjectOnPlane(slot.forward, Vector3.up);
            Quaternion level = flatForward.sqrMagnitude > 1e-6f ? Quaternion.LookRotation(flatForward.normalized, Vector3.up) : slot.rotation;
            box.SetPositionAndRotation(slot.position + Vector3.up * (dropFromHeight * (1f - descent)),
                                       Quaternion.Slerp(level, slot.rotation, descent));
            if (!box.gameObject.activeSelf) box.gameObject.SetActive(true);
        }

        Transform DescendingBox()
        {
            if (descendingBox != null) return descendingBox;
            if (cubePrefab == null) return null;
            // A renderer-only copy: instantiating the prefab would run the cube's own scripts and add a live impact trigger.
            var root = new GameObject(name + "_DescendingBox (visual only)").transform;
            root.SetParent(Holder(), false);
            // The real cube keeps the prefab root's scale (Launch sets only its pose), so the copy does too, and each part keeps
            // its pose relative to that root (PT04 QA D2: correct for a scaled prefab root as well).
            root.localScale = cubePrefab.transform.localScale;
            Matrix4x4 toRoot = cubePrefab.transform.worldToLocalMatrix;
            foreach (var mr in cubePrefab.GetComponentsInChildren<MeshRenderer>(true))
            {
                var mf = mr.GetComponent<MeshFilter>();
                if (mf == null || mf.sharedMesh == null || !mr.enabled || !mr.gameObject.activeSelf) continue;
                var part = new GameObject(mr.name).transform;
                part.SetParent(root, false);
                Matrix4x4 rel = toRoot * mr.transform.localToWorldMatrix;
                part.localPosition = rel.GetColumn(3);
                part.localRotation = rel.rotation;
                part.localScale = rel.lossyScale;
                part.gameObject.AddComponent<MeshFilter>().sharedMesh = mf.sharedMesh;
                part.gameObject.AddComponent<MeshRenderer>().sharedMaterials = mr.sharedMaterials;
            }
            root.gameObject.SetActive(false);
            descendingBox = root;
            return descendingBox;
        }

        void HideDescendingBox()
        {
            descent = 1f;
            volumeOccupied = false;
            if (descendingBox != null && descendingBox.gameObject.activeSelf) descendingBox.gameObject.SetActive(false);
        }

        int ChooseSlot()
        {
            int count = SlotCount;
            candidates.Clear();
            int partnerSlot = PartnerExcludedSlot();
            int partnerPending = partner != null && partner != this ? partner.PendingSlot : -1;
            for (int i = 0; i < count; i++)
                if (i != partnerSlot && i != partnerPending) candidates.Add(i);
            if (candidates.Count == 0)
                for (int i = 0; i < count; i++) candidates.Add(i);
            if (candidates.Count > 1) candidates.Remove(LastSlot);
            return candidates[rng.Range(candidates.Count)];
        }

        int PartnerExcludedSlot()
        {
            if (partner == null || partner == this || partner.LastSlot < 0) return -1;
            return partner.PieceTime - partner.LastSpawnTime < partnerExclusionSeconds ? partner.LastSlot : -1;
        }

        void TryRelease(float t)
        {
            Transform slot = SlotTransform(pendingSlot);
            if (UsesDispenser ? volumeOccupied : ReleaseBlocked(slot))
            {
                Postponed++;
                releaseTime = t + Mathf.Max(0.02f, postponeSeconds);
                return;
            }
            // PT04 QA D1: the release never waits for the box. If the volume cleared only on this frame the box has not come
            // down yet; it is hidden as the real cube appears at the slot (a visible jump), so timing matches pre-PT-04 exactly.
            if (UsesDispenser && !CourseDispenserDescent.Arrived(descent)) DescentSnaps++;

            var cube = TakeCube();
            if (cube != null)
            {
                Vector3 velocity = slot.forward * initialSpeed;
                Vector3 spin = slot.right * (initialSpinDegreesPerSecond * Mathf.Deg2Rad);
                cube.Launch(this, slot.position, slot.rotation, velocity, spin, cubeMass, maxCubeSpeed, cubeLifetime);
                Spawned++;
                LastSlot = pendingSlot;
                LastSpawnTime = t;
            }
            HideWarnings();
            HideDescendingBox();
            pendingSlot = -1;
            nextTime = t + Mathf.Max(0.1f, interval);
            phase = Phase.Waiting;
            if (sequencer != null) sequencer.NotifyTurnEnded(this, t, cube != null);
        }

        bool ReleaseBlocked(Transform slot)
        {
            Vector3 half = CubeHalfExtents() + Vector3.one * Mathf.Max(0f, playerClearance);
            Vector3 center = slot.position + slot.rotation * CubeCenterOffset();
            int n = Physics.OverlapBoxNonAlloc(center, half, overlap, slot.rotation, ~0, QueryTriggerInteraction.Collide);
            for (int i = 0; i < n; i++)
            {
                var c = overlap[i];
                if (c == null) continue;
                if (CourseActor.Find(c) != null) return true;
                var other = c.GetComponentInParent<CourseTumbleCube>();
                if (other != null && other.Alive) return true;
            }
            return false;
        }

        Vector3 CubeHalfExtents()
        {
            var box = cubePrefab.GetComponent<BoxCollider>();
            Vector3 size = box != null ? box.size : Vector3.one;
            return Vector3.Scale(size, cubePrefab.transform.localScale) * 0.5f;
        }

        /// <summary>The prefab BoxCollider's centre offset from the cube root, in slot space (zero for a centred box).</summary>
        Vector3 CubeCenterOffset()
        {
            var box = cubePrefab.GetComponent<BoxCollider>();
            return box != null ? Vector3.Scale(box.center, cubePrefab.transform.localScale) : Vector3.zero;
        }

        CourseTumbleCube TakeCube()
        {
            // A cube destroyed by something else must not hold a pool slot for ever.
            for (int i = pool.Count - 1; i >= 0; i--)
                if (pool[i] == null) pool.RemoveAt(i);
            for (int i = 0; i < pool.Count; i++)
                if (pool[i] != null && !pool[i].Alive) return pool[i];
            if (pool.Count >= poolSize)
            {
                if (!warnedPoolEmpty)
                {
                    warnedPoolEmpty = true;
                    Debug.LogWarning("[CourseKit] " + name + ": tumbler pool exhausted (poolSize " + poolSize + "); release skipped.", this);
                }
                return null;
            }

            var cube = Instantiate(cubePrefab, Holder());
            cube.name = cubePrefab.name + "_" + pool.Count;
            cube.gameObject.SetActive(false);   // inactive = pooled; Launch activates it
            pool.Add(cube);
            foreach (var piece in cube.GetComponentsInChildren<CoursePiece>(true)) piece.CourseInitialize(Run);
            return cube;
        }

        Transform Holder()
        {
            if (holder != null) return holder;
            holder = new GameObject(name + "_Cubes").transform;
            holder.SetParent(transform, false);
            // Cubes need world scale 1 so the prefab's collider size is the real cube size.
            Vector3 s = transform.lossyScale;
            holder.localScale = new Vector3(SafeInverse(s.x), SafeInverse(s.y), SafeInverse(s.z));
            return holder;
        }

        static float SafeInverse(float v) { return Mathf.Abs(v) < 1e-4f ? 1f : 1f / v; }

        Transform SlotTransform(int index)
        {
            if (spawnSlots == null || spawnSlots.Length == 0 || index < 0 || index >= spawnSlots.Length || spawnSlots[index] == null)
                return transform;
            return spawnSlots[index];
        }

        /// <summary>True when the point is outside the Keep Inside volume (false when none is set).</summary>
        public bool IsOutsideVolume(Vector3 worldPoint)
        {
            if (keepInside == null) return false;
            Vector3 local = keepInside.transform.InverseTransformPoint(worldPoint) - keepInside.center;
            Vector3 half = keepInside.size * 0.5f;
            return Mathf.Abs(local.x) > half.x || Mathf.Abs(local.y) > half.y || Mathf.Abs(local.z) > half.z;
        }

        /// <summary>Called by a cube when it returns to the pool.</summary>
        public void NotifyDespawned(CourseTumbleCube cube)
        {
            Despawned++;
        }

        // ---- Warnings --------------------------------------------------------------------------------
        void UpdateBlink(float t)
        {
            bool on = warningBlinkHz <= 0f || Mathf.FloorToInt((t - warningStart) * warningBlinkHz * 2f) % 2 == 0;
            ShowWarning(on ? pendingSlot : -1);
        }

        void ShowWarning(int slot)
        {
            if (slot == shownWarning) return;
            SetWarning(shownWarning, false);
            SetWarning(slot, true);
            shownWarning = slot;
        }

        void HideWarnings()
        {
            if (slotWarnings != null)
                for (int i = 0; i < slotWarnings.Length; i++)
                    if (slotWarnings[i] != null && slotWarnings[i].activeSelf) slotWarnings[i].SetActive(false);
            shownWarning = -1;
        }

        void SetWarning(int slot, bool on)
        {
            if (slotWarnings == null || slot < 0 || slot >= slotWarnings.Length || slotWarnings[slot] == null) return;
            if (slotWarnings[slot].activeSelf != on) slotWarnings[slot].SetActive(on);
        }

        public override string ValidateConfiguration()
        {
            if (cubePrefab == null) return "tumbler spawner has no cube prefab";
            if (interval <= 0f) return "tumbler spawner interval must be > 0";
            if (maxAlive < 1) return "tumbler spawner maxAlive must be >= 1";
            if (poolSize < maxAlive) return "tumbler spawner poolSize must be >= maxAlive";
            if (warningSeconds < 0f) return "tumbler spawner warningSeconds must be >= 0";
            if (slotWarnings != null && slotWarnings.Length > 0 && slotWarnings.Length != SlotCount)
                return "tumbler spawner slotWarnings must match spawnSlots in length";
            if (keepInside != null && !keepInside.isTrigger) return "tumbler spawner keepInside must be a trigger";
            if (dropFromHeight < 0f) return "tumbler spawner dropFromHeight must be >= 0";
            if (dropFromHeight > 0f && (holdHeight < 0f || holdHeight > dropFromHeight))
                return "tumbler spawner holdHeight must be between 0 and dropFromHeight";
            if (keepInside != null)
                for (int i = 0; i < SlotCount; i++)
                    if (IsOutsideVolume(SlotTransform(i).position))
                        return "tumbler spawner slot " + (i + 1) + " is outside keepInside (its cube would be recycled at once)";
            return null;
        }

        void OnDrawGizmosSelected()
        {
            if (cubePrefab == null) return;
            Vector3 half = CubeHalfExtents();
            Vector3 offset = CubeCenterOffset();
            for (int i = 0; i < SlotCount; i++)
            {
                var s = SlotTransform(i);
                Gizmos.matrix = Matrix4x4.TRS(s.position + s.rotation * offset, s.rotation, Vector3.one);
                Gizmos.color = new Color(1f, 0.45f, 0.1f, 0.9f);
                Gizmos.DrawWireCube(Vector3.zero, half * 2f);
                Gizmos.color = new Color(1f, 0.45f, 0.1f, 0.3f);
                Gizmos.DrawWireCube(Vector3.zero, (half + Vector3.one * playerClearance) * 2f);
                Gizmos.DrawRay(Vector3.zero, Vector3.forward * 3f);
            }
        }
    }
}
