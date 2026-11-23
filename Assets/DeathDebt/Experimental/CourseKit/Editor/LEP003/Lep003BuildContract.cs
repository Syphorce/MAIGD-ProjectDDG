// TNC-LEP-003 S04/S05 — builder contract shared by the orchestrator's bay builder and the per-experiment builders.
// Editor-only. Owned by the Unity integrator (orchestrator); experiment builders implement ILep003ExperimentBuilder
// and MUST NOT change this file. All values TEMP unless an HCD decision says otherwise.
using System.Collections.Generic;
using System.Text;
using DeathDebt.Experimental.CourseKit;
using UnityEngine;

namespace DeathDebt.Experimental.CourseKit.Lep003Editor
{
    /// <summary>Fixed bay frame from design 04 §4 (world axes, floor top y = 0, bay origin (0,0,18), module +Z = world +Z).</summary>
    public static class Lep003Bay
    {
        public static readonly Vector3 Origin = new Vector3(0f, 0f, 18f);           // O_bay = module-local origin (entry socket centre, floor level)
        public static readonly Vector3 TransitAnchor = new Vector3(0f, 0f, 15f);    // LAB.ANCHOR.BayTransit (S5) — framework-owned
        public static readonly Vector3 EntryAnchor = new Vector3(0f, 0f, 17f);      // LAB.ANCHOR.BayEntry (S9 for Module Solo / Composition)
        public static readonly Vector3 SoloOrigin = new Vector3(0f, 0f, 24f);       // LAB.SOLO.Origin (hazard solo fixture centre)
        public static readonly Vector3 SoloStand = new Vector3(0f, 0f, 18.5f);      // LAB.ANCHOR.SoloStand (S9 for Hazard Solo)
        // Module frame (module-local): x ∈ [-15, 15], z ∈ [0, 40], y ∈ [-6, 10]. Exceeding it is an HCD escalation.
        public static readonly Bounds ModuleFrameLocal = new Bounds(new Vector3(0f, 2f, 20f), new Vector3(30f, 16f, 40f));
        // Permanent shell (framework-owned, always present): entry pad x[-4,4] z[14,18] top 0 with 1.2 m rails
        // (south + outer sides); exit apron x[-15,15] z[58,62] top 0; catch deck x[-16,16] z[14,62] top -6.
        public const float CatchDeckTop = -6f;
        public static Vector3 ToWorld(Vector3 moduleLocal) => Origin + moduleLocal;
    }

    public enum Lep003PackageKind { HazardSolo, ModuleSolo, Composition }

    /// <summary>
    /// Decoupling hooks between parallel lanes (set from [InitializeOnLoad] static constructors of the implementing lane).
    /// EXP-01's builder calls <see cref="PlaceLinearCannon"/> when it is non-null; otherwise it places a clearly labelled
    /// placeholder block (no gameplay) and adds a ctx.Warnings entry — EXP-01 is never "complete" without the real cannon (B-7).
    /// </summary>
    public static class Lep003Hooks
    {
        /// <summary>(ctx, module-local mount position at floor level, yaw in degrees (0 = fires toward +Z), lane id) →
        /// the cannon root it created under ctx.Hazards. The implementation owns its visuals, scheduling and hit routing
        /// (exactly one health effect per projectile hit; no second policy path).</summary>
        public static System.Func<Lep003BuildContext, Vector3, float, string, GameObject> PlaceLinearCannon;
    }

