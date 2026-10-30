using NUnit.Framework;
using UnityEngine;
using DeathDebt.Editor;

namespace DeathDebt.Tests
{
    /// <summary>WP2 slice (EditMode): impact math, 3D family trajectories, placed-cannon data, editor ops and validator.</summary>
    public class WP2CannonTests
    {
        CannonProfile Profile() => ScriptableObject.CreateInstance<CannonProfile>();

        // ---- impact math ----

        [Test]
        public void Impact_ApproachingFastBody_CountsAndRequestsKnockdown()
        {
            var p = Profile();
            var r = CannonImpact.Evaluate(p, new Vector3(0f, 5f, 0f), Vector3.zero, new Vector3(0f, 1f, 0f), Vector3.forward);
            Assert.IsTrue(r.counts);
            Assert.IsTrue(r.requestsKnockdown);
            Assert.AreEqual(5f, r.closingSpeed, 1e-3f);
        }

        [Test]
        public void Impact_SlowApproach_CountsButNoKnockdown()
        {
            var p = Profile();
            var r = CannonImpact.Evaluate(p, new Vector3(0f, 1f, 0f), Vector3.zero, Vector3.up, Vector3.forward);
            Assert.IsTrue(r.counts, "above minClosingSpeed");
            Assert.IsFalse(r.requestsKnockdown, "below knockdownClosingSpeed");
        }

        [Test]
        public void Impact_RecedingOrStationaryBody_DoesNotCount()
        {
            var p = Profile();
            Assert.IsFalse(CannonImpact.Evaluate(p, new Vector3(0f, -4f, 0f), Vector3.zero, Vector3.up, Vector3.forward).counts, "retracting away");
            Assert.IsFalse(CannonImpact.Evaluate(p, Vector3.zero, Vector3.zero, Vector3.up, Vector3.forward).counts, "idle cannon never hits");
        }

        [Test]
        public void Impact_PlayerMovingAwayAtBodySpeed_DoesNotCount()
        {
            var p = Profile();
            var r = CannonImpact.Evaluate(p, new Vector3(0f, 4f, 0f), new Vector3(0f, 4f, 0f), Vector3.up, Vector3.forward);
            Assert.IsFalse(r.counts, "closing speed is relative");
        }

        [Test]
        public void Knockback_IsHorizontal_AndFallsBackWhenMotionIsVertical()
        {
            var d = CannonImpact.KnockDirection(Vector3.up * 4f, Vector3.up, new Vector3(0f, 0f, -2f));
            Assert.AreEqual(0f, d.y, 1e-5f);
            Assert.AreEqual(1f, d.magnitude, 1e-4f);
            Assert.Less(d.z, 0f, "uses the fallback direction");
        }

        // ---- 3D flight (cannon launches) ----

        [Test]
        public void HalfMoon_Full3D_SnapshotsBodyPoint_AndDoesNotRetarget()
        {
            var start = new Vector3(0f, 3f, 0f);
            var target = new Vector3(0f, 1f, 10f);
            var f = new HazardFlight(HazardSteering.TargetSnapshot, start, Vector3.forward, target, 5f, 5f, 120f, 0f, full3D: true);
            Assert.Less(f.Direction.y, 0f, "aims down at the body point");
            Assert.AreEqual(target, f.SnapshotTarget.Value);
            var dir = f.Direction;
            f.Step(0.5f, new Vector3(8f, 1f, 2f)); // player moved: no retarget
            Assert.AreEqual(dir, f.Direction);
            Assert.AreEqual(1f, f.Direction.magnitude, 1e-4f);
        }

        [Test]
        public void Cone_Full3D_HomesInHeight_WithinTurnRate_PreservingSpeed()
        {
            var start = new Vector3(0f, 1f, 0f);
            var f = new HazardFlight(HazardSteering.BoundedHoming, start, Vector3.forward, new Vector3(0f, 1f, 10f), 6f, 10f, 90f, 0f, full3D: true);
            var before = f.Direction;
            var up = new Vector3(0f, 6f, 10f); // target jumps up
            var p0 = f.Position;
            f.Step(0.1f, up);
            Assert.Greater(f.Direction.y, before.y, "turns toward the higher target");
            Assert.LessOrEqual(Vector3.Angle(before, f.Direction), 90f * 0.1f + 0.01f, "bounded turn rate");
            Assert.AreEqual(6f * 0.1f, Vector3.Distance(p0, f.Position), 1e-4f, "total speed preserved");
        }

