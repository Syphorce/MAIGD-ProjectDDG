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
    /// </summary>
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

        public PlacedCannon Record { get; private set; }
        public MountState State { get; private set; } = MountState.Hidden;
        public bool IsArmed => State == MountState.Armed;
        public bool IsDeployScheduled => !double.IsPositiveInfinity(deployAt);
        public int ActivationCount { get; private set; }
        public int ImpactsThisActivation => hitsThisActivation;
        public int MuzzleCount => muzzles.Count;
        public Vector3 SurfaceNormal => transform.up;
        /// <summary>Where the mount cue (warning plate) sits: on the surface, nudged out of it.</summary>
        public Vector3 CuePosition => transform.position + transform.up * 0.03f;
        public Quaternion CueRotation => Quaternion.LookRotation(transform.up, Mathf.Abs(Vector3.Dot(transform.up, Vector3.forward)) > 0.99f ? Vector3.right : Vector3.forward);
        public Transform Body => body;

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
            var prefab = prof.PrefabFor(rec.family);
            if (prefab == null) { Debug.LogError($"[CannonMount] '{rec.label}' ({rec.family}): CannonProfile has no prefab for this family.", this); return; }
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
            if (State == MountState.Hidden || State == MountState.Retracting) return;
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
            lastHitTime = double.NegativeInfinity;
            haveLast = false;
            SetVisible(true);
        }

        /// <summary>Restart / scene exit / run end: hide instantly and forget the impact history.</summary>
        public void ResetForRestart()
        {
            deployAt = double.PositiveInfinity;
            State = MountState.Hidden;
            stateTime = 0f;
            hitsThisActivation = 0;
            lastHitTime = double.NegativeInfinity;
            haveLast = false;
            nextMuzzle = 0;
            if (body != null) SetPose(0f, hidden: true);
        }

        /// <summary>Next barrel (alternating on twin-barrel models); the barrel is turned toward the aim before launch.</summary>
        public Transform TakeMuzzle(Vector3 worldAimDirection)
        {
            if (muzzles.Count == 0) return transform;
            var m = muzzles[nextMuzzle % muzzles.Count];
            nextMuzzle++;
            if (aimPivot != null && worldAimDirection.sqrMagnitude > 1e-8f)
                aimPivot.rotation = Quaternion.LookRotation(worldAimDirection.normalized, transform.up) * Quaternion.Inverse(m.localRotation);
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
    }
}
