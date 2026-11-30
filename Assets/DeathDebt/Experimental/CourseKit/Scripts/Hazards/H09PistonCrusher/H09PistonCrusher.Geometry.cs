using UnityEngine;

namespace DeathDebt.Experimental.CourseKit.Hazards
{
    /// <summary>
    /// H09 proxy geometry (PBX-01 piston head, PBX-02 housing, PBX-03 warning stripe), poses and telegraph presentation.
    /// Everything is built from Unity primitives and the serialized parameters; nothing is imported.
    /// Piece-local frame: origin = gate centre on the floor, +Z = direction of travel, +X = the runner's right, +Y = up.
    /// </summary>
    public sealed partial class H09PistonCrusher
    {
        const string StaticName = "Static";
        static readonly string[] JawStaticNames =
        {
            "Housing0_Back", "Housing0_Top", "Housing0_EndA", "Housing0_EndB",
            "Housing1_Back", "Housing1_Top", "Housing1_EndA", "Housing1_EndB", "Gantry", "Lamp", "Housing0_Low", "Housing1_Low"
        };
        static readonly string[] CeilingStaticNames = { "Wall_L", "Wall_R", "Roof", "Lintel_A", "Lintel_B", "Lamp_A", "Lamp_B" };

        /// <summary>06 §1.1 colour roles: neutral structure / danger red; white rim = safety halt (never red: not a hit).</summary>
        static readonly Color NeutralColor = new Color(0.541f, 0.525f, 0.659f);   // #8A86A8
        static readonly Color DangerColor = new Color(0.898f, 0.282f, 0.302f);    // #E5484D
        static readonly Color HeadColor = new Color(0.30f, 0.29f, 0.36f);
        static readonly Color HaltColor = Color.white;

        BoxCollider[] heads = new BoxCollider[0];
        Transform[] pistonRoots = new Transform[0];
        Renderer[][] faceStrips = new Renderer[0][];
        Renderer[] lamps = new Renderer[0];
        Renderer footprint;
        Material matStructure, matHead, matStrip, matLamp, matFootprint;
        bool materialsMade;
        MaterialPropertyBlock mpb;

        // ---- dimensions ----------------------------------------------------------------------------------------------------
        float JawHeadDepth { get { return (fullClosure ? Mathf.Max(jawStroke, laneWidth * 0.5f) : jawStroke) + 0.2f; } }                   // 0.2 m tail always stays inside the housing
        float JawCavity { get { return JawHeadDepth + windUp + 0.05f; } }
        float HeadZ { get { return gateLength - 0.04f; } }
        float CeilingHeadX { get { return laneWidth - 0.04f; } }
        float CeilingHeadH { get { return (fullClosure ? Mathf.Max(ceilingStroke, RestUnderside) : ceilingStroke) + 0.2f; } }
        float CeilingCavityTop { get { return RestUnderside + CeilingHeadH + windUp + 0.05f; } }

        static float SideSign(int i) { return i == 0 ? -1f : 1f; }   // piston 0 = left (−X), 1 = right (+X)

        Vector3 RestLocal(int i)
        {
            return variant == Variant.Ceiling ? new Vector3(0f, RestUnderside, 0f) : new Vector3(SideSign(i) * laneWidth * 0.5f, 0f, 0f);
        }

        Vector3 DirLocal(int i)
        {
            return variant == Variant.Ceiling ? Vector3.down : new Vector3(-SideSign(i), 0f, 0f);
        }

        void SetPose(int i, double offset)
        {
            if (i < 0 || i >= pistonRoots.Length || pistonRoots[i] == null) return;
            pistonRoots[i].localPosition = RestLocal(i) + DirLocal(i) * (float)offset;
        }

        Vector3 HeadWorldCentre(int i)
        {
            return i >= 0 && i < heads.Length && heads[i] != null ? heads[i].transform.position : transform.position;
        }