        [Test]
        public void Linear_Full3D_StaysFlatAtLaunchHeight()
        {
            var f = new HazardFlight(HazardSteering.Linear, new Vector3(0f, 2.2f, 0f), new Vector3(1f, 5f, 1f), new Vector3(9f, 0f, 9f), 4f, 5f, 0f, 0f, full3D: true);
            f.Step(1f, Vector3.zero);
            Assert.AreEqual(2.2f, f.Position.y, 1e-5f);
            Assert.AreEqual(0f, f.Direction.y, 1e-5f);
        }

        [Test]
        public void LegacyFlight_IsUnchanged_FlatXZ()
        {
            var f = new HazardFlight(HazardSteering.TargetSnapshot, new Vector3(0f, 1.65f, 0f), Vector3.forward, new Vector3(3f, 0f, 4f), 5f, 5f, 120f);
            Assert.AreEqual(0f, f.Direction.y, 1e-6f);
            f.Step(0.2f, Vector3.zero);
            Assert.AreEqual(1.65f, f.Position.y, 1e-6f);
        }

        // ---- data / editor ops ----

        static DeathDebtLevelDefinition NewLevel()
        {
            var l = ScriptableObject.CreateInstance<DeathDebtLevelDefinition>();
            l.hazards.waves.Add(LevelEditOps.NewWave(1, null));
            l.EnsureIds();
            return l;
        }

        [Test]
        public void PlacedCannon_SurvivesSerializationRoundTrip_IncludingAuthoredY()
        {
            var c = new PlacedCannon { label = "A", family = HazardKind.Cone, position = new Vector3(1.5f, 3.25f, -4f), mountEuler = new Vector3(10f, 20f, -90f) };
            var back = JsonUtility.FromJson<PlacedCannon>(JsonUtility.ToJson(c));
            Assert.AreEqual(c.position, back.position);
            Assert.AreEqual(c.mountEuler, back.mountEuler);
            Assert.AreEqual(HazardKind.Cone, back.family);
        }

        [Test]
        public void MountFrame_FloorPointsUp_WallPointsIntoArena()
        {
            var l = NewLevel();
            try
            {
                var floor = l.cannons[LevelEditOps.AddCannon(l, null, false).s];
                var wall = l.cannons[LevelEditOps.AddCannon(l, null, true).s];
                Assert.AreEqual(0f, Vector3.Distance(Vector3.up, floor.Normal), 1e-4f);
                Assert.AreEqual(0f, Vector3.Distance(Vector3.back, wall.Normal), 1e-4f, "north wall (+Z) cannon emerges toward -Z");
                Assert.Greater(wall.position.y, 0f, "authored Y is kept");
            }
            finally { Object.DestroyImmediate(l); }
        }

        [Test]
        public void EditorOps_AddCloneMoveToggleRemove_CannonNodes()
        {
            var l = NewLevel();
            try
            {
                var a = LevelEditOps.AddCannon(l, null, false);
                Assert.IsFalse(string.IsNullOrEmpty(l.cannons[a.s].cannonId));
                var b = LevelEditOps.Clone(l, a);
                Assert.AreEqual(2, l.cannons.Count);
                Assert.AreNotEqual(l.cannons[a.s].cannonId, l.cannons[b.s].cannonId, "clone gets a fresh ID");
                Assert.AreNotEqual(l.cannons[a.s].position, l.cannons[b.s].position, "clone is offset");
                Assert.IsFalse(LevelEditOps.ToggleEnabled(l, b));
                var moved = LevelEditOps.Move(l, b, -1);
                Assert.AreEqual(0, moved.s);
                LevelEditOps.Remove(l, moved);
                Assert.AreEqual(1, l.cannons.Count);
                Assert.IsFalse(LevelEditOps.Valid(l, new NodeRef(NodeKind.Cannon, -1, -1, 5)));
            }
            finally { Object.DestroyImmediate(l); }
        }

        [Test]
        public void RegenerateIds_RemapsSpawnerBindings_SoACopyStaysSelfConsistent()
        {
            var l = NewLevel();
            try
            {
                var a = LevelEditOps.AddCannon(l, null, false);
                var oldId = l.cannons[a.s].cannonId;
                l.hazards.waves[0].groups[0].spawners[0].cannonId = oldId;
                l.RegenerateIds();
                Assert.AreNotEqual(oldId, l.cannons[0].cannonId);
                Assert.AreEqual(l.cannons[0].cannonId, l.hazards.waves[0].groups[0].spawners[0].cannonId);
            }
            finally { Object.DestroyImmediate(l); }
        }

