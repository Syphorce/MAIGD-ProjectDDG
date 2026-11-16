using System;
using System.Collections;
using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEngine;

namespace DeathDebt.Experimental.CourseKit.Editor
{
    /// <summary>
    /// Engineering Play Mode probes for the HCD Level 01 candidate (TNC-MGPS-002). Each probe is a coroutine that
    /// places the player by script, waits, and writes measured values to a text file in the report folder.
    /// These are Engineering observations, not independent QA, and scripted placement is not a controller test.
    /// Usage (Play Mode, candidate scene): CourseProbes.Start("race").
    /// </summary>
    public static class CourseProbes
    {
        static StringBuilder sb;
        static string file;

        public static string Start(string probe)
        {
            if (!EditorApplication.isPlaying) return "not playing";
            var run = UnityEngine.Object.FindFirstObjectByType<CourseRun>();
            if (run == null) return "no CourseRun";
            string dir = EditorPrefs.GetString("DeathDebt.TestReportDir", "");
            if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir)) dir = Path.Combine(Directory.GetCurrentDirectory(), "Library", "CourseKit");
            Directory.CreateDirectory(dir);
            file = Path.Combine(dir, "probe_" + probe + ".txt");
            sb = new StringBuilder();
            var x = new Ctx(run);
            IEnumerator routine;
            switch (probe)
            {
                case "race": routine = Race(x); break;
                case "pads": routine = Pads(x); break;
                case "movers": routine = Movers(x); break;
                case "sweeper": routine = Sweeper(x); break;
                case "doors": routine = Doors(x); break;
                case "cubes": routine = Cubes(x); break;
                case "tiers": routine = Tiers(x); break;
                case "carry": routine = Carry(x); break;
                case "walk": routine = Walk(x); break;
                case "shots": routine = Shots(x); break;
                case "route": routine = Route(x); break;
                default: return "unknown probe " + probe;
            }
            L("PROBE " + probe + " scene=" + run.gameObject.scene.path + " fps~" + (1f / Mathf.Max(Time.smoothDeltaTime, 1e-4f)).ToString("F0") + " fixedDt=" + Time.fixedDeltaTime);
            run.StartCoroutine(Guard(routine));
            return "started " + file;
        }

        sealed class Ctx
        {
            public CourseRun run; public CourseActor actor; public FirstPersonPlayerMotor m; public PlayerHealth hp;
            public CharacterController cc; public CourseGroundRider rider; public CourseCarrier carrier; public CourseRagdollBridge bridge;
            public CourseHud hud;
            public Ctx(CourseRun r)
            {
                run = r; actor = r.actor; m = actor.motor; hp = r.health; cc = m.GetComponent<CharacterController>();
                rider = m.GetComponent<CourseGroundRider>(); carrier = m.GetComponent<CourseCarrier>();
                bridge = m.GetComponent<CourseRagdollBridge>(); hud = UnityEngine.Object.FindFirstObjectByType<CourseHud>();
            }
        }

        static void L(string s)
        {
            sb.AppendLine(Time.time.ToString("F2") + "  " + s);
            File.WriteAllText(file, sb.ToString());
        }

        static string P(Vector3 v) { return "(" + v.x.ToString("F2") + ", " + v.y.ToString("F2") + ", " + v.z.ToString("F2") + ")"; }

        static IEnumerator Guard(IEnumerator inner)
        {
            while (true)
            {
                bool more;
                try { more = inner.MoveNext(); }
                catch (Exception e) { L("EXCEPTION " + e); L("DONE"); yield break; }
                if (!more) break;
                yield return inner.Current;
            }
            L("DONE");
        }

        static IEnumerator Wait(float s) { float end = Time.time + s; while (Time.time < end) yield return null; }

        /// <summary>Walk by script: a constant external velocity, re-applied every frame, with normal gravity and collisions.</summary>
        static IEnumerator Drive(Ctx x, Vector3 dir, float speed, float seconds)
        {
            dir.y = 0f; dir.Normalize();
            float end = Time.time + seconds;
            while (Time.time < end)
            {
                if (x.m.enabled && !x.actor.IsDown) x.m.AddImpulse(dir * speed, 0f, 30f);
                yield return null;
            }
        }

        static IEnumerator OfficialStart(Ctx x)
        {
            x.run.FullRestart();
            yield return Wait(0.2f);
            x.m.Teleport(new Vector3(45f, 0.05f, 52f), 270f);
            float t = Time.time;
            while (x.run.State != CourseState.Running && Time.time - t < 12f) yield return null;
            L("official start: state=" + x.run.State + " after " + (Time.time - t).ToString("F2") + " s, seed=" + x.run.RunSeed);
        }

        // ---------------------------------------------------------------------------------------------
        static IEnumerator Race(Ctx x)
        {
            var run = x.run; var m = x.m;
            L("start state=" + run.State + " hud.built=" + (x.hud != null && x.hud.Built));
            m.Teleport(new Vector3(45f, 0.05f, 52f), 270f); yield return Wait(2.9f);
            L("2.9 s in zone: state=" + run.State + " dwellRemaining=" + run.DwellRemaining.ToString("F2") + " hudCenter='" + (x.hud != null ? x.hud.CenterText : "") + "'");
            m.Teleport(new Vector3(48.5f, 0.05f, 52f), 270f); yield return Wait(0.3f);
            L("left zone: state=" + run.State + " dwellProgress=" + run.DwellProgress01.ToString("F2"));
            for (int i = 0; i < 3; i++)
            {
                m.Teleport(new Vector3(45f, 0.05f, 52f), 270f); yield return Wait(1.0f);
                m.Teleport(new Vector3(48.5f, 0.05f, 52f), 270f); yield return Wait(0.2f);
            }
            L("3 x enter(1 s)/exit: state=" + run.State + " runIndex=" + run.RunIndex);

            float t0 = Time.time; m.Teleport(new Vector3(45f, 0.05f, 52f), 270f);
            while (run.State != CourseState.Countdown && Time.time - t0 < 6f) yield return null;
            L("countdown after " + (Time.time - t0).ToString("F2") + " s: inputEnabled=" + m.InputEnabled + " piecesActive=" + run.PiecesActive + " clock=" + run.ClockRemaining.ToString("F1") + " hp=" + x.hp.Current);
            // try to move while locked (scripted push ignores the input lock, so this checks only the input flag and station lock)
            bool station = run.GoToStation(3);
            L("station during countdown accepted=" + station + " state=" + run.State);
            float t1 = Time.time; int last = -1; string nums = "";
            while (run.State == CourseState.Countdown && Time.time - t1 < 8f)
            {
                if (run.CountdownNumber != last) { last = run.CountdownNumber; nums += last + "@" + (Time.time - t1).ToString("F2") + " "; }
                yield return null;
            }
            L("running after " + (Time.time - t1).ToString("F2") + " s: numbers " + nums + " inputEnabled=" + m.InputEnabled + " piecesActive=" + run.PiecesActive + " clock=" + run.ClockRemaining.ToString("F2") + " hudCenter='" + (x.hud != null ? x.hud.CenterText : "") + "' hudTimer='" + (x.hud != null ? x.hud.TimerText : "") + "'");
            yield return Wait(2f);
            L("2 s later: clock=" + run.ClockRemaining.ToString("F2") + " hudTimer='" + (x.hud != null ? x.hud.TimerText : "") + "' objective='" + (x.hud != null ? x.hud.ObjectiveText : "") + "'");

            // checkpoint gates and a real fall through a Checkered hole (hole centre measured from the mesh)
            m.Teleport(new Vector3(-20.3f, 0.3f, 53f), 270f); yield return Wait(0.3f);
            L("gate 09: cp=" + run.ActiveCheckpoint.DisplayName);
            float clockBefore = run.ClockRemaining; int falls = run.FallCount;
            m.Teleport(new Vector3(-28.8f, 0.6f, 54.0f), 270f);
            float tf = Time.time; while (run.FallCount == falls && Time.time - tf < 6f) yield return null;
            yield return null; yield return null;
            L("hole fall: falls " + falls + "->" + run.FallCount + " in " + (Time.time - tf).ToString("F2") + " s, pos=" + P(m.transform.position) + " vel=" + P(m.Velocity) + " yaw=" + m.Yaw.ToString("F0") + " clock " + clockBefore.ToString("F2") + "->" + run.ClockRemaining.ToString("F2") + " state=" + run.State + " toast='" + run.LastAnnouncement + "'");
            // section reset keeps the clock running
            float c2 = run.ClockRemaining; run.ResetSection(); yield return Wait(0.3f);
            L("section reset: pos=" + P(m.transform.position) + " clock " + c2.ToString("F2") + "->" + run.ClockRemaining.ToString("F2") + " state=" + run.State);

            m.Teleport(new Vector3(-49f, 14.05f, 52f), 270f); yield return Wait(0.5f);
            L("finish: state=" + run.State + " results=" + run.ResultsPosted + " completed=" + run.LastResult.completed + " official=" + run.LastResult.official + " bonus=" + run.LastResult.bonus + " earned=" + run.LastResult.bonusEarned + " granted=" + run.LastResultGranted + " left=" + run.LastResult.timeRemaining.ToString("F2") + " inputEnabled=" + m.InputEnabled + " piecesActive=" + run.PiecesActive);
            if (x.hud != null) L("hud result visible=" + x.hud.ResultVisible + " title='" + x.hud.ResultTitle + "' body='" + x.hud.ResultBody.Replace("\n", " | ") + "'");
            L("emote: " + (run.Emote != null ? run.Emote.Description + " playing=" + run.Emote.IsPlaying : "none"));
            float clockAtFinish = run.ClockRemaining; yield return Wait(1f);
            L("1 s after finish: clock " + clockAtFinish.ToString("F2") + "->" + run.ClockRemaining.ToString("F2"));
            m.Teleport(new Vector3(-44.6f, 14.05f, 52f), 270f); yield return Wait(0.3f);
            m.Teleport(new Vector3(-49f, 14.05f, 52f), 270f); yield return Wait(0.4f);
            L("re-enter finish: results=" + run.ResultsPosted + " rewards=" + run.RewardsGranted + " state=" + run.State);
            run.FullRestart(); yield return Wait(0.3f);
            L("full restart: state=" + run.State + " pos=" + P(m.transform.position) + " inputEnabled=" + m.InputEnabled + " hasResult=" + run.HasResult + " cp=" + run.ActiveCheckpoint.DisplayName + " emotePlaying=" + (run.Emote != null && run.Emote.IsPlaying));

            // practice: station then finish -> nothing granted
            run.GoToStation(11); yield return Wait(0.3f);
            m.Teleport(new Vector3(-49f, 14.05f, 52f), 270f); yield return Wait(0.5f);
            L("practice finish: state=" + run.State + " practice=" + run.Practice + " results=" + run.ResultsPosted + " rewards=" + run.RewardsGranted + " toast='" + run.LastAnnouncement + "'" + " hudPractice=" + (x.hud != null && x.hud.PracticeVisible));

            // timeout: shorten the race clock on a COPY of the rules via the public ruleset field, then restore
            var rs = run.ruleset; float keep = rs.race.raceSeconds; rs.race.raceSeconds = 3f;
            yield return OfficialStart(x);
            float tt = Time.time; while (run.State == CourseState.Running && Time.time - tt < 6f) yield return null;
            L("timeout: state=" + run.State + " after " + (Time.time - tt).ToString("F2") + " s results=" + run.ResultsPosted + " completed=" + run.LastResult.completed + " timedOut=" + run.LastResult.timedOut + " granted=" + run.LastResultGranted + " hudTitle='" + (x.hud != null ? x.hud.ResultTitle : "") + "'");
            m.Teleport(new Vector3(-49f, 14.05f, 52f), 270f); yield return Wait(0.4f);
            L("finish after timeout: state=" + run.State + " results=" + run.ResultsPosted);
            rs.race.raceSeconds = keep;
            run.FullRestart(); yield return Wait(0.2f);
        }

        // ---------------------------------------------------------------------------------------------
        static IEnumerator Pads(Ctx x)
        {
            var pads = UnityEngine.Object.FindObjectsByType<CourseBouncePad>(FindObjectsSortMode.None).OrderBy(p => p.pieceId).ToArray();
            L("pads=" + pads.Length);
            x.run.GoToStation(7); yield return Wait(0.3f);
            foreach (var pad in pads)
            {
                Vector3 top = pad.transform.position;
                int before = pad.PlayerLaunches;
                x.m.Teleport(top + Vector3.up * 0.8f, 270f);
                float maxY = top.y; float t = Time.time; int launchesAt2s = -1;
                while (Time.time - t < 4.0f)
                {
                    maxY = Mathf.Max(maxY, x.m.transform.position.y);
                    if (launchesAt2s < 0 && Time.time - t > 2f) launchesAt2s = pad.PlayerLaunches - before;
                    yield return null;
                }
                L(pad.pieceId + " player: launches in 4 s=" + (pad.PlayerLaunches - before) + " (2 s: " + launchesAt2s + ") apex above pad=" + (maxY - top.y).ToString("F2") + " m suppressed=" + pad.SuppressedLaunches + " hp=" + x.hp.Current);
            }
            // rigidbody receiver
            var padA = pads[0];
            var ball = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            ball.name = "ProbeBall"; ball.transform.position = padA.transform.position + Vector3.up * 2f;
            var rb = ball.AddComponent<Rigidbody>();
            float my = 0f; float tb = Time.time;
            while (Time.time - tb < 3f) { my = Mathf.Max(my, ball.transform.position.y - padA.transform.position.y); yield return null; }
            L(padA.pieceId + " rigidbody: launches=" + padA.RigidbodyLaunches + " max height above pad after drop from 2 m=" + my.ToString("F2"));
            UnityEngine.Object.Destroy(ball);

            // three resets: no launch without contact, counters cleared on full restart
            for (int i = 0; i < 3; i++)
            {
                x.run.FullRestart(); yield return Wait(0.5f);
                int total = pads.Sum(p => p.PlayerLaunches + p.RigidbodyLaunches + p.RagdollLaunches);
                L("reset " + (i + 1) + ": total launches after reset=" + total + " player at " + P(x.m.transform.position) + " vel=" + P(x.m.Velocity));
            }
            // one landing after reset = exactly one launch
            x.run.GoToStation(7); yield return Wait(0.2f);
            x.m.Teleport(padA.transform.position + Vector3.up * 0.8f, 270f);
            yield return Wait(0.9f);
            L("single landing after resets: launches=" + padA.PlayerLaunches);
            x.run.FullRestart(); yield return Wait(0.2f);
        }

        // ---------------------------------------------------------------------------------------------
        static IEnumerator Movers(Ctx x)
        {
            var movers = UnityEngine.Object.FindObjectsByType<CourseLinearMover>(FindObjectsSortMode.None).OrderBy(p => p.pieceId).ToArray();
            L("movers=" + movers.Length + " rider=" + (x.rider != null));
            x.run.GoToStation(5); yield return Wait(0.3f);
            foreach (var mv in movers)
            {
                x.rider.ResetCounters();
                Vector3 top = mv.transform.position + Vector3.up * 0.25f;
                x.m.Teleport(top, 270f);
                yield return Wait(0.4f);
                Vector3 rel0 = x.m.transform.position - mv.transform.position;
                float maxDrift = 0f, maxGap = 0f, minGap = 0f; int frames = 0, grounded = 0, riding = 0; float maxVy = 0f;
                float t = Time.time; float span = mv.period + 0.5f;
                Vector3 moverMin = mv.transform.position, moverMax = mv.transform.position;
                while (Time.time - t < span)
                {
                    Vector3 rel = x.m.transform.position - mv.transform.position;
                    Vector3 d = rel - rel0; maxGap = Mathf.Max(maxGap, d.y); minGap = Mathf.Min(minGap, d.y); d.y = 0f;
                    maxDrift = Mathf.Max(maxDrift, d.magnitude);
                    frames++; if (x.m.IsGrounded) grounded++; if (x.rider.Riding) riding++;
                    maxVy = Mathf.Max(maxVy, Mathf.Abs(x.m.Velocity.y));
                    moverMin = Vector3.Min(moverMin, mv.transform.position); moverMax = Vector3.Max(moverMax, mv.transform.position);
                    yield return null;
                }
                L(mv.pieceId + " axis=" + mv.axis + " ride " + span.ToString("F1") + " s: travel=" + P(moverMax - moverMin) + " horizDrift=" + maxDrift.ToString("F3") + " m, vertical gap " + minGap.ToString("F3") + ".." + maxGap.ToString("F3") + " m, grounded " + grounded + "/" + frames + ", riding " + riding + "/" + frames + ", carried=" + x.rider.TotalCarriedDistance.ToString("F2") + " m, inherits=" + x.rider.Inherits + ", teleports=" + x.rider.TeleportsDetected);
                // jump off, land back
                x.m.AddImpulse(Vector3.zero, 7.5f, 1f);
                yield return Wait(1.2f);
                Vector3 rel1 = x.m.transform.position - mv.transform.position; Vector3 dd = rel1 - rel0; float dy = dd.y; dd.y = 0f;
                L(mv.pieceId + " jump + land: grounded=" + x.m.IsGrounded + " riding=" + x.rider.Riding + " horizOffset=" + dd.magnitude.ToString("F2") + " dy=" + dy.ToString("F2") + " inherits=" + x.rider.Inherits);
                // teleport while riding
                x.m.Teleport(new Vector3(20.8f, 0.05f, 50f), 270f); yield return Wait(0.3f);
                L(mv.pieceId + " teleport off: pos=" + P(x.m.transform.position) + " vel=" + P(x.m.Velocity) + " riding=" + x.rider.Riding + " teleports=" + x.rider.TeleportsDetected + " inherits=" + x.rider.Inherits);
            }
            // reset mid-cycle: movers return to the phase-0 pose
            var m0 = movers[0]; yield return Wait(1.3f);
            Vector3 before = m0.transform.position; x.run.FullRestart(); yield return null; yield return null;
            L("reset mid-cycle: " + m0.pieceId + " " + P(before) + " -> " + P(m0.transform.position) + " courseTime=" + x.run.CourseTime.ToString("F2") + " offset=" + m0.CurrentOffset.ToString("F2"));
            // reachability: heights of the three platforms over one cycle (module 05)
            x.run.GoToStation(5); yield return Wait(0.1f);
        }

        // ---------------------------------------------------------------------------------------------
        static IEnumerator Sweeper(Ctx x)
        {
            var rot = UnityEngine.Object.FindFirstObjectByType<CourseRotator>();
            var arms = rot.GetComponentsInChildren<CourseImpactSource>();
            L("rotator dps=" + rot.SignedDegreesPerSecond + " arms=" + arms.Length + " bridge.Ready=" + (x.bridge != null && x.bridge.Ready));
            x.run.GoToStation(4); yield return Wait(0.5f);
            float a0 = rot.CurrentAngle; yield return Wait(1f);
            L("angle " + a0.ToString("F1") + " -> " + rot.CurrentAngle.ToString("F1") + " in 1 s (clockwise = increasing)");
            foreach (var arm in arms)
            {
                var b = arm.GetComponent<BoxCollider>();
                var wb = b.bounds;
                L(arm.pieceId + " trigger world y " + wb.min.y.ToString("F2") + ".." + wb.max.y.ToString("F2"));
            }
            // stand in the arm path
            int hp0 = x.hp.Current; int knocks0 = x.bridge.KnockCount;
            Vector3 hub = rot.transform.position;
            x.m.Teleport(new Vector3(hub.x + 2.0f, 0.05f, hub.z + 0.1f), 270f);
            float t = Time.time; while (!x.actor.IsDown && Time.time - t < 4f) yield return null;
            L("arm hit after " + (Time.time - t).ToString("F2") + " s: down=" + x.actor.IsDown + " tier=" + x.actor.LastImpact.tier + " reason=" + x.actor.LastDecision.reason + " hp " + hp0 + "->" + x.hp.Current + " knocks=" + (x.bridge.KnockCount - knocks0) + " lab=" + x.bridge.LabState + " heavy=" + x.bridge.LastKnockHeavy + " hold=" + x.bridge.LastHoldSeconds);
            var kc = x.bridge.knockdownCamera;
            yield return Wait(0.3f);
            L("while down: knockCam.Active=" + (kc != null && kc.Active) + " gameplayCam.enabled=" + (kc != null && kc.gameplayCamera != null && kc.gameplayCamera.enabled) + " body=" + P(x.actor.Position) + " inputEnabled=" + x.m.InputEnabled + " motor.enabled=" + x.m.enabled);
            float td = Time.time; int hpDown = x.hp.Current;
            while (x.actor.IsDown && Time.time - td < 14f) yield return null;
            L("recovered after " + (Time.time - td + 0.3f).ToString("F2") + " s down: down=" + x.actor.IsDown + " hp while down " + hpDown + "->" + x.hp.Current + " rehits=" + x.actor.Rehits + " pos=" + P(x.m.transform.position) + " grounded=" + x.m.IsGrounded + " motor.enabled=" + x.m.enabled + " cc.enabled=" + x.cc.enabled + " inputEnabled=" + x.m.InputEnabled + " knockCam.Active=" + (kc != null && kc.Active) + " gameplayCam.enabled=" + (kc != null && kc.gameplayCamera != null && kc.gameplayCamera.enabled) + " immune=" + x.actor.IsImmune + " watchdog=" + x.bridge.WatchdogResets + " recoveredEvents=" + x.bridge.RecoveredEvents);
            // control check after recovery: scripted walk moves the player
            Vector3 p0 = x.m.transform.position; yield return Drive(x, Vector3.right, 4f, 0.5f);
            L("post-recovery move 0.5 s: moved " + (x.m.transform.position - p0).magnitude.ToString("F2") + " m");

            // hub top: no hit, carried around
            x.run.GoToStation(4); yield return Wait(0.3f);
            int hits0 = x.actor.ImpactCount(CourseImpactTier.Medium);
            x.rider.ResetCounters();
            x.m.Teleport(new Vector3(hub.x + 0.5f, 2.05f, hub.z), 270f);
            yield return Wait(4f);
            L("hub top 4 s: pos=" + P(x.m.transform.position) + " grounded=" + x.m.IsGrounded + " riding=" + x.rider.Riding + " carried=" + x.rider.TotalCarriedDistance.ToString("F2") + " m mediumHits=" + (x.actor.ImpactCount(CourseImpactTier.Medium) - hits0) + " down=" + x.actor.IsDown);

            // step top: arms pass over at 1.10 m; a standing player on the 0.9 m step is hit
            x.run.GoToStation(4); yield return Wait(0.3f);
            // crouch-height clearance check: capsule of 0.9 m on the floor under the arm circle
            float under = float.MaxValue;
            foreach (var arm in arms) under = Mathf.Min(under, arm.GetComponent<BoxCollider>().bounds.min.y);
            L("lowest arm trigger underside=" + under.ToString("F2") + " m (slide capsule 0.9 m)");
            x.run.FullRestart(); yield return Wait(0.2f);
        }

        // ---------------------------------------------------------------------------------------------
        static IEnumerator Doors(Ctx x)
        {
            var maze = UnityEngine.Object.FindFirstObjectByType<CourseDoorMaze>();
            L("maze seed=" + maze.CurrentSeed + " pattern=" + maze.PatternText + " hasRoute=" + maze.HasRoute);
            // seeds: several official starts give patterns with a route
            string patterns = "";
            for (int i = 0; i < 3; i++)
            {
                yield return OfficialStart(x);
                patterns += maze.CurrentSeed + ":" + maze.PatternText + " route=" + maze.HasRoute + " ; ";
            }
            L("patterns over 3 official runs: " + patterns);
            string p1 = maze.PatternText;
            x.run.ResetSection(); yield return Wait(0.2f);
            L("after checkpoint retry pattern same=" + (maze.PatternText == p1));

            foreach (var row in maze.rows)
            {
                var fake = row.doors.First(d => d.IsFake);
                var real = row.doors.First(d => !d.IsFake);
                // fake: walk into it from +X
                int hp0 = x.hp.Current; int b0 = fake.Bumps; int ig0 = x.actor.ImpactCount(CourseImpactTier.Light);
                Vector3 fp = fake.transform.position;
                x.m.Teleport(new Vector3(fp.x + 1.6f, 0.05f, fp.z), 270f); yield return Wait(0.2f);
                yield return Drive(x, Vector3.left, 5f, 1.2f);
                yield return Wait(0.3f);
                L(row.name + " FAKE " + fake.pieceId + ": bumps +" + (fake.Bumps - b0) + " light +" + (x.actor.ImpactCount(CourseImpactTier.Light) - ig0) + " hp " + hp0 + "->" + x.hp.Current + " down=" + x.actor.IsDown + " open=" + fake.IsOpen + " player x=" + x.m.transform.position.x.ToString("F2") + " (door x=" + fp.x.ToString("F2") + ") passed=" + (x.m.transform.position.x < fp.x - 0.5f));
                // real: walk through
                Vector3 rp = real.transform.position; int o0 = real.Opens;
                x.m.Teleport(new Vector3(rp.x + 1.6f, 0.05f, rp.z), 270f); yield return Wait(0.2f);
                yield return Drive(x, Vector3.left, 5f, 1.2f);
                L(row.name + " REAL " + real.pieceId + ": opens +" + (real.Opens - o0) + " open=" + real.IsOpen + " player x=" + x.m.transform.position.x.ToString("F2") + " passed=" + (x.m.transform.position.x < rp.x - 0.5f) + " hp=" + x.hp.Current);
            }
            int openBefore = maze.rows.Sum(r => r.doors.Count(d => d.IsOpen));
            x.run.FullRestart(); yield return Wait(0.3f);
            L("full restart: open doors " + openBefore + " -> " + maze.rows.Sum(r => r.doors.Count(d => d.IsOpen)));
        }

        // ---------------------------------------------------------------------------------------------
        static IEnumerator Cubes(Ctx x)
        {
            var spawners = UnityEngine.Object.FindObjectsByType<CourseTumblerSpawner>(FindObjectsSortMode.None).OrderBy(s => s.pieceId).ToArray();
            x.run.FullRestart(); yield return Wait(0.3f);
            x.actor.ResetCounters();
            // Stand still low on the slope in each of the three cube lanes until a cube arrives.
            float[] lanes = { 52.0f, 49.6f, 54.4f };
            int maxAlive = 0; float maxSpeed = 0f;
            foreach (float z in lanes)
            {
                x.run.GoToStation(10); yield return Wait(1.3f);
                x.m.Teleport(new Vector3(-31.6f, 1.75f, z), 270f);
                yield return Wait(0.3f);
                if (z == lanes[0]) L("standing on the 45 degree incline: pos=" + P(x.m.transform.position) + " grounded=" + x.m.IsGrounded + " slopeLimit=" + x.cc.slopeLimit);
                int hp0 = x.hp.Current; float t0 = Time.time; bool hit = false;
                while (Time.time - t0 < 26f && !hit)
                {
                    maxAlive = Mathf.Max(maxAlive, spawners.Sum(s => s.Alive));
                    foreach (var cube in UnityEngine.Object.FindObjectsByType<CourseTumbleCube>(FindObjectsSortMode.None))
                        if (cube.Alive) maxSpeed = Mathf.Max(maxSpeed, cube.GetComponent<Rigidbody>().linearVelocity.magnitude);
                    if (x.actor.IsDown) hit = true;
                    yield return null;
                }
                L("lane z=" + z + ": knocked down=" + hit + " after " + (Time.time - t0).ToString("F1") + " s; last impact tier=" + x.actor.LastImpact.tier + " closing=" + x.actor.LastImpact.speed.ToString("F1") + " m/s reason=" + x.actor.LastDecision.reason + " hp " + hp0 + "->" + x.hp.Current
                    + " | counts W/L/M/H=" + x.actor.ImpactCount(CourseImpactTier.Weak) + "/" + x.actor.ImpactCount(CourseImpactTier.Light) + "/" + x.actor.ImpactCount(CourseImpactTier.Medium) + "/" + x.actor.ImpactCount(CourseImpactTier.Heavy) + " ragdolls=" + x.actor.RagdollsStarted + " rehits=" + x.actor.Rehits + " damage=" + x.actor.DamageDealt);
                int hpDown = x.hp.Current; float td = Time.time;
                while (x.actor.IsDown && Time.time - td < 16f) yield return null;
                L("   back in control after " + (Time.time - td).ToString("F1") + " s at " + P(x.m.transform.position) + " hp while down " + hpDown + "->" + x.hp.Current + " watchdog=" + x.bridge.WatchdogResets + " falls=" + x.run.FallCount + " state=" + x.run.State + " grounded=" + x.m.IsGrounded);
            }
            foreach (var s in spawners)
                L(s.pieceId + ": spawned=" + s.Spawned + " despawned=" + s.Despawned + " alive=" + s.Alive + " pool=" + s.PoolCount + " (cap " + s.poolSize + ", maxAlive " + s.maxAlive + ") postponed=" + s.Postponed);
            L("max cubes alive at once (both spawners)=" + maxAlive + " max cube speed=" + maxSpeed.ToString("F1") + " m/s");
            // a player standing in the release volume postpones the release
            x.run.GoToStation(10); yield return Wait(0.2f);
            var lower = spawners[0]; int p0 = lower.Postponed; int sp0 = lower.Spawned;
            x.m.Teleport(lower.spawnSlots[1].position - new Vector3(0.70711f, 0.70711f, 0f) * 1.7f, 270f);
            yield return Wait(9f);
            L("standing under " + lower.pieceId + " slot B for 9 s: postponed +" + (lower.Postponed - p0) + " spawned +" + (lower.Spawned - sp0) + " down=" + x.actor.IsDown);
            x.run.FullRestart(); yield return Wait(0.5f);
            L("full restart: alive=" + spawners.Sum(s => s.Alive) + " down=" + x.actor.IsDown + " hp=" + x.hp.Current);
        }

        // ---------------------------------------------------------------------------------------------
        static IEnumerator Tiers(Ctx x)
        {
            x.run.GoToStation(2); yield return Wait(0.5f);
            Vector3 home = x.m.transform.position;
            foreach (CourseImpactTier tier in Enum.GetValues(typeof(CourseImpactTier)))
            {
                x.run.GoToStation(2); yield return Wait(1.2f);   // also lets the post-recovery immunity expire
                int hp0 = x.hp.Current; int rag0 = x.actor.RagdollsStarted;
                var imp = new CourseImpact { tier = tier, source = "probe", sourcePosition = x.m.transform.position + Vector3.right * 2f, contactPoint = x.m.transform.position + Vector3.up, direction = Vector3.left, speed = 6f };
                var d = x.actor.ApplyImpact(imp);
                Vector3 p0 = x.m.transform.position;
                yield return Wait(0.5f);
                string s = tier + ": decision=" + d.reason + " ignored=" + d.ignored + " damage=" + d.damage + " hp " + hp0 + "->" + x.hp.Current + " ragdoll+" + (x.actor.RagdollsStarted - rag0) + " down@0.5s=" + x.actor.IsDown + " moved@0.5s=" + (x.actor.Position - p0).magnitude.ToString("F2") + " m";
                if (tier >= CourseImpactTier.Medium)
                {
                    // second hit while down: no extra Health
                    int hpd = x.hp.Current; var d2 = x.actor.ApplyImpact(imp);
                    float t = Time.time; while (x.actor.IsDown && Time.time - t < 14f) yield return null;
                    s += " | rehit=" + d2.reason + " hp " + hpd + "->" + x.hp.Current + " | down for " + (Time.time - t + 0.5f).ToString("F2") + " s, hold=" + x.bridge.LastHoldSeconds + " lab heavy=" + x.bridge.LastKnockHeavy + " | after: grounded=" + x.m.IsGrounded + " inputEnabled=" + x.m.InputEnabled + " immune=" + x.actor.IsImmune;
                    var d3 = x.actor.ApplyImpact(imp);
                    s += " | hit on the frame control returned=" + d3.reason + " hp=" + x.hp.Current;
                }
                L(s);
            }
            // zero Health in an official run -> Defeated (course-only)
            yield return OfficialStart(x);
            int n = 0;
            while (x.run.State == CourseState.Running && n < 12)
            {
                yield return Wait(1.3f);
                while (x.actor.IsDown) yield return null;
                yield return Wait(1.1f);
                x.actor.ApplyImpact(new CourseImpact { tier = CourseImpactTier.Heavy, source = "probe", sourcePosition = x.m.transform.position + Vector3.right, direction = Vector3.left, speed = 9f });
                n++;
            }
            yield return Wait(0.3f);
            var legacy = UnityEngine.Object.FindFirstObjectByType<RunStateMachine>(FindObjectsInactive.Include);
            L("zero Health after " + n + " heavy hits: state=" + x.run.State + " hp=" + x.hp.Current + " results=" + x.run.ResultsPosted + " defeated=" + x.run.LastResult.defeated + " granted=" + x.run.LastResultGranted + " hudTitle='" + (x.hud != null ? x.hud.ResultTitle : "") + "' legacyRun.enabled=" + legacy.enabled + " legacyState=" + legacy.State + " timeScale=" + Time.timeScale);
            x.run.FullRestart(); yield return Wait(0.5f);
            L("restart: state=" + x.run.State + " hp=" + x.hp.Current + " down=" + x.actor.IsDown + " inputEnabled=" + x.m.InputEnabled);
        }

        // ---------------------------------------------------------------------------------------------
        static IEnumerator Carry(Ctx x)
        {
            var sphere = UnityEngine.Object.FindFirstObjectByType<CourseCarryable>();
            var chest = UnityEngine.Object.FindFirstObjectByType<CourseRewardChest>();
            x.run.FullRestart(); yield return Wait(1.0f);
            L("sphere home=" + P(sphere.Position) + " kinematic=" + sphere.GetComponent<Rigidbody>().isKinematic + " vel=" + P(sphere.GetComponent<Rigidbody>().linearVelocity) + " bonus=" + x.run.Bonus.State);
            x.run.GoToStation(1); yield return Wait(0.4f);
            L("at pedestal: prompt='" + (x.carrier.InteractPrompt ?? "") + "' dist=" + (sphere.Position - x.m.transform.position).magnitude.ToString("F2"));
            bool ok = x.carrier.Interact(); yield return Wait(0.3f);
            L("pick up: ok=" + ok + " carried=" + sphere.IsCarried + " bonus=" + x.run.Bonus.State + " sphere y above feet=" + (sphere.Position.y - x.m.transform.position.y).ToString("F2") + " colliders enabled=" + sphere.GetComponentsInChildren<Collider>().Count(c => c.enabled) + " prompt='" + (x.carrier.InteractPrompt ?? "") + "' hudBonus='" + (x.hud != null ? x.hud.BonusText : "") + "'");
            // jump while carrying
            x.m.AddImpulse(Vector3.zero, 7.5f, 1f); yield return Wait(1.0f);
            L("jump while carrying: carried=" + sphere.IsCarried + " grounded=" + x.m.IsGrounded);
            // drop while moving and pick up again
            x.m.Teleport(new Vector3(47f, 0.05f, 52f), 270f); yield return Wait(0.2f);
            ok = x.carrier.Interact(); yield return Wait(1.0f);
            L("drop: ok=" + ok + " carried=" + sphere.IsCarried + " sphere=" + P(sphere.Position) + " speed=" + sphere.GetComponent<Rigidbody>().linearVelocity.magnitude.ToString("F2") + " lost=" + sphere.IsLost + " bonus=" + x.run.Bonus.State);
            x.m.Teleport(sphere.Position + new Vector3(1.2f, -0.45f, 0f), 270f); yield return Wait(0.3f);
            // push: walk into it
            int pushes0 = x.carrier.Pushes; Vector3 sp0 = sphere.Position;
            yield return Drive(x, Vector3.left, 4f, 0.8f); yield return Wait(0.5f);
            L("push: pushes +" + (x.carrier.Pushes - pushes0) + " sphere moved " + (sphere.Position - sp0).magnitude.ToString("F2") + " m");
            yield return Wait(2.5f);   // let the pushed sphere come to rest
            x.m.Teleport(sphere.Position + new Vector3(1.0f, -0.45f, 0f), 270f); yield return Wait(0.3f);
            ok = x.carrier.Interact(); yield return Wait(0.2f);
            L("pick up again: ok=" + ok + " carried=" + sphere.IsCarried + " sphere=" + P(sphere.Position));

            // official run while carrying
            x.m.Teleport(new Vector3(45f, 0.05f, 52f), 270f);
            float t = Time.time; while (x.run.State != CourseState.Running && Time.time - t < 12f) yield return null;
            L("official run started carrying: state=" + x.run.State + " carried=" + sphere.IsCarried + " bonus=" + x.run.Bonus.State);
            // Medium hit: drop + Health
            if (!sphere.IsCarried) { x.m.Teleport(sphere.Position + new Vector3(1.0f, -0.45f, 0f), 270f); yield return Wait(0.3f); x.carrier.Interact(); yield return Wait(0.2f); }
            int hp0 = x.hp.Current; int fd0 = x.carrier.ForcedDrops;
            x.actor.ApplyImpact(new CourseImpact { tier = CourseImpactTier.Medium, source = "probe", sourcePosition = x.m.transform.position + Vector3.right, direction = Vector3.left, speed = 5f });
            yield return Wait(0.6f);
            L("medium hit while carrying: forcedDrops +" + (x.carrier.ForcedDrops - fd0) + " carried=" + sphere.IsCarried + " hp " + hp0 + "->" + x.hp.Current + " down=" + x.actor.IsDown + " sphere=" + P(sphere.Position) + " sphere colliders=" + sphere.GetComponentsInChildren<Collider>().Count(c => c.enabled) + " lost=" + sphere.IsLost);
            float td = Time.time; while (x.actor.IsDown && Time.time - td < 14f) yield return null;
            yield return Wait(0.3f);
            x.m.Teleport(sphere.Position + new Vector3(1.0f, -0.45f, 0f), 270f); yield return Wait(0.3f);
            ok = x.carrier.Interact(); yield return Wait(0.2f);
            L("recovered and picked up: ok=" + ok + " carried=" + sphere.IsCarried + " bonus=" + x.run.Bonus.State);
            // finish with the sphere
            x.m.Teleport(new Vector3(-49f, 14.05f, 52f), 270f); yield return Wait(0.8f);
            L("finish with sphere: state=" + x.run.State + " earned=" + x.run.LastResult.bonusEarned + " cash=" + x.run.LastResult.bonusCash + " payout=" + x.run.LastResult.levelPayout + " granted=" + x.run.LastResultGranted + " rewards=" + x.run.RewardsGranted + " chest.Shown=" + (chest != null && chest.Shown) + " chest.Grants=" + (chest != null ? chest.Grants : -1) + " text='" + x.run.RewardText + "'");
            if (x.hud != null) L("hud body='" + x.hud.ResultBody.Replace("\n", " | ") + "'");
            x.m.Teleport(new Vector3(-44.6f, 14.05f, 52f), 270f); yield return Wait(0.3f);
            x.m.Teleport(new Vector3(-49f, 14.05f, 52f), 270f); yield return Wait(0.4f);
            L("re-enter finish: rewards=" + x.run.RewardsGranted + " chest.Grants=" + (chest != null ? chest.Grants : -1) + " results=" + x.run.ResultsPosted);
            x.run.FullRestart(); yield return Wait(1.0f);
            L("restart: sphere=" + P(sphere.Position) + " carried=" + sphere.IsCarried + " lost=" + sphere.IsLost + " chest.Shown=" + (chest != null && chest.Shown) + " bonus=" + x.run.Bonus.State);

            // official finish WITHOUT the sphere
            yield return OfficialStart(x);
            x.m.Teleport(new Vector3(-49f, 14.05f, 52f), 270f); yield return Wait(0.6f);
            L("finish without sphere: completed=" + x.run.LastResult.completed + " earned=" + x.run.LastResult.bonusEarned + " granted=" + x.run.LastResultGranted + " bonus=" + x.run.LastResult.bonus + " chest.Shown=" + (chest != null && chest.Shown));

            // out of bounds: carry into the void
            x.run.FullRestart(); yield return Wait(0.6f);
            x.run.GoToStation(1); yield return Wait(0.4f);
            x.carrier.Interact(); yield return Wait(0.2f);
            x.m.Teleport(new Vector3(45f, 0.05f, 52f), 270f);
            t = Time.time; while (x.run.State != CourseState.Running && Time.time - t < 12f) yield return null;
            float clock0 = x.run.ClockRemaining;
            x.m.Teleport(new Vector3(-28.8f, 0.6f, 54.0f), 270f);
            int f0 = x.run.FallCount; t = Time.time; while (x.run.FallCount == f0 && Time.time - t < 6f) yield return null;
            yield return Wait(0.3f);
            L("carried into the void: falls +" + (x.run.FallCount - f0) + " sphere lost=" + sphere.IsLost + " reason='" + sphere.LostReason + "' bonus=" + x.run.Bonus.State + " state=" + x.run.State + " clock " + clock0.ToString("F1") + "->" + x.run.ClockRemaining.ToString("F1") + " toast='" + x.run.LastAnnouncement + "'");
            x.m.Teleport(new Vector3(-49f, 14.05f, 52f), 270f); yield return Wait(0.6f);
            L("finish after losing the sphere: completed=" + x.run.LastResult.completed + " earned=" + x.run.LastResult.bonusEarned + " bonus=" + x.run.LastResult.bonus + " granted=" + x.run.LastResultGranted);
            // practice finish with the sphere grants nothing
            x.run.FullRestart(); yield return Wait(0.6f);
            x.run.GoToStation(1); yield return Wait(0.4f);
            x.carrier.Interact(); yield return Wait(0.2f);
            int r0 = x.run.RewardsGranted;
            x.run.GoToStation(11); yield return Wait(0.3f);
            x.m.Teleport(new Vector3(-49f, 14.05f, 52f), 270f); yield return Wait(0.6f);
            L("practice finish with sphere: rewards +" + (x.run.RewardsGranted - r0) + " state=" + x.run.State + " chest.Shown=" + (chest != null && chest.Shown));
            x.run.FullRestart(); yield return Wait(0.5f);
        }

        // ---------------------------------------------------------------------------------------------
        /// <summary>
        /// Scripted hop-by-hop traversal of sections 05-08 (floor -> platforms -> reversed platforms -> pads -> pads ->
        /// Checkered Lane). A feasibility probe only: a script that reaches each surface shows the jump is physically
        /// possible with the staging movement values; it says nothing about how hard it is for a person.
        /// </summary>
        static IEnumerator Route(Ctx x)
        {
            var movers = UnityEngine.Object.FindObjectsByType<CourseLinearMover>(FindObjectsSortMode.None).ToDictionary(p => p.pieceId, p => p);
            var pads = UnityEngine.Object.FindObjectsByType<CourseBouncePad>(FindObjectsSortMode.None).ToDictionary(p => p.pieceId, p => p);
            var A = movers["05-MOVER-1-Y"]; var B = movers["05-MOVER-2-Z"]; var C = movers["05-MOVER-3-X"];
            var A2 = movers["06-MOVER-1-Y"]; var B2 = movers["06-MOVER-2-Z"]; var C2 = movers["06-MOVER-3-X"];
            x.run.FullRestart(); yield return Wait(0.3f);
            x.run.GoToStation(5); yield return Wait(0.5f);
            int falls0 = x.run.FallCount;
            L("start at " + P(x.m.transform.position) + " cp=" + x.run.ActiveCheckpoint.DisplayName);

            bool ok = false;
            // floor -> A (board when the elevator is near its lowest point)
            yield return Until(() => Top(A) < 1.0f, 8f);
            yield return Hop(x, () => A.transform.position, A, true, 5f, r => ok = r); L("floor -> 05 platform 1 (Y), top was " + Top(A).ToString("F2") + ": " + Res(ok, x));
            if (!ok) { L("ROUTE STOPPED at step 1, falls=" + (x.run.FallCount - falls0)); yield break; }
            // A -> B (wait until the elevator is near the top)
            yield return Until(() => Top(A) > 2.55f, 8f);
            yield return Hop(x, () => B.transform.position, B, true, 5f, r => ok = r); L("05 platform 1 -> 2 (Z), rise " + (Top(B) - 2.6f).ToString("F2") + " m: " + Res(ok, x));
            if (!ok) { L("ROUTE STOPPED at step 2, falls=" + (x.run.FallCount - falls0)); yield break; }
            // B -> C (drop)
            yield return Wait(0.4f);
            yield return Hop(x, () => C.transform.position, C, true, 5f, r => ok = r); L("05 platform 2 -> 3 (X), jump down: " + Res(ok, x));
            if (!ok) { L("ROUTE STOPPED at step 3, falls=" + (x.run.FallCount - falls0)); yield break; }
            // C -> C2 (same height, across the module boundary)
            yield return Wait(0.4f);
            yield return Hop(x, () => C2.transform.position, C2, true, 5f, r => ok = r); L("05 platform 3 -> 06 platform 3 (X): " + Res(ok, x) + " cp=" + x.run.ActiveCheckpoint.DisplayName);
            if (!ok) { L("ROUTE STOPPED at step 4, falls=" + (x.run.FallCount - falls0)); yield break; }
            // C2 -> B2 (rise 1.0 m)
            yield return Wait(0.4f);
            yield return Hop(x, () => B2.transform.position, B2, true, 5f, r => ok = r); L("06 platform 3 -> 2 (Z), rise " + (Top(B2) - Top(C2)).ToString("F2") + " m: " + Res(ok, x));
            if (!ok) { L("ROUTE STOPPED at step 5, falls=" + (x.run.FallCount - falls0)); yield break; }
            // B2 -> A2 (drop onto the elevator)
            yield return Wait(0.4f);
            yield return Hop(x, () => A2.transform.position, A2, true, 5f, r => ok = r); L("06 platform 2 -> 1 (Y), jump down: " + Res(ok, x));
            if (!ok) { L("ROUTE STOPPED at step 6, falls=" + (x.run.FallCount - falls0)); yield break; }
            // A2 -> first drum pad when the elevator is high enough
            yield return Until(() => Top(A2) > 1.9f, 8f);
            var p1 = pads["07-PAD-2"]; int l0 = p1.PlayerLaunches;
            yield return HopTo(x, p1.transform.position, true, 5f, () => p1.PlayerLaunches > l0, r => ok = r); L("06 platform 1 -> 07 pad 2: " + Res(ok, x) + " cp=" + x.run.ActiveCheckpoint.DisplayName);
            if (!ok) { L("ROUTE STOPPED at step 7, falls=" + (x.run.FallCount - falls0)); yield break; }
            // pad to pad, bouncing
            string[] chain = { "07-PAD-3", "08-PAD-3", "08-PAD-1" };
            int step = 8;
            foreach (var id in chain)
            {
                var pad = pads[id]; int n0 = pad.PlayerLaunches;
                yield return HopTo(x, pad.transform.position, false, 7f, () => pad.PlayerLaunches > n0, r => ok = r);
                L("bounce to " + id + ": " + Res(ok, x) + " cp=" + x.run.ActiveCheckpoint.DisplayName);
                if (!ok) { L("ROUTE STOPPED at step " + step + ", falls=" + (x.run.FallCount - falls0)); yield break; }
                step++;
            }
            // last pad -> Checkered Lane entry (solid cell)
            Vector3 land = new Vector3(-20.9f, 0f, 53.0f);
            yield return HopTo(x, land, false, 6f, () => x.m.IsGrounded && x.m.transform.position.y < 0.3f && x.m.transform.position.x < -19.9f, r => ok = r);
            L("last pad -> Checkered Lane: " + Res(ok, x) + " cp=" + x.run.ActiveCheckpoint.DisplayName);
            L("ROUTE " + (ok ? "COMPLETE" : "STOPPED at the last step") + ": falls=" + (x.run.FallCount - falls0) + " hp=" + x.hp.Current);
            x.run.FullRestart(); yield return Wait(0.2f);
        }

        static float Top(CourseLinearMover m) { return m.transform.position.y + 0.2f; }
        static string Res(bool ok, Ctx x) { return (ok ? "OK" : "FAILED") + " at " + P(x.m.transform.position) + " riding=" + x.rider.Riding; }
        static IEnumerator Until(Func<bool> cond, float timeout) { float end = Time.time + timeout; while (!cond() && Time.time < end) yield return null; }

        /// <summary>
        /// Walk toward a moving platform, jump (optional) when close enough or at the edge of the current support,
        /// and keep steering until the rider reports standing on the expected platform.
        /// </summary>
        static IEnumerator Hop(Ctx x, Func<Vector3> target, CourseLinearMover expect, bool jump, float speed, Action<bool> done)
        {
            int falls = x.run.FallCount;
            var from = x.rider.CurrentSupport;
            // approach: stay on the current surface until within jumping distance (or until it ends)
            float approachEnd = Time.time + 2.5f;
            while (Time.time < approachEnd && x.run.FallCount == falls)
            {
                Vector3 d = target() - x.m.transform.position; d.y = 0f;
                if (d.magnitude <= JumpDistance) break;
                if (from != null && x.rider.CurrentSupport != from) break;   // walked off the edge
                if (jump && AtEdge(x, d.normalized, from)) break;             // jump from the edge, like a person would
                x.m.AddImpulse(d.normalized * speed, 0f, 30f);
                yield return null;
            }
            if (jump && x.m.IsGrounded) x.m.AddImpulse(Vector3.zero, 7.48f, 1f);
            float end = Time.time + 3.0f; bool ok = false; float settle = 0.15f;
            while (Time.time < end && x.run.FallCount == falls)
            {
                Vector3 d = target() - x.m.transform.position; d.y = 0f;
                if (d.magnitude > 0.35f) x.m.AddImpulse(d.normalized * speed, 0f, 30f);
                settle -= Time.deltaTime;
                if (settle < 0f && x.m.IsGrounded && x.rider.CurrentSupport == expect) { ok = true; break; }
                yield return null;
            }
            yield return Wait(0.15f);
            done(ok && x.run.FallCount == falls);
        }

        /// <summary>True when the surface the runner stands on ends within half a metre in the walking direction.</summary>
        static bool AtEdge(Ctx x, Vector3 dir, Component from)
        {
            if (from == null || !x.m.IsGrounded) return false;
            Vector3 origin = x.m.transform.position + dir * 0.5f + Vector3.up * 0.5f;
            RaycastHit hit;
            if (!Physics.Raycast(origin, Vector3.down, out hit, 1.0f, ~0, QueryTriggerInteraction.Ignore)) return true;
            return hit.collider.GetComponentInParent<ICourseMovingSupport>() as Component != from;
        }

        /// <summary>Horizontal distance covered by one standing jump at the probe's walking speed, less a margin.</summary>
        const float JumpDistance = 3.4f;

        /// <summary>Walk toward a fixed point (jumping when within range if asked) until the success test passes.</summary>
        static IEnumerator HopTo(Ctx x, Vector3 target, bool jump, float speed, Func<bool> success, Action<bool> done)
        {
            int falls = x.run.FallCount;
            var from = x.rider.CurrentSupport;
            if (jump)
            {
                float approachEnd = Time.time + 2.5f;
                while (Time.time < approachEnd && x.run.FallCount == falls)
                {
                    Vector3 d = target - x.m.transform.position; d.y = 0f;
                    if (d.magnitude <= JumpDistance) break;
                    if (from != null && x.rider.CurrentSupport != from) break;
                    if (AtEdge(x, d.normalized, from)) break;
                    x.m.AddImpulse(d.normalized * speed, 0f, 30f);
                    yield return null;
                }
                if (x.m.IsGrounded) x.m.AddImpulse(Vector3.zero, 7.48f, 1f);
            }
            float end = Time.time + 4.0f; bool ok = false;
            while (Time.time < end && x.run.FallCount == falls)
            {
                Vector3 d = target - x.m.transform.position; d.y = 0f;
                if (d.magnitude > 0.3f) x.m.AddImpulse(d.normalized * speed, 0f, 30f);
                if (success()) { ok = true; break; }
                yield return null;
            }
            done(ok && x.run.FallCount == falls);
        }

        // ---------------------------------------------------------------------------------------------
        /// <summary>Game-view screenshots of each mechanic (real frames from the running candidate, HUD included).</summary>
        static IEnumerator Shots(Ctx x)
        {
            string dir = Path.GetFullPath(Path.Combine(Path.GetDirectoryName(file), "..", "visual_evidence"));
            Directory.CreateDirectory(dir);
            var view = x.m.GetComponentInChildren<ThirdPersonCameraRig>(true);
            var run = x.run; var m = x.m;

            run.FullRestart(); yield return Wait(0.8f);
            yield return Shoot(dir, "01_spawn_view_first_person");
            m.Teleport(new Vector3(45f, 0.05f, 52f), 270f); yield return Wait(1.5f);
            yield return Shoot(dir, "02_start_zone_dwell_hold");
            while (run.State != CourseState.Countdown) yield return null;
            yield return Wait(2.2f);
            yield return Shoot(dir, "03_countdown_movement_locked");
            while (run.State != CourseState.Running) yield return null;
            yield return Wait(0.3f);
            yield return Shoot(dir, "04_go_race_clock_running");

            var maze = UnityEngine.Object.FindFirstObjectByType<CourseDoorMaze>();
            var fake = maze.rows[0].doors.First(d => d.IsFake); var real = maze.rows[0].doors.First(d => !d.IsFake);
            m.Teleport(new Vector3(40.6f, 0.05f, 52f), 270f); yield return Wait(0.4f);
            yield return Shoot(dir, "05_door_row_all_doors_look_alike");
            m.Teleport(new Vector3(fake.transform.position.x + 1.6f, 0.05f, fake.transform.position.z), 270f); yield return Wait(0.1f);
            yield return Drive(x, Vector3.left, 5f, 0.45f);
            yield return Shoot(dir, "06_fake_door_bump_no_health_loss");
            m.Teleport(new Vector3(real.transform.position.x + 1.6f, 0.05f, real.transform.position.z), 270f); yield return Wait(0.1f);
            yield return Drive(x, Vector3.left, 5f, 0.35f);
            yield return Shoot(dir, "07_real_door_opening");

            run.GoToStation(4); yield return Wait(0.6f);
            yield return Shoot(dir, "08_sweeper_from_checkpoint_practice_badge");
            var rot = UnityEngine.Object.FindFirstObjectByType<CourseRotator>();
            m.Teleport(new Vector3(rot.transform.position.x + 2.0f, 0.05f, rot.transform.position.z + 0.1f), 270f);
            float t = Time.time; while (!x.actor.IsDown && Time.time - t < 4f) yield return null;
            yield return Wait(0.6f);
            yield return Shoot(dir, "09_medium_hit_ragdoll_knockdown_camera");
            while (x.actor.IsDown) yield return null;
            yield return Wait(0.3f);
            yield return Shoot(dir, "10_after_get_up_health_reduced");

            run.GoToStation(5); yield return Wait(0.3f);
            if (view != null) view.SetThirdPerson(true, true);
            var mover = UnityEngine.Object.FindObjectsByType<CourseLinearMover>(FindObjectsSortMode.None).OrderBy(p => p.pieceId).First();
            m.Teleport(mover.transform.position + Vector3.up * 0.25f, 270f); yield return Wait(1.6f);
            yield return Shoot(dir, "11_riding_vertical_platform_third_person");
            var pad = UnityEngine.Object.FindObjectsByType<CourseBouncePad>(FindObjectsSortMode.None).OrderBy(p => p.pieceId).First();
            run.GoToStation(7); yield return Wait(0.2f);
            m.Teleport(pad.transform.position + Vector3.up * 0.8f, 270f); yield return Wait(0.75f);
            yield return Shoot(dir, "12_bounce_pad_launch_third_person");
            if (view != null) view.SetThirdPerson(false, true);
            run.GoToStation(9); yield return Wait(0.5f);
            yield return Shoot(dir, "13_checkered_lane_from_checkpoint");

            run.GoToStation(10); yield return Wait(4.5f);
            yield return Shoot(dir, "14_incline_with_tumbling_cube");
            x.actor.ApplyImpact(new CourseImpact { tier = CourseImpactTier.Heavy, source = "probe", sourcePosition = m.transform.position + Vector3.left, direction = Vector3.right, speed = 9f });
            yield return Wait(1.0f);
            yield return Shoot(dir, "15_heavy_hit_ragdoll_stun");
            while (x.actor.IsDown) yield return null;

            run.FullRestart(); yield return Wait(1.2f);
            run.GoToStation(1); yield return Wait(0.5f);
            yield return Shoot(dir, "16_sphere_on_pedestal_pick_up_prompt");
            x.carrier.Interact(); yield return Wait(0.2f);
            if (view != null) view.SetThirdPerson(true, true);
            yield return Wait(0.4f);
            yield return Shoot(dir, "17_sphere_carried_on_head_third_person");
            if (view != null) view.SetThirdPerson(false, true);
            m.Teleport(new Vector3(45f, 0.05f, 52f), 270f);
            while (run.State != CourseState.Running) yield return null;
            m.Teleport(new Vector3(-45.5f, 14.05f, 52f), 270f); yield return Wait(0.2f);
            yield return Drive(x, Vector3.left, 4f, 0.6f);
            yield return Wait(1.5f);
            yield return Shoot(dir, "18_finish_result_bonus_chest_victory_emote");
            run.FullRestart(); yield return Wait(0.5f);
        }

        static IEnumerator Shoot(string dir, string label)
        {
            yield return new WaitForEndOfFrame();
            string path = Path.Combine(dir, label + ".png");
            ScreenCapture.CaptureScreenshot(path);
            yield return null; yield return null;
            L("shot " + label + " -> " + path);
        }

        // ---------------------------------------------------------------------------------------------
        /// <summary>Scripted walk of the opening route: spawn, stairs, pedestal, drop into the lane.</summary>
        static IEnumerator Walk(Ctx x)
        {
            x.run.FullRestart(); yield return Wait(0.5f);
            L("spawn: " + P(x.m.transform.position) + " grounded=" + x.m.IsGrounded);
            yield return Drive(x, Vector3.left, 6f, 2.2f);
            L("after 2.2 s toward -X at 6 m/s (stairs): " + P(x.m.transform.position) + " grounded=" + x.m.IsGrounded + " cp=" + x.run.ActiveCheckpoint.DisplayName);
            yield return Drive(x, Vector3.left, 6f, 1.5f);
            L("after 3.7 s: " + P(x.m.transform.position) + " cp=" + x.run.ActiveCheckpoint.DisplayName + " state=" + x.run.State);
            // incline walk
            x.run.GoToStation(10); yield return Wait(0.3f);
            Vector3 a = x.m.transform.position;
            yield return Drive(x, Vector3.left, 6f, 3.0f);
            L("incline 3 s at 6 m/s: " + P(a) + " -> " + P(x.m.transform.position) + " grounded=" + x.m.IsGrounded + " down=" + x.actor.IsDown);
            x.run.FullRestart(); yield return Wait(0.2f);
        }
    }
}
