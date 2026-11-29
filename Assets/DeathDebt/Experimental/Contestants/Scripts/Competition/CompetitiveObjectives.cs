using System;
using System.Collections.Generic;
using DeathDebt.Core.Economy;
using DeathDebt.Core.Health;
using DeathDebt.Core.Objectives;
using DeathDebt.Core.Run;
using UnityEngine;

namespace DeathDebt.Experimental.Contestants
{
    /// <summary>
    /// TNC-NPC-004 — individual competition for ART03's Collection and Area Control minigames (GD-01..GD-04), on the same
    /// GameObject as the <see cref="ContestantDirector"/>, which hooks it in. It owns:
    /// <list type="bullet">
    /// <item>the per-contestant <see cref="ContestantObjectiveLedger"/> (individual state) and the human's
    /// <see cref="IndividualObjectiveEvaluator"/>, installed through <c>RunStateMachine.ObjectiveFactoryOverride</c>;</item>
    /// <item>attributed collection (<c>ObjectiveWorld.TryCollectBy</c>): an item counts for the contestant who reached it, once;</item>
    /// <item>item replenishment: <see cref="CompetitionConfig.simultaneousItems"/> visible, a collected item reappears after
    /// <see cref="CompetitionConfig.respawnDelaySeconds"/> at another validated spawn point (spacing + not on top of anyone);</item>
    /// <item>the relocating zone: its state is a pure function of the minigame clock (active for A s, gone for C s, next location),
    /// so nothing can stay "pending" after the minigame ends; NPC occupation seconds are credited here, the human's by the evaluator;</item>
    /// <item>outcomes at the buzzer for living NPCs who did not qualify (<see cref="CompetitionConfig.unqualifiedNpcOutcome"/>).</item>
    /// </list>
    /// Shared minigame state = clock, item positions, zone location/cycle (one copy). Individual state = the ledger (one entry each).
    /// </summary>
    [DefaultExecutionOrder(-40)]
    public class CompetitiveObjectives : MonoBehaviour
    {
        public CompetitionConfig config;

        public ContestantObjectiveLedger Ledger { get; } = new ContestantObjectiveLedger();
        /// <summary>The human's evaluator for the current individual minigame; null when the minigame is not individual.</summary>
        public IndividualObjectiveEvaluator Current { get; private set; }

        ContestantDirector director;
        ObjectiveSpec worldSpec;
        System.Random rng = new System.Random(1);
        int setupCount;

        // ---- collection state ----
        readonly List<string> itemIds = new List<string>();
        readonly Dictionary<string, Vector2> activeItems = new Dictionary<string, Vector2>();
        readonly List<KeyValuePair<string, float>> pendingRespawns = new List<KeyValuePair<string, float>>();
        readonly List<Vector2> fallbackPoints = new List<Vector2>();
        readonly List<KeyValuePair<float, Vector2>> scored = new List<KeyValuePair<float, Vector2>>();

        // ---- zone state ----
        string zoneId;
        float zoneRadius = 2.5f;
        readonly List<Vector2> zoneSequence = new List<Vector2>();
        readonly List<Vector2> zonePool = new List<Vector2>();
        int zoneIndexShown = -1;
        bool zoneActiveShown;

        public bool ZoneActive { get; private set; }
        public Vector2 ZonePosition { get; private set; }
        public float ZoneRadius => zoneRadius;
        public int ZoneIndex { get; private set; } = -1;
        /// <summary>Seconds left in the current active window (active) or cooldown (inactive).</summary>
        public float ZonePhaseRemaining { get; private set; }
        public int ActiveItemCount => activeItems.Count;
        public int PendingRespawnCount => pendingRespawns.Count;
        public IReadOnlyDictionary<string, Vector2> ActiveItems => activeItems;

        /// <summary>QA evidence: zone transitions on the minigame clock (clock s, index, active, position).</summary>
        public struct ZoneEvent { public float clock; public int index; public bool active; public Vector2 position; }
        public readonly List<ZoneEvent> ZoneLog = new List<ZoneEvent>();

        /// <summary>QA evidence: one row per contestant when the last individual minigame's clock ran out.</summary>
        public struct Result { public int id; public string name; public bool alive; public bool qualified; public int items; public double seconds; public int penaltyDamage; public bool eliminated; }
        public readonly List<Result> LastResults = new List<Result>();
        public string LastResultMode { get; private set; } = "";

