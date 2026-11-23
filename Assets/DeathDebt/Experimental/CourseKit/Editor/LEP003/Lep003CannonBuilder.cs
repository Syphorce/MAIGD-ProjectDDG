// TNC-LEP-003 S05 — EXP-01 Linear Cannon placement (implements Lep003Hooks.PlaceLinearCannon). Editor-only.
// Lives in the contract's Editor assembly (DeathDebt.Experimental.CourseKit.Lep003.Editor). All values TEMP.
using System.Globalization;
using DeathDebt.Experimental.CourseKit.Hazards;
using UnityEditor;
using UnityEngine;
using UnityEngine.ProBuilder;

namespace DeathDebt.Experimental.CourseKit.Lep003Editor
{
    /// <summary>
    /// Registers <see cref="Lep003Hooks.PlaceLinearCannon"/> on domain load. The hook creates one <see cref="Lep003LinearCannon"/> under
    /// ctx.Hazards (so the package's <c>CourseHazardLabHost</c> drives it) with a PBX-06 ProBuilder housing (twin barrels, muzzles at the
    /// production height 0.775 m and ±0.323 m spacing), the production <c>CannonCubeHazard</c> definition (read only), and — when the
    /// package already has one — the H10 floor it phase-locks to. No production asset, prefab or scene outside the context is touched;
    /// the third-party <c>Sci-fi turrets</c> model is not used.
    /// </summary>
    [InitializeOnLoad]
    public static class Lep003CannonBuilder
    {
        public const string HazardPath = "Assets/DeathDebt/Settings/CannonHazards/CannonCubeHazard.asset";   // GUID a95cf45a65e911845813d179ced29e51
        public const string HousingMaterialPath = "Assets/DeathDebt/Experimental/CourseKit/Prefabs/LEP003/LEP003_Shell.mat";
        public const string AccentMaterialPath = "Assets/DeathDebt/Experimental/EnvStaging/Materials/ENV01_DangerEdge_Unlit.mat";

        // PBX-06 housing dimensions (m, mount-local; +Z = firing direction at yaw 0). TEMP.
        public static readonly Vector3 PlinthSize = new Vector3(1.2f, 0.3f, 1.2f);
        public static readonly Vector3 PivotLocal = new Vector3(0f, 0.472f, 0.069f);            // = Canon_lvl_3 barrel pivot
        public static readonly Vector3 HousingSize = new Vector3(0.95f, 0.42f, 0.7f);
        public static readonly Vector3 HousingCentreInPivot = new Vector3(0f, 0.30f, -0.05f);
        public const float MuzzleSide = 0.323f;                                                 // = gunpoint_L/R x
        public const float MuzzleUp = 0.303f;                                                   // pivot-local → 0.775 m above the mount
        public const float BarrelRadius = 0.085f, BarrelLength = 0.6f;
        public const float MuzzleForward = 0.62f;                                               // barrel tip (production gunpoint z 0.02; +0.6 m)

        static Lep003CannonBuilder() { Lep003Hooks.PlaceLinearCannon = Place; }

        /// <summary>Hook implementation: (ctx, module-local mount at floor level, yaw (0 = fires toward +Z), lane id) → cannon root.</summary>
        public static GameObject Place(Lep003BuildContext ctx, Vector3 moduleLocal, float yawDeg, string laneId)
        {
            if (ctx == null || ctx.Hazards == null) { Debug.LogError("[LEP003 S05] PlaceLinearCannon: context or ctx.Hazards missing"); return null; }
            if (string.IsNullOrEmpty(laneId)) laneId = "C1";
            string name = "LEP003_LinearCannon_" + laneId;
            var old = ctx.Hazards.Find(name);
            if (old != null) Object.DestroyImmediate(old.gameObject);   // idempotent rebuild

            var root = new GameObject(name);
            root.layer = 0;
            root.transform.SetParent(ctx.Hazards, false);
            ctx.PlaceLocal(root.transform, moduleLocal, yawDeg);

            var cannon = root.AddComponent<Lep003LinearCannon>();
            cannon.pieceId = (string.IsNullOrEmpty(ctx.ExperimentId) ? "EXP-01" : ctx.ExperimentId) + ".CANNON." + laneId;
            cannon.hazard = AssetDatabase.LoadAssetAtPath<HazardDefinition>(HazardPath);
            if (cannon.hazard == null) ctx.Warnings.Add("S05 cannon: production hazard not found at " + HazardPath + " — the cannon will refuse to fire");

            BuildHousing(root.transform, cannon);

            // Phase lock: the package's H10 floor if it already exists (otherwise the cannon finds it under its parent at runtime).
            cannon.pulseFloor = ctx.Hazards.GetComponentInChildren<PulseFloorPiece>(true);
            cannon.phaseLock = true;
            // Zone gate (EXP01.C08): an explicit module-origin frame (Lep003Bay.Origin, module +Z = world +Z), independent of whether the
            // module instance exists yet. Zone = README M07.P12 X −6..6, Z 3..13 (module-local). The EXP-01 builder may override these fields.
            var zf = new GameObject("ZoneFrame (module origin)").transform;
            zf.SetParent(root.transform, false);
            ctx.PlaceLocal(zf, Vector3.zero, 0f);
            cannon.zoneFrame = zf;
            cannon.zoneCenter = new Vector3(0f, 1.25f, 8f);
            cannon.zoneSize = new Vector3(12f, 2.5f, 10f);
            cannon.zoneGate = ctx.Kind == Lep003PackageKind.Composition;

            if (ctx.Kind != Lep003PackageKind.Composition)
                ctx.Warnings.Add("S05 cannon placed in a " + ctx.Kind + " package: EXP-01 README §7.4 C-6 says no cannon in Hazard Solo / Module Solo");
            ctx.Warnings.Add("S05 cannon TEMP values: speed " + F(cannon.projectileSpeed) + " m/s, warning " + F(cannon.WarningSeconds) +
                             " s (definition), flight budget " + F(cannon.FlightBudgetSeconds) + " s, beat offset " + F(cannon.beatOffsetSeconds) +
                             " s, cooldown " + F(cannon.cooldownSeconds) + " s, first delay " + F(cannon.firstDelaySeconds) + " s; damage = the lab's " +
                             "Health/resolver for CannonCubeHazard (20 HP); zone gate " + (cannon.zoneGate ? "ON (module X −6..6, Z 3..13)" : "OFF"));
            ctx.Note(string.Format(CultureInfo.InvariantCulture,
                "{0} | Lep003LinearCannon | world ({1:0.###},{2:0.###},{3:0.###}) yaw {4:0.#} | plinth {5}x{6}x{7} m, muzzles ±{8} m at {9:0.###} m | " +
                "hazard CannonCubeHazard a95cf45a65e911845813d179ced29e51 | phaseLock {10} floor {11} | TEMP",
                cannon.pieceId, root.transform.position.x, root.transform.position.y, root.transform.position.z, yawDeg,
                PlinthSize.x, PlinthSize.y, PlinthSize.z, MuzzleSide, PivotLocal.y + MuzzleUp,
                cannon.phaseLock, cannon.pulseFloor != null ? cannon.pulseFloor.name : "(resolved at runtime)"));
            return root;
        }

