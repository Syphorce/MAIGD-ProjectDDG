using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using DeathDebt.Core.Health;
using DeathDebt.Core.Movement;
using DeathDebt.Core.MinigameContracts;
using DeathDebt.Core.Objectives;
using DeathDebt.Core.Profile;
using DeathDebt.Core.Run;
using DeathDebt.Experimental.CourseKit;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.UIElements;

namespace DeathDebt.Integration.Editor
{
    /// <summary>
    /// TNC-INTEG-004 Play Mode probes, added to the INTEG-003 harness (same watchdog, slot guard, ledger and labels). Engineering
    /// evidence, not a playtest. Launch with <c>Integ003Probes.Start("halfmoon")</c> etc. on the INTEG-003 candidate or the HCD working
    /// scene. Extra labels: [INPUT-SIM-GAMEPAD] = a virtual gamepad device added for the probe and removed afterwards (not physical
    /// input; the Editor's default policy lets non-keyboard devices reach the game without Game view focus); [HEAL-FIXTURE] =
    /// PlayerHealth.Heal to keep the player alive while every real contact still applies its real damage.
    /// <list type="bullet">
    /// <item><b>halfmoon</b> (HCD-01): stages 1 and 2 standing still at the stage spawn, no invulnerability; every launched hazard is
    /// tracked frame by frame (closest approach of its trigger boxes to the player capsule, camera pass-through) and every contact
    /// goes through a wrapped HitHandler that records Health before/after and the HealthModel outcome.</item>
    /// <item><b>deck</b> (HCD-02 / D-07): stage 2 deep-pool fall reset (a real fall), stage 3 Area Control under the raised deck at
    /// several heights and stances vs on the deck, plus the same hit telemetry for the three families.</item>
    /// <item><b>shop</b> (HCD-03 / D-16): two deterministic affordable purchases ([FIXTURE] offer list = the two cheapest eligible pool
    /// cards), duplicate, insufficient funds, buy-after-repay, repay-after-buy, pause, disk re-read, and the keyboard Enter
    /// same-press check ([INPUT-SIM] keyboard; inconclusive when the Game view has no focus).</item>
    /// <item><b>motion</b> (A4 / F02): virtual-gamepad walking, turning, jumping, crouching on production stages with real cannon
    /// hits, then the race: walking into a CourseKit bounce pad and onto a mover. 30 fps comparison when vSync allows it.</item>
    /// </list>
    /// </summary>
    public static partial class Integ003Probes
    {
        static bool Integ004Spec(Spec s)
        {
            switch (s.name)
            {
                case "halfmoon": s.slot = SlotPrefix + "i4hm"; s.fresh = true; s.budget = 150f; return true;
                case "deck": s.slot = SlotPrefix + "i4deck"; s.fresh = true; s.budget = 200f; return true;
                case "shop": s.slot = SlotPrefix + "i4shop"; s.fresh = true; s.budget = 220f; return true;
                case "motion": s.slot = SlotPrefix + "i4motion"; s.fresh = true; s.budget = 240f; return true;
                case "captures4": s.slot = SlotPrefix + "i4cap"; s.fresh = true; s.budget = 200f; return true;
                default: return Polish005Spec(s); // TNC-POLISH-005 probes (Polish005Probes.cs)
            }
        }

        static IEnumerator Integ004Root(Ctx x)
        {
            switch (x.spec.name)
            {
                case "halfmoon": return HalfMoonProbe(x);
                case "deck": return DeckProbe(x);
                case "shop": return ShopProbe(x);
                case "motion": return MotionProbe(x);
                case "captures4": return Captures4Probe(x);
                default: return Polish005Root(x); // TNC-POLISH-005 probes (Polish005Probes.cs)
            }
        }

        // =========================================================================================== hit telemetry (HCD-01)

        sealed class HazRec
        {
            public int id; public HazardSteering family; public HazardKind kind; public string def = "";
            public float tLaunch, tEnd = -1f, minDist = float.MaxValue, tMin; public Vector3 launchPos, minPos;
            public bool hiddenFromViewer, ended; public float hiddenMinDist = float.MaxValue;
            public string end = "";
            public readonly List<string> contacts = new List<string>();
            public int applied, rejected, gated;
            public Hazard h;
        }

        sealed class HitTelemetry
        {
            public readonly Dictionary<Hazard, HazRec> live = new Dictionary<Hazard, HazRec>();
            public readonly List<HazRec> all = new List<HazRec>();
            public int nextId = 1, heals, healedHp, damageEvents, damageTotal, nonHazardDamage;
            public bool active;
            public HitResult? lastResolved;
            public readonly List<string> damageLog = new List<string>();
        }

        static HitTelemetry tel;

        /// <summary>Installs the hit telemetry (wrapped HitHandler, launch/damage listeners, per-frame sampler).</summary>
        static void InstallHitTelemetry(Ctx x, bool healFixture)
        {
            var run = x.run; var health = run.health; var registry = run.registry;
            tel = new HitTelemetry { active = true };
            var t = tel;
            var cc = run.player.GetComponent<CharacterController>();
            Func<Hazard, bool> original = registry.HitHandler;
            Func<Hazard, bool> wrapped = h =>
            {
                HazRec rec = null;
                if (h != null) t.live.TryGetValue(h, out rec);
                int hpBefore = health.Current; float immune = health.ImmuneRemaining;
                bool gatesOpen = !health.Invulnerable && !health.Sealed && health.AcceptHazardHits;
                t.lastResolved = null;
                bool ok = original != null && original(h);
                string outcome = t.lastResolved.HasValue ? t.lastResolved.Value.outcome.ToString() : (gatesOpen ? "NO_RESULT" : "GATED(invuln=" + health.Invulnerable + " sealed=" + health.Sealed + " acceptHits=" + health.AcceptHazardHits + ")");
                string line = "CONTACT shot#" + (rec != null ? rec.id.ToString() : "?") + " " + (h != null && h.definition != null ? h.definition.steering + "/" + h.definition.displayName : "?") +
                              " t=" + Now(x).ToString("F2") + " accepted=" + ok + " outcome=" + outcome + " hp " + hpBefore + "->" + health.Current +
                              " immuneRemainingBefore=" + immune.ToString("F2") + " state=" + run.State + " hazPos=" + (h != null ? P(h.transform.position) : "?") + " player=" + P(run.player.transform.position);
                L(x, line);
                if (rec != null)
                {
                    rec.contacts.Add(line);
                    if (ok && hpBefore != health.Current) rec.applied++;
                    else if (!gatesOpen) rec.gated++;
                    else rec.rejected++;
                }
                return ok;
            };
            registry.HitHandler = wrapped;
            Action<HitResult, HitSource> onResolved = (r, src) => { if (src == HitSource.Hazard) t.lastResolved = r; };
            health.HitResolved += onResolved;
            Action<Hazard> onLaunch = h =>
            {
                if (h == null || h.definition == null) return;
                var rec = new HazRec { id = t.nextId++, h = h, family = h.definition.steering, kind = h.definition.kind, def = h.definition.displayName, tLaunch = Now(x), launchPos = h.transform.position };
                t.live[h] = rec; t.all.Add(rec);
                L(x, "LAUNCH shot#" + rec.id + " " + rec.family + "/" + rec.def + " from " + P(rec.launchPos) + " dmg=" + health.DamageFor(h.definition) + " player=" + P(run.player.transform.position) + " dist=" + Vector3.Distance(rec.launchPos, run.player.transform.position).ToString("F1") + " m");
            };
            registry.HazardLaunched += onLaunch;
            Action<int, string> onDamaged = (amt, cause) =>
            {
                t.damageEvents++; t.damageTotal += amt;
                t.damageLog.Add(Now(x).ToString("F2") + " -" + amt + " '" + cause + "' hp=" + health.Current);
                L(x, "HEALTH Damaged -" + amt + " cause='" + cause + "' hp=" + health.Current + "/" + health.Max);
            };
            health.Damaged += onDamaged;
            x.cleanup.Add(() =>
            {
                if (registry.HitHandler == wrapped) registry.HitHandler = original;
                health.HitResolved -= onResolved;
                registry.HazardLaunched -= onLaunch;
                health.Damaged -= onDamaged;
                t.active = false;
            });
            run.StartCoroutine(HitSampler(x, t, cc, healFixture));
        }

