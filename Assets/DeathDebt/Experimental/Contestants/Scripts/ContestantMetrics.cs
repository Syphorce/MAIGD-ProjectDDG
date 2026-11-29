using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

namespace DeathDebt.Experimental.Contestants
{
    /// <summary>
    /// TNC-NPC-001 measurement (NPC-R09): one record per attempt, written as JSON under
    /// <c>persistentDataPath/NPC001/</c> (outside the repository). Frame times are sampled every frame while Live; clustering
    /// (mean nearest-neighbour distance), heading correlation (|mean unit velocity| of moving contestants, 1 = all the same way)
    /// and live hazard counts are sampled at 4 Hz while Live. These numbers describe behaviour; they never decide whether it is fun.
    /// </summary>
    public class ContestantMetrics
    {
        [Serializable]
        public class VictoryRecord
        {
            public string runId;
            public long pot, sharePerSurvivor, houseRemainder, humanBanked, walletBefore, walletAfter, debtAtRunStart, debtAfter, debtDeductionsThisRun;
            public int survivors;
            public string[] npcSurvivors;
        }

        [Serializable]
        public class EliminationEvent { public float t; public string who, archetype, cause, minigame; public int livingAfter; }

        [Serializable]
        public class ShotEvent { public float t; public int livingNpcs; public bool human, extra; }

        [Serializable]
        public class NpcRow
        {
            public string id, archetype, look, outcome;
            public int shotsTargeted, hits, damage, jumps, slides, items, knockdowns, cannonImpacts, knockdownRecoveries, decisions, evasions, evasiveJumps, evasiveSlides, stuckEvents, threatsNoticed, threatsMissed;
            public float zoneSeconds;
            public long sessionBalance;
        }

        [Serializable]
        public class AttemptRecord
        {
            public int attempt, seed, npcsAtStart, contestantsAtStart, survivorsAtEnd, livingNpcsAtEnd;
            public string startedUtc, endedReason = "", outcome = "", movementProfile, platform;
            public bool editor, humanAutopilot, humanInvulnerable;
            public float liveSeconds, attemptSeconds;
            public int shotsTotal, shotsAtHuman, shotsAtNpcs, extraShots, humanDamage, npcDamage, humanItems, npcItems, humanJumps;
            public float humanZoneSeconds;
            public int liveHazardMax; public float liveHazardMean;
            public float clusterMeanNN, clusterMinNN, headingCorrelationMean;
            public float frameP50ms, frameP95ms, frameP99ms, frameMaxMs, frameOver33Pct; public int frameSamples;
            public List<EliminationEvent> eliminations = new List<EliminationEvent>();
            public List<ShotEvent> shots = new List<ShotEvent>();
            public List<NpcRow> npcs = new List<NpcRow>();
            public VictoryRecord victory;
            // TNC-NPC-002 physical comedy
            public int ragdollHitsNpc, humanRagdolls, npcRecoveries, watchdogResets, downHitsIgnored, maxSimultaneousDown, maxSimultaneousAirborne;
            public float peakHipsHeight;
            public int turretsThisMinigame;
            public float multiDownP50ms, multiDownP95ms, multiDownP99ms, multiDownOver33Pct; public int multiDownFrames;
        }

        public AttemptRecord Current { get; private set; }
        public List<AttemptRecord> Completed { get; } = new List<AttemptRecord>();
        public string LastWrittenPath { get; private set; } = "";
        /// <summary>Override for the output folder (QA tooling); empty = persistentDataPath/NPC001.</summary>
        public static string OutputFolderOverride = "";

        readonly List<float> frameMs = new List<float>(8192);
        readonly List<float> multiDownMs = new List<float>(2048);
        float sampleTimer, startTime;
        double nnSum, headingSum, liveSum; int nnCount, headingCount, liveCount; float nnMin = float.MaxValue;
        readonly List<Vector3> pts = new List<Vector3>();
        readonly List<Vector3> vels = new List<Vector3>();
        int humanJumpsAtStart;

        public void BeginAttempt(ContestantDirector d, int index)
        {
            Current = new AttemptRecord
            {
                attempt = index, seed = d.config.seed, npcsAtStart = d.Roster.Count, contestantsAtStart = d.Roster.Count + 1,
                startedUtc = DateTime.UtcNow.ToString("o"), editor = Application.isEditor, platform = Application.platform.ToString(),
                humanAutopilot = d.config.qaHumanAutopilot, humanInvulnerable = d.config.qaHumanInvulnerable,
                movementProfile = d.human != null && d.human.feel != null ? d.human.feel.name : "(none)",
            };
            frameMs.Clear();
            multiDownMs.Clear();
            sampleTimer = 0f; startTime = Time.time;
            nnSum = headingSum = liveSum = 0; nnCount = headingCount = liveCount = 0; nnMin = float.MaxValue;
        }