        [Test]
        public void Validator_FlagsBindingToMissingCannon_AndWarnsOnUnboundLegacyEmitters()
        {
            var hz = ScriptableObject.CreateInstance<HazardDefinition>();
            var l = ScriptableObject.CreateInstance<DeathDebtLevelDefinition>();
            try
            {
                l.hazards.waves.Add(LevelEditOps.NewWave(1, hz));
                l.EnsureIds();
                var sp = l.hazards.waves[0].groups[0].spawners[0];
                var issues = LevelValidator.Validate(l);
                Assert.IsTrue(issues.Exists(i => i.severity == Severity.Warning && i.message.Contains("legacy")), "unbound = visible warning");
                sp.cannonId = "does-not-exist";
                Assert.IsTrue(l.Validate().Contains("does not exist"), "dangling binding is an error");
            }
            finally { Object.DestroyImmediate(l); Object.DestroyImmediate(hz); }
        }

        [Test]
        public void Profile_DefaultsAreSane_AndEveryPlayerFeltValueIsSerialized()
        {
            var p = Profile();
            Assert.Greater(p.knockdownClosingSpeed, p.minClosingSpeed);
            Assert.GreaterOrEqual(p.maxHitsPerActivation, 1);
            Assert.Greater(p.deploySeconds, 0f);
            foreach (var n in new[] { "impactDamage", "minClosingSpeed", "knockdownClosingSpeed", "maxHitsPerActivation", "rehitCooldownSeconds", "knockbackSpeed",
                                      "knockbackUpSpeed", "knockbackDamping", "separationSpeed", "knockdownSeconds", "knockdownImmunitySeconds", "deploySeconds",
                                      "deployDistance", "retractSeconds", "cueLeadSeconds", "contactPadding", "aimHeight" })
            {
                var f = typeof(CannonProfile).GetField(n);
                Assert.IsNotNull(f, n);
                Assert.IsTrue(f.IsPublic, $"{n} is Inspector-visible");
                Assert.IsNotEmpty(f.GetCustomAttributes(typeof(TooltipAttribute), false), $"{n} has a tooltip");
            }
        }

        // ---- cannon hazards (a hazard definition with a Cannon Prefab, created like ConeHazard) ----

        static HazardDefinition CannonHazard(HazardKind kind, string name)
        {
            var d = ScriptableObject.CreateInstance<HazardDefinition>();
            d.name = name;
            d.kind = kind;
            d.cannonPrefab = new GameObject(name + "_model");
            return d;
        }

        static void Dispose(HazardDefinition d) { if (d == null) return; if (d.cannonPrefab != null) Object.DestroyImmediate(d.cannonPrefab); Object.DestroyImmediate(d); }

        [Test]
        public void CannonHazard_IsRecognisedByItsPrefab_AndOrdinaryHazardsAreNot()
        {
            var plain = ScriptableObject.CreateInstance<HazardDefinition>();
            var cannon = CannonHazard(HazardKind.Cone, "CannonCone");
            try
            {
                Assert.IsFalse(plain.IsCannon);
                Assert.IsTrue(cannon.IsCannon);
            }
            finally { Object.DestroyImmediate(plain); Dispose(cannon); }
        }

        [Test]
        public void PlacedCannon_KindFollowsItsHazard_AndFallsBackToTheLegacyFamily()
        {
            var h = CannonHazard(HazardKind.HalfMoon, "CannonHM");
            try
            {
                var legacy = new PlacedCannon { family = HazardKind.Cone };
                Assert.AreEqual(HazardKind.Cone, legacy.Kind, "no hazard = legacy family");
                var c = new PlacedCannon { hazard = h, family = HazardKind.Cone };
                Assert.AreEqual(HazardKind.HalfMoon, c.Kind, "the hazard wins");
            }
            finally { Dispose(h); }
        }

        [Test]
        public void Validate_CannonHazardWithNoPlacedCannon_IsAnError_AndPlacingOneFixesIt()
        {
            var h = CannonHazard(HazardKind.Cube, "CannonCube");
            var l = ScriptableObject.CreateInstance<DeathDebtLevelDefinition>();
            try
            {
                l.hazards.waves.Add(LevelEditOps.NewWave(1, h));
                l.EnsureIds();
                StringAssert.Contains("can never fire", l.Validate(), "a cannon hazard with no cannon would never fire");
                LevelEditOps.AddCannon(l, h, false);
                StringAssert.DoesNotContain("can never fire", l.Validate());
                l.cannons[0].enabled = false;
                StringAssert.Contains("can never fire", l.Validate(), "disabled cannons do not count");
            }
            finally { Object.DestroyImmediate(l); Dispose(h); }
        }

