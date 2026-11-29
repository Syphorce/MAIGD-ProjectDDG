using System.Collections.Generic;
using UnityEngine;

namespace DeathDebt
{
    /// <summary>
    /// Builds the visible cannons of the active level from its saved <see cref="PlacedCannon"/> records, finds them
    /// by ID or family, and hides them again on restart. The records stay the single source of truth: Build always
    /// regenerates the scene objects from them.
    /// </summary>
    public class CannonRegistry : MonoBehaviour
    {
        public CannonProfile profile;
        public FirstPersonPlayerMotor player;
        public PlayerImpactReceiver receiver;
        public RestartController restart;

        readonly List<CannonMount> mounts = new List<CannonMount>();
        readonly HashSet<HazardDefinition> reportedMissing = new HashSet<HazardDefinition>();
        readonly HashSet<string> reportedDisabled = new HashSet<string>();

        public IReadOnlyList<CannonMount> Mounts => mounts;
        public bool HasAny => mounts.Count > 0;

        /// <summary>
        /// TNC-NPC-001 (opt-in): other bodies (living NPC controllers) a deploying cannon body can strike, in addition to the
        /// player. Null (default, every production scene) = the player only, exactly as before.
        /// </summary>
        public System.Func<IReadOnlyList<Collider>> ExtraImpactBodies { get; set; }
        /// <summary>TNC-NPC-001: receives a cannon-body impact on one of <see cref="ExtraImpactBodies"/> (same request the player gets).</summary>
        public System.Action<Collider, ImpactRequest> ExtraImpactHandler { get; set; }

        void OnEnable() { if (restart != null) restart.Restarted += ResetAll; }
        void OnDisable() { if (restart != null) restart.Restarted -= ResetAll; }

        /// <summary>Replaces the scene cannons with the level's records. A null level or no records leaves none (legacy wall emitters).</summary>
        public void Build(DeathDebtLevelDefinition level)
        {
            Clear();
            reportedMissing.Clear();
            reportedDisabled.Clear();
            if (level == null || level.cannons == null || profile == null) return;
            foreach (var rec in level.cannons)
            {
                if (rec == null) continue;
                var go = new GameObject($"Cannon_{rec.label}_{rec.cannonId}");
                go.transform.SetParent(transform, false);
                var m = go.AddComponent<CannonMount>();
                m.Configure(rec, profile, player, receiver);
                m.SetOwner(this);
                m.gameObject.SetActive(rec.enabled);
                mounts.Add(m);
            }
        }

        public void Clear()
        {
            foreach (var m in mounts) if (m != null) Destroy(m.gameObject);
            mounts.Clear();
        }

        public void ResetAll()
        {
            foreach (var m in mounts) if (m != null) m.ResetForRestart();
        }

        public void RetractAll()
        {
            foreach (var m in mounts) if (m != null && m.gameObject.activeSelf) m.BeginRetract();
        }

        /// <summary>
        /// The ENABLED placed cannon with this ID, or null. TNC-INTEG-003 D2: a disabled (inactive) cannon is skipped like in
        /// <see cref="PickRandom"/>; it never runs Update, so a shot bound to it would never deploy and its warning would extend forever.
        /// </summary>
        public CannonMount Find(string id)
        {
            if (string.IsNullOrEmpty(id)) return null;
            foreach (var m in mounts) if (m != null && m.gameObject.activeSelf && m.Record.cannonId == id) return m;
            return null;
        }

        /// <summary>True when a cannon with this ID exists in the level but is disabled (so <see cref="Find"/> skips it).</summary>
        public bool IsDisabled(string id)
        {
            if (string.IsNullOrEmpty(id)) return false;
            foreach (var m in mounts) if (m != null && !m.gameObject.activeSelf && m.Record.cannonId == id) return true;
            return false;
        }

        /// <summary>Logs once per cannon ID per <see cref="Build"/> that an emission is bound to a disabled cannon (a warning, not an error).</summary>
        public void ReportDisabledBindingOnce(string id)
        {
            if (string.IsNullOrEmpty(id) || !reportedDisabled.Add(id)) return;
            Debug.LogWarning($"[CannonRegistry] An emission is bound to cannon '{id}', which is disabled in this level; its shots are not fired.", this);
        }

        /// <summary>
        /// Uniform pick among the enabled cannons that fire <paramref name="def"/>: cannons of that very hazard; an
        /// ordinary hazard also uses cannons of its family, and a legacy cannon (no hazard) of its family.
        /// No player-distance exclusion of any kind.
        /// </summary>
        public CannonMount PickRandom(HazardDefinition def, System.Random rng)
        {
            int n = 0;
            foreach (var m in mounts) if (Eligible(m, def)) n++;
            if (n == 0)
            {
                if (reportedMissing.Add(def))
                    Debug.LogError($"[CannonRegistry] No enabled placed cannon fires '{def.name}' ({def.kind}); shots of it are not fired. Place a cannon whose Hazard is '{def.name}'.", this);
                return null;
            }
            int k = rng.Next(n);
            foreach (var m in mounts) if (Eligible(m, def) && k-- == 0) return m;
            return null;
        }

        /// <summary>Does this level have an enabled cannon that fires <paramref name="def"/>?</summary>
        public bool HasCannonFor(HazardDefinition def)
        {
            foreach (var m in mounts) if (Eligible(m, def)) return true;
            return false;
        }

        static bool Eligible(CannonMount m, HazardDefinition def)
        {
            if (m == null || !m.gameObject.activeSelf) return false;
            var rec = m.Record;
            if (rec.hazard == def) return true;
            // Compatibility: a plain Cube/HalfMoon/Cone hazard also fires from a placed cannon of its family
            // (a cannon hazard only from cannons of that hazard, or legacy cannons that name no hazard).
            return rec.Kind == def.kind && (!def.IsCannon || rec.hazard == null);
        }
    }
}
