using System;
using DeathDebt.Core.Health;
using UnityEngine;

namespace DeathDebt.Experimental.Contestants
{
    /// <summary>
    /// TNC-NPC-001/002: one autonomous contestant. Owns its identity, its own <see cref="HealthModel"/> (the same health rules as the
    /// human), its elimination lifecycle and its visible body.
    /// <list type="bullet">
    /// <item>Movement: the shared <see cref="FirstPersonPlayerMotor"/> (V1 profile) driven by <see cref="AIMotorInput"/>; no separate NPC physics.</item>
    /// <item>Body: worn through the same <see cref="PlayerCharacterRig"/> as the human (approved outfit + unique head), in third person
    /// (no first-person head split), rig hotkeys/inspection never started.</item>
    /// <item>NPC-002 physical comedy: the Character Lab's <see cref="HazardLabReactionController"/> (the Hazard Lab ragdoll, impulse,
    /// knockdown hold and animated get-up), one per contestant — the same component the human uses in this scene.</item>
    /// </list>
    /// Never teleported by the experiment while active (spawn/reset placement only; the Hazard Lab get-up places the root under the
    /// risen body, exactly as it does for the human).
    /// </summary>
    public class ContestantAgent : MonoBehaviour
    {
        // ---- identity (fixed for the session) ----
        public int Index { get; private set; }
        public int Number => Index + 2; // #1 is the human
        public string DisplayName => $"#{Number:00}";
        public ContestantTraits Traits { get; private set; }
        public ContestantArchetype Archetype => Traits.archetype;
        public CharacterLook Look { get; private set; }

        // ---- components ----
        public FirstPersonPlayerMotor Motor { get; private set; }
        public CharacterController Controller { get; private set; }
        public AIMotorInput Input { get; private set; }
        public ContestantBrain Brain { get; private set; }
        public PlayerCharacterRig Rig { get; private set; }
        public HazardLabReactionController Reaction { get; private set; }
        public Animator BodyAnimator => Rig != null && Rig.Presenter != null ? Rig.Presenter.animator : null;
        /// <summary>Scale the height fit applied to the body (1 = none; QA: the fit ran).</summary>
        public float BodyFitScale { get; private set; } = 1f;
        public GameObject Body => Rig != null && Rig.Presenter != null ? Rig.Presenter.gameObject : null;
        ContestantDirector director;

        // ---- state ----
        HealthModel health;
        public bool InRoster { get; private set; }
        public bool Alive { get; private set; }
        public int Health => health != null ? health.Current : 0;
        public int MaxHealth => health != null ? health.MaxHealth : 0;
        public string EliminationCause { get; private set; } = "";
        public float EliminatedAt { get; private set; } = -1f;
        /// <summary>Session-only ledger of victory shares (never saved; cleared by a full reset).</summary>
        public long SessionBalance { get; set; }
        /// <summary>TNC-NPC-006 GD-17: this contestant's OWN carried cash for the run (earned like the human's minigame payouts, spent only
        /// on the Intermission Heal). Session only: never saved, never banked, never part of the human's economy or the victory pot.</summary>
        public readonly NpcHealParity.Purse Purse = new NpcHealParity.Purse();
        /// <summary>TNC-NPC-006 Addendum 01 GD-26: finished the current continuous stage. A qualified contestant takes no further
        /// active-course damage (projectiles, cannon bodies, course impacts) until the stage resolves; never set before qualifying.</summary>
        public bool Qualified { get; private set; }
        public void SetQualified(bool on) => Qualified = on && Alive;

        /// <summary>TNC-NPC-006 GD-17: restores health through the same <see cref="HealthModel.Heal"/> clamp as the human (0 when eliminated).</summary>
        public int Heal(int amount) => Alive && health != null ? health.Heal(amount) : 0;
        /// <summary>Down = ragdolled or getting up (Hazard Lab reaction not in Controlled).</summary>
        public bool IsDown => Reaction != null && Reaction.Current != HazardLabReactionController.State.Controlled;

