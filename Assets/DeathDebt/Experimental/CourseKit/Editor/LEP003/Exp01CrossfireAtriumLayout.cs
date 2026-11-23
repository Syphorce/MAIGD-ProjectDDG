// TNC-LEP-003 S04 — EXP-01 Crossfire Atrium (M07 + H10 + Linear Cannon lane): the measured layout, module-local.
// Editor-only data for Exp01CrossfireAtriumBuilder. Every value is TEMP (not HCD approved). Source of the numbers:
// EXP-01 design package (README §3, Placement_Manifest_DRAFT.csv) + Rev 3.1 Gate 4 corrections + the offline geometry
// check in method\drafts\S04_EXP01\offline_geometry\ (arithmetic, not a Unity measurement).
using UnityEngine;

namespace DeathDebt.Experimental.CourseKit.Lep003Editor
{
    internal enum Exp01Part
    {
        Collision,      // BoxCollider only (no renderer)
        Visual,         // renderer only (no collider)
        Solid,          // renderer + BoxCollider
        PassThrough     // BoxCollider only + HazardPassThrough (blocks the player, never a shot)
    }

    internal struct Exp01Box
    {
        public string id;
        public Vector3 min, max;
        public Exp01Part part;
        public string material;
        public string note;

        public Vector3 Center { get { return (min + max) * 0.5f; } }
        public Vector3 Size { get { return max - min; } }

        public Exp01Box(string id, Vector3 min, Vector3 max, Exp01Part part, string material, string note)
        {
            this.id = id; this.min = min; this.max = max; this.part = part; this.material = material; this.note = note;
        }
    }

    /// <summary>
    /// M07 Crossfire Atrium layout (module-local metres: origin = entry socket centre at floor level, +Z = travel, +X = right).
    /// Rev 3.1 corrections against the S01 draft:
    /// <list type="bullet">
    /// <item>Back wall moved to z ∈ [0, 0.25] (was centred on z = −0.125, i.e. 0.25 m over the permanent entry pad z ∈ [−4, 0]).</item>
    /// <item>Walls, bay walls and grille 3.5 m (were 3.0 / 2.2): from the 1.5 m baffle top a Movement_V2 jump reaches
    ///       1.5 + 1.4 + 0.3 = 3.2 m, so 3.0 m walls could be mounted.</item>
    /// <item>Bay window (pass-through grille) z ∈ [6, 13] (draft 8–16); solid wall stub z ∈ [13, 16.25]. The exit landing,
    ///       exit doorway and exit corridor are out of the cannon's reach, so no shot can head for the exit doorway.</item>
    /// <item>Rev B (S05 swept-box finding): pylon P1 moved D1 → C1 (x ∈ [−6.5, −4], z ∈ [7, 9], filler to the wall) and the
    ///       window opened down to z 6. With P1 on D1 in front of a z 8–13 window, the real 0.59 m projectile box could reach
    ///       only 1.1 % of the standable grid from both barrels; Rev B gives 32.7 % (43.4 % from at least one barrel).</item>
    /// <item>Pylons 3.5 m (Rev A 2.0 m): with P1 on C1 the pylon is 5.15 m from the baffle top, inside a sprint jump from it.</item>
    /// <item>Exit corridor (3 m wide, 3.5 m walls) from the exit doorway to the permanent exit apron at z = 40.</item>
    /// <item>One continuous floor collider for room + corridor (H10 tiles are visual-only in the module: no tile seams).</item>
    /// </list>
    /// </summary>
    internal static class Exp01Layout
    {
        public const string ExperimentId = "EXP-01";
        public const string ModuleId = "M07";
        public const string ModuleName = "M07_CrossfireAtrium";
        public const string DisplayName = "Crossfire Atrium";   // integrator: short, so SelectionId = EXP-01_CrossfireAtrium_<Kind> (was the long title)
        public const string Version = "0.1.0-draft";
        public const string LaneId = "EXP01.LANE.C1";