        /// <summary>Piece-local box swept by piston <paramref name="i"/> moving from extension <paramref name="from"/> to <paramref name="to"/>, plus <paramref name="skin"/> ahead.</summary>
        void SweptBoxLocal(int i, double from, double to, float skin, out Vector3 centre, out Vector3 half)
        {
            if (variant == Variant.Ceiling)
            {
                float ya = RestUnderside - (float)from;
                float yb = RestUnderside - (float)to - skin;
                centre = new Vector3(0f, (ya + yb) * 0.5f, 0f);
                half = new Vector3(CeilingHeadX * 0.5f, Mathf.Abs(ya - yb) * 0.5f, HeadZ * 0.5f);
            }
            else
            {
                float s = SideSign(i);
                float xa = s * (laneWidth * 0.5f - (float)from);
                float xb = s * (laneWidth * 0.5f - (float)to) - s * skin;
                centre = new Vector3((xa + xb) * 0.5f, (jawBottom + jawTop) * 0.5f, 0f);
                half = new Vector3(Mathf.Abs(xa - xb) * 0.5f, (jawTop - jawBottom) * 0.5f, HeadZ * 0.5f);
            }
        }

        /// <summary>The part of head <paramref name="i"/> that is inside the lane at extension <paramref name="d"/>, shrunk by <paramref name="inset"/>.</summary>
        void IntrudedBoxLocal(int i, double d, float inset, out Vector3 centre, out Vector3 half)
        {
            float e = Mathf.Max(0f, (float)d);
            if (variant == Variant.Ceiling)
            {
                centre = new Vector3(0f, RestUnderside - e * 0.5f, 0f);
                half = new Vector3(CeilingHeadX * 0.5f - inset, Mathf.Max(0f, e * 0.5f - inset), HeadZ * 0.5f - inset);
            }
            else
            {
                float s = SideSign(i);
                centre = new Vector3(s * (laneWidth * 0.5f - e * 0.5f), (jawBottom + jawTop) * 0.5f, 0f);
                half = new Vector3(Mathf.Max(0f, e * 0.5f - inset), (jawTop - jawBottom) * 0.5f - inset, HeadZ * 0.5f - inset);
            }
        }

        void IntrudedBoxLocal(int i, double d, out Vector3 centre, out Vector3 half)
        {
            IntrudedBoxLocal(i, d, 0.01f, out centre, out half);
        }

        void ToWorld(Vector3 localCentre, Vector3 localHalf, out Vector3 worldCentre, out Vector3 worldHalf)
        {
            worldCentre = transform.TransformPoint(localCentre);
            Vector3 s = transform.lossyScale;
            worldHalf = Vector3.Scale(localHalf, new Vector3(Mathf.Abs(s.x), Mathf.Abs(s.y), Mathf.Abs(s.z)));
        }

        // =====================================================================================================================
        // Proxy geometry
        // =====================================================================================================================