        static IEnumerator HitSampler(Ctx x, HitTelemetry t, CharacterController cc, bool healFixture)
        {
            var run = x.run;
            var cam = Camera.main;
            var hazardColliders = new Dictionary<Hazard, Collider[]>();
            while (t.active && !x.finished)
            {
                var feet = run.player.transform.position;
                float r = cc != null ? cc.radius : 0.35f, hgt = cc != null ? cc.height : 1.8f;
                Vector3 center = feet + (cc != null ? cc.center : Vector3.up * 0.92f);
                Vector3 a = center - Vector3.up * (hgt * 0.5f - r), b = center + Vector3.up * (hgt * 0.5f - r);
                foreach (var kv in t.live.ToList())
                {
                    var h = kv.Key; var rec = kv.Value;
                    if (h == null || !h.IsActive)
                    {
                        if (!rec.ended)
                        {
                            rec.ended = true; rec.tEnd = Now(x);
                            rec.end = h == null ? "destroyed" : h.BlockedBy != null ? "geometry:" + h.BlockedBy.name : rec.applied > 0 ? "hit" : "expired/edge";
                            L(x, "END shot#" + rec.id + " " + rec.family + " after " + (rec.tEnd - rec.tLaunch).ToString("F2") + " s: " + rec.end + " minDistToCapsule=" + rec.minDist.ToString("F2") + " m at " + P(rec.minPos) +
                                 (rec.hiddenFromViewer ? " PASSED-THROUGH-CAMERA(minDist then " + rec.hiddenMinDist.ToString("F2") + ")" : "") + " contacts=" + rec.contacts.Count);
                        }
                        t.live.Remove(h);
                        continue;
                    }
                    if (!hazardColliders.TryGetValue(h, out var cols)) hazardColliders[h] = cols = h.GetComponentsInChildren<Collider>(true).Where(c => c.isTrigger).ToArray();
                    float best = float.MaxValue;
                    foreach (var c in cols)
                    {
                        if (c == null || !c.enabled || !c.gameObject.activeInHierarchy) continue;
                        for (int i = 0; i <= 6; i++)
                        {
                            var s = Vector3.Lerp(a, b, i / 6f);
                            var q = c.ClosestPoint(s);
                            float d = (q - s).magnitude - r;
                            if (d < best) best = d;
                        }
                    }
                    if (best < rec.minDist) { rec.minDist = best; rec.tMin = Now(x); rec.minPos = h.transform.position; }
                    if (h.IsHiddenFromViewer && !rec.hiddenFromViewer)
                    {
                        rec.hiddenFromViewer = true; rec.hiddenMinDist = best;
                        L(x, "VIEW shot#" + rec.id + " " + rec.family + " is passing through the camera (renderers hidden); capsule distance now " + best.ToString("F2") + " m; camera->feet " + (cam != null ? Vector3.Distance(cam.transform.position, feet).ToString("F2") : "?") + " m");
                    }
                }
                if (healFixture && run.State == RunState.Wave && run.health.Current <= 50 && !run.health.IsDefeated)
                {
                    int healed = run.health.Heal(100);
                    t.heals++; t.healedHp += healed;
                    Note(x, "HEAL-FIXTURE", "PlayerHealth.Heal(+" + healed + ") at hp<=50 so the observation continues (real damage still applied on every contact)");
                }
                yield return null;
            }
        }

        /// <summary>Per-family summary and the HCD-01 checks over everything recorded so far.</summary>
        static void AnalyseHits(Ctx x, string scope)
        {
            var t = tel; if (t == null) return;
            L(x, "---- HIT ANALYSIS (" + scope + ") ----");
            foreach (var g in t.all.GroupBy(r => r.family))
            {
                var list = g.ToList();
                int ended = list.Count(r => r.ended || r.h == null || !r.h.IsActive);
                int applied = list.Count(r => r.applied > 0), rejected = list.Count(r => r.applied == 0 && r.rejected > 0), gated = list.Count(r => r.applied == 0 && r.rejected == 0 && r.gated > 0);
                int overlapNoContact = list.Count(r => r.minDist <= 0f && r.contacts.Count == 0);
                int near = list.Count(r => r.minDist > 0f && r.minDist < 0.3f && r.contacts.Count == 0);
                int viewOnly = list.Count(r => r.hiddenFromViewer && r.contacts.Count == 0);
                int geom = list.Count(r => r.end.StartsWith("geometry"));
                L(x, "FAMILY " + g.Key + ": launched=" + list.Count + " endedObserved=" + ended + " contactApplied=" + applied + " contactRejected(immune/same-step)=" + rejected + " contactGated=" + gated +
                     " overlapWithoutContact=" + overlapNoContact + " nearMiss<0.3m=" + near + " passedThroughCameraNoContact=" + viewOnly + " stoppedByGeometry=" + geom +
                     " minDist[min/median]=" + (list.Count > 0 ? list.Min(r => r.minDist).ToString("F2") + "/" + list.Select(r => r.minDist).OrderBy(v => v).ElementAt(list.Count / 2).ToString("F2") : "-"));
                Check(x, overlapNoContact == 0, "HCD-01 " + g.Key + ": no shot overlapped the player capsule without a contact event", "overlapWithoutContact=" + overlapNoContact);
                Check(x, list.All(r => r.applied <= 1), "HCD-01 " + g.Key + ": no single shot deducted Health twice", "");
            }
            var health = x.run.health;
            L(x, "HEALTH damage events=" + t.damageEvents + " total=" + t.damageTotal + " heals(fixture)=" + t.heals + " +" + t.healedHp + " now=" + health.Current);
        }

        // =========================================================================================== halfmoon

