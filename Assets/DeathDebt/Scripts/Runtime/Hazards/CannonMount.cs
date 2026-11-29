using System.Collections.Generic;
using UnityEngine;

namespace DeathDebt
{
    /// <summary>
    /// One placed cannon in the world. The GameObject is the fixed placement root (the saved mount frame: +Y out of
    /// the surface). The moving presentation and impact body is the child <c>Body</c>; it emerges along +Y, retracts
    /// along the same path, and is the only thing that can hit the player, and only while it moves (deploying).
    /// A stationary cannon is a plain solid collider: no damage for touching or standing on it.
    /// Runs on scaled time (pause freezes it). Cleaned up by <see cref="ResetForRestart"/>.
    /// Runs before the player motor each frame: the body moves and any overlap is resolved (or marked pinned and
    /// ignored) before the CharacterController moves, so its built-in overlap recovery never shoves the player into walls.
    /// </summary>
    [DefaultExecutionOrder(-50)]
    public class CannonMount : MonoBehaviour
    {
        public enum MountState { Hidden, Deploying, Armed, Retracting }

        static readonly Collider[] OverlapBuffer = new Collider[16];
        static readonly RaycastHit[] CastBuffer = new RaycastHit[32];

        public CannonProfile profile;
        public PlayerImpactReceiver receiver;
        public FirstPersonPlayerMotor player;

        Transform body, aimPivot;
        readonly List<Transform> muzzles = new List<Transform>();
        Renderer[] renderers;
        BoxCollider solid;
        Collider playerCollider;
        Bounds localBounds; // body-local, deployed pose
        int nextMuzzle;

        float stateTime;
        double deployAt = double.PositiveInfinity;
        Vector3 lastCenter;
        bool haveLast;
        int hitsThisActivation;
        double lastHitTime = double.NegativeInfinity;
        System.Func<Vector3> aimTarget;
        bool aimFlat;
        bool ignoringPlayer, pinned, crushReported;

        // ---- TNC-NPC-001 (opt-in): the moving body may also strike other contestants (hooks on the owning registry) ----
        CannonRegistry owner;
        readonly HashSet<Collider> struckThisActivation = new HashSet<Collider>();
        static readonly List<Collider> ContestantTouches = new List<Collider>();
        internal void SetOwner(CannonRegistry registry) => owner = registry;

        public PlacedCannon Record { get; private set; }
        public MountState State { get; private set; } = MountState.Hidden;
        public bool IsArmed => State == MountState.Armed;
        public bool IsDeployScheduled => !double.IsPositiveInfinity(deployAt);
        /// <summary>Hidden with a deploy scheduled: seconds (scaled time) until it starts emerging; +Infinity when none is scheduled; 0 otherwise.</summary>
        public float DeployLeadRemaining =>
            State != MountState.Hidden ? 0f : IsDeployScheduled ? Mathf.Max(0f, (float)(deployAt - Time.timeAsDouble)) : float.PositiveInfinity;
        /// <summary>Deploying/Retracting: seconds left in that motion; 0 when Hidden or Armed (TNC-INTEG-003 cue timing, read-only).</summary>
        public float StateSecondsRemaining =>
            profile == null ? 0f
            : State == MountState.Deploying ? Mathf.Max(0f, profile.deploySeconds - stateTime)
            : State == MountState.Retracting ? Mathf.Max(0f, profile.retractSeconds - stateTime)
            : 0f;
        public int ActivationCount { get; private set; }
        public int ImpactsThisActivation => hitsThisActivation;
        public int MuzzleCount => muzzles.Count;
        public Vector3 SurfaceNormal => transform.up;
        /// <summary>Where the mount cue (warning plate) sits: on the surface, nudged out of it.</summary>
        public Vector3 CuePosition => transform.position + transform.up * 0.03f;
        public Quaternion CueRotation => Quaternion.LookRotation(transform.up, Mathf.Abs(Vector3.Dot(transform.up, Vector3.forward)) > 0.99f ? Vector3.right : Vector3.forward);
        public Transform Body => body;
        /// <summary>Times the player could not be pushed clear of this cannon (pinned against walls/ceiling). Disclosed, not hidden.</summary>
        public int UnresolvedCrushes { get; private set; }
        /// <summary>Empty when the hidden body is fully concealed by the surface; otherwise what is exposed and by how much.</summary>
        public string ConcealmentIssue { get; private set; } = "";