        // =====================================================================================================

        public void Hook(ContestantDirector d)
        {
            director = d;
            if (config == null) { Debug.LogWarning("[NPC004] No CompetitionConfig: minigames stay shared (NPC-003).", this); return; }
            director.run.ObjectiveFactoryOverride = CreateObjective;
            director.objectives.TryCollectBy = TryCollectBy;
            director.objectives.ItemCollectedBy += OnItemCollected;
            LoopHudView.ObjectiveLinesOverride = HudLines;
            LoopHudView.IntroTextOverride = IntroText;
            Ledger.Qualified += OnQualified;
        }

        public void Unhook()
        {
            if (director == null) return;
            if (director.run != null && director.run.ObjectiveFactoryOverride == (Func<ObjectiveSpec, IObjectiveEvaluator>)CreateObjective)
                director.run.ObjectiveFactoryOverride = null;
            if (director.objectives != null)
            {
                if (director.objectives.TryCollectBy == (Func<string, Transform, bool>)TryCollectBy) director.objectives.TryCollectBy = null;
                director.objectives.ItemCollectedBy -= OnItemCollected;
            }
            if (LoopHudView.ObjectiveLinesOverride == (Func<RunStateMachine, ObjectiveProgress, string[]>)HudLines) LoopHudView.ObjectiveLinesOverride = null;
            if (LoopHudView.IntroTextOverride == (Func<RunStateMachine, DeathDebtLevelDefinition, string>)IntroText) LoopHudView.IntroTextOverride = null;
            Ledger.Qualified -= OnQualified;
        }

        void OnDisable() => Unhook();

        /// <summary>
        /// Development launch (<see cref="CompetitionConfig.launch"/>): replaces the runtime path copy's minigames with the one ART03
        /// minigame of that type (no chest). Called by the Director in READY, after Level 02 is appended. Full Path = no change.
        /// </summary>
        public string ApplyLaunch(ContestantDirector d)
        {
            if (config == null || config.launch == Art03Launch.FullPath || d.run == null || d.run.path == null) return "ART03 launch: Full Path";
            var want = config.launch == Art03Launch.CollectionOnly ? ObjectiveType.Collection : ObjectiveType.AreaControl;
            DeathDebtLevelDefinition pick = null;
            foreach (var lv in d.run.path.minigames) if (lv != null && lv.ToObjectiveSpec().type == want) { pick = lv; break; }
            if (pick == null) { Debug.LogError($"[NPC004] Launch {config.launch}: the path has no {want} minigame; Full Path kept.", this); return "ART03 launch: Full Path (no match)"; }
            var p = d.run.path.name.Contains("[NPC") ? d.run.path : Instantiate(d.run.path);
            if (!p.name.Contains("[NPC")) p.name = d.run.path.name + " [NPC004]";
            p.minigames = new List<DeathDebtLevelDefinition> { pick };
            p.rewardChest = null;
            d.run.path = p;
            d.run.ApplySource();
            string msg = $"ART03 launch: {config.launch} ({pick.displayName}, one-minigame run; development shortcut)";
            Debug.Log("[NPC004] " + msg);
            return msg;
        }

        bool Individual(ObjectiveType t) => config != null &&
            (t == ObjectiveType.Collection && config.individualCollection || t == ObjectiveType.AreaControl && config.individualAreaControl);

        /// <summary>The NPC sits a Combination minigame out (it is the human's own task).</summary>
        public bool NpcsSitOut(ObjectiveSpec spec) => config != null && config.combinationHumanOnly && spec != null && spec.type == ObjectiveType.Combination;

        /// <summary>False once this NPC has qualified (it roams and dodges instead) — or for a Combination it sits out.</summary>
        public bool ShouldPursue(ContestantAgent a, ObjectiveSpec spec)
        {
            if (NpcsSitOut(spec)) return false;
            if (Current == null || !Ledger.Active || a == null) return true;
            if (config.npcsWaitForLive && director != null && director.IsIntro) return false; // fair start: nobody pre-positions on an item / the zone
            return !(config.qualifiedNpcsStopPursuing && Ledger.IsQualified(a.Index));
        }