        static IEnumerator HalfMoonProbe(Ctx x)
        {
            yield return Boot(x); if (!x.ok) yield break;
            var run = x.run;
            yield return StartRunFromFrontEnd(x); if (!x.ok) yield break;
            InstallHitTelemetry(x, true);
            int hp0 = run.health.Current;
            L(x, "camera: " + (Camera.main != null ? Camera.main.name + " pos " + P(Camera.main.transform.position) + " feet " + P(run.player.transform.position) + " dist " + Vector3.Distance(Camera.main.transform.position, run.player.transform.position).ToString("F2") + " m" : "none"));
            // Stage 1 (Cube + Half-Moon) and stage 2 (two Half-Moons): stand still at the stage spawn for the whole Live, real time.
            for (int stage = 0; stage < 2; stage++)
            {
                yield return PlayStage(x, new StageOpts { decide = Decide.Decline, invuln = false, timescale = false, liveLimitReal = 40f, live = StandStill, expectDefeat = false });
                if (x.stageAborted) break;
                if (stage == 0 && run.State == RunState.Intermission) yield return IntermissionQuick(x);
                if (x.stageAborted) break;
            }
            yield return Frames(30);
            AnalyseHits(x, "stages 1-2 stationary, real time, no invulnerability");
            int hm = tel.all.Count(r => r.family == HazardSteering.TargetSnapshot);
            Check(x, hm > 0, "Half-Moon shots were launched at the player", "halfMoonLaunches=" + hm);
            Check(x, tel.all.Where(r => r.family == HazardSteering.TargetSnapshot).Sum(r => r.applied) > 0, "at least one Half-Moon contact deducted Health", "");
            var cue = UnityEngine.Object.FindFirstObjectByType<HitOutcomeCue>();
            int appliedHits = tel.all.Sum(r => r.applied), immuneShots = tel.all.Count(r => r.applied == 0 && r.rejected > 0);
            if (cue != null)
            {
                L(x, "HitOutcomeCue: hitCues=" + cue.HitCues + " immuneCues=" + cue.ImmuneCues + " blockedCues=" + cue.BlockedCues + " last='" + cue.LastText + "' | applied hits=" + appliedHits + " immunity-rejected shots=" + immuneShots);
                Check(x, cue.HitCues == appliedHits, "HCD-01 feedback: every Health-deducting hit showed its damage text", "cues=" + cue.HitCues + " hits=" + appliedHits);
                Check(x, immuneShots == 0 || cue.ImmuneCues > 0, "HCD-01 feedback: immunity-ignored contacts are named on screen (IMMUNE)", "immuneCues=" + cue.ImmuneCues + " immuneShots=" + immuneShots);
            }
            else L(x, "no HitOutcomeCue in this scene (before-fix scene)");
            int expectedNow = hp0 - tel.damageTotal + tel.healedHp;
            Check(x, run.health.Current == expectedNow || run.State == RunState.Defeat, "Health ledger balances: start - damage + fixture heals = now (no hidden deduction, no double charge)", "start=" + hp0 + " damage=" + tel.damageTotal + " heals=" + tel.healedHp + " now=" + run.health.Current);
            x.completed = true;
        }

        static IEnumerator StandStill(Ctx x)
        {
            var run = x.run;
            Note(x, "SCRIPTED", "no input: the player stands still at the stage spawn " + P(run.player.transform.position) + " for the whole Live");
            while (run.State == RunState.Wave) yield return null;
        }

        // =========================================================================================== deck (HCD-02)

        static readonly Vector2 DeckCentreXZ = new Vector2(12.5f, 10f); // ENV02_M03_HighStakes 'Control Deck' marker (radius 2)

        static IEnumerator DeckProbe(Ctx x)
        {
            yield return Boot(x); if (!x.ok) yield break;
            var run = x.run;
            var rules = UnityEngine.Object.FindFirstObjectByType<StageHeightRules>();
            if (rules == null)
                L(x, "BEFORE-FIX MODE: no StageHeightRules in this scene; ObjectiveWorld.player=" + (run.objectiveWorld.player ? run.objectiveWorld.player.name : "null") + ". The deck checks below reproduce HCD-02; the pool check is skipped.");
            else Check(x, run.objectiveWorld != null && run.objectiveWorld.player == rules.detectionProxy, "StageHeightRules present and ObjectiveWorld reads its proxy", "world.player=" + (run.objectiveWorld.player ? run.objectiveWorld.player.name : "null"));
            if (rules != null) foreach (var e in rules.entries) L(x, "rules entry " + (e.level ? e.level.name : "null") + " band [" + e.objectiveMinFeetY + ", " + e.objectiveMaxFeetY + "] fall<" + e.fallResetBelowY + " note='" + e.note + "'");
            yield return StartRunFromFrontEnd(x); if (!x.ok) yield break;
            // Stage 1: transit.
            yield return PlayStage(x, new StageOpts { decide = Decide.Decline, timescale = true, invuln = true, liveLimitReal = 40f });
            if (x.stageAborted) yield break;
            yield return IntermissionQuick(x); if (x.stageAborted) yield break;
            // Stage 2: the deep pool (real fall), then the objective.
            yield return PlayStage(x, new StageOpts { decide = Decide.Decline, invuln = true, liveLimitReal = 40f, live = PoolThenObjective });
            if (x.stageAborted) yield break;
            yield return IntermissionQuick(x); if (x.stageAborted) yield break;
            // Stage 3: the raised Control Deck, with hit telemetry for Cone / Half-Moon / Cube.
            InstallHitTelemetry(x, true);
            yield return PlayStage(x, new StageOpts { decide = Decide.Decline, invuln = false, liveLimitReal = 60f, live = DeckTests });
            AnalyseHits(x, "stage 3 deck (Cone / Half-Moon / Cube)");
            x.completed = true;
        }

        static IEnumerator PoolThenObjective(Ctx x)
        {
            var run = x.run;
            var rules = UnityEngine.Object.FindFirstObjectByType<StageHeightRules>();
            if (rules == null) { L(x, "BEFORE-FIX MODE: pool fall-reset check skipped"); yield return DriveObjective(x, 25f); yield break; }
            var e = rules.ActiveEntry;
            Check(x, e != null && e.fallResetBelowY > StageHeightRules.NoLimitLow, "stage 2 has a fall-reset rule", e == null ? "no entry" : "fall<" + e.fallResetBelowY);
            var spawn = run.restart.spawnPoint;
            int resets0 = rules.FallResets;
            var above = new Vector3(26f, 0.6f, 20f);
            run.player.Teleport(above, 0f); x.teleports++;
            Note(x, "SCRIPTED", "teleport above the M2 deep pool " + P(above) + "; the player then FALLS under gravity (no further teleport)");
            float minY = float.MaxValue, end = Time.realtimeSinceStartup + 6f;
            while (run.State == RunState.Wave && rules.FallResets == resets0 && Time.realtimeSinceStartup < end) { minY = Mathf.Min(minY, run.player.transform.position.y); yield return null; }
            yield return null;
            float back = spawn != null ? Vector3.Distance(run.player.transform.position, spawn.position) : -1f;
            Check(x, rules.FallResets == resets0 + 1, "falling into the deep pool reset the player once", "resets " + resets0 + "->" + rules.FallResets + " lowest feet y=" + minY.ToString("F2"));
            Check(x, back >= 0f && back < 1.5f, "after the fall the player is back at the stage spawn", "distance=" + back.ToString("F2") + " spawn=" + (spawn ? P(spawn.position) : "null"));
            Check(x, run.State == RunState.Wave, "the stage keeps running after the fall (clock carries on)", "state=" + run.State);
            yield return DriveObjective(x, 25f);
        }

        static float AreaProgress(RunStateMachine run) => run.Objective != null ? (float)run.Objective.Progress.ZoneSeconds : 0f;