        /// <summary>Where the next shot's muzzle will be once the cannon is fully out (valid while still hidden or deploying).</summary>
        public Vector3 PredictedMuzzle
        {
            get
            {
                if (muzzles.Count == 0 || body == null) return transform.position;
                var m = muzzles[nextMuzzle % muzzles.Count];
                return m.position - transform.TransformVector(body.localPosition);
            }
        }

        public void Configure(PlacedCannon rec, CannonProfile prof, FirstPersonPlayerMotor playerMotor, PlayerImpactReceiver impactReceiver)
        {
            Record = rec;
            profile = prof;
            player = playerMotor;
            receiver = impactReceiver;
            playerCollider = playerMotor != null ? playerMotor.GetComponent<Collider>() : null;
            transform.SetPositionAndRotation(rec.position, rec.Rotation);

            body = new GameObject("Body").transform;
            body.SetParent(transform, false);
            var prefab = rec.hazard != null && rec.hazard.IsCannon ? rec.hazard.cannonPrefab : prof.PrefabFor(rec.Kind);
            if (prefab == null) { Debug.LogError($"[CannonMount] '{rec.label}' ({rec.Kind}): no cannon prefab (set the hazard's Cannon Prefab, or the CannonProfile fallback for this family).", this); return; }
            var model = Instantiate(prefab, body);
            model.transform.localPosition = Vector3.zero;
            model.transform.localRotation = Quaternion.identity;
            foreach (var t in model.GetComponentsInChildren<Transform>(true))
                if (t.name.StartsWith("gunpoint")) muzzles.Add(t);
            muzzles.Sort((a, b) => string.CompareOrdinal(a.name, b.name));
            aimPivot = muzzles.Count > 0 && muzzles[0].parent != null ? muzzles[0].parent : model.transform;
            if (muzzles.Count == 0) Debug.LogError($"[CannonMount] '{rec.label}': prefab '{prefab.name}' has no 'gunpoint' muzzle transform.", this);

            renderers = model.GetComponentsInChildren<Renderer>(true);
            localBounds = ComputeLocalBounds();
            var solidGo = new GameObject("Solid");
            solidGo.transform.SetParent(body, false);
            solid = solidGo.AddComponent<BoxCollider>();
            solid.center = localBounds.center;
            solid.size = localBounds.size;
            SetPose(0f, hidden: true);
            State = MountState.Hidden;
            ConcealmentIssue = CheckConcealment();
            if (ConcealmentIssue.Length > 0) Debug.LogWarning($"[CannonMount] '{rec.label}': {ConcealmentIssue}", this);
        }

        /// <summary>
        /// Thin-surface check at the hidden pose. (1) The body's top must sit below the surface. (2) A ray from the
        /// deepest buried point back toward the surface must not hit a back face: if it does, the surface is thinner than
        /// the buried depth and the body pokes out behind it (harmless only if that side is never visible to the player).
        /// </summary>
        string CheckConcealment()
        {
            var issues = new System.Text.StringBuilder();
            float topBelow = profile.deployDistance - localBounds.max.y;
            if (topBelow < 0.01f)
                issues.Append($"hidden body's top sticks out of the surface by {-topBelow:0.00} m (raise Deploy Distance above {localBounds.max.y:0.00} m). ");
            float depth = profile.deployDistance - localBounds.min.y;
            Physics.SyncTransforms();
            var deepest = transform.position - transform.up * (depth + 0.01f);
            if (Physics.Raycast(deepest, transform.up, out var hit, depth, ~0, QueryTriggerInteraction.Ignore) && !hit.collider.transform.IsChildOf(transform))
            {
                float backDepth = depth + 0.01f - hit.distance; // depth of the surface's back face below the mount plane
                if (!OverrunCoveredByBacking(backDepth))
                    issues.Append($"surface '{hit.collider.name}' is thinner than the buried depth ({depth:0.00} m): the hidden body extends {depth + 0.01f - hit.distance:0.00} m past its back face.");
            }
            return issues.ToString().Trim();
        }

