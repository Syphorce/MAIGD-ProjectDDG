using System;
using System.Collections.Generic;
using UnityEngine;

namespace DeathDebt
{
    /// <summary>
    /// The single authoritative list of live hazards and warnings (GDD v1.1 §5, §9.1), with per-definition pools.
    /// <see cref="ClearAll"/> runs on restart and defeat so nothing survives into the next attempt.
    /// </summary>
    public class HazardRegistry : MonoBehaviour
    {
        public RestartController restart;
        [Tooltip("The player camera: hazards hide while it is inside them (no full-screen blackout).")]
        public Transform viewer;

        [Header("World geometry (TNC-ENV-01; opt-in, defaults = legacy)")]
        [Tooltip("On: a hazard stops where its swept trigger box meets a solid (non-trigger) collider on Blocking Layers, with no damage. The player, the firing cannon, other hazards and objects marked Hazard Pass-Through never block. Off (default): legacy, hazards pass through level geometry.")]
        public bool geometryBlocksHazards;
        [Tooltip("Layers whose solid colliders stop hazards while Geometry Blocks Hazards is on. Move a decorative collider to another layer to let shots pass it.")]
        public LayerMask blockingLayers = 1; // Default
        [Tooltip("Legacy circular-arena rule: a hazard ends at the tuning's Arena Radius around the world origin. Turn off in staging scenes that are not the circular arena; lifetime (and geometry, if on) still end every flight.")]
        public bool cullAtArenaRadius = true;

        readonly Dictionary<HazardDefinition, Stack<Hazard>> hazardPools = new Dictionary<HazardDefinition, Stack<Hazard>>();
        readonly Dictionary<HazardDefinition, Stack<HazardWarning>> warningPools = new Dictionary<HazardDefinition, Stack<HazardWarning>>();
        readonly List<Hazard> activeHazards = new List<Hazard>();
        readonly List<HazardWarning> activeWarnings = new List<HazardWarning>();

        /// <summary>Decides whether a contact counts (health/shield/immunity). Null = contacts are ignored.</summary>
        public Func<Hazard, bool> HitHandler { get; set; }

        /// <summary>
        /// TNC-NPC-001 (opt-in): with several contestants in the arena, decides a contact per touched motor (the experiment routes
        /// the human's motor to <see cref="HitHandler"/> and each NPC motor to its own health). Null (default, every production
        /// scene) = every motor contact goes to <see cref="HitHandler"/>, exactly as before. Applied to hazards launched after it is set.
        /// </summary>
        public Func<Hazard, FirstPersonPlayerMotor, bool> ContactRouter { get; set; }

        public event Action<Hazard> HazardLaunched;
        public event Action<Hazard> HazardFinished;
        /// <summary>A hazard ended on level geometry (raised before <see cref="HazardFinished"/>); read its BlockedBy / BlockPoint.</summary>
        public event Action<Hazard> HazardBlocked;

        public IReadOnlyList<Hazard> ActiveHazards => activeHazards;
        public IReadOnlyList<HazardWarning> ActiveWarnings => activeWarnings;
        public int InstantiatedCount { get; private set; }

        void OnEnable() { if (restart != null) restart.Restarted += ClearAll; }
        void OnDisable() { if (restart != null) restart.Restarted -= ClearAll; }

        /// <summary>Live hazards plus pending warnings, all families (wave caps count both).</summary>
        public int CountLive() => activeHazards.Count + activeWarnings.Count;

        public int CountLiveOf(HazardDefinition def)
        {
            int n = 0;
            foreach (var h in activeHazards) if (h.definition == def) n++;
            foreach (var w in activeWarnings) if (w.Definition == def) n++;
            return n;
        }

        public HazardWarning TakeWarning(HazardDefinition def)
        {
            var w = Take(warningPools, def, def.warningPrefab);
            activeWarnings.Add(w);
            return w;
        }

        public void ReleaseWarning(HazardWarning w)
        {
            if (!activeWarnings.Remove(w)) return;
            Pool(warningPools, w.Definition).Push(w);
        }

        /// <param name="launcher">The firing cannon, if any: its own colliders never stop the shot (geometry mode only).</param>
        public Hazard Launch(HazardDefinition def, HazardFlight flight, Transform playerTarget, float arenaRadius, Vector3 aimOffset = default,
                             Transform launcher = null)
        {
            var h = Take(hazardPools, def, def.hazardPrefab);
            h.definition = def; // prefabs can be shared between definitions (cannon hazards): damage must come from the one launched
            activeHazards.Add(h);
            h.ConfigureWorld(geometryBlocksHazards ? blockingLayers.value : 0, cullAtArenaRadius, launcher);
            h.SetContactRouter(ContactRouter);
            h.Launch(flight, playerTarget, arenaRadius, OnHit, OnFinished, viewer, aimOffset);
            HazardLaunched?.Invoke(h);
            if (h.SmotheredAtLaunch) h.Finish(); // muzzle inside solid cover: never active in physics, ends as blocked
            return h;
        }

        bool OnHit(Hazard h) => HitHandler != null && HitHandler(h);

        void OnFinished(Hazard h)
        {
            if (!activeHazards.Remove(h)) return;
            if (h.BlockedBy != null) HazardBlocked?.Invoke(h); // before pooling, so a listener reads this flight's data
            Pool(hazardPools, h.definition).Push(h);
            HazardFinished?.Invoke(h);
        }

        /// <summary>Removes every live hazard and pending warning (restart, defeat, wave end).</summary>
        public void ClearAll()
        {
            for (int i = activeWarnings.Count - 1; i >= 0; i--) activeWarnings[i].Release();
            for (int i = activeHazards.Count - 1; i >= 0; i--) activeHazards[i].Finish();
        }

        T Take<T>(Dictionary<HazardDefinition, Stack<T>> pools, HazardDefinition def, T prefab) where T : Component
        {
            var pool = Pool(pools, def);
            if (pool.Count > 0) return pool.Pop();
            var instance = Instantiate(prefab, transform);
            instance.gameObject.SetActive(false);
            InstantiatedCount++;
            return instance;
        }

        static Stack<T> Pool<T>(Dictionary<HazardDefinition, Stack<T>> pools, HazardDefinition def)
        {
            if (!pools.TryGetValue(def, out var pool)) pools[def] = pool = new Stack<T>();
            return pool;
        }
    }
}