        public void RunStarted(ContestantDirector d) { if (Current != null) Current.startedUtc = DateTime.UtcNow.ToString("o"); }

        public void Tick(ContestantDirector d, bool live)
        {
            if (Current == null || !live) return;
            float dt = Time.unscaledDeltaTime;
            frameMs.Add(dt * 1000f);
            Current.liveSeconds += Time.deltaTime;
            // NPC-002: how many contestants are down / airborne right now (every frame, for the maxima and the multi-down frame times).
            int down = 0, air = 0;
            foreach (var a in d.Roster)
            {
                if (!a.gameObject.activeInHierarchy || !a.IsDown) continue;
                down++;
                var rig = a.Reaction.Ragdoll;
                if (rig != null && rig.IsPhysical && rig.Hips != null && rig.Hips.transform.position.y - a.transform.position.y > 1.25f) air++;
            }
            var hr = d.HumanReaction;
            if (hr != null && hr.Current != HazardLabReactionController.State.Controlled) down++;
            Current.maxSimultaneousDown = Mathf.Max(Current.maxSimultaneousDown, down);
            Current.maxSimultaneousAirborne = Mathf.Max(Current.maxSimultaneousAirborne, air);
            if (down >= 3) multiDownMs.Add(dt * 1000f);
            sampleTimer -= Time.deltaTime;
            if (sampleTimer > 0f) return;
            sampleTimer = 0.25f;
            liveSum += d.registry.CountLive(); liveCount++;
            Current.liveHazardMax = Mathf.Max(Current.liveHazardMax, d.registry.CountLive());
            pts.Clear(); vels.Clear();
            foreach (var p in d.LivingPositions) pts.Add(p);
            if (pts.Count >= 2)
            {
                double s = 0;
                for (int i = 0; i < pts.Count; i++)
                {
                    float best = float.MaxValue;
                    for (int j = 0; j < pts.Count; j++) if (i != j) best = Mathf.Min(best, Vector2.Distance(new Vector2(pts[i].x, pts[i].z), new Vector2(pts[j].x, pts[j].z)));
                    s += best; nnMin = Mathf.Min(nnMin, best);
                }
                nnSum += s / pts.Count; nnCount++;
            }
            if (!d.humanHealth.IsDefeated) AddVel(d.human.Velocity);
            foreach (var a in d.Roster) if (a.Alive) AddVel(a.Motor.Velocity);
            if (vels.Count >= 2)
            {
                Vector3 sum = Vector3.zero;
                foreach (var v in vels) sum += v;
                headingSum += sum.magnitude / vels.Count; headingCount++;
            }
        }

        void AddVel(Vector3 v) { v.y = 0f; if (v.magnitude > 0.5f) vels.Add(v.normalized); }

        public void Shot(ContestantDirector d, bool human, bool extra)
        {
            if (Current == null) return;
            Current.shotsTotal++;
            if (human) Current.shotsAtHuman++; else Current.shotsAtNpcs++;
            if (extra) Current.extraShots++;
            Current.shots.Add(new ShotEvent { t = Time.time - startTime, livingNpcs = d.LivingNpcCount, human = human, extra = extra });
        }

        public void NpcDamage(ContestantAgent a, int dmg, HazardDefinition def) { if (Current != null) Current.npcDamage += dmg; }
        public void HumanDamage(int dmg) { if (Current != null) Current.humanDamage += dmg; }
        public void HumanItem() { if (Current != null) Current.humanItems++; }
        public void NpcItem() { if (Current != null) Current.npcItems++; }
        public void HumanZone(float dt) { if (Current != null) Current.humanZoneSeconds += dt; }

        public void Elimination(ContestantDirector d, ContestantAgent a)
        {
            if (Current == null) return;
            Current.eliminations.Add(new EliminationEvent
            {
                t = Time.time - startTime, who = a.DisplayName, archetype = a.Archetype.ToString(), cause = a.EliminationCause,
                minigame = d.run.CurrentMinigame != null ? d.run.CurrentMinigame.name : "", livingAfter = d.LivingNpcCount,
            });
        }

        public void Outcome(ContestantDirector d, string outcome) { if (Current != null) Current.outcome = outcome; }
        public void Victory(VictoryRecord v) { if (Current != null) Current.victory = v; }

        /// <summary>Closes the current record (restart / QA snapshot), fills the summaries and writes it. Returns the record.</summary>
        public AttemptRecord EndAttempt(ContestantDirector d, string why)
        {
            var r = Current;
            if (r == null) return null;
            Fill(d, r, why);
            Completed.Add(r);
            Write(r);
            Current = null;
            return r;
        }