        /// <summary>
        /// True when every sampled point of the hidden body that lies past the surface's back face (deeper than <paramref name="backDepth"/>
        /// below the mount plane) is inside a non-colliding <see cref="CannonBacking"/> volume (ART-03 housing art) whose housing mesh is
        /// really present (<see cref="CannonBacking.BackedByHousing"/>). The body box is sampled on a 5 x 5 x 5 grid, so a slab between
        /// the back face and the housing start is found even when no corner lies in it (QA D2). No usable backing: false.
        /// </summary>
        bool OverrunCoveredByBacking(float backDepth)
        {
            var usable = new System.Collections.Generic.List<CannonBacking>();
            foreach (var b in FindObjectsByType<CannonBacking>(FindObjectsSortMode.None))
                if (b.BackedByHousing(out _)) usable.Add(b);
            if (usable.Count == 0) return false;
            var st = solid.transform;
            const int n = 4; // 5 samples per axis
            for (int ix = 0; ix <= n; ix++)
                for (int iy = 0; iy <= n; iy++)
                    for (int iz = 0; iz <= n; iz++)
                    {
                        var f = new Vector3(ix, iy, iz) / n - Vector3.one * 0.5f;
                        var c = st.TransformPoint(solid.center + Vector3.Scale(solid.size, f));
                        if (Vector3.Dot(transform.position - c, transform.up) <= backDepth + 0.005f) continue; // still inside the surface
                        bool covered = false;
                        foreach (var b in usable) if (b.Contains(c)) { covered = true; break; }
                        if (!covered) return false;
                    }
            return true;
        }

        /// <summary>Turns the barrel toward a live target while the cannon is out (Linear: level aim only).</summary>
        public void TrackAim(System.Func<Vector3> target, bool flat)
        {
            aimTarget = target;
            aimFlat = flat;
        }

        void AimPivotAt(Vector3 worldDirection, Quaternion muzzleLocal)
        {
            if (aimPivot == null || worldDirection.sqrMagnitude < 1e-8f) return;
            var up = Mathf.Abs(Vector3.Dot(worldDirection.normalized, transform.up)) > 0.99f ? transform.forward : transform.up;
            aimPivot.rotation = Quaternion.LookRotation(worldDirection.normalized, up) * Quaternion.Inverse(muzzleLocal);
        }

        Bounds ComputeLocalBounds()
        {
            bool any = false;
            var b = new Bounds();
            foreach (var mf in body.GetComponentsInChildren<MeshFilter>(true))
            {
                if (mf.sharedMesh == null) continue;
                var mb = mf.sharedMesh.bounds;
                for (int i = 0; i < 8; i++)
                {
                    var corner = mb.center + Vector3.Scale(mb.extents, new Vector3((i & 1) == 0 ? -1 : 1, (i & 2) == 0 ? -1 : 1, (i & 4) == 0 ? -1 : 1));
                    var p = body.InverseTransformPoint(mf.transform.TransformPoint(corner));
                    if (!any) { b = new Bounds(p, Vector3.zero); any = true; } else b.Encapsulate(p);
                }
            }
            return any ? b : new Bounds(Vector3.up * 0.25f, Vector3.one * 0.5f);
        }

