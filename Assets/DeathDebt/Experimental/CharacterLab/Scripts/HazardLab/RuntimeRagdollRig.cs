using System.Collections.Generic;
using UnityEngine;

namespace DeathDebt.Experimental
{
    /// <summary>
    /// TNC-HAZLAB-01 (lab only, TEMP): an articulated ragdoll built at runtime on a worn humanoid body, from
    /// <see cref="Animator.GetBoneTransform"/>. 11 bodies: hips, torso (Spine and everything above it up to the neck), head,
    /// upper/lower arms, upper/lower legs (the feet are extra colliders of the lower legs). Built once per worn body: the
    /// component lives on the model, so it is destroyed with the body when the outfit changes. Never touches a prefab.
    ///
    /// Sizes are measured in world space and divided by the bone's lossy scale (the CV rig's bones carry ×23.3).
    /// Joint axes come from each bone's own direction and the character's right axis, because the body is built in its
    /// standing pose (not a T-pose): CharacterJoint twist = bend axis (character right), swing 1 = the other bend,
    /// swing 2 = roll along the bone — the same convention as Unity's Ragdoll Wizard.
    /// While the actor is in control the bodies are kinematic and their colliders disabled (the Animator owns the bones).
    /// </summary>
    [DisallowMultipleComponent]
    public class RuntimeRagdollRig : MonoBehaviour
    {
        public class Part
        {
            public string name;
            public HumanBodyBones bone;
            public Transform transform;
            public Rigidbody body;
            public Part parent;
            /// <summary>CharacterJoint (torso, head, arms) or ConfigurableJoint (hips and knees, see <see cref="leg"/>).</summary>
            public Joint joint;
            /// <summary>Hip or knee only (TNC-HAZLAB-02 knee fix): the hinge set up on the bone's own authored axis.</summary>
            public ConfigurableJoint leg;
            public bool isKnee;
            /// <summary>Leg: hinge axis in this bone's local space, signed so + = flexion (knee bends back, thigh swings forward).</summary>
            public Vector3 hingeLocal;
            /// <summary>Leg: this bone's direction (toward its child) in its local space, and the reference it bends from in the
            /// parent's local space (knee: the thigh; hip: the pelvis' "straight down").</summary>
            public Vector3 dirLocal, parentRefLocal, rollLocal, sideLocal;
            /// <summary>Leg: anatomical bend at build (deg; knee 0 = straight, hip 0 = thigh straight down, + = flexion).</summary>
            public float restBend;
            /// <summary>Leg: signed anatomical bend range seen since <see cref="ResetMeasurements"/> (deg), and the largest rotation
            /// that was NOT about the hinge (deg; knee: sideways/twist, should stay near 0).</summary>
            public float minBend, maxBend, maxOffHinge;
            public readonly List<Collider> colliders = new List<Collider>();
            public float massShare;
            /// <summary>Child-in-parent rotation at build (the joint's zero), and at the last hit (measurement baseline).</summary>
            public Quaternion restRelative, hitRelative;
            /// <summary>Largest rotation away from the build pose since <see cref="ResetMeasurements"/> (deg).</summary>
            public float maxArticulation;
        }

        readonly List<Part> parts = new List<Part>();
        readonly List<(Collider a, Collider b)> ignoredPairs = new List<(Collider, Collider)>();
        readonly HashSet<Collider> own = new HashSet<Collider>();

        public Animator Animator { get; private set; }
        public IReadOnlyList<Part> Parts => parts;
        public bool IsPhysical { get; private set; }
        public Part Hips => parts.Count > 0 ? parts[0] : null;
        public Part Torso => parts.Count > 1 ? parts[1] : null;
        /// <summary>Character forward / up in the hips' local frame at build (face-up vs face-down, stand-up yaw).</summary>
        public Vector3 HipsLocalForward { get; private set; }
        public Vector3 HipsLocalUp { get; private set; }
        /// <summary>Largest joint separation (m) seen since <see cref="ResetMeasurements"/>: a stable joint stays near 0.</summary>
        public float MaxJointSeparation { get; private set; }
        public int BodyCount => parts.Count;
        public int JointCount { get { int n = 0; foreach (var p in parts) if (p.joint != null) n++; return n; } }
        public int ColliderCount => own.Count;
        public int DynamicBodyCount { get { int n = 0; foreach (var p in parts) if (p.body != null && !p.body.isKinematic) n++; return n; } }