        /// <summary>
        /// Creates the gate's PBX-style primitive children from the parameters if they are missing, and lays out every named
        /// child again from the parameters (idempotent: calling it twice changes nothing). Works in Edit Mode (prefab baking;
        /// no runtime materials are created there) and at runtime (a bare component builds itself). Children of the other
        /// variant are removed. Colliders: heads, housings, walls, roof, lintels and gantry are solid; strips, lamps and the
        /// floor footprint have none.
        /// </summary>
        [ContextMenu("H09: Build Proxy Geometry")]
        public void BuildProxyGeometry()
        {
            var stat = Ensure(transform, StaticName, null, false);
            RemoveForeign(stat);
            int n = PistonCount;
            for (int i = 0; i < n; i++)
            {
                var root = Ensure(transform, "Piston" + i, null, false);
                var rb = root.GetComponent<Rigidbody>();
                if (rb == null) rb = root.gameObject.AddComponent<Rigidbody>();
                rb.isKinematic = true;
                rb.useGravity = false;
                rb.interpolation = RigidbodyInterpolation.None;
                root.localRotation = Quaternion.identity;
                root.localScale = Vector3.one;
                root.localPosition = RestLocal(i) + DirLocal(i) * (i < act.Length ? (float)act[i].Offset : 0f);
                var head = Ensure(root, "Head", PrimitiveType.Cube, true);
                var strip = Ensure(root, "FaceStrip", PrimitiveType.Cube, false);
                if (variant == Variant.Ceiling)
                {
                    float hh = CeilingHeadH;
                    Place(head, new Vector3(0f, hh * 0.5f, 0f), new Vector3(CeilingHeadX, hh, HeadZ));
                    Place(strip, new Vector3(0f, -0.006f, 0f), new Vector3(CeilingHeadX - 0.06f, 0.012f, HeadZ - 0.06f));
                    Place(Ensure(root, "EdgeA", PrimitiveType.Cube, false), new Vector3(0f, 0.15f, HeadZ * 0.5f + 0.006f), new Vector3(CeilingHeadX - 0.06f, 0.3f, 0.012f));
                    Place(Ensure(root, "EdgeB", PrimitiveType.Cube, false), new Vector3(0f, 0.15f, -HeadZ * 0.5f - 0.006f), new Vector3(CeilingHeadX - 0.06f, 0.3f, 0.012f));
                }
                else
                {
                    float s = SideSign(i);
                    float hgt = jawTop - jawBottom, midY = (jawTop + jawBottom) * 0.5f;
                    Place(head, new Vector3(s * JawHeadDepth * 0.5f, midY, 0f), new Vector3(JawHeadDepth, hgt, HeadZ));
                    Place(strip, new Vector3(-s * 0.006f, midY, 0f), new Vector3(0.012f, hgt - 0.1f, HeadZ - 0.1f));
                    RemoveChild(root, "EdgeA");
                    RemoveChild(root, "EdgeB");
                }
            }
            for (int i = n; i < 2; i++) RemoveChild(transform, "Piston" + i);

            float W = laneWidth, L = gateLength;
            if (variant == Variant.Ceiling)
            {
                float R = RestUnderside, top = CeilingCavityTop + 0.2f;
                Place(Ensure(stat, "Wall_L", PrimitiveType.Cube, true), new Vector3(-(W * 0.5f + 0.25f), top * 0.5f, 0f), new Vector3(0.5f, top, L + 0.2f));
                Place(Ensure(stat, "Wall_R", PrimitiveType.Cube, true), new Vector3(W * 0.5f + 0.25f, top * 0.5f, 0f), new Vector3(0.5f, top, L + 0.2f));
                Place(Ensure(stat, "Roof", PrimitiveType.Cube, true), new Vector3(0f, CeilingCavityTop + 0.1f, 0f), new Vector3(W + 1.0f, 0.2f, L + 0.2f));
                Place(Ensure(stat, "Lintel_A", PrimitiveType.Cube, true), new Vector3(0f, (R + top) * 0.5f, L * 0.5f + 0.05f), new Vector3(W, top - R, 0.1f));
                Place(Ensure(stat, "Lintel_B", PrimitiveType.Cube, true), new Vector3(0f, (R + top) * 0.5f, -L * 0.5f - 0.05f), new Vector3(W, top - R, 0.1f));
                Place(Ensure(stat, "Lamp_A", PrimitiveType.Cube, false), new Vector3(0f, R + 0.15f, L * 0.5f + 0.106f), new Vector3(W - 0.1f, 0.2f, 0.012f));
                Place(Ensure(stat, "Lamp_B", PrimitiveType.Cube, false), new Vector3(0f, R + 0.15f, -L * 0.5f - 0.106f), new Vector3(W - 0.1f, 0.2f, 0.012f));
            }
            else
            {
                float cav = JawCavity;
                float topPlate = Mathf.Max(0.05f, jawHousingTop - jawTop - 0.02f);
                for (int i = 0; i < 2; i++)
                {
                    float s = SideSign(i);
                    Place(Ensure(stat, "Housing" + i + "_Back", PrimitiveType.Cube, true), new Vector3(s * (W * 0.5f + cav + 0.1f), jawHousingTop * 0.5f, 0f), new Vector3(0.2f, jawHousingTop, L + 0.4f));
                    Place(Ensure(stat, "Housing" + i + "_Top", PrimitiveType.Cube, true), new Vector3(s * (W * 0.5f + cav * 0.5f), jawHousingTop - topPlate * 0.5f, 0f), new Vector3(cav, topPlate, L + 0.4f));
                    Place(Ensure(stat, "Housing" + i + "_EndA", PrimitiveType.Cube, true), new Vector3(s * (W * 0.5f + cav * 0.5f), jawHousingTop * 0.5f, L * 0.5f + 0.1f), new Vector3(cav, jawHousingTop, 0.2f));
                    Place(Ensure(stat, "Housing" + i + "_EndB", PrimitiveType.Cube, true), new Vector3(s * (W * 0.5f + cav * 0.5f), jawHousingTop * 0.5f, -L * 0.5f - 0.1f), new Vector3(cav, jawHousingTop, 0.2f));
                    // Slide-slot jaws: fill the housing cavity UNDER the raised head so nobody can slide sideways into the housing.
                    if (jawBottom > 0.1f)
                    {
                        float lowH = jawBottom - 0.02f;
                        Place(Ensure(stat, "Housing" + i + "_Low", PrimitiveType.Cube, true), new Vector3(s * (W * 0.5f + cav * 0.5f), lowH * 0.5f, 0f), new Vector3(cav, lowH, L));
                    }
                    else RemoveChild(stat, "Housing" + i + "_Low");
                }
                Place(Ensure(stat, "Gantry", PrimitiveType.Cube, true), new Vector3(0f, gantryUnderside + 0.075f, 0f), new Vector3(W + 2f * cav + 0.4f, 0.15f, 0.4f));
                Place(Ensure(stat, "Lamp", PrimitiveType.Cube, false), new Vector3(0f, gantryUnderside - 0.026f, 0f), new Vector3(W, 0.05f, 0.3f));
            }
            Place(Ensure(stat, "Footprint", PrimitiveType.Cube, false), new Vector3(0f, 0.006f, 0f), new Vector3(W, 0.012f, L));
#if UNITY_EDITOR
            if (!Application.isPlaying) UnityEditor.EditorUtility.SetDirty(gameObject);
#endif
        }