        /// <summary>Starts emerging <paramref name="leadSeconds"/> from now (the mount cue shows meanwhile). No-op if already out.</summary>
        public void ScheduleDeploy(float leadSeconds)
        {
            if (State != MountState.Hidden || IsDeployScheduled) return;
            deployAt = Time.timeAsDouble + Mathf.Max(0f, leadSeconds);
        }

        public void BeginRetract()
        {
            // TNC-INTEG-003 D1: a retract while still Hidden (wave end / defeat inside the cue lead) must also cancel the
            // pending deploy, else the cannon would emerge later with no warning showing.
            if (State == MountState.Hidden) { deployAt = double.PositiveInfinity; return; }
            if (State == MountState.Retracting) return;
            deployAt = double.PositiveInfinity;
            State = MountState.Retracting;
            stateTime = 0f;
            haveLast = false;
        }

        void BeginDeploy()
        {
            deployAt = double.PositiveInfinity;
            State = MountState.Deploying;
            stateTime = 0f;
            ActivationCount++;
            hitsThisActivation = 0;
            struckThisActivation.Clear();
            lastHitTime = double.NegativeInfinity;
            haveLast = false;
            pinned = false;
            crushReported = false;
            SetVisible(true);
            // While the body moves, the CharacterController must not "see" it: its built-in overlap recovery would shove
            // the player out with no regard for walls or ceilings. ResolveOverlap moves the player instead.
            SetIgnorePlayer(true);
        }

        /// <summary>Restart / scene exit / run end: hide instantly and forget the impact history.</summary>
        public void ResetForRestart()
        {
            deployAt = double.PositiveInfinity;
            State = MountState.Hidden;
            stateTime = 0f;
            hitsThisActivation = 0;
            struckThisActivation.Clear();
            lastHitTime = double.NegativeInfinity;
            haveLast = false;
            nextMuzzle = 0;
            aimTarget = null;
            SetIgnorePlayer(false);
            pinned = false;
            crushReported = false;
            if (body != null) SetPose(0f, hidden: true);
        }

        /// <summary>Suspends (or restores) solid collision between this cannon's body and the player only.</summary>
        void SetIgnorePlayer(bool ignore)
        {
            if (ignore == ignoringPlayer || playerCollider == null || solid == null) return;
            Physics.IgnoreCollision(playerCollider, solid, ignore);
            ignoringPlayer = ignore;
        }

        /// <summary>Next barrel (alternating on twin-barrel models); the barrel is turned toward the aim before launch.</summary>
        public Transform TakeMuzzle(Vector3 worldAimDirection)
        {
            if (muzzles.Count == 0) return transform;
            var m = muzzles[nextMuzzle % muzzles.Count];
            nextMuzzle++;
            AimPivotAt(worldAimDirection, m.localRotation);
            return m;
        }

        void Update()
        {
            if (body == null) return;
            if (State == MountState.Hidden && Time.timeAsDouble >= deployAt) BeginDeploy();

            float dt = Time.deltaTime;
            if (State == MountState.Deploying)
            {
                stateTime += dt;
                float t = Mathf.Clamp01(stateTime / profile.deploySeconds);
                SetPose(Smooth(t), hidden: false);
                SweepForPlayer(dt);
                if (t >= 1f) { State = MountState.Armed; haveLast = false; }
            }
            else if (State == MountState.Retracting)
            {
                stateTime += dt;
                float t = Mathf.Clamp01(stateTime / profile.retractSeconds);
                SetPose(1f - Smooth(t), hidden: false);
                if (t >= 1f) { State = MountState.Hidden; SetPose(0f, hidden: true); }
            }

            if (State != MountState.Hidden)
            {
                if (aimTarget != null && muzzles.Count > 0)
                {
                    var dir = aimTarget() - aimPivot.position;
                    if (aimFlat) dir.y = 0f;
                    AimPivotAt(dir, muzzles[nextMuzzle % muzzles.Count].localRotation);
                }
                ResolveOverlap();
            }
            else SetIgnorePlayer(false);
        }