        // ---- per-attempt stats (metrics) ----
        public int ShotsTargeted, HitsTaken, DamageTaken, Jumps, Slides, ItemsCollected, Knockdowns, CannonImpacts, KnockdownRecoveries;
        public int RagdollHits, DownHitsIgnored, WatchdogResets;
        public float ZoneSeconds, PeakHipsHeight;
        bool wasSliding, wasDown;
        int serial;

        public event Action<ContestantAgent> Eliminated;

        /// <summary>Builds the contestant. The GameObject must be inactive until this returns (the motor's Awake reads its tuning).</summary>
        public void Setup(ContestantDirector owner, int index, ContestantTraits traits, CharacterLook look, MovementFeelProfile movement)
        {
            director = owner;
            Index = index;
            Look = look;
            var human = owner.human;
            Controller = GetComponent<CharacterController>();
            Motor = GetComponent<FirstPersonPlayerMotor>();
            Motor.tuning = human.tuning;     // shared, read-only
            Motor.feel = movement;           // shared, read-only (the V1 profile)
            Motor.input = null;              // never reads a device
            Motor.comfort = null;
            Motor.cameraRig = null;
            Input = new AIMotorInput(Motor);
            Motor.InputSource = Input;
            Motor.Jumped += _ => Jumps++;
            Motor.KnockedDown += _ => Knockdowns++;
            Brain = GetComponent<ContestantBrain>();
            Rig = GetComponent<PlayerCharacterRig>();
            Rig.motor = Motor;
            Rig.library = owner.library;
            Rig.restart = null;
            Rig.reviewHotkeys = false;
            Rig.inspectionHotkey = false;
            Rig.showOverlay = false;
            Rig.firstPersonArms = false;
            Rig.startView = PlayerCharacterRig.InspectionView.Off;
            Rig.characterHeight = owner.characterHeight;
            Rig.enabled = false; // its Start (inspection camera, review keys, first-person sync) never runs for an NPC
            Reaction = GetComponent<HazardLabReactionController>();
            Reaction.motor = Motor;
            Reaction.characterRig = Rig;
            Reaction.observer = null;
            Reaction.Profile = owner.RagdollProfile;
            health = new HealthModel(owner.humanHealth.baseMaxHealth) { InvulnerabilitySeconds = owner.humanHealth.invulnerabilitySeconds };
            ApplyTraits(traits, owner.config.seed);
        }

        /// <summary>(Re)assigns the personality (full roster reset). Seeded per contestant index.</summary>
        public void ApplyTraits(ContestantTraits traits, int seed)
        {
            Traits = traits;
            Brain.Bind(director, Motor, Input, traits, this, seed * 7919 + Index * 104729);
        }

        /// <summary>Wears the body through the rig (outfit + unique head), third person, fitted to the character height.</summary>
        public void BuildBody(float characterHeight)
        {
            if (Rig.library == null) return;
            Rig.Wear(Look.outfitId);
            Rig.SetHead(Look.skin, Look.hair, Look.hairColor); // re-wears with the head
            var presenter = Rig.Presenter;
            if (presenter == null) return;
            presenter.firstPerson = false;   // before its Start: no first-person head split, no arm copy, no shadow copies
            presenter.targetHeight = characterHeight;
            presenter.SetThirdPerson(true);
            var anim = presenter.animator;
            if (anim != null && characterHeight > 0f && anim.isActiveAndEnabled)
                BodyFitScale = Experimental.CharacterScale.FitHeight(anim, presenter.transform, characterHeight);
            var drv = Rig.Driver;
            if (drv != null && Motor.feel != null)
            {
                float stand = Motor.tuning.playerHeight;
                drv.SetPostureReference(stand, Mathf.Min(Motor.feel.crouchHeight, stand));
                drv.proceduralEnabled = Motor.UsesLocomotionV1;
            }
            foreach (var r in presenter.GetComponentsInChildren<Renderer>(true))
                if (r is SkinnedMeshRenderer smr) smr.updateWhenOffscreen = false;
        }