        void RemoveForeign(Transform stat)
        {
            var foreign = variant == Variant.Ceiling ? JawStaticNames : CeilingStaticNames;
            for (int k = 0; k < foreign.Length; k++) RemoveChild(stat, foreign[k]);
        }

        static void RemoveChild(Transform parent, string childName)
        {
            var t = parent.Find(childName);
            if (t == null) return;
            t.gameObject.SetActive(false);
            t.SetParent(null, false);
            if (Application.isPlaying) Destroy(t.gameObject); else DestroyImmediate(t.gameObject);
        }

        static Transform Ensure(Transform parent, string childName, PrimitiveType? prim, bool keepCollider)
        {
            var t = parent.Find(childName);
            if (t != null) return t;
            var go = prim.HasValue ? GameObject.CreatePrimitive(prim.Value) : new GameObject();
            go.name = childName;
            go.transform.SetParent(parent, false);
            if (prim.HasValue && !keepCollider)
            {
                var c = go.GetComponent<Collider>();
                if (c != null) DestroyImmediate(c);
            }
            return go.transform;
        }

        static void Place(Transform t, Vector3 localPos, Vector3 size)
        {
            t.localPosition = localPos;
            t.localRotation = Quaternion.identity;
            t.localScale = size;
        }

        /// <summary>Runtime: build/lay out, cache parts, allocate per-piston state, create runtime materials once.</summary>
        bool EnsureBuilt()
        {
            if (built) return true;
            int n = PistonCount;
            if (act.Length != n)
            {
                act = new PistonActuator[n];
                for (int i = 0; i < n; i++) act[i] = new PistonActuator();
                haltRimUntil = new float[n];
                haltBy = new string[n];
            }
            BuildProxyGeometry();
            heads = new BoxCollider[n];
            pistonRoots = new Transform[n];
            faceStrips = new Renderer[n][];
            for (int i = 0; i < n; i++)
            {
                pistonRoots[i] = transform.Find("Piston" + i);
                var h = pistonRoots[i] != null ? pistonRoots[i].Find("Head") : null;
                heads[i] = h != null ? h.GetComponent<BoxCollider>() : null;
                var list = new System.Collections.Generic.List<Renderer>();
                foreach (var nm in new[] { "FaceStrip", "EdgeA", "EdgeB" })
                {
                    var st = pistonRoots[i] != null ? pistonRoots[i].Find(nm) : null;
                    var r = st != null ? st.GetComponent<Renderer>() : null;
                    if (r != null) list.Add(r);
                }
                faceStrips[i] = list.ToArray();
            }
            var stat = transform.Find(StaticName);
            var lampList = new System.Collections.Generic.List<Renderer>();
            foreach (var nm in new[] { "Lamp", "Lamp_A", "Lamp_B" })
            {
                var t = stat != null ? stat.Find(nm) : null;
                var r = t != null ? t.GetComponent<Renderer>() : null;
                if (r != null) lampList.Add(r);
            }
            lamps = lampList.ToArray();
            var fp = stat != null ? stat.Find("Footprint") : null;
            footprint = fp != null ? fp.GetComponent<Renderer>() : null;
            if (Application.isPlaying) MakeRuntimeMaterials(stat);
            built = true;
            for (int i = 0; i < n; i++) SetPose(i, act[i].Offset);
            ApplyTelegraph(true);
            return true;
        }