        // ---- controlled collision resolution (not damage) ----

        /// <summary>
        /// A body moved by its transform is not resolved against the player by the physics solver, and the
        /// CharacterController's own overlap recovery ignores walls and ceilings. So while the body moves (and while the
        /// player still overlaps it), body-vs-player collision is suspended and this method moves the player out along
        /// the shortest separation through the movement owner, where walls and ceilings still block. If the player is
        /// pinned and cannot get clear, collision stays suspended for this cannon only until they walk out: no ejection
        /// through walls, no teleport, no repeated damage. Each pinned episode is counted and logged.
        /// </summary>
        void ResolveOverlap()
        {
            if (solid == null || !solid.enabled || playerCollider == null || player == null) return;
            var pt = playerCollider.transform;
            var st = solid.transform;
            if (!Physics.ComputePenetration(playerCollider, pt.position, pt.rotation, solid, st.position, st.rotation, out var dir, out float dist))
            {
                pinned = false;
                crushReported = false;
                if (State != MountState.Deploying) SetIgnorePlayer(false); // clear and still: solid and climbable again
                return;
            }
            if (pinned) return; // let them walk out
            SetIgnorePlayer(true);
            player.Depenetrate(dir * (dist + 0.02f));
            Physics.SyncTransforms();
            if (Physics.ComputePenetration(playerCollider, pt.position, pt.rotation, solid, st.position, st.rotation, out _, out float left) && left > 0.03f)
            {
                pinned = true;
                if (!crushReported)
                {
                    crushReported = true;
                    UnresolvedCrushes++;
                    Debug.LogWarning($"[CannonMount] '{Record?.label}': player pinned against geometry ({left:0.00} m inside the cannon); collision with this cannon is suspended until they move clear.", this);
                }
            }
            else if (State != MountState.Deploying) SetIgnorePlayer(false);
        }

        static float Smooth(float t) => t * t * (3f - 2f * t);

        void SetPose(float extension, bool hidden)
        {
            body.localPosition = Vector3.down * (profile.deployDistance * (1f - extension));
            body.localRotation = Quaternion.identity;
            SetVisible(!hidden);
        }

        void SetVisible(bool visible)
        {
            if (renderers == null) return;
            foreach (var r in renderers) if (r != null) r.enabled = visible;
            if (solid != null) solid.enabled = visible || State != MountState.Hidden;
        }

        // ---- impact: swept against the visible moving body, once per activation ----

        void SweepForPlayer(float dt)
        {
            Vector3 center = body.TransformPoint(localBounds.center);
            Vector3 prev = haveLast ? lastCenter : center;
            lastCenter = center;
            haveLast = true;
            SweepForContestants(center, prev, dt); // TNC-NPC-001: no-op unless the registry has the hooks
            if (dt <= 1e-5f || playerCollider == null || receiver == null || profile == null) return;
            if (hitsThisActivation >= profile.maxHitsPerActivation) return;
            double now = Time.timeAsDouble;
            if (now < lastHitTime + profile.rehitCooldownSeconds) return;

            Vector3 half = localBounds.extents + Vector3.one * profile.contactPadding;
            Quaternion rot = body.rotation;
            bool touching = false;
            int n = Physics.OverlapBoxNonAlloc(center, half, OverlapBuffer, rot, ~0, QueryTriggerInteraction.Ignore);
            for (int i = 0; i < n && !touching; i++) touching = OverlapBuffer[i] == playerCollider;
            Vector3 delta = center - prev;
            if (!touching && delta.sqrMagnitude > 1e-8f)
            {
                int c = Physics.BoxCastNonAlloc(prev, half, delta.normalized, CastBuffer, rot, delta.magnitude, ~0, QueryTriggerInteraction.Ignore);
                for (int i = 0; i < c && !touching; i++) touching = CastBuffer[i].collider == playerCollider;
            }
            if (!touching) return;

            Vector3 bodyVel = delta / dt;
            Vector3 playerCenter = player.transform.position + Vector3.up * profile.aimHeight;
            var eval = CannonImpact.Evaluate(profile, bodyVel, player.Velocity, playerCenter - center, playerCenter - transform.position);
            if (!eval.counts) return;

            hitsThisActivation++;
            lastHitTime = now;
            receiver.Receive(new ImpactRequest
            {
                damage = profile.impactDamage,
                cause = "Cannon impact",
                from = center,
                knockHorizontal = eval.knockHorizontal,
                knockUp = profile.knockbackUpSpeed,
                knockbackDamping = profile.knockbackDamping,
                requestKnockdown = eval.requestsKnockdown,
                knockdownSeconds = profile.knockdownSeconds,
                knockdownImmunitySeconds = profile.knockdownImmunitySeconds,
                separationSpeed = profile.separationSpeed,
            });
        }