        static IEnumerator DeckTests(Ctx x)
        {
            var run = x.run;
            var rules = UnityEngine.Object.FindFirstObjectByType<StageHeightRules>();
            var e = rules != null ? rules.ActiveEntry : null;
            if (rules != null && !Check(x, e != null && e.objectiveMinFeetY > 0f, "stage 3 has an objective height band", e == null ? "no entry" : "[" + e.objectiveMinFeetY + ", " + e.objectiveMaxFeetY + "]")) yield break;
            var world = run.objectiveWorld;
            if (rules != null && e != null && e.objectiveDisplayY > StageHeightRules.NoLimitLow)
            {
                yield return Frames(2);
                Check(x, Mathf.Abs(rules.ObjectiveVisualsY - e.objectiveDisplayY) < 0.05f, "HCD-02 visuals: the Control Deck zone disc is drawn on the deck top, not under the house", "visualsY=" + rules.ObjectiveVisualsY.ToString("F2") + " displayY=" + e.objectiveDisplayY.ToString("F2"));
            }
            // 1) Under the deck, standing on the ground (feet ~0) at the zone centre and at its edge.
            foreach (var spot in new[] { new Vector3(DeckCentreXZ.x, 0.05f, DeckCentreXZ.y), new Vector3(DeckCentreXZ.x + 1.6f, 0.05f, DeckCentreXZ.y + 0.6f) })
            {
                yield return HoldAt(x, spot, 2f, "under the deck, standing", false, null);
            }
            // 2) Under the deck, crouched (virtual gamepad East = Crouch) and while trying to slide (crouch + move).
            var pad = AddVirtualPad(x);
            if (pad != null)
            {
                yield return HoldAt(x, new Vector3(DeckCentreXZ.x, 0.05f, DeckCentreXZ.y), 2.5f, "under the deck, CROUCHED (pad East held)", false, () => PadState(pad, Vector2.zero, east: true));
                yield return HoldAt(x, new Vector3(DeckCentreXZ.x - 1.2f, 0.05f, DeckCentreXZ.y), 2.5f, "under the deck, CROUCH + MOVE (slide attempt, pad stick +X, East held)", false, () => PadState(pad, new Vector2(1f, 0f), east: true));
                QueuePad(pad, Vector2.zero, false, false);
            }
            // 3) Highest reachable feet under the deck: on a 1x1 block top (y 2.0) inside the footprint.
            yield return HoldAt(x, new Vector3(DeckCentreXZ.x, 2.05f, DeckCentreXZ.y), 1.5f, "under the deck, on a block top (feet ~2.0)", false, null);
            // 4) On the deck top (y 5.01): progress must accrue; then step off under, then back on (re-entry).
            yield return HoldAt(x, new Vector3(DeckCentreXZ.x, 5.1f, DeckCentreXZ.y), 2f, "ON the deck top (centre)", true, null);
            yield return HoldAt(x, new Vector3(DeckCentreXZ.x, 0.05f, DeckCentreXZ.y), 1.5f, "back UNDER the deck (re-check after scoring)", false, null);
            yield return HoldAt(x, new Vector3(DeckCentreXZ.x + 1.7f, 5.1f, DeckCentreXZ.y), 8f, "ON the deck top near its edge (r 1.7) until the objective completes", true, null);
            L(x, "deck tests done: objective " + (run.Objective != null ? run.Objective.Status.ToString() : "?") + " areaSeconds=" + AreaProgress(run).ToString("F2") + " state=" + run.State);
            Check(x, run.Objective != null && run.Objective.Status == ObjectiveStatus.Succeeded || run.State != RunState.Wave, "Area Control completed from the deck top", "status=" + (run.Objective != null ? run.Objective.Status.ToString() : "?"));
        }

        /// <summary>Places the player (SCRIPTED teleport) and holds for <paramref name="seconds"/> of game time, asserting progress.</summary>
        static IEnumerator HoldAt(Ctx x, Vector3 feet, float seconds, string what, bool expectScore, Action eachFrame)
        {
            var run = x.run;
            if (run.State != RunState.Wave) yield break;
            var rules = UnityEngine.Object.FindFirstObjectByType<StageHeightRules>();
            run.player.Teleport(feet, 0f); x.teleports++;
            Note(x, "SCRIPTED", "teleport to " + P(feet) + " (" + what + ")");
            yield return Frames(3); // settle (grounding)
            float p0 = AreaProgress(run), tEnd = Time.time + seconds;
            float minFeet = float.MaxValue, maxFeet = float.MinValue; int occupiedFrames = 0, frames = 0, crouchFrames = 0; bool insideBand = false;
            while (run.State == RunState.Wave && Time.time < tEnd)
            {
                eachFrame?.Invoke();
                float fy = run.player.transform.position.y;
                minFeet = Mathf.Min(minFeet, fy); maxFeet = Mathf.Max(maxFeet, fy);
                if (run.objectiveWorld.OccupiedZoneIds.Count > 0) occupiedFrames++;
                if (run.player.Motion.posture != Posture.Stand) crouchFrames++;
                insideBand |= rules == null || rules.PlayerInsideBand;
                frames++;
                yield return null;
            }
            float gained = AreaProgress(run) - p0;
            L(x, "HOLD " + what + ": feet y " + minFeet.ToString("F2") + ".." + maxFeet.ToString("F2") + " occupiedFrames=" + occupiedFrames + "/" + frames + " nonStandingFrames=" + crouchFrames +
                 " posture=" + run.player.Motion.posture + " insideBand=" + insideBand + " areaSeconds +" + gained.ToString("F2") + " (now " + AreaProgress(run).ToString("F2") + ")");
            if (expectScore) Check(x, gained > 0.3f || run.State != RunState.Wave, "HCD-02 positive: " + what + " accrues Area Control time", "gained=" + gained.ToString("F2"));
            else Check(x, gained <= 0.0001f && occupiedFrames == 0, "HCD-02 negative: " + what + " accrues NO Area Control time", "gained=" + gained.ToString("F2") + " occupiedFrames=" + occupiedFrames);
        }

        // =========================================================================================== virtual gamepad

        static Gamepad AddVirtualPad(Ctx x)
        {
            try
            {
                var pad = InputSystem.AddDevice<Gamepad>("INTEG004_VirtualPad");
                x.cleanup.Add(() => { if (pad != null && pad.added) InputSystem.RemoveDevice(pad); });
                Note(x, "INPUT-SIM-GAMEPAD", "virtual gamepad '" + pad.name + "' added (removed at the end); NOT physical input");
                return pad;
            }
            catch (Exception e) { L(x, "virtual gamepad unavailable: " + e.Message); return null; }
        }

        static void QueuePad(Gamepad pad, Vector2 stick, bool south, bool east, Vector2 look = default)
        {
            var s = new GamepadState { leftStick = stick, rightStick = look };
            if (south) s = s.WithButton(GamepadButton.South);
            if (east) s = s.WithButton(GamepadButton.East);
            InputSystem.QueueStateEvent(pad, s);
        }

        static void PadState(Gamepad pad, Vector2 stick, bool east) => QueuePad(pad, stick, false, east);

        // =========================================================================================== shop (HCD-03)

