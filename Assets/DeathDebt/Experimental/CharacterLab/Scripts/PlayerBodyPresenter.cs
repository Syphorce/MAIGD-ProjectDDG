using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace DeathDebt.Experimental
{
    /// <summary>
    /// Visual-only full-body representation of the player (Stage 2 Character Lab, TEMP).
    /// Lives on a child of the Player root, so it inherits the motor's position and yaw and never writes back:
    /// the motor, CharacterController and camera stay authoritative. The Animator never applies root motion.
    ///
    /// First-person head treatment ("split renderer"): each body SkinnedMeshRenderer is duplicated once.
    /// The original draws for the camera with shadows off and its head bones remapped to a zero-scale proxy,
    /// so the head never covers the view. The duplicate is ShadowsOnly and keeps the real bones, so the
    /// shadow still has a head and the animated skeleton is never deformed.
    /// </summary>
    [DefaultExecutionOrder(200)] // LateUpdate after CharacterLocomotionAnimator (100) has finished the pose
    public class PlayerBodyPresenter : MonoBehaviour
    {
        [Tooltip("Animator on the character model (Humanoid avatar). Root motion is forced off.")]
        public Animator animator;
        [Tooltip("True on the player (head hidden from the first-person camera); false for lineup display copies.")]
        public bool firstPerson = true;
        [Tooltip("How far the body sits behind the camera (m), so looking down shows the torso without seeing inside the neck. TEMP.")]
        public float bodyBackOffset = 0.12f;
        [Tooltip("In first person, scale the model so its head bone sits this far below the player camera (m). 0 disables the fit. TEMP.")]
        public float headBelowEye = 0.10f;
        [Tooltip("If above 0, scale the model so the top of the skull is at this height (m) instead of the eye fit (e.g. the 1.8 m player capsule).")]
        public float targetHeight;
        [Tooltip("First-person camera only: this bone and everything under it is hidden (Head = the head; Chest = chest, arms, neck and head, so " +
                 "looking down shows hips, legs and feet without the collar ring). The shadow and review cameras keep the whole body. TEMP.")]
        public HumanBodyBones firstPersonHideFrom = HumanBodyBones.Head;
        [Tooltip("Renderers that are only head parts (hair, eyebrows, hats). In first person they become ShadowsOnly.")]
        public List<Renderer> headOnlyRenderers = new List<Renderer>();

        [Tooltip("First person: keep the neck at least this far behind the camera (m) by sliding the body back when an animation leans forward (e.g. the run). 0 = fixed bodyBackOffset only. TEMP.")]
        public float neckBehindCamera;

        readonly List<GameObject> shadowCopies = new List<GameObject>();
        readonly List<SkinnedMeshRenderer> viewRenderers = new List<SkinnedMeshRenderer>();
        [Tooltip("First person: while standing still the body stays planted in the world when the view turns, so the feet don't skate. " +
                 "It steps back under the view once the view stops turning (settleDelay) or turns past maxPlantedTwist. TEMP.")]
        public bool plantWhileStanding;
        public float maxPlantedTwist = 140f;
        public float settleDelay = 0.3f;
        [Tooltip("Degrees per second the planted body turns back under the view.")]
        public float realignSpeed = 270f;

        /// <summary>
        /// MOVE-V1-P07: horizontal velocity to present (wired by PlayerCharacterRig to the animation adapter's presented velocity, which
        /// uses the motor's slide velocity during a supported slide). Null = the CharacterController's velocity (unchanged behaviour).
        /// </summary>
        public System.Func<Vector3> velocitySource;
        /// <summary>
        /// Extra vertical lift of the first-person arm copy (m, + up), added to <see cref="armOffset"/>.y. Wired by PlayerCharacterRig
        /// (P07 R1) as its Inspector 'First Person Arm Height Offset' + the optional camera-height compensation + the camera's stair
        /// smoothing lift (P07 R3). Read every frame. Null = 0 (unchanged behaviour).
        /// </summary>
        public System.Func<float> armViewLift;

        Vector3 MoverVelocity
        {
            get
            {
                if (velocitySource != null) return velocitySource();
                if (mover == null) mover = GetComponentInParent<CharacterController>();
                return mover != null ? mover.velocity : Vector3.zero;
            }
        }

        Transform headProxy;
        float leanBack;
        CharacterController mover;
        bool planted;
        Vector3 plantPos;
        float plantYaw, stillTime, lastViewYaw;

        /// <summary>Extra distance (m) the body is currently moved back to keep the neck clear of the camera (QA hook).</summary>
        public float LeanBack => leanBack;

        bool thirdPerson;
        /// <summary>
        /// MOVE-V1: true while the gameplay camera views the body from outside (third person). The whole body, head included,
        /// renders for the gameplay camera; the first-person back offset, neck lean-back and arm copy are off, so the body is
        /// centred on the capsule. Default false = the first-person behaviour, unchanged.
        /// </summary>
        public bool ThirdPerson => thirdPerson;

        public void SetThirdPerson(bool value)
        {
            if (thirdPerson == value) return;
            thirdPerson = value;
            SetFullBodyVisible(value);
        }
        /// <summary>True while the body is held in place in the world (standing, view turning).</summary>
        public bool Planted => planted;

        /// <summary>
        /// TNC-HAZLAB-02 (Character Lab Hazard Lab): forgets the standing plant and puts the body at its home offset under the
        /// player now. Used when something else (the get-up hand-off) has just placed the player root under the body, so the
        /// body must not slide back to a plant position recorded before the hit.
        /// </summary>
        public void SnapHome()
        {
            planted = false;
            var home = thirdPerson ? Vector3.zero : new Vector3(0f, 0f, -bodyBackOffset - leanBack);
            transform.SetLocalPositionAndRotation(home, Quaternion.identity);
        }

        // After animation (and the locomotion adapter's spine twist): the pose is final, so place the body, then the arm copy.
        void LateUpdate()
        {
            PlaceBody();
            if (firstPerson && transform.parent != null) UpdateArms(Time.deltaTime);
        }

        void PlaceBody()
        {
            var parent = transform.parent;
            if (!firstPerson || parent == null || (neckBehindCamera <= 0f && !plantWhileStanding)) return;
            float dt = Time.deltaTime;
            if (thirdPerson) leanBack = 0f;
            else if (!planted) UpdateLean(parent, dt);
            var home = thirdPerson ? Vector3.zero : new Vector3(0f, 0f, -bodyBackOffset - leanBack);
            if (!plantWhileStanding)
            {
                transform.localPosition = home;
                return;
            }

            if (mover == null) mover = GetComponentInParent<CharacterController>();
            var v = MoverVelocity;
            v.y = 0f;
            bool standing = mover.isGrounded && v.magnitude < 0.2f;
            float viewYaw = parent.eulerAngles.y;
            var homeWorld = parent.TransformPoint(home);
            if (planted && !standing) planted = false;
            if (planted && new Vector2(plantPos.x - homeWorld.x, plantPos.z - homeWorld.z).sqrMagnitude > 1f)
            {
                planted = false; // teleported or pushed away: snap home rather than fly back
                transform.SetLocalPositionAndRotation(home, Quaternion.identity);
            }
            else if (standing && !planted)
            {
                planted = true;
                plantPos = transform.position;
                plantYaw = transform.eulerAngles.y;
                stillTime = 0f;
            }

            if (planted)
            {
                stillTime = Mathf.Abs(Mathf.DeltaAngle(viewYaw, lastViewYaw)) > 0.01f ? 0f : stillTime + dt;
                if (Mathf.Abs(Mathf.DeltaAngle(plantYaw, viewYaw)) > maxPlantedTwist || stillTime > settleDelay)
                {
                    plantYaw = Mathf.MoveTowardsAngle(plantYaw, viewYaw, realignSpeed * dt); // the adapter steps in place meanwhile
                    plantPos = Vector3.MoveTowards(plantPos, homeWorld, 1.5f * dt);
                }
                transform.SetPositionAndRotation(new Vector3(plantPos.x, parent.position.y, plantPos.z), Quaternion.Euler(0f, plantYaw, 0f));
            }
            else
            {
                // Ease back home in the player's frame, so moving off never makes the body lag behind.
                float k = 1f - Mathf.Exp(-dt * 15f);
                transform.SetLocalPositionAndRotation(Vector3.Lerp(transform.localPosition, home, k),
                    Quaternion.Euler(0f, Mathf.LerpAngle(transform.localEulerAngles.y, 0f, k), 0f));
            }
            lastViewYaw = viewYaw;
        }

        /// <summary>Slides the body back when an animation leans the neck toward the camera (e.g. the run).</summary>
        void UpdateLean(Transform parent, float dt)
        {
            if (neckBehindCamera <= 0f || animator == null || !animator.isHuman) return;
            var neck = animator.GetBoneTransform(HumanBodyBones.Neck);
            if (neck == null) return;
            float neckZ = parent.InverseTransformPoint(neck.position).z - transform.localPosition.z - bodyBackOffset; // as if at the base offset
            float wanted = Mathf.Max(0f, neckZ + neckBehindCamera);
            leanBack = Mathf.Lerp(leanBack, wanted, 1f - Mathf.Exp(-dt * 12f)); // smooth, so the shift never pops
        }

        void Awake()
        {
            if (animator == null) animator = GetComponentInChildren<Animator>();
            if (animator != null)
            {
                animator.applyRootMotion = false;
                animator.cullingMode = AnimatorCullingMode.AlwaysAnimate;
            }
        }

        // Start, not Awake, so a spawner can set firstPerson right after Instantiate.
        void Start()
        {
            if (firstPerson) EnableFirstPerson();
        }

        /// <summary>Applies the body offset and the split-renderer head treatment. Idempotent; also used by edit-mode captures.</summary>
        public void EnableFirstPerson()
        {
            transform.localPosition = new Vector3(0f, 0f, -bodyBackOffset);
            if (headProxy == null)
            {
                FitToEye();
                ApplyFirstPersonHead();
            }
        }

        /// <summary>
        /// Scales the model so the head bone sits <see cref="headBelowEye"/> under the player camera. Reads the camera
        /// height only; the camera, motor and capsule are untouched. Models with large heads end up taller than the capsule.
        /// </summary>
        void FitToEye()
        {
            if (targetHeight > 0f && animator != null)
            {
                FitScale = CharacterScale.FitHeight(animator, transform, targetHeight);
                return;
            }
            var motor = GetComponentInParent<FirstPersonPlayerMotor>();
            if (headBelowEye <= 0f || motor == null || motor.cameraRig == null || animator == null || !animator.isHuman) return;
            animator.Update(0f); // current (idle) pose
            var head = animator.GetBoneTransform(HumanBodyBones.Head);
            float headY = head.position.y - transform.position.y;
            float targetY = motor.cameraRig.transform.localPosition.y - headBelowEye;
            if (headY <= 0.01f) return;
            animator.transform.localScale *= targetY / headY;
            FitScale = targetY / headY;
        }

        /// <summary>Scale factor applied by the first-person fit (1 = none). QA hook.</summary>
        public float FitScale { get; private set; } = 1f;

        void ApplyFirstPersonHead()
        {
            if (animator == null) animator = GetComponentInChildren<Animator>();
            var head = animator != null && animator.isHuman ? animator.GetBoneTransform(firstPersonHideFrom) : null;
            if (head == null && animator != null && animator.isHuman) head = animator.GetBoneTransform(HumanBodyBones.Head);
            if (head == null)
            {
                Debug.LogWarning($"[PlayerBodyPresenter] {name}: no humanoid head bone; head stays visible.", this);
                return;
            }
            headProxy = new GameObject("FirstPersonHeadProxy").transform;
            headProxy.SetParent(head.parent, false);
            headProxy.SetPositionAndRotation(head.position, head.rotation);
            headProxy.localScale = Vector3.one * 0.0001f;

            var headBones = new HashSet<Transform>(head.GetComponentsInChildren<Transform>(true)); // everything the first-person view hides
            foreach (var r in animator.GetComponentsInChildren<Renderer>(true))
            {
                if (headOnlyRenderers.Contains(r)) { r.shadowCastingMode = ShadowCastingMode.ShadowsOnly; continue; }
                if (!(r is SkinnedMeshRenderer smr)) continue;

                var copy = new GameObject(smr.name + "_Shadow");
                copy.transform.SetParent(smr.transform.parent, false);
                copy.transform.SetLocalPositionAndRotation(smr.transform.localPosition, smr.transform.localRotation);
                copy.transform.localScale = smr.transform.localScale;
                var shadow = copy.AddComponent<SkinnedMeshRenderer>();
                shadow.sharedMesh = smr.sharedMesh;
                shadow.sharedMaterials = smr.sharedMaterials;
                shadow.rootBone = smr.rootBone;
                shadow.bones = smr.bones;
                shadow.localBounds = smr.localBounds;
                shadow.updateWhenOffscreen = true;
                shadow.shadowCastingMode = ShadowCastingMode.ShadowsOnly;
                shadowCopies.Add(copy);

                var bones = smr.bones;
                if (firstPersonArms) BuildArms(smr, bones, headBones);
                for (int i = 0; i < bones.Length; i++)
                    if (headBones.Contains(bones[i])) bones[i] = headProxy;
                smr.bones = bones;
                viewRenderers.Add(smr);
                smr.shadowCastingMode = ShadowCastingMode.Off;
                smr.updateWhenOffscreen = true; // bounds stay valid when the camera is inside the body
            }
            if (thirdPerson) SetFullBodyVisible(true); // third person was requested before the split existed
        }

        // ---------- First-person arms ----------

        [Header("First-person arms (shown only while moving)")]
        [Tooltip("When the first-person view hides the arms (firstPersonHideFrom = Chest), draw a copy of them for the player camera that follows " +
                 "the animated swing, moved into view, while the player moves. Shadows and review cameras are unaffected.")]
        public bool firstPersonArms;
        [Tooltip("Where the arm copy is drawn relative to the real arms, in the player's facing frame (x outward for each arm, y up, z forward; m). TEMP.")]
        public Vector3 armOffset = new Vector3(0.08f, 0.2f, 0.85f); // measured: running hands swing 0.03–0.67 m behind and 0.40–0.75 m below the camera
        [Tooltip("How far the arms drop out of view when the player stops (m).")]
        public float armHiddenDrop = 0.6f;
        [Tooltip("Ground speed above which the arms are shown while moving forward (within 60° of facing) (m/s), and the seconds they take to come in or go out.")]
        public float armShowSpeed = 0.5f, armFadeTime = 0.2f;

        readonly List<Transform> armSources = new List<Transform>(), armProxies = new List<Transform>();
        readonly List<float> armSide = new List<float>(); // −1 left, +1 right
        readonly List<SkinnedMeshRenderer> armRenderers = new List<SkinnedMeshRenderer>();
        readonly List<UnityEngine.Mesh> armMeshes = new List<UnityEngine.Mesh>();
        Dictionary<Transform, Transform> armMap;
        float armBlend;

        /// <summary>0 hidden … 1 fully in view (QA hook).</summary>
        public float ArmBlend => armBlend;
        /// <summary>Vertical lift (m) from <see cref="armViewLift"/> applied to the arm copy in the last update (QA hook, P07 R1).</summary>
        public float ArmLiftApplied { get; private set; }
        /// <summary>Arm-copy bones (QA hook, P07 R1): world positions show where the first-person arms are drawn.</summary>
        public IReadOnlyList<Transform> ArmProxies => armProxies;
        public int ArmRendererCount => armRenderers.Count;

        /// <summary>
        /// Copies the arm part of one body/garment renderer into an arms-only renderer for the player camera. Only triangles whose three
        /// vertices are mostly (≥ 50 %) skinned to arm bones are kept, and their weights are moved entirely onto the arm bones, so
        /// the copy never stretches back toward the hidden chest.
        /// </summary>
        void BuildArms(SkinnedMeshRenderer smr, Transform[] bones, HashSet<Transform> hidden)
        {
            if (armMap == null)
            {
                armMap = new Dictionary<Transform, Transform>();
                // Forearms and hands only: the shoulder and upper sleeve sit at camera height, so drawn near the view they fill it.
                foreach (var side in new[] { HumanBodyBones.LeftLowerArm, HumanBodyBones.RightLowerArm })
                {
                    var root = animator.GetBoneTransform(side);
                    if (root == null || !hidden.Contains(root)) continue; // arms already visible: nothing to copy
                    foreach (var b in root.GetComponentsInChildren<Transform>(true))
                    {
                        var p = new GameObject("FirstPersonArm_" + b.name).transform;
                        p.SetParent(transform, false);
                        armMap[b] = p;
                        armSources.Add(b);
                        armProxies.Add(p);
                        armSide.Add(side == HumanBodyBones.LeftLowerArm ? -1f : 1f);
                    }
                }
            }
            var mesh = smr.sharedMesh;
            if (armMap.Count == 0 || mesh == null || !mesh.isReadable) return;

            var isArm = new bool[bones.Length];
            for (int i = 0; i < bones.Length; i++) isArm[i] = bones[i] != null && armMap.ContainsKey(bones[i]);
            var weights = mesh.boneWeights;
            var armShare = new float[weights.Length];
            for (int v = 0; v < weights.Length; v++)
            {
                var w = weights[v];
                float a = (isArm[w.boneIndex0] ? w.weight0 : 0f) + (isArm[w.boneIndex1] ? w.weight1 : 0f)
                        + (isArm[w.boneIndex2] ? w.weight2 : 0f) + (isArm[w.boneIndex3] ? w.weight3 : 0f);
                armShare[v] = a;
                if (a <= 0f) continue;
                if (!isArm[w.boneIndex0]) w.weight0 = 0f;
                if (!isArm[w.boneIndex1]) w.weight1 = 0f;
                if (!isArm[w.boneIndex2]) w.weight2 = 0f;
                if (!isArm[w.boneIndex3]) w.weight3 = 0f;
                w.weight0 /= a; w.weight1 /= a; w.weight2 /= a; w.weight3 /= a;
                weights[v] = w;
            }

            var copy = Instantiate(mesh);
            copy.name = mesh.name + "_FirstPersonArms";
            int kept = 0;
            for (int sm = 0; sm < mesh.subMeshCount; sm++)
            {
                var tris = mesh.GetTriangles(sm);
                var keep = new List<int>();
                for (int t = 0; t < tris.Length; t += 3)
                    if (armShare[tris[t]] >= 0.5f && armShare[tris[t + 1]] >= 0.5f && armShare[tris[t + 2]] >= 0.5f)
                    {
                        keep.Add(tris[t]);
                        keep.Add(tris[t + 1]);
                        keep.Add(tris[t + 2]);
                    }
                copy.SetTriangles(keep, sm);
                kept += keep.Count;
            }
            if (kept == 0)
            {
                Destroy(copy);
                return;
            }
            copy.boneWeights = weights;
            armMeshes.Add(copy);

            var go = new GameObject(smr.name + "_FirstPersonArms");
            go.transform.SetParent(smr.transform.parent, false);
            go.transform.SetLocalPositionAndRotation(smr.transform.localPosition, smr.transform.localRotation);
            go.transform.localScale = smr.transform.localScale;
            var r = go.AddComponent<SkinnedMeshRenderer>();
            r.sharedMesh = copy;
            r.sharedMaterials = smr.sharedMaterials;
            r.rootBone = smr.rootBone;
            var armBones = new Transform[bones.Length];
            for (int i = 0; i < bones.Length; i++) armBones[i] = isArm[i] ? armMap[bones[i]] : bones[i];
            r.bones = armBones;
            r.updateWhenOffscreen = true;
            r.shadowCastingMode = ShadowCastingMode.Off; // the shadow copy already casts the real arms
            go.SetActive(false); // shown by UpdateArms while moving forward
            armRenderers.Add(r);
        }

        /// <summary>Moves the arm copy onto the animated arms plus the view offset; shows it while moving, drops it out of view when not.</summary>
        void UpdateArms(float dt)
        {
            if (armProxies.Count == 0) return;
            var v = MoverVelocity;
            v.y = 0f;
            // Forward-ish movement only: a backpedal plays the swing in reverse and a strafe swings the arms across the view.
            float speed = v.magnitude;
            bool forward = !thirdPerson && speed > armShowSpeed && Vector3.Dot(v / speed, transform.parent.forward) > 0.5f; // within 60° of facing
            armBlend = Mathf.MoveTowards(armBlend, forward ? 1f : 0f, dt / Mathf.Max(0.01f, armFadeTime));
            ArmLiftApplied = armViewLift != null ? armViewLift() : 0f; // read live (Inspector tuning in Play)
            bool show = armBlend > 0.001f;
            foreach (var r in armRenderers)
                if (r.gameObject.activeSelf != show) r.gameObject.SetActive(show); // hidden arms do not exist, so nothing stale is left near the camera
            if (!show) return;
            var facing = Quaternion.Euler(0f, transform.parent.eulerAngles.y, 0f);
            var drop = Vector3.down * (armHiddenDrop * (1f - armBlend)) + Vector3.up * ArmLiftApplied;
            for (int i = 0; i < armProxies.Count; i++)
            {
                var src = armSources[i];
                var offset = facing * (new Vector3(armOffset.x * armSide[i], armOffset.y, armOffset.z) + drop);
                armProxies[i].SetPositionAndRotation(src.position + offset, src.rotation);
                armProxies[i].localScale = src.lossyScale; // the proxies sit directly under this unscaled object
            }
        }

        void OnDestroy()
        {
            foreach (var m in armMeshes)
                if (m != null) Destroy(m);
        }

        /// <summary>Plays a named Animator state (lab clip preview only; Stage 3 owns the real state machine).</summary>
        public void Play(string state)
        {
            if (animator != null) animator.CrossFadeInFixedTime(state, 0.2f);
        }

        /// <summary>
        /// Review cameras only: true shows the full body with its head (the shadow copies render normally and the headless
        /// first-person renderers are hidden); false restores the first-person split. Call around a review camera's render.
        /// </summary>
        public void SetFullBodyVisible(bool full)
        {
            foreach (var copy in shadowCopies)
                if (copy != null) copy.GetComponent<SkinnedMeshRenderer>().shadowCastingMode = full ? ShadowCastingMode.On : ShadowCastingMode.ShadowsOnly;
            foreach (var r in viewRenderers)
                if (r != null) r.forceRenderingOff = full;
            foreach (var r in armRenderers)
                if (r != null) r.forceRenderingOff = full; // the review view shows the real arms
        }

        /// <summary>Number of ShadowsOnly copies created (QA hook).</summary>
        public int ShadowCopyCount => shadowCopies.Count;
        /// <summary>
        /// QA hook (P07 R2): renderers that always carry the FULL skeleton, head included (the shadow copies in first person; the
        /// model's own renderers when no split exists). Bake them (SkinnedMeshRenderer.BakeMesh) to measure real mesh clearance.
        /// </summary>
        public List<SkinnedMeshRenderer> FullBodyRenderers()
        {
            var list = new List<SkinnedMeshRenderer>();
            foreach (var c in shadowCopies) if (c != null) list.Add(c.GetComponent<SkinnedMeshRenderer>());
            if (list.Count == 0 && animator != null) list.AddRange(animator.GetComponentsInChildren<SkinnedMeshRenderer>());
            list.RemoveAll(r => r == null || r.name.EndsWith("_FirstPersonArms"));
            return list;
        }
        public Transform HeadProxy => headProxy;
    }
}