        public const float WallHeight = 3.5f;          // TEMP (see class notes)
        public const float CoverHeight = 3.5f;         // pylons = wall height: > baffle-top reach 3.2 m (P1 is 5.15 m from the baffle)
        public const float BaffleHeight = 1.5f;        // eye 1.65 m sees over it at the entry
        public const float GridZ0 = 3f, GridZ1 = 13f;  // H10 grid 6 × 5 tiles of 2 m, x ∈ [−6, 6]
        public const float WindowZ0 = 6f, WindowZ1 = 13f;   // Rev B: opened down from 8
        public const float CorridorEndZ = 40f;         // module frame end = exit apron start (world z 58)

        // Linear Cannon lane (owned here: placement and firing lane; the cannon lane owns the cannon itself).
        public static readonly Vector3 Mount = new Vector3(-10.5f, 0f, 14f);   // M07.MNT.C1, floor level
        // Rest yaw only (0° = +Z). Rev B fan through the window is 104.04°–153.43° (bisector 128.7°); 125° is no longer the
        // bisector and is kept on purpose: S05's aim pivot turns to the player before every shot, so the rest yaw changes neither
        // reach nor cover; 125° stays inside the fan, between the grid centre (119.7°) and the bisector, and keeping it avoids
        // re-issuing the S05 placement and manifests.
        public const float MountYaw = 125f;
        public const float FanYawMin = 104.04f, FanYawMax = 153.43f;
        public const float MuzzleHeight = 0.775f, MuzzleHeightMin = 0.6f, MuzzleHeightMax = 1.2f, MuzzleRadius = 0.45f;   // 0.775 = production / S05 PBX-06 muzzle
        public const float MaxFlight = 21.9f;          // 21.45 m from the mount axis + 0.45 muzzle disc (offline, Rev B)
        public const float BarrelSide = 0.323f, BarrelForward = 0.689f;   // S05 PBX-06 (= production gunpoints), measured at build time
        public const float GeometryHalf = 0.295f, HitDistance = 0.625f;   // Hazard sweep half (0.275 + skin 0.02); 0.275 + capsule 0.35

        public static readonly string[] BlockedCells = { "C1", "E3" };
        /// <summary>Every capsule-centre position of these cells is shadowed from every muzzle sample (offline, 0.25 m grid,
        /// muzzle disc r 0.45 m, 0.05 m cover margin), and the swept projectile box from both real barrels never reaches them.
        /// Checked again in Unity by EXP01_06.</summary>
        public static readonly string[] ProtectedCells = { "A3", "B2", "E4", "E5", "E6" };

        /// <summary>README "standard route": right of the baffle, up column 5, exit. Index 3 = staging point on the entry landing.</summary>
        public static readonly Vector3[] StandardRoute =
        {
            new Vector3(0f, 0f, -1f), new Vector3(0f, 0f, 0.9f), new Vector3(4.75f, 0f, 0.9f), new Vector3(4.75f, 0f, 2.6f),
            new Vector3(3f, 0f, 4f), new Vector3(3f, 0f, 12f), new Vector3(3f, 0f, 14.5f), new Vector3(0f, 0f, 15f),
            new Vector3(0f, 0f, 16.5f), new Vector3(0f, 0f, 18.5f)
        };