        public bool Owns(Collider c) => c != null && own.Contains(c);

        /// <summary>Returns the rig on this body, building it the first time. Idempotent: never adds a second set of components.</summary>
        public static RuntimeRagdollRig Ensure(Animator animator, HazardLabProfile profile)
        {
            var rig = animator.GetComponent<RuntimeRagdollRig>();
            if (rig != null && rig.parts.Count > 0) return rig;
            // Bodies left without their rig = scene/body teardown in progress (the rig component died first): never rebuild there.
            if (rig == null && animator.GetComponentInChildren<Rigidbody>(true) != null) return null;
            if (rig == null) rig = animator.gameObject.AddComponent<RuntimeRagdollRig>();
            if (rig == null) return null;
            // TNC-FINAL-001 (D-FINAL-03): a rig component with no parts while its bones still carry ragdoll bodies (a body whose part
            // list was lost, e.g. a copied hierarchy) made Build fail on the first AddComponent<Rigidbody> every FixedUpdate: ~300k
            // "Can't add component 'Rigidbody' to Hips" errors in one race and a stalled level clock. Strip the orphaned ragdoll
            // components once and rebuild; a failed build backs off instead of retrying every physics step.
            if (Time.frameCount < rig.retryAfterFrame) return null;
            if (rig.StripOrphanedParts(animator) > 0) OrphanRebuilds++;
            try { rig.Build(animator, profile); }
            catch (System.InvalidOperationException) { rig.parts.Clear(); rig.retryAfterFrame = Time.frameCount + 120; return null; } // body torn down mid-build (scene exit / outfit swap)
            return rig;
        }

        /// <summary>QA (TNC-FINAL-001): rigs rebuilt after orphaned ragdoll components were found on their bones.</summary>
        public static int OrphanRebuilds { get; private set; }
        int retryAfterFrame;

        /// <summary>Removes ragdoll bodies, joints and their bone colliders below the animator (never on the animator's own object)
        /// left without a part list. Returns the number of bodies removed.</summary>
        int StripOrphanedParts(Animator animator)
        {
            int n = 0;
            foreach (var rb in animator.GetComponentsInChildren<Rigidbody>(true))
            {
                if (rb == null || rb.gameObject == animator.gameObject) continue;
                var go = rb.gameObject;
                foreach (var j in go.GetComponents<Joint>()) DestroyImmediate(j);
                foreach (var c in go.GetComponents<Collider>()) DestroyImmediate(c);
                DestroyImmediate(rb);
                n++;
            }
            own.Clear();
            parts.Clear();
            return n;
        }