        // ---------------- evaluator (RunStateMachine.ObjectiveFactoryOverride) ----------------

        IObjectiveEvaluator CreateObjective(ObjectiveSpec spec)
        {
            if (spec == null || !Individual(spec.type) || director == null || director.Level02Active)
            {
                Current = null;
                Ledger.End();
                return null; // the factory as before
            }
            double required = spec.type == ObjectiveType.AreaControl
                ? (config.areaRequiredSeconds > 0f ? config.areaRequiredSeconds : spec.requiredSeconds) : 0;
            Ledger.Begin(spec.type, config.collectionQualifyCount, required);
            var e = new IndividualObjectiveEvaluator(spec, Ledger, HumanInActiveZone, config.qualifiedCannotCollect);
            e.TimeLimitReached += OnTimeLimit;
            Current = e;
            return e;
        }

        /// <summary>The human is in the ACTIVE zone by exactly the rule used for NPCs (horizontal distance to the zone centre ≤ radius),
        /// evaluated from the zone state of this frame — one definition for every contestant (QA D-03).</summary>
        bool HumanInActiveZone()
        {
            if (!ZoneActive || director == null || director.humanHealth.IsDefeated) return false;
            var p = director.human.transform.position;
            return (new Vector2(p.x, p.z) - ZonePosition).sqrMagnitude <= zoneRadius * zoneRadius;
        }

        // ---------------- per frame ----------------

        void Update()
        {
            if (director == null || config == null) return;
            var world = director.objectives;
            if (world.Spec != worldSpec)
            {
                worldSpec = world.Spec;
                pendingRespawns.Clear();
                activeItems.Clear();
                zoneId = null;
                ZoneActive = false;
                ZoneIndex = -1;
                if (worldSpec != null && Current != null && director.run.Objective == Current && worldSpec.type == Current.Mode) SetupWorld();
            }
            if (worldSpec == null || Current == null || director.run.Objective != Current) return;
            if (Current.Mode == ObjectiveType.Collection) TickRespawns();
            else TickZone();
        }

        void SetupWorld()
        {
            setupCount++;
            rng = new System.Random(director.config.seed * 31 + director.AttemptIndex * 1009 + director.run.MinigameIndex * 97 + setupCount);
            ZoneLog.Clear();
            if (Current.Mode == ObjectiveType.Collection) SetupItems();
            else SetupZone();
        }

        // ---------------- collection ----------------

        void SetupItems()
        {
            var world = director.objectives;
            world.GetItemIds(itemIds);
            var markerPositions = new List<Vector2>();
            var views = new List<ObjectiveWorld.MarkerView>();
            world.GetMarkers(views);
            foreach (var v in views) if (!v.isZone) markerPositions.Add(v.position);
            BuildFallbackPoints(markerPositions);
            int want = Mathf.Max(1, config.simultaneousItems);
            for (int k = 0; itemIds.Count < want; k++)
            {
                string id = "npc004_item_" + k;
                if (world.AddRuntimeItem(id, Vector2.zero, config.itemRadius)) itemIds.Add(id);
                else if (k > want * 4) break;
            }
            for (int i = 0; i < itemIds.Count; i++)
            {
                if (i >= want) { world.HideItem(itemIds[i]); continue; }
                var p = PickSpawn();
                world.RespawnItem(itemIds[i], p);
                activeItems[itemIds[i]] = p;
            }
        }

        void BuildFallbackPoints(List<Vector2> markers)
        {
            fallbackPoints.Clear();
            if (config.itemSpawnPoints != null && config.itemSpawnPoints.Count > 0) { fallbackPoints.AddRange(config.itemSpawnPoints); return; }
            fallbackPoints.AddRange(markers); // not generated yet: the level's own token positions (validated when authored)
        }