        /// <summary>Protected cover route (Rev B): round the baffle's east end, along the diagonal shadow of P1, one hop across
        /// the fire band (segment 4 → 5: 3.89 m, 3.79 m outside the thin-ray shadow, 2.79 m swept-box reachable), then the
        /// shadow of P2 to the exit. 29.1 m in total. Index 3 = staging point on the entry landing.</summary>
        public static readonly Vector3[] CoverRoute =
        {
            new Vector3(0f, 0f, -1f), new Vector3(0f, 0f, 0.9f), new Vector3(3.4f, 0f, 0.9f), new Vector3(3.4f, 0f, 2.2f),
            new Vector3(-2.75f, 0f, 7.75f), new Vector3(0f, 0f, 10.5f), new Vector3(1.5f, 0f, 10.5f), new Vector3(1.5f, 0f, 14.5f),
            new Vector3(0f, 0f, 15.5f), new Vector3(0f, 0f, 16.5f), new Vector3(0f, 0f, 18.5f)
        };
        public const int CoverRouteExposedSegment = 4;
        /// <summary>Cell whose centre both barrels reach with the swept box (control: the window really fires into the room).</summary>
        public const string ExposedControlCell = "C4";
        /// <summary>Swept-box reach (both barrels) over the standable grid: offline 32.7 %; the build and EXP01_06 accept [25 %, 42 %].</summary>
        public const float ReachMin = 0.25f, ReachMax = 0.42f;
        public const int StagingIndex = 3;

        // Anchors (world) and observer.
        public static readonly Vector3 ObserverWorld = new Vector3(7f, 9f, 13f);
        public static readonly Vector3 ObserverLookAtWorld = new Vector3(-2f, 0f, 27f);
        public static readonly Vector3 SoloObserverWorld = new Vector3(7f, 3.5f, 20f);        // LAB.CAM.SoloClose (design 04 §4.4)
        public static readonly Vector3 SoloObserverLookAtWorld = new Vector3(0f, 1f, 24f);

        static Vector3 V(float x, float y, float z) { return new Vector3(x, y, z); }