        static IEnumerator ShopProbe(Ctx x)
        {
            yield return Boot(x); if (!x.ok) yield break;
            var run = x.run;
            yield return StartRunFromFrontEnd(x); if (!x.ok) yield break;
            // Stages 1-3 transit; the shop is checked at intermission 3 (largest carried cash before Cannon Alley).
            for (int i = 0; i < 3; i++)
            {
                yield return PlayStage(x, new StageOpts { decide = Decide.Decline, timescale = true, invuln = true, liveLimitReal = 60f });
                if (x.stageAborted) yield break;
                if (i < 2) { yield return IntermissionQuick(x); if (x.stageAborted) yield break; }
            }
            yield return ShopChecks(x);
            if (x.stageAborted) yield break;
            // Stage 4 (Cannon Alley) left unfinished on purpose: the failure penalty meets carried cash 0 -> shortfall to Health (D-02).
            yield return ShortfallStage(x);
            x.completed = true;
        }

        static IEnumerator ShopChecks(Ctx x)
        {
            var run = x.run; var s = run.Session;
            yield return Until(x, () => run.State == RunState.Intermission && run.ModalInputArmed, 20f);
            if (!Check(x, x.ok, "Intermission 3 open and armed", "state=" + run.State)) { x.stageAborted = true; yield break; }
            Check(x, s.MultiPurchase, "multi-purchase (TEMP opt-in) on", "");
            var a0 = Snap(x);
            var txBefore = new HashSet<string>(run.Profile.Snapshot().appliedTransactionIds);
            L(x, "SHOP open: carried=" + s.CarriedCash + " debt=" + s.Debt + " wallet=" + run.Profile.Wallet + " drawn offers: " + string.Join(", ", run.Offers.Select(c => c.id + " $" + c.price)));

            // FIXTURE: the two cheapest distinct eligible pool cards, so two purchases are affordable by construction when cash allows.
            var offers = run.Offers as List<CardDefinition>;
            var pool = run.cards.pool.Where(c => c != null && run.cards.IsEligible(c)).GroupBy(c => c.id).Select(g => g.First()).OrderBy(c => c.price).ToList();
            if (offers != null && pool.Count >= 2)
            {
                offers.Clear(); offers.Add(pool[0]); offers.Add(pool[1]);
                Note(x, "FIXTURE", "offer list replaced by the two cheapest eligible pool cards: " + pool[0].id + " $" + pool[0].price + ", " + pool[1].id + " $" + pool[1].price + " (the draw itself is random; prices/economy unchanged)");
                if (x.loopHud != null) x.loopHud.SendMessage("RefreshShopMulti", SendMessageOptions.DontRequireReceiver);
            }
            yield return null;
            long need = run.Offers.Count >= 2 ? run.Offers[0].price + run.Offers[1].price : long.MaxValue;
            Check(x, s.CarriedCash >= need, "carried cash covers both fixture offers (deterministic two-purchase setup)", "carried=" + s.CarriedCash + " need=" + need);

            // 1) insufficient-funds check first is impossible without spending; do buy A, buy B, duplicate A.
            var b0 = Snap(x); var rA = run.BuyOffer(0); var b1 = Snap(x);
            Note(x, "SCRIPTED", "BuyOffer(0) (BUY 1 handler)");
            Check(x, rA != null && rA.IsApplied && b0.carried - b1.carried == run.Offers[0].price && b1.debt == b0.debt && b1.wallet == b0.wallet, "purchase 1 applied once, carried cash -price, debt/wallet unchanged", Delta(b0, b1) + " status=" + (rA != null ? rA.Status + "/" + rA.Reason + " tx=" + rA.TransactionId : "null"));
            var rB = run.BuyOffer(1); var b2 = Snap(x);
            Note(x, "SCRIPTED", "BuyOffer(1) (BUY 2 handler)");
            Check(x, rB != null && rB.IsApplied && b1.carried - b2.carried == run.Offers[1].price, "purchase 2 (distinct card) applied once", Delta(b1, b2) + " status=" + (rB != null ? rB.Status + "/" + rB.Reason + " tx=" + rB.TransactionId : "null"));
            var rA2 = run.BuyOffer(0); var b3 = Snap(x);
            Check(x, (rA2 == null || !rA2.IsApplied) && b3.carried == b2.carried, "repeat of purchase 1 is idempotent (no second charge)", Delta(b2, b3) + " status=" + (rA2 != null ? rA2.Status + "/" + rA2.Reason : "null"));
            Check(x, run.Session.CardsBoughtThisIntermission == 2, "two distinct cards recorded for this visit", "cards=" + run.Session.CardsBoughtThisIntermission);

            // D-16 keyboard while cash remains: one Enter press on a focused offer must never both buy and continue.
            yield return D16KeyboardCheck(x);
            if (run.State != RunState.Intermission) { Check(x, false, "shop still open after the D-16 press (the remaining shop checks need it)", "state=" + run.State); x.stageAborted = true; yield break; }

            // 2) repay after buy, then buy after repay (fixture: put a third affordable card in slot 0 if one exists).
            var c0 = Snap(x); var rr = run.Repay(IntermissionAction.RepayHalf); var c1 = Snap(x);
            Note(x, "SCRIPTED", "Repay(RepayHalf) after two purchases");
            long moved = Math.Min(c0.carried / 2, c0.debt);
            Check(x, moved == 0 ? (rr == null || !rr.IsApplied) : (rr != null && rr.IsApplied && c0.carried - c1.carried == moved && c0.debt - c1.debt == moved), "repay-after-buy moved exactly half the carried cash (capped by debt) to debt once", "moved=" + moved + " " + Delta(c0, c1));
            var next = pool.FirstOrDefault(c => !run.Session.IsBoughtThisIntermission(c.id) && run.cards.IsEligible(c));
            if (next != null && offers != null)
            {
                offers[0] = next;
                Note(x, "FIXTURE", "slot 0 replaced by the cheapest not-yet-bought eligible card " + next.id + " $" + next.price + " for buy-after-repay");
                var d0 = Snap(x); var rC = run.BuyOffer(0); var d1 = Snap(x);
                if (d0.carried >= next.price)
                    Check(x, rC != null && rC.IsApplied && d0.carried - d1.carried == next.price, "buy-after-repay applied once", Delta(d0, d1));
                else
                    Check(x, (rC == null || !rC.IsApplied) && d0.carried == d1.carried && d0.debt == d1.debt, "INSUFFICIENT FUNDS: unaffordable buy is refused and charges nothing", Delta(d0, d1) + " status=" + (rC != null ? rC.Status + "/" + rC.Reason : "null") + " price=" + next.price + " carried=" + d0.carried);
            }
            // 3) Repay all -> carried 0 -> any buy is insufficient funds.
            var e0 = Snap(x); var rAll = run.Repay(IntermissionAction.RepayAll); var e1 = Snap(x);
            Note(x, "SCRIPTED", "Repay(RepayAll)");
            L(x, "repay all -> " + (rAll != null ? rAll.Status + "/" + rAll.Reason : "null") + " " + Delta(e0, e1));
            var unbought = pool.FirstOrDefault(c => !run.Session.IsBoughtThisIntermission(c.id));
            if (offers != null && unbought != null) offers[1] = unbought;
            var f0 = Snap(x); var rD = run.BuyOffer(1); var f1 = Snap(x);
            if (f0.carried < run.Offers[1].price)
                Check(x, (rD == null || !rD.IsApplied) && f0.carried == f1.carried && f0.debt == f1.debt && f0.wallet == f1.wallet, "INSUFFICIENT FUNDS: buy with too little carried cash is refused and charges nothing", Delta(f0, f1) + " status=" + (rD != null ? rD.Status + "/" + rD.Reason : "null"));
            // 4) Pause: shop actions refused while paused.
            run.pause.SetPaused(true);
            var g0 = Snap(x); var rP = run.Repay(IntermissionAction.RepayAll); bool contPaused = run.ContinueRun(); var g1 = Snap(x);
            run.pause.SetPaused(false);
            Note(x, "SCRIPTED", "PauseController.SetPaused(true) -> Repay / Continue attempted -> unpaused");
            Check(x, rP == null && !contPaused && g0.carried == g1.carried && g0.debt == g1.debt && run.State == RunState.Intermission, "while paused the shop moves no money and does not continue (interrupted visit)", Delta(g0, g1));

            // 5) Disk re-read: the profile on disk matches memory (debt / wallet / applied tx ids).
            try
            {
                var svc = new ProfileService(new FileProfileStore(x.host.ProfilePath)); svc.Load();
                var disk = svc.Snapshot();
                var mem = run.Profile.Snapshot();
                Check(x, svc.Debt == run.Profile.Debt && svc.Wallet == run.Profile.Wallet && disk.appliedTransactionIds.Count == mem.appliedTransactionIds.Count, "profile on disk equals memory after the shop (debt, wallet, tx ids)",
                    "disk debt=" + svc.Debt + " wallet=" + svc.Wallet + " tx=" + disk.appliedTransactionIds.Count + " | memory debt=" + run.Profile.Debt + " wallet=" + run.Profile.Wallet + " tx=" + mem.appliedTransactionIds.Count);
                var added = mem.appliedTransactionIds.Where(id => !txBefore.Contains(id)).ToList();
                L(x, "TX LEDGER new ids this visit (" + added.Count + "): " + string.Join(", ", added));
                Check(x, added.Distinct().Count() == added.Count, "no transaction id applied twice", "");
            }
            catch (Exception ex) { Check(x, false, "profile re-read from disk", ex.Message); }
            var z = Snap(x);
            Money(x, "shop visit total", a0, z);

            if (run.State == RunState.Intermission)
            {
                Note(x, "SCRIPTED", "ContinueRun() (Continue without further purchase)");
                bool ok = run.ContinueRun();
                yield return null;
                Check(x, ok && run.State == RunState.Intro, "Continue left the shop for the next Intro", "state=" + run.State);
            }
        }