        void Build(Animator animator, HazardLabProfile p)
        {
            Animator = animator;
            if (!animator.isHuman) { Debug.LogError("[HazardLab] Ragdoll needs a humanoid Animator.", this); return; }
            Transform B(HumanBodyBones b) => animator.GetBoneTransform(b);
            var hips = B(HumanBodyBones.Hips);
            var spine = B(HumanBodyBones.Spine);
            var neck = B(HumanBodyBones.Neck) ?? B(HumanBodyBones.Head);
            var head = B(HumanBodyBones.Head);
            var model = animator.transform;
            Vector3 right = model.right, up = model.up, fwd = model.forward;
            // Body-size factor: the CV base measures 0.593 m hips→head at the 1.8 m prefab scale (TNC-HAZLAB-01 step A).
            float k = Vector3.Distance(hips.position, head.position) / 0.593f;

            var lul = B(HumanBodyBones.LeftUpperLeg); var rul = B(HumanBodyBones.RightUpperLeg);
            float hipWidth = Vector3.Distance(lul.position, rul.position);

            // ---- bodies (order matters: parents first) ----
            var pHips = AddPart("Hips", HumanBodyBones.Hips, hips, null, 0.15f);
            var hc = Vector3.Lerp(hips.position, (lul.position + rul.position) * 0.5f, 0.5f);
            AddCapsule(pHips, hips, hc - right * hipWidth * 0.5f, hc + right * hipWidth * 0.5f, hipWidth * 0.6f);

            var pTorso = AddPart("Torso", HumanBodyBones.Spine, spine, pHips, 0.30f);
            float tr = 0.13f * k;
            AddCapsule(pTorso, spine, spine.position + up * tr, neck.position - up * tr * 0.5f, tr);

            var pHead = AddPart("Head", HumanBodyBones.Head, head, pTorso, 0.07f);
            AddSphere(pHead, head, head.position + up * 0.08f * k, 0.11f * k);

            foreach (var side in new[] { 0, 1 })
            {
                bool left = side == 0;
                var ua = B(left ? HumanBodyBones.LeftUpperArm : HumanBodyBones.RightUpperArm);
                var la = B(left ? HumanBodyBones.LeftLowerArm : HumanBodyBones.RightLowerArm);
                var hand = B(left ? HumanBodyBones.LeftHand : HumanBodyBones.RightHand);
                var ul = B(left ? HumanBodyBones.LeftUpperLeg : HumanBodyBones.RightUpperLeg);
                var ll = B(left ? HumanBodyBones.LeftLowerLeg : HumanBodyBones.RightLowerLeg);
                var foot = B(left ? HumanBodyBones.LeftFoot : HumanBodyBones.RightFoot);
                var toes = B(left ? HumanBodyBones.LeftToes : HumanBodyBones.RightToes);
                string s = left ? "L" : "R";

                var pUA = AddPart("UpperArm" + s, left ? HumanBodyBones.LeftUpperArm : HumanBodyBones.RightUpperArm, ua, pTorso, 0.035f);
                AddCapsule(pUA, ua, ua.position, la.position, 0.05f * k);
                var pLA = AddPart("LowerArm" + s, left ? HumanBodyBones.LeftLowerArm : HumanBodyBones.RightLowerArm, la, pUA, 0.025f);
                AddCapsule(pLA, la, la.position, hand.position + (hand.position - la.position).normalized * 0.08f * k, 0.045f * k);

                var pUL = AddPart("UpperLeg" + s, left ? HumanBodyBones.LeftUpperLeg : HumanBodyBones.RightUpperLeg, ul, pHips, 0.11f);
                AddCapsule(pUL, ul, ul.position, ll.position, 0.075f * k);
                var pLL = AddPart("LowerLeg" + s, left ? HumanBodyBones.LeftLowerLeg : HumanBodyBones.RightLowerLeg, ll, pUL, 0.07f);
                AddCapsule(pLL, ll, ll.position, foot.position, 0.055f * k);
                // Foot: a collider on the foot bone (no body of its own) joins the lower leg's compound collider.
                var toeEnd = toes != null ? toes.position + (toes.position - foot.position).normalized * 0.05f * k : foot.position + fwd * 0.15f * k;
                AddCapsule(pLL, foot, foot.position, toeEnd, 0.045f * k);
            }

            // ---- joints (limits in degrees; TEMP) ----
            // Sign convention (Unity): + rotation about the character's right axis tips an UP-pointing bone forward and a
            // DOWN-pointing bone backward. Twist = bend, swing1 = side bend, swing2 = roll along the bone.
            AddJoint(pTorso, right, spine.position, neck.position, -25f, 40f, 25f, 20f);
            AddJoint(pHead, right, neck.position, head.position + up * 0.1f * k, -35f, 45f, 30f, 45f);
            foreach (var part in parts)
            {
                switch (part.bone)
                {
                    case HumanBodyBones.LeftUpperArm: case HumanBodyBones.RightUpperArm:
                        AddJoint(part, right, part.transform.position, Child(part.bone).position, -100f, 45f, 75f, 30f); break;
                    case HumanBodyBones.LeftLowerArm: case HumanBodyBones.RightLowerArm:
                        AddJoint(part, right, part.transform.position, Child(part.bone).position, -130f, 2f, 5f, 15f); break;
                    // TNC-HAZLAB-02 knee fix: legs no longer use the character's right axis (the right knee's real hinge was ~45° away
                    // on CV04, so it "bent" through its side limits), nor limits counted from a bent-knee animation frame.
                    case HumanBodyBones.LeftUpperLeg: case HumanBodyBones.RightUpperLeg:
                        AddLegJoint(part, false, Child(part.bone), up, fwd); break;
                    case HumanBodyBones.LeftLowerLeg: case HumanBodyBones.RightLowerLeg:
                        AddLegJoint(part, true, Child(part.bone), up, fwd); break;
                }
            }

            HipsLocalForward = hips.InverseTransformDirection(fwd);
            HipsLocalUp = hips.InverseTransformDirection(up);
            foreach (var part in parts)
                part.restRelative = part.parent != null ? Quaternion.Inverse(part.parent.body.rotation) * part.body.rotation : Quaternion.identity;

            ComputeIgnoredPairs();
            ApplyTuning(p);
            SetPhysical(false, Vector3.zero);
            Debug.Log($"[HazardLab] Ragdoll built on {name}: {BodyCount} bodies, {JointCount} joints, {ColliderCount} colliders, size factor {k:F2}, bone scale {hips.lossyScale.x:F2}.");

            Transform Child(HumanBodyBones b)
            {
                switch (b)
                {
                    case HumanBodyBones.LeftUpperArm: return B(HumanBodyBones.LeftLowerArm);
                    case HumanBodyBones.RightUpperArm: return B(HumanBodyBones.RightLowerArm);
                    case HumanBodyBones.LeftLowerArm: return B(HumanBodyBones.LeftHand);
                    case HumanBodyBones.RightLowerArm: return B(HumanBodyBones.RightHand);
                    case HumanBodyBones.LeftUpperLeg: return B(HumanBodyBones.LeftLowerLeg);
                    case HumanBodyBones.RightUpperLeg: return B(HumanBodyBones.RightLowerLeg);
                    case HumanBodyBones.LeftLowerLeg: return B(HumanBodyBones.LeftFoot);
                    default: return B(HumanBodyBones.RightFoot);
                }
            }
        }