        /// <summary>Module geometry (module-local AABBs). Material keys: Floor, GridBase, Structure, Cover, Grille.</summary>
        public static readonly Exp01Box[] Boxes =
        {
            // floor: one continuous collider (room + corridor) + visual-only slabs
            new Exp01Box("M07.FLOOR.Collision", V(-6.75f, -0.2f, 0f), V(6.75f, 0f, CorridorEndZ), Exp01Part.Collision, null,
                         "single walkable collider, top y 0 (no internal seams; H10 tiles are visual-only here)"),
            new Exp01Box("M07.P01.EntryLanding", V(-6.75f, -0.2f, 0f), V(6.75f, 0f, GridZ0), Exp01Part.Visual, "Floor", "entry landing (safe, no tiles)"),
            new Exp01Box("M07.P02.GridBase", V(-6.75f, -0.22f, GridZ0), V(6.75f, -0.02f, GridZ1), Exp01Part.Visual, "GridBase",
                         "visual under the H10 tiles, 2 cm low so the tile slabs (top 0) never z-fight"),
            new Exp01Box("M07.P03.ExitLanding", V(-6.75f, -0.2f, GridZ1), V(6.75f, 0f, 16.25f), Exp01Part.Visual, "Floor", "exit landing (safe)"),
            new Exp01Box("M07.P04.ExitCorridor", V(-1.75f, -0.2f, 16.25f), V(1.75f, 0f, CorridorEndZ), Exp01Part.Visual, "Floor",
                         "exit corridor floor to the exit apron"),

            // walls 3.5 m (back wall entirely at z >= 0: no overlap with the permanent entry pad)
            new Exp01Box("M07.W.Back.W", V(-6.75f, 0f, 0f), V(-1.5f, WallHeight, 0.25f), Exp01Part.Solid, "Structure", "back wall, entry doorway x[-1.5,1.5]"),
            new Exp01Box("M07.W.Back.E", V(1.5f, 0f, 0f), V(6.75f, WallHeight, 0.25f), Exp01Part.Solid, "Structure", "back wall"),
            new Exp01Box("M07.W.Left.S", V(-6.75f, 0f, 0.25f), V(-6.5f, WallHeight, WindowZ0), Exp01Part.Solid, "Structure", "left wall below the bay window"),
            new Exp01Box("M07.W.Left.N", V(-6.75f, 0f, WindowZ1), V(-6.5f, WallHeight, 16.25f), Exp01Part.Solid, "Structure",
                         "left wall stub above the bay window: keeps the exit landing out of the cannon's reach"),
            new Exp01Box("M07.W.Right", V(6.5f, 0f, 0.25f), V(6.75f, WallHeight, 16.25f), Exp01Part.Solid, "Structure", "right wall"),
            new Exp01Box("M07.W.Front.W", V(-6.5f, 0f, 16f), V(-1.5f, WallHeight, 16.25f), Exp01Part.Solid, "Structure", "front wall, exit doorway x[-1.5,1.5]"),
            new Exp01Box("M07.W.Front.E", V(1.5f, 0f, 16f), V(6.5f, WallHeight, 16.25f), Exp01Part.Solid, "Structure", "front wall"),
            new Exp01Box("M07.W.Corridor.W", V(-1.75f, 0f, 16.25f), V(-1.5f, WallHeight, CorridorEndZ), Exp01Part.Solid, "Structure", "exit corridor wall"),
            new Exp01Box("M07.W.Corridor.E", V(1.5f, 0f, 16.25f), V(1.75f, WallHeight, CorridorEndZ), Exp01Part.Solid, "Structure", "exit corridor wall"),

            // cover (solid, vertical faces, Default layer)
            new Exp01Box("M07.COV.BAF", V(-3f, 0f, 1.65f), V(3f, BaffleHeight, 1.95f), Exp01Part.Solid, "Cover",
                         "entry baffle 1.5 m: blocks every muzzle line through the entry doorway; side gaps 3.5 m"),
            new Exp01Box("M07.COV.P1", V(-6.5f, 0f, 7f), V(-4f, CoverHeight, 9f), Exp01Part.Solid, "Cover", "cover pylon P1, cell C1 (+0.5 m filler to the wall), 3.5 m (Rev B)"),
            new Exp01Box("M07.COV.P2", V(-2f, 0f, 11f), V(0f, CoverHeight, 13f), Exp01Part.Solid, "Cover", "cover pylon P2, cell E3, 3.5 m (Rev B)"),

            // cannon bay (unreachable): floor + walls; window = pass-through grille
            new Exp01Box("M07.BAY.Floor", V(-11.75f, -0.2f, 5.5f), V(-6.75f, 0f, 16.25f), Exp01Part.Solid, "Floor", "cannon bay floor (unreachable)"),
            new Exp01Box("M07.BAY.W.West", V(-11.75f, 0f, 5.5f), V(-11.5f, WallHeight, 16.25f), Exp01Part.Solid, "Structure", "cannon bay wall"),
            new Exp01Box("M07.BAY.W.North", V(-11.5f, 0f, 16f), V(-6.75f, WallHeight, 16.25f), Exp01Part.Solid, "Structure", "cannon bay wall (stops lines toward +Z)"),
            new Exp01Box("M07.BAY.W.South", V(-11.5f, 0f, 5.5f), V(-6.75f, WallHeight, 5.75f), Exp01Part.Solid, "Structure", "cannon bay wall"),
            new Exp01Box("M07.BAY.Grille", V(-6.75f, 0f, WindowZ0), V(-6.5f, WallHeight, WindowZ1), Exp01Part.PassThrough, null,
                         "bay window: blocks the player (3.5 m), never a shot (HazardPassThrough); visual bars have no colliders"),
        };