        // ---------------- roster lifecycle ----------------

        /// <summary>In or out of the current roster. Out = hidden, no collision, no input (eliminated earlier, or above the population).</summary>
        public void SetInRoster(bool on)
        {
            InRoster = on;
            if (!on)
            {
                Alive = false;
                Input.Clear();
                Motor.InputEnabled = false;
                if (Reaction != null && Reaction.isActiveAndEnabled) Reaction.ResetState("left the roster");
                gameObject.SetActive(false);
            }
        }

        /// <summary>
        /// Start of an attempt for a contestant in the roster: alive, full health, standing, placed at its spawn (a spawn
        /// placement, never a mid-play teleport). Any ragdoll from the previous attempt is released (bodies kinematic, colliders off).
        /// </summary>
        public void PrepareForAttempt(Vector3 position, float yaw)
        {
            CancelInvoke(nameof(RemoveBody));
            InRoster = true;
            Alive = true;
            EliminationCause = "";
            EliminatedAt = -1f;
            gameObject.SetActive(true);
            if (Reaction != null) Reaction.ResetState("new attempt");
            if (Body != null) Body.SetActive(true);
            if (toppled && Body != null) { Body.transform.localRotation = Quaternion.identity; toppled = false; }
            Controller.enabled = true;
            Motor.enabled = true;
            Motor.InputEnabled = true;
            Input.Clear();
            Motor.Teleport(position, yaw);
            Input.SnapYaw(yaw);
            if (Rig.Driver != null && Rig.Driver.isActiveAndEnabled) Rig.Driver.SnapToStanding();
            health.InvulnerabilitySeconds = director.humanHealth.invulnerabilitySeconds;
            health.BeginRun(director.humanHealth.baseMaxHealth);
            ResetAttemptStats();
            Brain.ResetForAttempt();
            wasDown = false;
        }

        public void ResetAttemptStats()
        {
            ShotsTargeted = HitsTaken = DamageTaken = Jumps = Slides = ItemsCollected = Knockdowns = CannonImpacts = KnockdownRecoveries = ObjectivePenalties = 0;
            RagdollHits = DownHitsIgnored = WatchdogResets = 0;
            CourseHits = 0;
            ZoneSeconds = PeakHipsHeight = 0f;
            wasSliding = false;
        }

        void Update()
        {
            if (!Alive) return;
            bool sliding = Motor.enabled && Motor.UsesLocomotionV1 && Motor.Motion.sliding;
            if (sliding && !wasSliding) Slides++;
            wasSliding = sliding;

            bool down = IsDown;
            if (down)
            {
                var rig = Reaction.Ragdoll;
                if (rig != null && rig.IsPhysical && rig.Hips != null)
                    PeakHipsHeight = Mathf.Max(PeakHipsHeight, rig.Hips.transform.position.y - transform.position.y);
                // Safety net (NPC-002 "no endless ragdoll"): reset to standing, counted and logged, never silent.
                if (Reaction.UncontrolledElapsed > director.config.knockdownWatchdogSeconds)
                {
                    WatchdogResets++;
                    Debug.LogWarning($"[NPC001] {DisplayName}: down for {Reaction.UncontrolledElapsed:F1}s ({Reaction.Current}); watchdog reset to standing.", this);
                    Reaction.ResetState("NPC002 watchdog");
                    down = false;
                }
            }
            if (wasDown && !down)
            {
                // Control is back (get-up done, or watchdog): the motor was placed under the risen body; resync the AI input.
                KnockdownRecoveries++;
                Input.Clear();
                Input.SnapYaw(Motor.Yaw);
                Brain.OnControlRegained(); // TNC-NPC-003: pick the route up again from where the body got up
            }
            wasDown = down;
        }