        Part AddPart(string partName, HumanBodyBones bone, Transform t, Part parent, float share)
        {
            var body = t.gameObject.AddComponent<Rigidbody>();
            if (body == null) throw new System.InvalidOperationException("bone is being destroyed"); // AddComponent fails during teardown
            body.isKinematic = true;
            body.useGravity = true;
            var part = new Part { name = partName, bone = bone, transform = t, body = body, parent = parent, massShare = share };
            parts.Add(part);
            return part;
        }

        /// <summary>Capsule between world points a and b (sphere centres) with world radius r, on bone t, axis-aligned in t's space.</summary>
        void AddCapsule(Part part, Transform t, Vector3 a, Vector3 b, float r)
        {
            float s = Mathf.Max(1e-6f, t.lossyScale.x);
            var c = t.gameObject.AddComponent<CapsuleCollider>();
            var local = t.InverseTransformDirection(b - a);
            var abs = new Vector3(Mathf.Abs(local.x), Mathf.Abs(local.y), Mathf.Abs(local.z));
            c.direction = abs.x >= abs.y && abs.x >= abs.z ? 0 : abs.y >= abs.z ? 1 : 2;
            c.center = t.InverseTransformPoint((a + b) * 0.5f);
            c.radius = r / s;
            c.height = (Vector3.Distance(a, b) + 2f * r) / s;
            part.colliders.Add(c);
            own.Add(c);
        }

        void AddSphere(Part part, Transform t, Vector3 centre, float r)
        {
            var c = t.gameObject.AddComponent<SphereCollider>();
            c.center = t.InverseTransformPoint(centre);
            c.radius = r / Mathf.Max(1e-6f, t.lossyScale.x);
            part.colliders.Add(c);
            own.Add(c);
        }

        void AddJoint(Part part, Vector3 characterRight, Vector3 boneStart, Vector3 boneEnd, float lowTwist, float highTwist, float swing1, float swing2)
        {
            var dir = (boneEnd - boneStart).normalized;
            var twist = (characterRight - Vector3.Dot(characterRight, dir) * dir).normalized;
            if (twist.sqrMagnitude < 0.5f) twist = characterRight;
            var swing = Vector3.Cross(twist, dir).normalized;
            var j = part.transform.gameObject.AddComponent<CharacterJoint>();
            j.connectedBody = part.parent.body;
            j.anchor = Vector3.zero;
            j.axis = part.transform.InverseTransformDirection(twist);
            j.swingAxis = part.transform.InverseTransformDirection(swing);
            j.lowTwistLimit = new SoftJointLimit { limit = lowTwist };
            j.highTwistLimit = new SoftJointLimit { limit = highTwist };
            j.swing1Limit = new SoftJointLimit { limit = swing1 };
            j.swing2Limit = new SoftJointLimit { limit = swing2 };
            j.enablePreprocessing = false;
            j.enableProjection = true;
            // TNC-HAZLAB-02-R1: 2 cm → 1 cm (the leg joints' value). A/B over 40 hits at 50–500 N·s: the physics gap is held at the
            // projection distance, so the drawn neck stretched up to 1.22× (+1.9 cm) at 2 cm and ≤ 1.11× at 1 cm; nothing else changed.
            j.projectionDistance = 0.01f;
            j.projectionAngle = 30f;
            part.joint = j;
        }