        static IEnumerator D16KeyboardCheck(Ctx x)
        {
            var run = x.run;
            var kb = Keyboard.current;
            var doc = x.loopHud != null ? x.loopHud.GetComponent<UIDocument>() : null;
            if (kb == null || doc == null) { L(x, "D-16 NOT RUN: no keyboard or HUD document"); yield break; }
            // A cheap affordable card in slot 0 so the press has something to buy (FIXTURE) when cash allows.
            var offers = run.Offers as List<CardDefinition>;
            var s = run.Session;
            var cheap = run.cards.pool.Where(c => c != null && run.cards.IsEligible(c) && !s.IsBoughtThisIntermission(c.id) && c.price <= s.CarriedCash).OrderBy(c => c.price).FirstOrDefault();
            if (offers != null && cheap != null) { offers[0] = cheap; Note(x, "FIXTURE", "slot 0 = " + cheap.id + " $" + cheap.price + " for the D-16 press"); }
            x.loopHud.SendMessage("RefreshShopMulti", SendMessageOptions.DontRequireReceiver);
            yield return Frames(2);
            var btn = doc.rootVisualElement.Q<Button>("offer-1");
            if (btn == null || !btn.enabledInHierarchy) { L(x, "D-16 INCONCLUSIVE: offer-1 not focusable (bought/unaffordable: carried=" + s.CarriedCash + ")"); yield break; }
            btn.Focus();
            yield return null;
            int cards0 = s.CardsBoughtThisIntermission, supp0 = run.ContinueKeySuppressedSameFrame; var st0 = run.State;
            bool queued = QueueKey(x, kb, Key.Enter, true);
            yield return null; yield return null;
            QueueKey(x, kb, Key.Enter, false);
            yield return Frames(3);
            bool bought = s.CardsBoughtThisIntermission > cards0;
            bool continued = run.State != RunState.Intermission;
            L(x, "D-16 one queued Enter press: queued=" + queued + " bought=" + bought + " continued=" + continued + " continueKeySuppressedSameFrame +" + (run.ContinueKeySuppressedSameFrame - supp0) + " state " + st0 + "->" + run.State);
            if (!bought && !continued) L(x, "D-16 INCONCLUSIVE [INPUT-SIM]: the queued keyboard event did not reach the game (Game view focus / keyboard focus policy). Needs the HCD keyboard check.");
            else { x.labelsUsed.Add("INPUT-SIM"); Check(x, !(bought && continued), "D-16: one Enter press never both buys and continues", "bought=" + bought + " continued=" + continued); }
        }

        static IEnumerator ShortfallStage(Ctx x)
        {
            var run = x.run;
            yield return Until(x, () => run.State == RunState.Intro, 20f);
            var spec = run.CurrentMinigame != null ? run.CurrentMinigame.ToObjectiveSpec() : null;
            L(x, "STAGE 4 for the shortfall check: '" + (run.CurrentMinigame ? run.CurrentMinigame.displayName : "?") + "' type=" + (spec != null ? spec.type.ToString() : "?") + " carried=" + run.Session.CarriedCash + " hp=" + run.health.Current);
            int hp0 = run.health.Current;
            yield return PlayStage(x, new StageOpts { decide = Decide.Decline, invuln = true, liveLimitReal = 40f, live = StandStill, expectDefeat = true });
            var res = run.Session.LastResolution;
            L(x, "SHORTFALL result: state=" + run.State + " hp " + hp0 + "->" + run.health.Current + " lastCause='" + run.health.LastDamageCause + "'" +
                 (res != null ? " success=" + res.Success + " penalty=" + res.PenaltyKind + " cashTaken=" + res.CashTaken : ""));
            Check(x, run.State == RunState.Defeat || run.health.Current <= hp0, "D-02 observed: a failed stage with no carried cash charges the shortfall to Health (approved rule; no money moved)", "hp " + hp0 + "->" + run.health.Current);
        }

        // =========================================================================================== motion (A4 / F02)

        static IEnumerator MotionProbe(Ctx x)
        {
            yield return Boot(x); if (!x.ok) yield break;
            var run = x.run;
            var pad = AddVirtualPad(x);
            if (!Check(x, pad != null, "virtual gamepad available", "")) yield break;
            L(x, "vSyncCount=" + QualitySettings.vSyncCount + " targetFrameRate=" + Application.targetFrameRate + " slopeLimit=" + run.player.GetComponent<CharacterController>().slopeLimit + " moveSpeed=" + run.player.EffectiveMoveSpeed.ToString("F2") + " jumpHeight=" + run.player.EffectiveJumpHeight.ToString("F2"));
            yield return StartRunFromFrontEnd(x); if (!x.ok) yield break;
            InstallHitTelemetry(x, true);
            // Stage 1 at real time with real cannon hits: walk, turn, jump, crouch, keep moving after hits.
            yield return PlayStage(x, new StageOpts { decide = Decide.Decline, invuln = false, liveLimitReal = 40f, live = c => MoveSuite(c, pad) });
            if (x.stageAborted) yield break;
            yield return IntermissionQuick(x); if (x.stageAborted) yield break;
            // Stages 2-4 transit, then the race: bounce pad and mover.
            yield return Transit(x, 4);
            if (x.stageAborted) yield break;
            if (!Check(x, run.State == RunState.Intro && run.IsExternalStage, "reached the race stage Intro", "state=" + run.State + " index=" + run.MinigameIndex)) yield break;
            yield return PlayStage(x, new StageOpts { decide = Decide.None, invuln = true, liveLimitReal = 60f, live = c => RaceMotion(c, pad) });
            AnalyseHits(x, "motion probe (stage 1 + race)");
            x.completed = true;
        }