        [Test]
        public void Validator_CannonHazardNeedsNoBinding_ButAPlainHazardStillWarnsAsLegacy()
        {
            var cannonHz = CannonHazard(HazardKind.Cube, "CannonCube");
            var plain = ScriptableObject.CreateInstance<HazardDefinition>();
            var l = ScriptableObject.CreateInstance<DeathDebtLevelDefinition>();
            try
            {
                LevelEditOps.AddCannon(l, cannonHz, false);
                l.hazards.waves.Add(LevelEditOps.NewWave(1, cannonHz));
                l.EnsureIds();
                var issues = LevelValidator.Validate(l);
                Assert.IsFalse(issues.Exists(i => i.message.Contains("wall bearing")), "a cannon hazard is not a legacy wall emitter");
                Assert.IsFalse(HasErrors(issues));
                l.hazards.waves[0].groups[0].spawners[0].hazard = plain;
                Assert.IsTrue(LevelValidator.Validate(l).Exists(i => i.severity == Severity.Warning && i.message.Contains("wall bearing")));
            }
            finally { Object.DestroyImmediate(l); Object.DestroyImmediate(plain); Dispose(cannonHz); }
        }

        static bool HasErrors(System.Collections.Generic.List<Issue> issues) => issues.Exists(i => i.severity == Severity.Error);

        [Test]
        public void Validator_WarnsWhenTheBoundCannonIsADifferentFamilyFromTheSpawnerHazard()
        {
            var cube = CannonHazard(HazardKind.Cube, "CannonCube");
            var half = CannonHazard(HazardKind.HalfMoon, "CannonHM");
            var l = ScriptableObject.CreateInstance<DeathDebtLevelDefinition>();
            try
            {
                var node = LevelEditOps.AddCannon(l, half, false);
                l.hazards.waves.Add(LevelEditOps.NewWave(1, cube));
                l.EnsureIds();
                l.hazards.waves[0].groups[0].spawners[0].cannonId = l.cannons[node.s].cannonId;
                Assert.IsTrue(LevelValidator.Validate(l).Exists(i => i.severity == Severity.Warning && i.message.Contains("bound cannon")));
            }
            finally { Object.DestroyImmediate(l); Dispose(cube); Dispose(half); }
        }

        [Test]
        public void RemovingACannon_UnbindsItsSpawners_SoNothingDangles()
        {
            var h = CannonHazard(HazardKind.Cube, "CannonCube");
            var l = ScriptableObject.CreateInstance<DeathDebtLevelDefinition>();
            try
            {
                var a = LevelEditOps.AddCannon(l, h, false);
                var b = LevelEditOps.AddCannon(l, h, true);
                l.hazards.waves.Add(LevelEditOps.NewWave(1, h));
                l.EnsureIds();
                var spawners = l.hazards.waves[0].groups[0].spawners;
                spawners[0].cannonId = l.cannons[a.s].cannonId;
                spawners.Add(new LevelSpawner { hazard = h, cannonId = l.cannons[b.s].cannonId });
                l.EnsureIds();
                LevelEditOps.Remove(l, a);
                Assert.AreEqual("", spawners[0].cannonId, "binding to the removed cannon cleared");
                Assert.AreEqual(l.cannons[0].cannonId, spawners[1].cannonId, "other bindings untouched");
                StringAssert.DoesNotContain("does not exist", l.Validate());
            }
            finally { Object.DestroyImmediate(l); Dispose(h); }
        }

        [Test]
        public void AddCannon_StartsAsTheGivenHazard_AndCloneKeepsIt()
        {
            var h = CannonHazard(HazardKind.Cone, "CannonCone");
            var l = ScriptableObject.CreateInstance<DeathDebtLevelDefinition>();
            try
            {
                var a = LevelEditOps.AddCannon(l, h, false);
                Assert.AreSame(h, l.cannons[a.s].hazard);
                Assert.AreEqual(HazardKind.Cone, l.cannons[a.s].family, "legacy family kept in step for old readers");
                var b = LevelEditOps.Clone(l, a);
                Assert.AreSame(h, l.cannons[b.s].hazard);
            }
            finally { Object.DestroyImmediate(l); Dispose(h); }
        }

        [Test]
        public void ProjectileDefinitions_DefaultToNoReaction_SoOrdinaryHitsNeverKnockDown()
        {
            var d = ScriptableObject.CreateInstance<HazardDefinition>();
            Assert.AreEqual(0f, d.reactionKnockbackSpeed);
            Assert.IsFalse(d.requestsKnockdown);
        }
    }
}