        /// <summary>
        /// Hip or knee as a ConfigurableJoint hinge on the bone's OWN authored axis (local X on this Mixamo-named rig; on CV04 it
        /// matches the geometric knee hinge to within 15° on both legs, while the character's right axis was ~45° off on the right
        /// knee). The axis sign is chosen per leg so + = flexion. Knee: sideways and roll locked (a true hinge). Hip: limited
        /// roll about the thigh and sideways swing. Limits and resistance are applied from the profile by <see cref="ApplyLegs"/>.
        /// </summary>
        void AddLegJoint(Part part, bool knee, Transform child, Vector3 charUp, Vector3 charFwd)
        {
            var t = part.transform;
            var dir = (child.position - t.position).normalized;
            var hinge = t.TransformDirection(Vector3.right);
            hinge = (hinge - Vector3.Dot(hinge, dir) * dir).normalized;
            var moved = Quaternion.AngleAxis(5f, hinge) * dir - dir;
            bool plusIsFlexion = knee ? Vector3.Dot(moved, charFwd) < 0f : Vector3.Dot(moved, charFwd) > 0f;
            if (!plusIsFlexion) hinge = -hinge;
            var parentRef = knee ? (t.position - part.parent.transform.position).normalized : -charUp;
            part.isKnee = knee;
            part.hingeLocal = t.InverseTransformDirection(hinge).normalized;
            part.dirLocal = t.InverseTransformDirection(dir).normalized;
            part.parentRefLocal = part.parent.transform.InverseTransformDirection(parentRef).normalized;
            part.restBend = Vector3.SignedAngle(parentRef, dir, hinge);

            var j = t.gameObject.AddComponent<ConfigurableJoint>();
            j.connectedBody = part.parent.body;
            j.anchor = Vector3.zero;
            j.axis = part.hingeLocal;
            var along = (dir - Vector3.Dot(dir, hinge) * hinge).normalized;
            j.secondaryAxis = t.InverseTransformDirection(along); // joint Y = roll about the bone, joint Z = sideways swing
            j.xMotion = j.yMotion = j.zMotion = ConfigurableJointMotion.Locked;
            j.angularXMotion = ConfigurableJointMotion.Limited;
            j.angularYMotion = knee ? ConfigurableJointMotion.Locked : ConfigurableJointMotion.Limited;
            j.angularZMotion = knee ? ConfigurableJointMotion.Locked : ConfigurableJointMotion.Limited;
            j.rotationDriveMode = RotationDriveMode.Slerp;
            j.targetRotation = Quaternion.identity; // resistance pulls back toward the standing pose the body was built in
            j.projectionMode = JointProjectionMode.PositionAndRotation;
            j.projectionDistance = 0.01f;
            j.projectionAngle = 2f; // a locked knee may drift at most ~2° sideways before PhysX projects it back
            j.enablePreprocessing = false;
            part.joint = j;
            part.leg = j;
            part.rollLocal = j.secondaryAxis.normalized;
            part.sideLocal = Vector3.Cross(j.axis.normalized, part.rollLocal).normalized;
        }

        /// <summary>
        /// PhysX measures a ConfigurableJoint's X angle with the OPPOSITE sign to Unity's AngleAxis convention used above.
        /// Verified in Play Mode (TNC-HAZLAB-02 knee probe): with +1 the knees hyperextended to −55° and flexion stopped near rest + |low|.
        /// </summary>
        public const float JointXSign = -1f;