        // =====================================================================================================================
        // Telegraph (06 §2.2 CUE-H09-01…05, 07; muted-audio safe: every state is a colour + motion change)
        // =====================================================================================================================

        static Material MakeMaterial(string label, Color c, bool emissive)
        {
            var sh = Shader.Find("Universal Render Pipeline/Lit");
            if (sh == null) sh = Shader.Find("Standard");
            var m = new Material(sh) { name = "H09_runtime_" + label, hideFlags = HideFlags.DontSave };
            m.SetColor("_BaseColor", c);
            m.SetColor("_Color", c);
            if (emissive)
            {
                m.EnableKeyword("_EMISSION");
                m.globalIlluminationFlags = MaterialGlobalIlluminationFlags.RealtimeEmissive;
                m.SetColor("_EmissionColor", c * 0.5f);
            }
            return m;
        }

        void MakeRuntimeMaterials(Transform stat)
        {
            if (materialsMade) return;
            matStructure = MakeMaterial("structure", NeutralColor, false);
            matHead = MakeMaterial("head", HeadColor, false);
            matStrip = MakeMaterial("strip", NeutralColor, true);
            matLamp = MakeMaterial("lamp", NeutralColor, true);
            matFootprint = MakeMaterial("footprint", DangerColor * 0.5f, true);
            mpb = new MaterialPropertyBlock();
            if (stat != null)
                foreach (var r in stat.GetComponentsInChildren<Renderer>(true)) r.sharedMaterial = matStructure;
            for (int i = 0; i < heads.Length; i++) if (heads[i] != null) { var r = heads[i].GetComponent<Renderer>(); if (r != null) r.sharedMaterial = matHead; }
            for (int i = 0; i < faceStrips.Length; i++) foreach (var r in faceStrips[i]) r.sharedMaterial = matStrip;
            foreach (var r in lamps) r.sharedMaterial = matLamp;
            if (footprint != null) footprint.sharedMaterial = matFootprint;
            materialsMade = true;
        }

        void DestroyRuntimeMaterials()
        {
            if (!materialsMade) return;
            foreach (var m in new[] { matStructure, matHead, matStrip, matLamp, matFootprint }) if (m != null) Destroy(m);
            materialsMade = false;
        }

        void Update()
        {
            if (built) ApplyTelegraph(false);
        }