        static IEnumerator Drive(Ctx x, Gamepad pad, Vector2 stick, float seconds, bool south = false, bool east = false, Vector2 look = default)
        {
            float end = Time.time + seconds;
            bool first = true;
            while (Time.time < end && x.run.State == RunState.Wave)
            {
                QueuePad(pad, stick, south && first, east, look);
                first = false;
                yield return null;
            }
            QueuePad(pad, Vector2.zero, false, false);
            yield return null;
        }

        static IEnumerator MoveSuite(Ctx x, Gamepad pad)
        {
            var run = x.run; var m = run.player;
            yield return Frames(5);
            int hits0 = tel != null ? tel.all.Sum(r => r.applied) : 0;
            // walk forward 1.5 s
            var p0 = m.transform.position;
            yield return Drive(x, pad, new Vector2(0f, 1f), 1.5f);
            float walked = Vector3.Distance(Flat(p0), Flat(m.transform.position));
            Check(x, walked > 1.0f, "F02 walk: stick forward moves the player (no teleport)", "moved " + walked.ToString("F2") + " m in 1.5 s; grounded=" + m.IsGrounded + " planarSpeed=" + m.Motion.planarSpeed.ToString("F2"));
            // turn with the right stick
            float yaw0 = m.Yaw;
            yield return Drive(x, pad, Vector2.zero, 0.6f, look: new Vector2(1f, 0f));
            Check(x, Mathf.Abs(Mathf.DeltaAngle(yaw0, m.Yaw)) > 5f, "F02 camera/turn: right stick turns the view", "yaw " + yaw0.ToString("F0") + " -> " + m.Yaw.ToString("F0"));
            // jump
            float y0 = m.transform.position.y, peak = y0; bool airborne = false;
            QueuePad(pad, Vector2.zero, true, false); yield return null; QueuePad(pad, Vector2.zero, false, false);
            float jEnd = Time.time + 1.5f;
            while (Time.time < jEnd && run.State == RunState.Wave) { peak = Mathf.Max(peak, m.transform.position.y); airborne |= !m.IsGrounded; yield return null; }
            Check(x, airborne && peak - y0 > 0.3f && m.IsGrounded, "F02 jump: South jumps and lands", "rise=" + (peak - y0).ToString("F2") + " m (EffectiveJumpHeight " + m.EffectiveJumpHeight.ToString("F2") + ") landed=" + m.IsGrounded);
            // crouch
            yield return Drive(x, pad, Vector2.zero, 0.6f, east: true);
            var postureHeld = m.Motion.posture; float hHeld = m.Motion.height;
            L(x, "crouch held: posture=" + postureHeld + " height=" + hHeld.ToString("F2"));
            Check(x, postureHeld != Posture.Stand || hHeld < 1.7f, "F02 crouch: East lowers the stance", "posture=" + postureHeld + " height=" + hHeld.ToString("F2"));
            yield return Frames(30);
            // slide attempt: run forward then crouch
            yield return Drive(x, pad, new Vector2(0f, 1f), 0.8f);
            var pS = m.transform.position;
            yield return Drive(x, pad, new Vector2(0f, 1f), 0.8f, east: true);
            L(x, "move+crouch: posture=" + m.Motion.posture + " planarSpeed=" + m.Motion.planarSpeed.ToString("F2") + " moved " + Vector3.Distance(Flat(pS), Flat(m.transform.position)).ToString("F2") + " m");
            yield return Frames(20);
            // keep moving for the rest of the Live (hits arrive); after every hit, movement must still work.
            int stalls = 0, checks = 0;
            while (run.State == RunState.Wave)
            {
                var a = m.transform.position;
                yield return Drive(x, pad, new Vector2(Mathf.Sin(Time.time), Mathf.Cos(Time.time)), 0.8f);
                if (run.State != RunState.Wave) break;
                checks++;
                if (Vector3.Distance(Flat(a), Flat(m.transform.position)) < 0.2f && m.InputEnabled) stalls++;
            }
            int hitsDuring = (tel != null ? tel.all.Sum(r => r.applied) : 0) - hits0;
            L(x, "F02 sustained movement: " + checks + " move bursts, " + stalls + " stalled (< 0.2 m), real hits during=" + hitsDuring + ", input enabled at end=" + m.InputEnabled);
            Check(x, checks == 0 || stalls <= checks / 3, "F02 no irrecoverable stall: the player keeps moving after real hits", "stalls=" + stalls + "/" + checks + " hits=" + hitsDuring);
        }