        /// <summary>Applies the anatomical leg limits and the active impact preset's leg resistance (call before going physical).</summary>
        public void ApplyLegs(HazardLabProfile p)
        {
            var s = p.Active;
            foreach (var part in parts)
            {
                var j = part.leg;
                if (j == null) continue;
                // Anatomical range, then widened just enough to contain the pose at the hit: a hit mid-jump can arrive with the
                // knees tucked past the range, and a joint that starts outside its limit snaps back violently (20 cm gaps seen).
                float now = CurrentBend(part);
                float lo = Mathf.Min((part.isKnee ? p.kneeMinBend : -p.hipExtendMax), now - 2f) - part.restBend;
                float hi = Mathf.Max((part.isKnee ? p.kneeMaxBend : p.hipFlexMax), now + 2f) - part.restBend;
                if (JointXSign < 0f) { float tmp = lo; lo = -hi; hi = -tmp; }
                lo = Mathf.Clamp(lo, -177f, 176f);
                hi = Mathf.Clamp(hi, lo + 1f, 177f);
                j.lowAngularXLimit = new SoftJointLimit { limit = lo };
                j.highAngularXLimit = new SoftJointLimit { limit = hi };
                if (!part.isKnee)
                {
                    var d = Quaternion.Inverse(part.restRelative) * (Quaternion.Inverse(part.parent.body.rotation) * part.body.rotation);
                    j.angularYLimit = new SoftJointLimit { limit = Mathf.Min(177f, Mathf.Max(p.hipRoll, Mathf.Abs(TwistAbout(d, part.rollLocal)) + 2f)) };
                    j.angularZLimit = new SoftJointLimit { limit = Mathf.Min(177f, Mathf.Max(p.hipSideSwing, Mathf.Abs(TwistAbout(d, part.sideLocal)) + 2f)) };
                }
                j.slerpDrive = new JointDrive
                {
                    positionSpring = part.isKnee ? s.kneeSpring : s.hipSpring,
                    positionDamper = s.legDamper,
                    maximumForce = s.legMaxTorque,
                };
            }
        }

        /// <summary>Colliders of different, unjoined bodies that already overlap in the standing pose never collide (no start-up explosion).</summary>
        void ComputeIgnoredPairs()
        {
            ignoredPairs.Clear();
            foreach (var c in own) c.enabled = true;
            for (int i = 0; i < parts.Count; i++)
                for (int j = i + 1; j < parts.Count; j++)
                {
                    var a = parts[i]; var b = parts[j];
                    bool joined = a.parent == b || b.parent == a;
                    bool shoulder = (a == Torso && (b.bone == HumanBodyBones.LeftUpperArm || b.bone == HumanBodyBones.RightUpperArm));
                    foreach (var ca in a.colliders)
                        foreach (var cb in b.colliders)
                        {
                            if (joined) continue; // joints already disable collision between their two bodies
                            bool overlap = shoulder || Physics.ComputePenetration(ca, ca.transform.position, ca.transform.rotation,
                                                                                  cb, cb.transform.position, cb.transform.rotation, out _, out _);
                            if (overlap) ignoredPairs.Add((ca, cb));
                        }
                }
        }

        public void ApplyTuning(HazardLabProfile p)
        {
            foreach (var part in parts)
            {
                var b = part.body;
                b.mass = Mathf.Max(0.1f, p.totalMass * part.massShare);
                b.linearDamping = p.linearDamping;
                b.angularDamping = p.angularDamping;
                b.solverIterations = p.solverIterations;
                b.solverVelocityIterations = p.solverVelocityIterations;
                b.maxLinearVelocity = p.maxBodySpeed;
                b.maxAngularVelocity = p.maxBodyAngularSpeed;
                b.collisionDetectionMode = CollisionDetectionMode.ContinuousSpeculative;
            }
            ApplyLegs(p);
        }

        /// <summary>
        /// On: bodies dynamic, colliders on, every body starts at <paramref name="seedVelocity"/> (the actor's momentum).
        /// Off: velocities cleared, bodies kinematic, colliders off (the Animator owns the bones again).
        /// </summary>
        public void SetPhysical(bool on, Vector3 seedVelocity)
        {
            if (on)
            {
                MatchAnchorsToPose();
                foreach (var c in own) if (c != null) c.enabled = true;
                foreach (var (a, b) in ignoredPairs) if (a != null && b != null) Physics.IgnoreCollision(a, b, true); // re-applied: disabling a collider can clear it
                foreach (var part in parts)
                {
                    if (part.body == null) continue;
                    part.body.isKinematic = false;
                    part.body.interpolation = RigidbodyInterpolation.Interpolate;
                    part.body.linearVelocity = seedVelocity;
                    part.body.angularVelocity = Vector3.zero;
                    part.body.WakeUp();
                }
            }
            else
            {
                foreach (var part in parts)
                {
                    if (part.body == null) continue; // scene teardown destroys components in any order
                    if (!part.body.isKinematic)
                    {
                        part.body.linearVelocity = Vector3.zero;
                        part.body.angularVelocity = Vector3.zero;
                    }
                    part.body.isKinematic = true;
                    part.body.interpolation = RigidbodyInterpolation.None;
                }
                foreach (var c in own) if (c != null) c.enabled = false;
            }
            IsPhysical = on;
        }