        // ---------------- damage ----------------

        /// <summary>
        /// A hazard touched this contestant. Same gates as the human (Live only, never after the outcome is sealed), same damage
        /// (the level's resolver), same post-hit window and same-physics-step rule. While the body is DOWN (ragdolled or dead) a
        /// contact never reaches Health (the Hazard Lab default); a hit during the get-up is accepted and interrupts it.
        /// An accepted hit asks the Hazard Lab reaction for a ragdoll with the configured impulse (lethal → Dead, no recovery).
        /// True = the hit counted (the hazard is consumed).
        /// </summary>
        public bool TryHit(Hazard hazard, PlayerHealth rules)
        {
            if (!Alive || rules == null || rules.Sealed || !rules.AcceptHazardHits) return false;
            if (Qualified) return false; // GD-26 protected after qualifying
            if (Reaction != null && (Reaction.Current == HazardLabReactionController.State.Ragdolled || Reaction.Current == HazardLabReactionController.State.Dead))
            {
                DownHitsIgnored++;
                return false;
            }
            var def = hazard != null ? hazard.definition : null;
            int dmg = rules.DamageFor(def);
            var r = health.ApplyHit(dmg, Time.timeAsDouble, PhysicsStepKey());
            if (!r.Accepted) return false;
            HitsTaken++;
            DamageTaken += r.damageApplied;
            director.ReportNpcDamage(this, r.damageApplied, def);
            bool ragdoll = director.ShouldRagdoll(r.damageApplied, r.died);
            if (ragdoll) RequestKnock(def, hazard, r, hazard != null && hazard.Flight != null ? hazard.Flight.Direction : transform.position - (hazard != null ? hazard.transform.position : transform.position));
            if (r.died) Eliminate(def != null ? def.displayName : "Hazard", hazard != null ? hazard.transform.position : transform.position, ragdoll);
            return true;
        }

        void RequestKnock(HazardDefinition def, Hazard hazard, HitResult r, Vector3 direction)
        {
            if (Reaction == null || !Reaction.Ready) return;
            var at = hazard != null ? hazard.transform.position : transform.position + Vector3.up;
            Reaction.RequestRagdoll(new HazardLabImpact
            {
                serial = ++serial,
                source = def != null ? def.name : "impact",
                hazardInstanceId = hazard != null ? hazard.GetInstanceID() : 0,
                definition = def,
                hazardPosition = at,
                contactPoint = at,
                direction = direction,
                speed = def != null ? def.speed : 0f,
                outcome = r.outcome,
                resolved = true,
                damage = r.damageApplied,
                healthAfter = r.healthAfter,
                lethal = r.died,
                actorVelocity = Controller.enabled ? Controller.velocity : Vector3.zero,
                time = Time.time,
                frame = Time.frameCount,
            });
            RagdollHits++;
        }

        /// <summary>
        /// A deploying cannon body struck this contestant: same gates and health rules as a hazard hit; an accepted impact that asks
        /// for a knockdown goes through the same Hazard Lab ragdoll (one ragdoll owner), otherwise it is the push the human gets.
        /// </summary>
        public void ReceiveImpact(in ImpactRequest r, PlayerHealth rules)
        {
            if (!Alive || IsDown || Qualified) return;
            var away = transform.position - r.from; away.y = 0f;
            if (away.sqrMagnitude < 1e-6f) away = -transform.forward;
            if (rules == null || rules.Sealed || !rules.AcceptHazardHits)
            {
                if (r.separationSpeed > 0f) Motor.AddImpulse(away.normalized * r.separationSpeed, 0f, r.knockbackDamping);
                return;
            }
            var res = health.ApplyHit(r.damage, Time.timeAsDouble, PhysicsStepKey());
            if (!res.Accepted)
            {
                if (r.separationSpeed > 0f) Motor.AddImpulse(away.normalized * r.separationSpeed, 0f, r.knockbackDamping);
                return;
            }
            HitsTaken++;
            DamageTaken += res.damageApplied;
            CannonImpacts++;
            director.ReportNpcDamage(this, res.damageApplied, null);
            bool ragdoll = (r.requestKnockdown || res.died) && director.ShouldRagdoll(res.damageApplied, res.died);
            if (ragdoll) RequestKnock(null, null, res, r.knockHorizontal.sqrMagnitude > 1e-6f ? r.knockHorizontal : away);
            else Motor.AddImpulse(r.knockHorizontal, r.knockUp, r.knockbackDamping);
            if (res.died) Eliminate(r.cause, r.from, ragdoll);
        }