        Vector2 PickSpawn()
        {
            var pts = fallbackPoints;
            if (pts.Count == 0) return Vector2.zero;
            // Every validated point is scored: overlapping a visible item is never allowed, closer than the spacing is heavily
            // penalised, a point someone stands on is penalised, and isolation is preferred. One of the best few is picked at random,
            // so spawns spread over the arena without a fixed pattern.
            scored.Clear();
            foreach (var c in pts)
            {
                float nearestItem = 30f;
                foreach (var kv in activeItems) nearestItem = Mathf.Min(nearestItem, (kv.Value - c).magnitude);
                if (nearestItem < 0.5f) continue;
                float nearestBody = 30f;
                foreach (var lp in director.LivingPositions) nearestBody = Mathf.Min(nearestBody, (new Vector2(lp.x, lp.z) - c).magnitude);
                float score = Mathf.Min(nearestItem, 12f) + (float)rng.NextDouble() * 1.5f;
                if (nearestItem < config.minItemSpacing) score -= 100f;
                if (nearestBody < config.minDistanceFromContestants) score -= 20f;
                scored.Add(new KeyValuePair<float, Vector2>(score, c));
            }
            if (scored.Count == 0) return pts[rng.Next(pts.Count)];
            scored.Sort((a, b) => b.Key.CompareTo(a.Key));
            return scored[rng.Next(Mathf.Min(5, scored.Count))].Value;
        }

        void OnItemCollected(string id, Transform by)
        {
            if (Current == null || Current.Mode != ObjectiveType.Collection || !activeItems.ContainsKey(id)) return;
            activeItems.Remove(id);
            pendingRespawns.Add(new KeyValuePair<string, float>(id, Time.time + config.respawnDelaySeconds));
        }

        void TickRespawns()
        {
            if (Current.Status != ObjectiveStatus.Running) return;
            for (int i = pendingRespawns.Count - 1; i >= 0; i--)
            {
                if (Time.time < pendingRespawns[i].Value) continue;
                string id = pendingRespawns[i].Key;
                pendingRespawns.RemoveAt(i);
                var p = PickSpawn();
                if (director.objectives.RespawnItem(id, p)) activeItems[id] = p;
            }
        }

        bool TryCollectBy(string itemId, Transform by)
        {
            var world = director.objectives;
            if (Current == null || Current.Mode != ObjectiveType.Collection || director.run.Objective != Current)
                return world.TryCollect != null && world.TryCollect(itemId); // not individual: the original rule
            if (director.run.State != RunState.Wave || Current.Status != ObjectiveStatus.Running) return false;
            if (by == director.human.transform) return world.TryCollect != null && world.TryCollect(itemId); // RSM → evaluator → ledger(Human)
            var a = director.AgentFor(by);
            return a != null && a.Alive && Ledger.CreditItem(a.Index, config.qualifiedCannotCollect);
        }

        // ---------------- relocating zone ----------------

        void SetupZone()
        {
            var world = director.objectives;
            var ids = new List<string>();
            world.GetZoneIds(ids);
            if (ids.Count == 0) return;
            var views = new List<ObjectiveWorld.MarkerView>();
            world.GetMarkers(views);
            zonePool.Clear();
            float markerRadius = 2.5f;
            foreach (var v in views) if (v.isZone) { markerRadius = v.radius; if (config.zoneLocations == null || config.zoneLocations.Count == 0) zonePool.Add(v.position); }
            if (config.zoneLocations != null) zonePool.AddRange(config.zoneLocations);
            if (zonePool.Count == 0) zonePool.Add(Vector2.zero);
            zoneRadius = config.areaZoneRadius > 0f ? config.areaZoneRadius : markerRadius;
            zoneId = ids[0];
            for (int i = 1; i < ids.Count; i++) world.SetZoneState(ids[i], Vector2.zero, false, false); // one active area at a time
            zoneSequence.Clear();
            zoneIndexShown = -1;
            zoneActiveShown = false;
            ApplyZoneState(0, true, false, 0f);
        }

        Vector2 ZoneLocation(int index)
        {
            while (zoneSequence.Count <= index)
            {
                Vector2? prev = zoneSequence.Count > 0 ? zoneSequence[zoneSequence.Count - 1] : (Vector2?)null;
                var options = new List<Vector2>();
                foreach (var p in zonePool) if (!prev.HasValue || (p - prev.Value).magnitude >= config.areaMinRelocationDistance) options.Add(p);
                if (options.Count == 0) foreach (var p in zonePool) if (!prev.HasValue || (p - prev.Value).sqrMagnitude > 0.01f) options.Add(p); // any different one
                if (options.Count == 0) options.AddRange(zonePool); // a single location: it can only reappear in place
                zoneSequence.Add(options[rng.Next(options.Count)]);
            }
            return zoneSequence[index];
        }