        /// <summary>Largest distance (m) a joint's attach point on its parent body moved at the last <see cref="MatchAnchorsToPose"/>.</summary>
        public float LastAnchorRematch { get; private set; }
        public string LastAnchorRematchPart { get; private set; } = "";

        /// <summary>
        /// TNC-HAZLAB-02-R1 shoulder fix. Between some bodies there are animated bones with no body of their own (Spine1, Spine2 and the
        /// clavicles between the torso and each upper arm; the neck before the head). They keep the pose they had at the hit, while each
        /// joint's attach point on its parent body was fixed in the standing pose the rig was built in. When the hit pose's clavicle or
        /// neck differs from that standing pose (running arm swing: up to 4.4 cm at the right clavicle, measured), the joint pulls the
        /// limb to the old point and the visible shoulder opens by that much for the whole ragdoll, while the physics joint itself holds
        /// (0.1–0.5 cm). So before each handoff to physics, every joint's attach point on its parent is re-seated to where the child bone
        /// is NOW: the limb stays attached exactly where it is drawn. A rigid chain (the legs) gets back the value it already had.
        /// Joint angle limits are unchanged.
        /// </summary>
        public void MatchAnchorsToPose()
        {
            LastAnchorRematch = 0f; LastAnchorRematchPart = "";
            foreach (var part in parts)
            {
                var j = part.joint;
                if (j == null || part.parent == null) continue;
                var pt = part.parent.transform;
                var before = pt.TransformPoint(j.connectedAnchor);
                var now = part.transform.TransformPoint(j.anchor);
                float d = Vector3.Distance(before, now);
                if (d > LastAnchorRematch) { LastAnchorRematch = d; LastAnchorRematchPart = part.name; }
                j.autoConfigureConnectedAnchor = false;
                j.connectedAnchor = pt.InverseTransformPoint(now);
            }
        }

        /// <summary>The ragdoll collider nearest to a world point, and the nearest point on it (colliders must be on).</summary>
        public Part ClosestPart(Vector3 point, out Vector3 closest)
        {
            Part best = Hips;
            closest = Hips != null ? Hips.transform.position : point;
            float bestD = float.PositiveInfinity;
            foreach (var part in parts)
                foreach (var c in part.colliders)
                {
                    if (!c.enabled) continue;
                    var q = c.ClosestPoint(point);
                    float d = (q - point).sqrMagnitude;
                    if (d < bestD) { bestD = d; best = part; closest = q; }
                }
            return best;
        }

        public void ResetMeasurements()
        {
            MaxJointSeparation = 0f;
            skipMeasures = 2; // the first samples run before any simulation, on poses PhysX has not synced yet (false 7–20 cm gaps)
            foreach (var p in parts)
            {
                p.maxArticulation = 0f;
                p.maxOffHinge = 0f;
                if (p.parent == null) continue;
                // Transforms, not bodies: at the handoff the bodies are still kinematic and may hold last step's pose.
                p.hitRelative = Quaternion.Inverse(p.parent.transform.rotation) * p.transform.rotation;
                p.minBend = float.PositiveInfinity; // only simulated samples count
                p.maxBend = float.NegativeInfinity;
            }
        }
        int skipMeasures;

        /// <summary>Largest knee flexion (deg, 0 = straight) and largest sideways/twist knee rotation since the last reset (QA hooks).</summary>
        public float MaxKneeBend { get { float m = 0f; foreach (var p in parts) if (p.leg != null && p.isKnee && !float.IsInfinity(p.maxBend)) m = Mathf.Max(m, p.maxBend); return m; } }
        public float MinKneeBend { get { float m = 0f; bool any = false; foreach (var p in parts) if (p.leg != null && p.isKnee && !float.IsInfinity(p.minBend)) { m = any ? Mathf.Min(m, p.minBend) : p.minBend; any = true; } return m; } }
        public float MaxKneeOffHinge { get { float m = 0f; foreach (var p in parts) if (p.leg != null && p.isKnee) m = Mathf.Max(m, p.maxOffHinge); return m; } }

