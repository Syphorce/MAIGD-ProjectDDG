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
        readonly HashSet<HazardKind> reportedMissing = new HashSet<HazardKind>();

        public IReadOnlyList<CannonMount> Mounts => mounts;
        public bool HasAny => mounts.Count > 0;

        void OnEnable() { if (restart != null) restart.Restarted += ResetAll; }
        void OnDisable() { if (restart != null) restart.Restarted -= ResetAll; }

        /// <summary>Replaces the scene cannons with the level's records. A null level or no records leaves none (legacy wall emitters).</summary>
        public void Build(DeathDebtLevelDefinition level)
        {
            Clear();
            reportedMissing.Clear();
            if (level == null || level.cannons == null || profile == null) return;
            foreach (var rec in level.cannons)
            {
                if (rec == null) continue;
                var go = new GameObject($"Cannon_{rec.label}_{rec.cannonId}");
                go.transform.SetParent(transform, false);
                var m = go.AddComponent<CannonMount>();
                m.Configure(rec, profile, player, receiver);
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

        public CannonMount Find(string id)
        {
            if (string.IsNullOrEmpty(id)) return null;
            foreach (var m in mounts) if (m != null && m.Record.cannonId == id) return m;
            return null;
        }

        /// <summary>Uniform pick among enabled cannons of the family. No player-distance exclusion of any kind.</summary>
        public CannonMount PickRandom(HazardKind family, System.Random rng)
        {
            int n = 0;
            foreach (var m in mounts) if (Eligible(m, family)) n++;
            if (n == 0)
            {
                if (reportedMissing.Add(family))
                    Debug.LogError($"[CannonRegistry] Level has placed cannons but none enabled for family {family}; shots of that family are not fired.", this);
                return null;
            }
            int k = rng.Next(n);
            foreach (var m in mounts) if (Eligible(m, family) && k-- == 0) return m;
            return null;
        }

        static bool Eligible(CannonMount m, HazardKind family) => m != null && m.gameObject.activeSelf && m.Record.family == family;
    }
}