        /// <summary>
        /// TNC-NPC-001 (opt-in): the same swept body test against the registry's extra contestant bodies. Each body is struck at
        /// most once per activation and gets the same impact request (and closing-speed rule) as the player. No-op without hooks.
        /// </summary>
        static bool Has(IReadOnlyList<Collider> list, Collider c)
        {
            if (c == null) return false;
            for (int i = 0; i < list.Count; i++) if (list[i] == c) return true;
            return false;
        }

        void SweepForContestants(Vector3 center, Vector3 prev, float dt)
        {
            if (owner == null || owner.ExtraImpactBodies == null || owner.ExtraImpactHandler == null || profile == null || dt <= 1e-5f) return;
            var bodies = owner.ExtraImpactBodies();
            if (bodies == null || bodies.Count == 0) return;
            Vector3 half = localBounds.extents + Vector3.one * profile.contactPadding;
            Quaternion rot = body.rotation;
            ContestantTouches.Clear();
            int n = Physics.OverlapBoxNonAlloc(center, half, OverlapBuffer, rot, ~0, QueryTriggerInteraction.Ignore);
            for (int i = 0; i < n; i++) if (Has(bodies, OverlapBuffer[i]) && !ContestantTouches.Contains(OverlapBuffer[i])) ContestantTouches.Add(OverlapBuffer[i]);
            Vector3 delta = center - prev;
            if (delta.sqrMagnitude > 1e-8f)
            {
                int c = Physics.BoxCastNonAlloc(prev, half, delta.normalized, CastBuffer, rot, delta.magnitude, ~0, QueryTriggerInteraction.Ignore);
                for (int i = 0; i < c; i++) if (Has(bodies, CastBuffer[i].collider) && !ContestantTouches.Contains(CastBuffer[i].collider)) ContestantTouches.Add(CastBuffer[i].collider);
            }
            if (ContestantTouches.Count == 0) return;
            Vector3 bodyVel = delta / dt;
            foreach (var col in ContestantTouches)
            {
                if (struckThisActivation.Contains(col)) continue;
                var cc = col as CharacterController;
                Vector3 v = cc != null ? cc.velocity : Vector3.zero;
                Vector3 target = col.transform.position + Vector3.up * profile.aimHeight;
                var eval = CannonImpact.Evaluate(profile, bodyVel, v, target - center, target - transform.position);
                if (!eval.counts) continue;
                struckThisActivation.Add(col);
                owner.ExtraImpactHandler(col, new ImpactRequest
                {
                    damage = profile.impactDamage,
                    cause = "Cannon impact",
                    from = center,
                    knockHorizontal = eval.knockHorizontal,
                    knockUp = profile.knockbackUpSpeed,
                    knockbackDamping = profile.knockbackDamping,
                    requestKnockdown = eval.requestsKnockdown,
                    knockdownSeconds = profile.knockdownSeconds,
                    knockdownImmunitySeconds = profile.knockdownImmunitySeconds,
                    separationSpeed = profile.separationSpeed,
                });
            }
        }
    }
}