        /// <summary>
        /// TNC-NPC-003: a CourseKit impact's tier damage (via <see cref="ContestantCourseBridge"/>): the same gates and health rules as a
        /// hazard hit (Live only, never after the outcome is sealed, post-hit window, same-step rule). Does not eliminate: the bridge
        /// requests the lethal ragdoll first, then calls <see cref="Eliminate"/>.
        /// </summary>
        public void ApplyCourseDamage(int damage, string source, Vector3 from, out int applied, out bool died)
        {
            applied = 0; died = false;
            var rules = director.humanHealth;
            if (!Alive || rules == null || rules.Sealed || !rules.AcceptHazardHits || Qualified) return;
            var r = health.ApplyHit(damage, Time.timeAsDouble, PhysicsStepKey());
            if (!r.Accepted) return;
            HitsTaken++;
            DamageTaken += r.damageApplied;
            CourseHits++;
            director.ReportNpcDamage(this, r.damageApplied, null);
            applied = r.damageApplied;
            died = r.died;
        }

        public int CourseHits;

        /// <summary>
        /// TNC-NPC-004: the minigame failure penalty for an NPC who did not qualify, under the same penalty rules the human gets
        /// (<see cref="HealthModel.ApplyPenalty"/>: can kill, ignores invulnerability). A lethal penalty eliminates the contestant
        /// (no ragdoll; the body topples). Returns the damage actually applied.
        /// </summary>
        public int ApplyObjectivePenalty(int damage, string cause, PenaltyApplication rules, out bool died)
        {
            died = false;
            if (!Alive || health == null || damage <= 0) return 0;
            var r = health.ApplyPenalty(damage, Time.timeAsDouble, rules);
            if (!r.Accepted) return 0;
            DamageTaken += r.damageApplied;
            ObjectivePenalties++;
            director.ReportNpcDamage(this, r.damageApplied, null);
            if (r.died) { died = true; Eliminate(cause, transform.position); }
            return r.damageApplied;
        }

        public int ObjectivePenalties;

        /// <summary>
        /// TNC-NPC-005 perimeter rule DamageAndReset: health lost for falling off a module edge, through the same penalty path as the
        /// human (<see cref="HealthModel.ApplyPenalty"/>). Lethal only when health is that low (then eliminated, cause given).
        /// </summary>
        public int ApplyPerimeterFall(int damage, string cause, PenaltyApplication rules, out bool died)
        {
            died = false;
            if (!Alive || health == null || damage <= 0) return 0;
            var r = health.ApplyPenalty(damage, Time.timeAsDouble, rules);
            if (!r.Accepted) return 0;
            DamageTaken += r.damageApplied;
            PerimeterFalls++;
            director.ReportNpcDamage(this, r.damageApplied, null);
            if (r.died) { died = true; Eliminate(cause, transform.position); }
            return r.damageApplied;
        }

        public int PerimeterFalls;