    /// <summary>
    /// One selectable package. The framework creates, BEFORE calling the builder:
    ///  PackageRoot (active, carries CourseHazardLabHost with selectionId/mode/anchors/profile filled in)
    ///   ├─ Content      (active GameObject but listed in host.packageRoots; the framework deactivates it after the build)
    ///   │   ├─ Course   (module instance + checkpoints / fall zones / start / finish go here; run.pieceRoots = [Course])
    ///   │   └─ Hazards  (hazard pieces go here; host.hazardRoots = [Hazards])
    ///   ├─ Run          (inactive CourseRun, externally owned; null for HazardSolo unless RequestRun is set)
    ///   ├─ StartAnchor  (builder sets its pose; S9 start)
    ///   └─ ObserverAnchor (builder sets its pose; Fixed observer view)
    /// After the builder returns, the framework: fills run.checkpoints from Course (sorted by CourseCheckpoint.order)
    /// unless the builder set them, validates anchors (capsule clear 2.0/0.35, ground ≤ 0.1 m), writes the manifest,
    /// then deactivates Content.
    /// </summary>
    public sealed class Lep003BuildContext
    {
        public string ExperimentId;          // "EXP-01"
        public string SelectionId;           // e.g. "EXP-01_CrossfireAtrium_Composition"
        public string Version = "0.1.0-draft";
        public Lep003PackageKind Kind;
        public Transform PackageRoot, Content, Course, Hazards, StartAnchor, ObserverAnchor;
        public CourseRun Run;                // null for HazardSolo
        public CourseActor Actor;            // the lab player's CourseActor (for references only; do not modify)
        public CourseRuleset Ruleset;        // the lab ruleset (Medium = TEMP 10 HP, Light = push only)
        public string PrefabFolder;          // Assets/DeathDebt/Experimental/CourseKit/Prefabs/LEP003
        public float DefeatAutoResetSeconds = 3f;          // Composition only (B-5), TEMP
        public readonly StringBuilder Manifest = new StringBuilder();   // one line per placed object: id, world pos, size, notes
        public readonly List<string> Warnings = new List<string>();     // anything QA / the HCD must see

        /// <summary>Place an object by module-local position/yaw (design 04 mapping rule).</summary>
        public void PlaceLocal(Transform t, Vector3 moduleLocal, float yawDeg)
        {
            t.position = Lep003Bay.ToWorld(moduleLocal);
            t.rotation = Quaternion.Euler(0f, yawDeg, 0f);
        }
        public void Note(string line) { Manifest.AppendLine(line); }
    }

    /// <summary>
    /// Implemented once per experiment (EXP-01 M07 + H10 + cannon, EXP-02 M08 + H09, EXP-03 M09 + H15).
    /// Every method must be idempotent with respect to the objects it is given (the framework rebuilds from scratch),
    /// must create geometry on layer Default, must not touch any object outside the context it is handed, and must not
    /// load or reference assets outside Assets/DeathDebt (except the lab's own Movement_V2 / ruleset references given
    /// by the context) unless the HCD asset gate has listed them.
    /// </summary>
    public interface ILep003ExperimentBuilder
    {
        string ExperimentId { get; }         // "EXP-0N"
        string ModuleId { get; }             // "M07" / "M08" / "M09"
        string DisplayName { get; }

        /// <summary>Build (or rebuild) the hazard-free module prefab at PrefabFolder/&lt;ModuleId&gt;_&lt;Name&gt;.prefab and return it.
        /// Root carries CourseModule (moduleId, entry/exit sockets, requiredAbilities that match the real minimum route,
        /// boundsCenter/Size, designNotes, hcdApproval = "PENDING"). Checkpoints, respawn points and fall zones belong in the prefab.</summary>
        GameObject BuildModulePrefab(string prefabFolder, StringBuilder log);

        /// <summary>Hazard Solo: the experiment's hazard + its solo fixture around Lep003Bay.SoloOrigin, no module, ctx.Run == null.</summary>
        void BuildHazardSolo(Lep003BuildContext ctx);

        /// <summary>Module Solo: one instance of the module prefab under ctx.Course at Lep003Bay.Origin; no hazards.</summary>
        void BuildModuleSolo(Lep003BuildContext ctx, GameObject modulePrefab);

        /// <summary>Composition: module prefab instance under ctx.Course + configured hazards under ctx.Hazards.</summary>
        void BuildComposition(Lep003BuildContext ctx, GameObject modulePrefab);
    }
}