        static string F(float v) { return v.ToString("0.##", CultureInfo.InvariantCulture); }

        /// <summary>PBX-06 cannon housing from ProBuilder shapes + one solid box collider on the root. Returns nothing; wires the cannon.</summary>
        static void BuildHousing(Transform root, Lep003LinearCannon cannon)
        {
            var shell = AssetDatabase.LoadAssetAtPath<Material>(HousingMaterialPath);
            var accent = AssetDatabase.LoadAssetAtPath<Material>(AccentMaterialPath);

            var visual = new GameObject("Visual (PBX-06 ProBuilder, TEMP)").transform;
            visual.SetParent(root, false);

            var plinth = ShapeGenerator.GenerateCube(PivotLocation.Center, PlinthSize);
            Setup(plinth, "Plinth", visual, new Vector3(0f, PlinthSize.y * 0.5f, 0f), Quaternion.identity, shell);

            var ring = ShapeGenerator.GenerateCylinder(PivotLocation.Center, 16, 0.32f, 0.12f, 0);
            Setup(ring, "YawRing (amber trim)", visual, new Vector3(0f, PlinthSize.y + 0.06f, 0f), Quaternion.identity, accent != null ? accent : shell);

            var pivot = new GameObject("AimPivot").transform;
            pivot.SetParent(root, false);
            pivot.localPosition = PivotLocal;
            pivot.localRotation = Quaternion.identity;

            var housing = ShapeGenerator.GenerateCube(PivotLocation.Center, HousingSize);
            Setup(housing, "Housing", pivot, HousingCentreInPivot, Quaternion.identity, shell);

            var muzzles = new Transform[2];
            for (int i = 0; i < 2; i++)
            {
                float x = i == 0 ? -MuzzleSide : MuzzleSide;
                var barrel = ShapeGenerator.GenerateCylinder(PivotLocation.Center, 12, BarrelRadius, BarrelLength, 0);
                // ProBuilder cylinders run along +Y: tip them onto +Z.
                Setup(barrel, i == 0 ? "Barrel_L" : "Barrel_R", pivot, new Vector3(x, MuzzleUp, MuzzleForward - BarrelLength * 0.5f), Quaternion.Euler(90f, 0f, 0f), shell);
                var m = new GameObject(i == 0 ? "Muzzle_L" : "Muzzle_R").transform;
                m.SetParent(pivot, false);
                m.localPosition = new Vector3(x, MuzzleUp, MuzzleForward);
                m.localRotation = Quaternion.identity;
                muzzles[i] = m;
            }

            var cue = new GameObject("CuePoint").transform;
            cue.SetParent(root, false);
            cue.localPosition = new Vector3(0f, 0f, 0.9f);   // production plate lies on the floor just in front of the mount

            // One solid collider (Default layer): the cannon is not ghost geometry; its own shots ignore it (launcher root).
            var box = root.gameObject.AddComponent<BoxCollider>();
            box.center = new Vector3(0f, 0.55f, 0.15f);
            box.size = new Vector3(1.2f, 1.1f, 1.5f);

            cannon.aimPivot = pivot;
            cannon.muzzles = muzzles;
            cannon.cuePoint = cue;
        }

        static void Setup(ProBuilderMesh pb, string name, Transform parent, Vector3 localPos, Quaternion localRot, Material mat)
        {
            var go = pb.gameObject;
            go.name = name;
            go.layer = 0;
            go.transform.SetParent(parent, false);
            go.transform.localPosition = localPos;
            go.transform.localRotation = localRot;
            var r = go.GetComponent<MeshRenderer>();
            if (r != null && mat != null) r.sharedMaterial = mat;
            // Visual only: no collider on the parts (the root box is the collider).
            foreach (var c in go.GetComponents<Collider>()) Object.DestroyImmediate(c);
        }
    }
}