        void TickZone()
        {
            if (zoneId == null) return;
            float active = Mathf.Max(0.5f, config.areaActiveSeconds), cooldown = Mathf.Max(0f, config.areaCooldownSeconds);
            float cycle = active + cooldown;
            bool running = Current.Status == ObjectiveStatus.Running;
            if (!running) { if (Current.Status == ObjectiveStatus.NotStarted) ApplyZoneState(0, true, false, active); return; } // intro: show where it starts
            float clock = (float)Current.Elapsed;
            int index = Mathf.FloorToInt(clock / cycle);
            float phase = clock - index * cycle;
            bool isActive = phase < active;
            float remaining = isActive ? active - phase : cycle - phase;
            bool blink = isActive && remaining <= config.areaExpiryWarningSeconds;
            ApplyZoneState(index, isActive, blink, remaining);

            // NPC occupation: only while the zone is active, only for living NPCs standing in it, never past the time limit.
            if (!isActive || director.run.State != RunState.Wave) return;
            double step = Math.Min(Time.deltaTime, Current.TimeLimit - Current.Elapsed);
            if (!(step > 0)) return;
            float r2 = zoneRadius * zoneRadius;
            foreach (var a in director.Roster)
            {
                if (!a.Alive) continue;
                var p = a.transform.position;
                if ((new Vector2(p.x, p.z) - ZonePosition).sqrMagnitude <= r2) Ledger.AddSeconds(a.Index, step);
            }
        }

        void ApplyZoneState(int index, bool isActive, bool blink, float remaining)
        {
            var pos = ZoneLocation(index);
            ZoneIndex = index;
            ZonePosition = pos;
            ZoneActive = isActive && Current != null && Current.Status == ObjectiveStatus.Running;
            ZonePhaseRemaining = remaining;
            director.objectives.SetZoneState(zoneId, pos, isActive, blink, zoneRadius);
            bool running = Current != null && Current.Status == ObjectiveStatus.Running;
            if (running && (index != zoneIndexShown || isActive != zoneActiveShown)) // the intro preview is not a transition
            {
                ZoneLog.Add(new ZoneEvent { clock = (float)Current.Elapsed, index = index, active = isActive, position = pos });
                if (isActive && index > 0 && config.announceRelocation) director.Announce("ZONE MOVED!", 1.2f);
                zoneIndexShown = index;
                zoneActiveShown = isActive;
            }
        }

        // ---------------- outcomes ----------------

        void OnQualified(int id)
        {
            if (director == null) return;
            if (id == ContestantObjectiveLedger.Human)
            {
                director.Announce("QUALIFIED! Survive until the buzzer", 2.5f);
                director.AddFeed("YOU qualified");
            }
            else
            {
                var a = director.AgentByIndex(id);
                if (a != null) director.AddFeed($"{a.DisplayName} {a.Archetype} qualified");
            }
        }