        /// <summary>
        /// TNC-NPC-003 level transition / Finale return / non-lethal pit reset: an explicit placement of a LIVING contestant, keeping its
        /// health, identity and stats. A body that is down is stood up first (the transition happens out of live play).
        /// </summary>
        public void TransferTo(Vector3 position, float yaw)
        {
            if (!Alive) return;
            if (Reaction != null && Reaction.Current != HazardLabReactionController.State.Controlled) Reaction.ResetState("level transfer");
            Controller.enabled = true;
            Motor.enabled = true;
            Motor.InputEnabled = true;
            Input.Clear();
            Motor.Teleport(position, yaw);
            Input.SnapYaw(yaw);
            if (Rig.Driver != null && Rig.Driver.isActiveAndEnabled) Rig.Driver.SnapToStanding();
            Brain.OnTransferred();
            wasDown = false;
            Transfers++;
        }

        public int Transfers;

        static long PhysicsStepKey() =>
            ((long)Time.frameCount << 24) ^ (long)Math.Round(Time.fixedTimeAsDouble / Math.Max(1e-6, Time.fixedDeltaTime));

        // ---------------- elimination ----------------

        bool toppled;

        /// <summary>
        /// Health reached 0 through a real hit. The contestant stops taking part at once (no input, no targeting, no objective, no
        /// payout); with a ragdoll, the Hazard Lab reaction takes the body to its Dead state at the next physics step (no recovery is
        /// ever scheduled from Dead). The root transform stays where it was, so a shot already aimed at it keeps flying at that last
        /// living position (no re-target). After a few seconds the body is released (kinematic, colliders off) and hidden.
        /// </summary>
        public void Eliminate(string cause, Vector3 hitFrom, bool ragdollRequested = false)
        {
            if (!Alive) return;
            Alive = false;
            EliminationCause = cause;
            EliminatedAt = Time.time;
            Input.Clear();
            Motor.InputEnabled = false;
            if (!(ragdollRequested && Reaction != null && Reaction.Ready && director.config.ragdollOnElimination))
            {
                // No ragdoll (not built yet, or turned off): stop at once and topple the body.
                Motor.enabled = false;
                Controller.enabled = false;
                if (Body != null)
                {
                    var push = transform.position - hitFrom; push.y = 0f;
                    var axis = Vector3.Cross(Vector3.up, push.sqrMagnitude > 1e-6f ? push.normalized : transform.forward);
                    Body.transform.rotation = Quaternion.AngleAxis(85f, axis) * Body.transform.rotation;
                    toppled = true;
                }
            }
            Invoke(nameof(RemoveBody), director.config.bodyRemoveSeconds);
            Eliminated?.Invoke(this);
        }

        /// <summary>Releases the dead ragdoll (bodies kinematic, colliders off: no lingering physics) and hides the body.</summary>
        void RemoveBody()
        {
            if (Alive) return;
            if (Reaction != null) Reaction.ResetState("eliminated body removed");
            Motor.enabled = false;        // the reset gives back what was enabled at the hit; an eliminated contestant stays off
            Controller.enabled = false;
            if (Body != null) Body.SetActive(false);
        }

        /// <summary>QA / debug: the motion the brain asked for and why.</summary>
        public string DebugLine => $"{DisplayName} {Archetype} HP {Health}/{MaxHealth} · {(Alive ? (IsDown ? "DOWN: " + Reaction.Current : Brain.Reason) : "OUT: " + EliminationCause)}";
    }

    /// <summary>A unique character look: approved outfit + head (skin, hairstyle, hair colour).</summary>
    [Serializable]
    public struct CharacterLook : IEquatable<CharacterLook>
    {
        public int outfitId;
        public Experimental.SkinTone skin;
        public Experimental.HairStyle hair;
        public Experimental.HairColor hairColor;

        public bool Equals(CharacterLook o) => outfitId == o.outfitId && skin == o.skin && hair == o.hair && hairColor == o.hairColor;
        public override bool Equals(object obj) => obj is CharacterLook o && Equals(o);
        public override int GetHashCode() => (((outfitId * 31) + (int)skin) * 31 + (int)hair) * 31 + (int)hairColor;
        public override string ToString() => $"outfit {outfitId} / {skin} / {hair} / {hairColor}";
    }
}