        // Course pieces (module-local).
        // CP.01 gate: the whole room width, z 0–2.0 (2.0 m deep along travel; with the 0.7 m capsule a 2.7 m span > the
        // 6.5 m/s × 0.333 s = 2.17 m worst frame step, QA S04/S05). Every entry passes the 3 m doorway at z 0–0.25 into it.
        public static readonly Vector3 CheckpointPos = new Vector3(0f, 0f, 1.0f);
        public static readonly Vector3 CheckpointTriggerSize = new Vector3(13f, 2.5f, 2.0f);
        public const float CheckpointMinDepth = 2.0f;
        public static readonly Vector3 RespawnPos = new Vector3(0f, 0f, 0.9f);      // behind the baffle: cannon-shadowed, no tiles
        // No CourseStartZone (D-LAB-06 default "start-finish pads, race clock optional"; same as EXP-02): a start zone would start
        // the 3 s dwell + 5 s countdown movement lock, and CP.01's respawn would sit inside it. The finish zone stays as a practice
        // exit marker (outside a race CourseRun only counts the entry and shows a toast; no result, no lock).
        public static readonly Vector3 FinishZonePos = new Vector3(0f, 0f, 18f);
        public static readonly Vector3 FinishZoneSize = new Vector3(3f, 2.5f, 2f); // z 17–19 in the exit corridor
        public static readonly Vector3 FallZonePos = new Vector3(0f, -3f, 20f);
        public static readonly Vector3 FallZoneSize = new Vector3(30f, 1f, 40f);   // module frame footprint, y −3.5…−2.5

        public static readonly Vector3 EntrySocket = Vector3.zero;
        public static readonly Vector3 ExitSocket = new Vector3(0f, 0f, CorridorEndZ);   // lands on the exit apron
        public static readonly Vector3 ExitDoor = new Vector3(0f, 0f, 16.125f);

        // CourseModule bounds (world, at the bay placement): x[-11.75, 6.75] y[-0.22, 3.5] z[18, 58].
        public static readonly Vector3 BoundsCenterWorld = new Vector3(-2.5f, 1.64f, 38f);
        public static readonly Vector3 BoundsSize = new Vector3(18.5f, 3.72f, 40f);

        // ---- H10 Hazard Solo fixture (world): flat 12 × 12 m deck at LAB.SOLO.Origin (design 04 §4.2) ----
        public static readonly Vector3 SoloGridOrigin = new Vector3(0f, 0f, 19f);   // grid z 19–29, 1 m deck margins
        public static readonly Exp01Box[] SoloBoxes =
        {
            new Exp01Box("H10.SOLO.Deck.Collision", V(-6f, -0.2f, 18f), V(6f, 0f, 30f), Exp01Part.Collision, null, "12 × 12 m deck, one collider, top y 0"),
            new Exp01Box("H10.SOLO.Deck.South", V(-6f, -0.2f, 18f), V(6f, 0f, 19f), Exp01Part.Visual, "Floor", "deck margin (entry side)"),
            new Exp01Box("H10.SOLO.Deck.Base", V(-6f, -0.22f, 19f), V(6f, -0.02f, 29f), Exp01Part.Visual, "GridBase", "visual under the tiles"),
            new Exp01Box("H10.SOLO.Deck.North", V(-6f, -0.2f, 29f), V(6f, 0f, 30f), Exp01Part.Visual, "Floor", "deck margin (far side)"),
            new Exp01Box("H10.SOLO.Rail.East", V(6f, 0f, 18f), V(6.2f, 2f, 30.2f), Exp01Part.Solid, "Structure", "2.0 m rail: no jump off the deck"),
            new Exp01Box("H10.SOLO.Rail.West", V(-6.2f, 0f, 18f), V(-6f, 2f, 30.2f), Exp01Part.Solid, "Structure", "2.0 m rail"),
            new Exp01Box("H10.SOLO.Rail.North", V(-6f, 0f, 30f), V(6f, 2f, 30.2f), Exp01Part.Solid, "Structure", "2.0 m rail"),
            new Exp01Box("H10.SOLO.Rail.SouthE", V(4.25f, 0f, 17.8f), V(6f, 2f, 18f), Exp01Part.Solid, "Structure", "closes the deck edge beside the entry pad"),
            new Exp01Box("H10.SOLO.Rail.SouthW", V(-6f, 0f, 17.8f), V(-4.25f, 2f, 18f), Exp01Part.Solid, "Structure", "closes the deck edge beside the entry pad"),
        };
    }
}