        void ApplyTelegraph(bool force)
        {
            if (!materialsMade || mpb == null) return;
            Color c;
            float fp;
            switch (machine.Phase)
            {
                case PistonPhase.Off: c = NeutralColor * 0.55f; fp = 0.35f; break;
                case PistonPhase.Idle: c = NeutralColor; fp = 0.5f; break;
                case PistonPhase.Warning:
                {
                    // 2 Hz smooth sine, ±25 % (06 §1.3: ≤ 2 Hz, no hard strobe); steady red with reduced flashing.
                    float k = reducedFlashing ? 1f : 1f + 0.25f * Mathf.Sin(Time.time * 2f * Mathf.PI * 2f);
                    c = DangerColor * k;
                    fp = 0.75f;
                    break;
                }
                case PistonPhase.Advance: c = DangerColor; fp = 0.9f; break;
                case PistonPhase.Dwell: c = DangerColor; fp = 1f; break;
                case PistonPhase.Retract:
                {
                    float t = machine.PhaseSteps > 0 ? Mathf.Clamp01((float)machine.StepInPhase / machine.PhaseSteps) : 1f;
                    c = Color.Lerp(DangerColor, NeutralColor, t);
                    fp = Mathf.Lerp(0.9f, 0.5f, t);
                    break;
                }
                default: c = NeutralColor; fp = 0.5f; break;
            }
            for (int i = 0; i < faceStrips.Length; i++)
            {
                Color ci = i < haltRimUntil.Length && Time.time < haltRimUntil[i] ? HaltColor : c;
                foreach (var r in faceStrips[i]) SetColour(r, ci, 1.2f);
            }
            foreach (var r in lamps) SetColour(r, c, 1.5f);
            if (footprint != null) SetColour(footprint, DangerColor * fp, 0.6f * fp);
        }

        void SetColour(Renderer r, Color c, float emission)
        {
            if (r == null) return;
            r.GetPropertyBlock(mpb);
            Color baseC = new Color(Mathf.Clamp01(c.r), Mathf.Clamp01(c.g), Mathf.Clamp01(c.b), 1f);
            mpb.SetColor("_BaseColor", baseC);
            mpb.SetColor("_Color", baseC);
            mpb.SetColor("_EmissionColor", c * emission);
            r.SetPropertyBlock(mpb);
        }

        // =====================================================================================================================
        // Gizmos (H09.P24)
        // =====================================================================================================================

        void OnDrawGizmos()
        {
            if (!drawGizmos) return;
            Gizmos.matrix = transform.localToWorldMatrix;
            Gizmos.color = new Color(1f, 0.3f, 0.3f, 0.8f);
            Gizmos.DrawWireCube(new Vector3(0f, 0.01f, 0f), new Vector3(laneWidth, 0.02f, gateLength));
            for (int i = 0; i < PistonCount; i++)
            {
                Vector3 c, h;
                IntrudedBoxLocal(i, Stroke, 0f, out c, out h);
                Gizmos.color = new Color(0.9f, 0.28f, 0.3f, 0.5f);
                Gizmos.DrawWireCube(c, h * 2f);
            }
            Gizmos.color = new Color(0.13f, 0.83f, 0.93f, 0.4f);
            Gizmos.DrawWireCube(new Vector3(0f, 1f, 0f), new Vector3(laneWidth + 2f * downWatchMargin, 2f, gateLength + 2f * downWatchMargin));
            if (variant == Variant.Ceiling)
            {
                // clearance references: crouch sweep top (1.52) and stand top (2.02) across the lane
                Gizmos.color = Color.green;
                float crouchSweep = designCrouchHeight + 0.02f + designStepOffset;
                Gizmos.DrawLine(new Vector3(-laneWidth * 0.5f, crouchSweep, 0f), new Vector3(laneWidth * 0.5f, crouchSweep, 0f));
                Gizmos.color = Color.yellow;
                float standTop = designStandHeight + 0.02f;
                Gizmos.DrawLine(new Vector3(-laneWidth * 0.5f, standTop, 0f), new Vector3(laneWidth * 0.5f, standTop, 0f));
            }
            if (lastProbeHalf != Vector3.zero)
            {
                Gizmos.matrix = Matrix4x4.TRS(lastProbeCenter, transform.rotation, Vector3.one);
                Gizmos.color = lastProbeBlocked ? Color.red : Color.yellow;
                Gizmos.DrawWireCube(Vector3.zero, lastProbeHalf * 2f);
            }
            Gizmos.matrix = Matrix4x4.identity;
        }
    }
}