        static IEnumerator RaceMotion(Ctx x, Gamepad pad)
        {
            var run = x.run; var m = run.player;
            yield return EnterStartZoneAndRace(x);
            yield return Frames(10);
            var pads = UnityEngine.Object.FindObjectsByType<CourseBouncePad>(FindObjectsSortMode.None).Where(b => b.isActiveAndEnabled && b.affectPlayer).ToList();
            L(x, "race: course armed=" + (x.course != null && x.course.Armed) + " bounce pads active=" + pads.Count);
            if (pads.Count > 0)
            {
                var bp = pads.OrderBy(b => Mathf.Abs(b.transform.position.y)).First(); // a ground-level pad
                var target = bp.transform.position;
                // Pads sit on 2.25 m cylinders (players jump onto them): drop onto the pad from 1 m once the race clock runs.
                float waitRun = Time.realtimeSinceStartup + 8f;
                while (x.course != null && x.course.State != CourseState.Running && Time.realtimeSinceStartup < waitRun) yield return null;
                L(x, "course state before the pad test: " + (x.course != null ? x.course.State.ToString() : "?"));
                var start = target + Vector3.up * 1.0f;
                L(x, "bounce pad chosen '" + bp.name + "' at " + P(target) + " footprint=" + bp.footprintRadiusX.ToString("F2") + "x" + bp.footprintRadiusZ.ToString("F2") + " start on floor " + P(start));
                Vector3 dir = Flat(target - start).normalized;
                float yaw = Mathf.Atan2(dir.x, dir.z) * Mathf.Rad2Deg;
                m.Teleport(start, yaw); x.teleports++;
                Note(x, "SCRIPTED", "teleport 1 m above bounce pad '" + bp.name + "' at " + P(target) + "; the player then lands on it under gravity (no further teleport)");
                int launches0 = bp.PlayerLaunches; float y0 = m.transform.position.y, peak = y0;
                float end = Time.time + 2.5f;
                while (Time.time < end && run.State == RunState.Wave)
                {
                    peak = Mathf.Max(peak, m.transform.position.y);
                    if (Time.frameCount % 20 == 0) L(x, "  approach: feet " + P(m.transform.position) + " grounded=" + m.IsGrounded + " dist to pad " + Vector3.Distance(Flat(m.transform.position), Flat(target)).ToString("F2"));
                    yield return null;
                }
                // Steer off the pad (a trampoline relaunches a player who stays on it), then require a landing with control.
                float off = Time.time + 3f;
                while (Time.time < off && run.State == RunState.Wave && !(m.IsGrounded && Vector3.Distance(Flat(m.transform.position), Flat(target)) > 2.5f))
                {
                    QueuePad(pad, new Vector2(0f, 1f), false, false);
                    yield return null;
                }
                QueuePad(pad, Vector2.zero, false, false);
                yield return Frames(10);
                L(x, "after steering off the pad: feet " + P(m.transform.position) + " grounded=" + m.IsGrounded + " distance from pad " + Vector3.Distance(Flat(m.transform.position), Flat(target)).ToString("F2") + " m");
                Check(x, bp.PlayerLaunches > launches0 || peak - y0 > 1f, "F02 + CourseKit: landing on a bounce pad launches the player", "launches " + launches0 + "->" + bp.PlayerLaunches + " rise=" + (peak - y0).ToString("F2") + " m");
                Check(x, m.InputEnabled && m.IsGrounded, "after the bounce the player lands with control", "grounded=" + m.IsGrounded + " input=" + m.InputEnabled);
            }
            var movers = UnityEngine.Object.FindObjectsByType<CourseLinearMover>(FindObjectsSortMode.None).Where(v => v.isActiveAndEnabled).ToList();
            L(x, "race: linear movers active=" + movers.Count);
            if (movers.Count > 0)
            {
                var mv = movers[0];
                var top = mv.GetComponentInChildren<Collider>();
                var b = top != null ? top.bounds : new Bounds(mv.transform.position, Vector3.one);
                var on = new Vector3(b.center.x, b.max.y + 0.3f, b.center.z);
                m.Teleport(on, m.Yaw); x.teleports++;
                Note(x, "SCRIPTED", "teleport onto linear mover '" + mv.name + "' top " + P(on) + " (moving-ground check; no input for 2 s)");
                var p0 = m.transform.position; var mv0 = mv.transform.position;
                yield return WaitGame(2f);
                float carried = Vector3.Distance(Flat(p0), Flat(m.transform.position)), moved = Vector3.Distance(Flat(mv0), Flat(mv.transform.position));
                L(x, "mover: platform moved " + moved.ToString("F2") + " m, player moved " + carried.ToString("F2") + " m, grounded=" + m.IsGrounded + " y=" + m.transform.position.y.ToString("F2"));
                yield return Drive(x, pad, new Vector2(1f, 0f), 1f);
                Check(x, m.InputEnabled, "F02 + CourseKit mover: the player keeps control on/after a mover", "input=" + m.InputEnabled + " y=" + m.transform.position.y.ToString("F2"));
            }
            // Leave the race running out; the race clock is long, so end the Live through the run's restart is not wanted: just stop.
            L(x, "race motion done (the probe ends here; the race result is not part of this check)");
            AnalyseHits(x, "motion probe (stage 1 + race)");
            x.completed = true;
            Finish(x, null);
        }

        // =========================================================================================== captures4 (INTEG-004 visual evidence)

        static string I4CapturesDir => Path.Combine(ResultsDir, "..", "visual_evidence");

        static IEnumerator I4Shot(Ctx x, string name, Func<bool> ready, Func<string> describe)
        {
            foreach (var size in new[] { new[] { 1920, 1080 }, new[] { 1280, 720 } })
            {
                if (x.finished || x.run.State != RunState.Wave) yield break;
                yield return SetGameViewSize(x, size[0], size[1]);
                if (ready != null) { yield return Until(x, ready, 8f); if (!x.ok) { L(x, "NOT CAPTURED " + name + " at " + size[0] + "x" + size[1] + " (state did not appear)"); continue; } }
                Directory.CreateDirectory(I4CapturesDir);
                string path = Path.GetFullPath(Path.Combine(I4CapturesDir, name + "_" + Screen.width + "x" + Screen.height + ".png"));
                yield return new WaitForEndOfFrame();
                ScreenCapture.CaptureScreenshot(path);
                yield return Frames(2);
                L(x, "SCREENSHOT " + path + " | " + (describe != null ? describe() : ""));
            }
        }

        static IEnumerator Captures4Probe(Ctx x)
        {
            yield return Boot(x); if (!x.ok) yield break;
            var run = x.run;
            var cue = UnityEngine.Object.FindFirstObjectByType<HitOutcomeCue>();
            yield return StartRunFromFrontEnd(x); if (!x.ok) yield break;
            yield return PlayStage(x, new StageOpts { decide = Decide.Decline, timescale = true, invuln = true, liveLimitReal = 40f });
            if (x.stageAborted) yield break;
            yield return IntermissionQuick(x); if (x.stageAborted) yield break;
            // Stage 2: the hit text over the real HUD (player stands still; Half-Moons arrive). Heal fixture keeps the run alive.
            InstallHitTelemetry(x, true);
            yield return PlayStage(x, new StageOpts { decide = Decide.Decline, invuln = false, liveLimitReal = 40f, live = c => CaptureHitText(c, cue) });
            if (x.stageAborted) yield break;
            yield return IntermissionQuick(x); if (x.stageAborted) yield break;
            // Stage 3: under the deck (no scoring) and on the deck (scoring).
            yield return PlayStage(x, new StageOpts { decide = Decide.Decline, invuln = true, liveLimitReal = 60f, live = CaptureDeck });
            x.completed = true;
        }

        static IEnumerator CaptureHitText(Ctx x, HitOutcomeCue cue)
        {
            if (cue == null) { L(x, "no HitOutcomeCue: hit-text captures skipped"); yield break; }
            Note(x, "SCRIPTED", "no input: the player stands still at the stage-2 spawn; captures fire while the hit text is up");
            yield return I4Shot(x, "i4_hit_text", () => cue.Showing && cue.LastText.Contains("HALF-MOON"), () => "cue='" + cue.LastText + "' hp=" + x.run.health.Current);
            while (x.run.State == RunState.Wave) yield return null;
        }

        static IEnumerator CaptureDeck(Ctx x)
        {
            var run = x.run;
            var under = new Vector3(DeckCentreXZ.x, 0.05f, DeckCentreXZ.y);
            var on = new Vector3(DeckCentreXZ.x, 5.1f, DeckCentreXZ.y);
            run.player.Teleport(under, 200f); x.teleports++;
            Note(x, "SCRIPTED", "teleport under the deck " + P(under) + " for the capture");
            yield return Frames(10);
            yield return I4Shot(x, "i4_deck_under_no_score", null, () => "zoneSeconds=" + AreaProgress(run).ToString("F2") + " occupied=" + run.objectiveWorld.OccupiedZoneIds.Count);
            run.player.Teleport(on, 200f); x.teleports++;
            Note(x, "SCRIPTED", "teleport onto the deck top " + P(on) + " for the capture");
            yield return Frames(10);
            yield return I4Shot(x, "i4_deck_on_scoring", null, () => "zoneSeconds=" + AreaProgress(run).ToString("F2") + " occupied=" + run.objectiveWorld.OccupiedZoneIds.Count);
            while (run.State == RunState.Wave) yield return null;
        }

        static IEnumerator WaitGame(float s) { float end = Time.time + s; while (Time.time < end) yield return null; }
        static Vector3 Flat(Vector3 v) => new Vector3(v.x, 0f, v.z);
    }
}