        /// <summary>Summaries of the current record without closing it (QA probes).</summary>
        public AttemptRecord Snapshot(ContestantDirector d)
        {
            if (Current != null) Fill(d, Current, "snapshot");
            return Current;
        }

        void Fill(ContestantDirector d, AttemptRecord r, string why)
        {
            r.endedReason = why;
            r.attemptSeconds = Time.time - startTime;
            r.livingNpcsAtEnd = d.LivingNpcCount;
            r.survivorsAtEnd = d.LivingContestants;
            r.liveHazardMean = liveCount > 0 ? (float)(liveSum / liveCount) : 0f;
            r.clusterMeanNN = nnCount > 0 ? (float)(nnSum / nnCount) : 0f;
            r.clusterMinNN = nnMin < float.MaxValue ? nnMin : 0f;
            r.headingCorrelationMean = headingCount > 0 ? (float)(headingSum / headingCount) : 0f;
            r.frameSamples = frameMs.Count;
            if (frameMs.Count > 0)
            {
                var sorted = new List<float>(frameMs);
                sorted.Sort();
                r.frameP50ms = Pct(sorted, 0.50f); r.frameP95ms = Pct(sorted, 0.95f); r.frameP99ms = Pct(sorted, 0.99f);
                r.frameMaxMs = sorted[sorted.Count - 1];
                int over = 0; foreach (var f in sorted) if (f > 33.3f) over++;
                r.frameOver33Pct = 100f * over / sorted.Count;
            }
            if (multiDownMs.Count > 0)
            {
                var md = new List<float>(multiDownMs); md.Sort();
                r.multiDownP50ms = Pct(md, 0.5f); r.multiDownP95ms = Pct(md, 0.95f); r.multiDownP99ms = Pct(md, 0.99f);
                int o = 0; foreach (var f in md) if (f > 33.3f) o++;
                r.multiDownOver33Pct = 100f * o / md.Count; r.multiDownFrames = md.Count;
            }
            r.ragdollHitsNpc = r.npcRecoveries = r.watchdogResets = r.downHitsIgnored = 0; r.peakHipsHeight = 0f;
            foreach (var a in d.Pool) { r.ragdollHitsNpc += a.RagdollHits; r.npcRecoveries += a.KnockdownRecoveries; r.watchdogResets += a.WatchdogResets; r.downHitsIgnored += a.DownHitsIgnored; r.peakHipsHeight = Mathf.Max(r.peakHipsHeight, a.PeakHipsHeight); }
            r.humanRagdolls = d.HumanRagdolls;
            r.npcs.Clear();
            foreach (var a in d.Pool)
            {
                if (!a.InRoster && a.EliminatedAt < 0f) continue;
                var b = a.Brain;
                r.npcs.Add(new NpcRow
                {
                    id = a.DisplayName, archetype = a.Archetype.ToString(), look = a.Look.ToString(), outcome = a.Alive ? "alive" : "eliminated: " + a.EliminationCause,
                    shotsTargeted = a.ShotsTargeted, hits = a.HitsTaken, damage = a.DamageTaken, jumps = a.Jumps, slides = a.Slides, items = a.ItemsCollected,
                    knockdowns = a.Knockdowns, cannonImpacts = a.CannonImpacts, knockdownRecoveries = a.KnockdownRecoveries, zoneSeconds = a.ZoneSeconds, sessionBalance = a.SessionBalance,
                    decisions = b.Decisions, evasions = b.Evasions, evasiveJumps = b.EvasiveJumps, evasiveSlides = b.EvasiveSlides,
                    stuckEvents = b.StuckEvents, threatsNoticed = b.ThreatsNoticed, threatsMissed = b.ThreatsMissed,
                });
            }
        }

        static float Pct(List<float> sorted, float p) => sorted[Mathf.Clamp(Mathf.CeilToInt(p * sorted.Count) - 1, 0, sorted.Count - 1)];

        void Write(AttemptRecord r)
        {
            try
            {
                var dir = string.IsNullOrEmpty(OutputFolderOverride) ? Path.Combine(Application.persistentDataPath, "NPC001") : OutputFolderOverride;
                Directory.CreateDirectory(dir);
                var path = Path.Combine(dir, $"attempt_{DateTime.UtcNow:yyyyMMdd_HHmmss}_{r.attempt:000}_n{r.npcsAtStart:00}.json");
                File.WriteAllText(path, JsonUtility.ToJson(r, true));
                LastWrittenPath = path;
            }
            catch (Exception e) { Debug.LogWarning("[NPC001] Metrics not written: " + e.Message); }
        }
    }
}