        /// <summary>Updates the joint stability and articulation measurements (call while physical).</summary>
        public void Measure()
        {
            if (skipMeasures > 0) { skipMeasures--; return; }
            foreach (var part in parts)
            {
                if (part.parent == null) continue;
                var rel = Quaternion.Inverse(part.parent.body.rotation) * part.body.rotation;
                part.maxArticulation = Mathf.Max(part.maxArticulation, Quaternion.Angle(part.restRelative, rel));
                if (part.leg != null)
                {
                    var hinge = part.body.rotation * part.hingeLocal;
                    float bend = Vector3.SignedAngle(part.parent.body.rotation * part.parentRefLocal, part.body.rotation * part.dirLocal, hinge);
                    part.minBend = Mathf.Min(part.minBend, bend);
                    part.maxBend = Mathf.Max(part.maxBend, bend);
                    // From the pose at the hit (the animation's own leg shape is not a physics error).
                    part.maxOffHinge = Mathf.Max(part.maxOffHinge, OffAxis(Quaternion.Inverse(part.hitRelative) * rel, part.hingeLocal));
                }
                if (part.joint == null) continue;
                // From the bodies' simulated poses, not the transforms: with interpolation on, a transform read in FixedUpdate is
                // the rendered (interpolated) pose and reports false gaps (TNC-HAZLAB-01 diagnosis: 5.0 cm read vs ≤2.3 cm real).
                var a = part.body.position + part.body.rotation * Vector3.Scale(part.joint.anchor, part.transform.lossyScale);
                var b = part.parent.body.position + part.parent.body.rotation * Vector3.Scale(part.joint.connectedAnchor, part.parent.transform.lossyScale);
                MaxJointSeparation = Mathf.Max(MaxJointSeparation, Vector3.Distance(a, b));
            }
        }

        /// <summary>Anatomical bend of a hip or knee right now (deg; + = flexion; 0 = straight leg / thigh straight down).</summary>
        public static float CurrentBend(Part part) =>
            Vector3.SignedAngle(part.parent.body.rotation * part.parentRefLocal, part.body.rotation * part.dirLocal, part.body.rotation * part.hingeLocal);

        /// <summary>Signed twist (deg) of rotation <paramref name="q"/> about unit <paramref name="axis"/>.</summary>
        public static float TwistAbout(Quaternion q, Vector3 axis)
        {
            float p = Vector3.Dot(new Vector3(q.x, q.y, q.z), axis);
            return Mathf.DeltaAngle(0f, 2f * Mathf.Atan2(p, q.w) * Mathf.Rad2Deg);
        }

        /// <summary>Angle (deg) of the part of rotation <paramref name="q"/> that is NOT about <paramref name="axis"/> (swing-twist split).</summary>
        public static float OffAxis(Quaternion q, Vector3 axis)
        {
            float p = Vector3.Dot(new Vector3(q.x, q.y, q.z), axis);
            var twist = new Quaternion(axis.x * p, axis.y * p, axis.z * p, q.w);
            float n = Mathf.Sqrt(twist.x * twist.x + twist.y * twist.y + twist.z * twist.z + twist.w * twist.w);
            if (n < 1e-6f) return Quaternion.Angle(Quaternion.identity, q);
            twist = new Quaternion(twist.x / n, twist.y / n, twist.z / n, twist.w / n);
            return Quaternion.Angle(Quaternion.identity, q * Quaternion.Inverse(twist));
        }

        public float HipsSpeed => Hips != null && !Hips.body.isKinematic ? Hips.body.linearVelocity.magnitude : 0f;

        /// <summary>Fastest body (m/s), for the settle rule.</summary>
        public float MaxBodySpeed
        {
            get
            {
                float m = 0f;
                foreach (var p in parts) if (!p.body.isKinematic) m = Mathf.Max(m, p.body.linearVelocity.magnitude);
                return m;
            }
        }
    }
}