        void OnTimeLimit(IndividualObjectiveEvaluator e)
        {
            LastResults.Clear();
            LastResultMode = e.Mode.ToString();
            var h = ContestantObjectiveLedger.Human;
            LastResults.Add(new Result { id = h, name = "YOU", alive = !director.humanHealth.IsDefeated, qualified = Ledger.IsQualified(h), items = Ledger.Items(h), seconds = Ledger.Seconds(h) });
            var terms = director.run.CurrentMinigame != null ? director.run.CurrentMinigame.ToMinigameTerms() : null;
            var econ = director.run.BalanceSettings != null ? director.run.BalanceSettings.ToEconomyConfig() : new EconomyConfig();
            int failed = 0, out_ = 0;
            foreach (var a in director.Roster)
            {
                var row = new Result { id = a.Index, name = a.DisplayName, alive = a.Alive, qualified = Ledger.IsQualified(a.Index), items = Ledger.Items(a.Index), seconds = Ledger.Seconds(a.Index) };
                if (a.Alive && !row.qualified)
                {
                    failed++;
                    string cause = $"Failed to qualify — {(director.run.CurrentMinigame != null ? director.run.CurrentMinigame.displayName : "minigame")}";
                    switch (config.unqualifiedNpcOutcome)
                    {
                        case UnqualifiedNpcOutcome.Eliminate:
                            a.Eliminate(cause, a.transform.position);
                            row.eliminated = true;
                            break;
                        case UnqualifiedNpcOutcome.MirrorHumanPenalty:
                            int dmg = 0;
                            if (terms != null && terms.Penalty == PenaltyKind.Financial && terms.FinancialPenalty > 0)
                                dmg = PenaltyCalculator.ComputeDamage(econ.Penalty, a.MaxHealth, a.Health); // no carried cash: the cashless conversion
                            else if (terms != null && terms.Penalty == PenaltyKind.Health) dmg = terms.HealthPenalty;
                            var rules = new PenaltyApplication { canKill = econ.Penalty.CanKill, ignoresInvulnerability = econ.Penalty.IgnoresInvulnerability, startsInvulnerability = econ.Penalty.StartsInvulnerability };
                            row.penaltyDamage = a.ApplyObjectivePenalty(dmg, cause, rules, out bool died);
                            row.eliminated = died;
                            break;
                    }
                    if (row.eliminated) out_++;
                }
                LastResults.Add(row);
            }
            director.AddFeed($"Buzzer: {Ledger.QualifiedCount} qualified · {failed} NPC missed{(out_ > 0 ? $" ({out_} eliminated)" : "")}");
            Debug.Log($"[NPC004] {LastResultMode} time limit: human {(Ledger.IsQualified(h) ? "QUALIFIED" : "not qualified")}, {Ledger.QualifiedCount} qualified in total, " +
                      $"{failed} NPC unqualified ({out_} eliminated), {Ledger.Transactions} item transactions.");
        }

        // ---------------- HUD ----------------

        string[] HudLines(RunStateMachine run, ObjectiveProgress p)
        {
            if (Current == null || run.Objective != Current) return null;
            int living = director.LivingContestants;
            string field = $"{Ledger.QualifiedCount} / {Mathf.Max(living, Ledger.QualifiedCount)} qualified";
            bool q = Current.HumanQualified;
            if (Current.Mode == ObjectiveType.Collection)
            {
                return new[]
                {
                    q ? "QUALIFIED! Survive until the buzzer" : $"COLLECT {Ledger.RequiredItems} FOR YOURSELF · items respawn",
                    $"{Ledger.Items(ContestantObjectiveLedger.Human)} / {Ledger.RequiredItems} collected  ·  {field}",
                };
            }
            string head = q ? "QUALIFIED! Survive until the buzzer"
                : !ZoneActive ? $"ZONE MOVING… {ZonePhaseRemaining.ToString("0.0")} s"
                : director.objectives.PlayerInActiveZone ? $"HOLD THE ZONE · [IN] counting · moves in {ZonePhaseRemaining.ToString("0.0")} s"
                : $"HOLD THE ZONE · [OUT] · moves in {ZonePhaseRemaining.ToString("0.0")} s";
            return new[] { head, $"{Ledger.Seconds(ContestantObjectiveLedger.Human).ToString("0.0")} / {Ledger.RequiredSeconds.ToString("0.0")} s in zone  ·  {field}" };
        }

        string IntroText(RunStateMachine run, DeathDebtLevelDefinition m)
        {
            if (m == null || director == null || director.Level02Active) return null;
            var spec = m.ToObjectiveSpec();
            if (!Individual(spec.type)) return null;
            if (spec.type == ObjectiveType.Collection)
                return $"Every contestant needs {config.collectionQualifyCount} items of their OWN within {spec.timeLimitSeconds:0} s. " +
                       "Items respawn around the arena; whoever touches one first keeps it. Qualify, then survive to the buzzer.";
            double req = config.areaRequiredSeconds > 0f ? config.areaRequiredSeconds : spec.requiredSeconds;
            return $"Build up {req:0} s inside the zone — your own clock. The zone stays {config.areaActiveSeconds:0} s, vanishes for " +
                   $"{config.areaCooldownSeconds:0} s, then reappears somewhere else. Your time is kept. Qualify before the buzzer.";
        }
    }
}
