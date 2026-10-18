# DEATH DEBT — EXPERIMENT 1B
## First-Person Dodge Loop: Unity Rebuild GDD

**Version:** 1.1 — October 18, 2026  
**Status:** Proposed Unity implementation baseline for human review  
**Owner:** Human creator / MAIGD capstone  
**Project:** Isolated `DeathDebt_Exp1_Unity` project; not a Team Soup or RogueDot production asset  
**Source baseline:** *Death Debt — Experiment 1 GDD v1.0* (October 17, 2026)  
**New evidence:** Google Playground four-level prototype and playtest recording (`2026-10-18 11-49-49.mp4`, approximately 32 seconds)  
**Decision boundary:** This revision authorizes a proposed *technical core-loop rebuild*. It does **not** approve recommendations from the separate Claude GDD Gap Resolution Plan, rewrite the intended 30-minute full-game vision, or commit the project to the seven-minute economy/narrative capstone milestone.

---

## 0. Change control and precedence

The source GDD v1.0 described a 75-second, three-phase, one-hit-death Unity proof of concept while also discussing a larger seven-minute capstone vertical slice. A subsequent Google Playground experiment used **four waves, three hearts, and power-up choices after the first three waves**. The user reported finding the fun immediately and regularly relying on the 2D compass/minimap when the 3D view became overwhelming. The user also reported motion sickness associated with the moving geometric presentation and requested a purchasable/earnable player-heading triangle on the map.

**For Experiment 1B only, this document supersedes conflicting Experiment 1 P0 mechanics in GDD v1.0.** The full game's one-contestant debt-show premise, future debt economy, original art direction, four major trials and longer narrative target remain conceptual, and their detailed gap-resolution decisions remain unapproved. The *four waves in this document are four waves of one prototype trial—not the four major trials of the complete game*.

| Change ID | Previous technical baseline | Experiment 1B decision | Status |
|---|---|---|---|
| CR-01 | Three phases, 75 seconds | Four waves, 20/20/20/25 active seconds | Test-proven structure; tune in Unity |
| CR-02 | One unshielded collision ends attempt | Three hearts; one heart lost per valid collision; 1.0-second post-hit immunity | New experiment requirement |
| CR-03 | Base minimap already contains a forward wedge | Base minimap has **position dot only**; selecting the **Heading Triangle** card replaces it with a yaw-oriented triangle | New explicit upgrade requirement |
| CR-04 | Stack Reveal is the mandatory first map upgrade | Heading Triangle is the mandatory *available* map upgrade for this rebuild; Stack Reveal remains a separate, later vertical-overlap experiment | Scope update; not removing future feature |
| CR-05 | Camera comfort broadly specified | Add strict comfort presentation rules, QA protocol, and configurable Unity settings | New gate prompted by playtest |
| CR-06 | Several elevated-overlap cases are P0 | All moving hazards spawn at player's eye level in Experiment 1B; elevated overlap tests remain available as QA/future scope, not a blockers to completing the four-wave loop | Scope split |
| CR-07 | 75-second chest claims proof token | After Wave 4, trial-complete victory and replay; reward chest and economy are outside this rebuild | Scope split |
| CR-08 | Gamepad-first input | Keyboard/mouse must be fully playable; test gamepad if available, without reducing existing intended capstone controller ambition | Rebuild test priority |

**Acceptance authority:** The creator approves final visuals, motion-comfort choices, and gameplay tuning. Agents may implement proposed numerical defaults in the isolated project, but should not present this draft as a retroactive approval of other GDD changes.

## 1. Design brief and learnings

### 1.1 Core proposition

*A first-person survival dodge game in a cylindrical arena, where Cubes sweep linearly, Half-Moons commit to snapshotted targets, and Cones pursue the player. Survive four increasingly complex waves, choose a temporary mobility or survival upgrade after each of the first three waves, and use an upgradeable 2D tactical map when vision is constrained.*

### 1.2 Experiment hypotheses

- **H1 — Mechanical translation:** Three differentiated threat strategies remain skill-readable and fun in first-person 3D.
- **H2 — Spatial fallback:** The circular minimap improves tactical awareness without becoming a substitute for an unusable main camera.
- **H3 — Information as reward:** An optional Heading Triangle map card provides a noticeable navigation advantage by revealing where the player is looking.
- **H4 — Comfort:** A stabilized camera, low-distraction geometry and controlled threat motion reduce reported discomfort relative to the browser prototype; improvement must be playtested, not assumed.
- **H5 — Engine portability:** The observed browser prototype loop can be rebuilt with tunable, testable, human-editable Unity systems.

### 1.3 Recorded qualitative evidence and limitations

**Observed/reported:** The user found the immediate dodge loop engaging and recognized its RogueDot roots; the 2D map became a useful navigational fallback as the 3D view grew overwhelming; the user experienced motion sickness while viewing the moving geometric hazards. In the recording, the overhead white ceiling disk covers large portions of the viewport during upward look, dark walls contrast sharply with bright flat-colored hazards, and a close Cube temporarily dominates the visible scene. Hazard silhouettes include conspicuous bright highlights/rings.

**Not established:** The video alone cannot isolate whether the discomfort originates from camera movement, frame pacing, object spin, size/looming, light contrast, floor optical flow, or a combination. It cannot establish that any proposed fix will eliminate motion sickness. Treat all candidate causes below as hypotheses and ask human testers to stop immediately if discomfort develops.

## 2. Scope

### 2.1 P0 — Must ship for this Unity rebuild

1. Playable first-person 3D cylindrical arena with appropriate lighting and solid collision boundary.
2. Player movement, mouse look, jumping, collision-aware character motor, pause and reliable restart.
3. Three distinct hazards (Cube / Half-Moon / Cone) with actual 3D movement, physical overlap, spawn telegraph and bounded lifetime.
4. Three-heart health model, shield priority, hit immunity and defeat at zero hearts.
5. Four waves with accurate state transitions and temporary upgrade choice after Waves 1–3.
6. Live north-up circular minimap from the authoritative Unity 3D world.
7. Earnable **Heading Triangle** upgrade (dot → triangle; tip tracks the player's camera/world facing yaw).
8. Explicit visual comfort defaults and accessibility controls; no forced camera tilt, bob, roll, shakes or dynamic FOV.
9. Data-driven Inspector/ScriptableObject tuning for arena, camera, hazards, waves, cards and map.
10. Unity Editor Play Mode validation plus documented automated/human acceptance tests.

### 2.2 P1 — After P0 is playable and comfortable

- Gamepad-only navigation through complete trial and upgrade flow.
- Optional non-disorienting audio telegraphs and positional cues.
- Additional minimap size, opacity and contrast options.
- Optional vertical-overlap QA fixture and Stack Reveal card in a **separate** test scene.
- Small winscreen presentation enhancements with no camera movement.

### 2.3 Out of scope for Experiment 1B

Debt, cash, stash, Host dialogue and investors, cinematics, persistent upgrades or saves, designer-facing full level editor, multiple arenas, branching maps, four complete story trials, original character art/animation, multiplayer, motion-blur effects and production-grade audiovisual horror. Existing GDD v1.0 long-term goals are not abandoned by being deferred here.

## 3. Arena and rendering

| Parameter | Initial Unity default | Requirement |
|---|---|---|
| Arena plan | True cylinder / circular walkable floor | Radius 13 m; real curved/segmented physical wall |
| Floor | Y = 0 m | Clear matte surface; subdued stable grid only if helpful |
| Player capsule | Height 1.8 m; radius 0.35 m | Real collision capsule |
| Standing eye height | 1.65 m | First-person camera anchor |
| Ceiling | Y = 3.6 m | Exactly 2 × standing player height |
| Ceiling lighting | Large *diffuse* light/fixture | Clearly light room without blown-out white disk |
| Walls | Medium-dark neutral, matte | Enough luminance contrast to read hazard edges |
| Ceiling fixture | Smaller bounded emissive patch or diffused area lights | Avoid filling the upper field of view with uniform pure white |
| Floor reference | Few broad, low-contrast rings or radial lines | Direction/depth cues without fast flickering/tight stripes |
| Shadow/post-processing | Minimal by default | No bloom, motion blur, chromatic aberration, film grain or screen distortion required |

### 3.1 Visual readability rules

- Each hazard must be distinguishable by **silhouette, geometry and motion**, not by color alone.
- Use simple **matte, unlit/standard diffuse** material presentation for first Unity greybox. Keep emissive accents low and never use mirrorlike specular bands as the primary contour.
- All three hazard models default to **zero decorative self-spin, wobble, bob, pulsating scale or screen-facing billboarding**. If motion is essential to behavior, the movement vector changes, not the shape's visual ornamentation.
- Separate hazard orientation changes from position updates. A Cone may turn to indicate its steering direction, but shall rotate smoothly with its actual capped steering. Cubes and Half-Moons shall not rotate rapidly in flight.
- At eye level, large geometric hazards can occupy much of the viewport. Use conservative sizes and visible collision outlines; the proposed Cube edge length starts at **0.55 m**, crescent maximum diameter **0.65 m**, Cone length **0.7 m**. These are tunable and must not conceal unavoidable threats at spawn.
- Limit simultaneous visual clutter to configured active hazard caps. No camera-space UI, hit flash, particle burst or giant color overlay is allowed to conceal incoming hazards.
- Design visible outside-field-of-view danger cues that remain available when the map is hidden and sound muted (subtle edge arrows / threat bearing indicator), subject to QA for distraction.

## 4. Player, camera and comfort contract

### 4.1 Controls and movement

| Action | Required binding |
|---|---|
| Walk/strafe | WASD (and optional controller left stick) |
| Look | Mouse delta (optional right stick) |
| Jump | Space |
| Pause / free mouse | Escape |
| Show/hide tactical map | M |
| Select three presented cards | Mouse or 1/2/3 |
| Restart at results | R or explicit UI control |

Starting movement speed **6.5 m/s**; gravity **−20 m/s²**; a **0.65 m** jump-height prototype target; pitch clamp **−75° to +75°**; head motion and camera roll **zero**. Walking direction follows player yaw. Use Unity `CharacterController` or a documented, verified equivalent; world geometry must block translation. Current gamepad ambition in GDD v1.0 remains a downstream requirement, but the initial rebuilt experience must be reliably playable with mouse/keyboard.

### 4.2 Camera requirements — P0 comfort gate

| Setting | Unity default | Constraint / verification |
|---|---|---|
| Vertical FOV | 70° | Configurable 60°–85°; no automatic FOV kicks |
| Camera yaw | Directly follows actual user input | No forced re-centering, procedural oscillation or scripted turns |
| Camera pitch | User controlled, clamped | No unsignaled pitch drift or forced looks |
| Camera roll | 0° | No banking, tilt on strafing, damage roll or wall lean |
| Head bob / sway | Disabled | No positional oscillation while walking/jumping |
| Screen shake | Disabled | No damage or victory shake |
| Camera collision movement | Smooth, collision-safe | No clipping/jitter or camera displacement from approaching hazards |
| Motion blur / chromatic aberration | Disabled | Remain off for baseline comfort test |
| Camera acceleration smoothing | Off by default | Adjustable mouse sensitivity; optional *tested* smoothing only by user choice |
| Dynamic vignette, zoom, warp | Disabled | No unsignaled visual focus shifts |
| Target rendering | Stable 60 FPS on test rig | Log frame-time outliers and measured hardware; no fabricated performance claims |

**Camera stabilization:** Camera pose shall follow the resolved player position in a consistent update order (for example, input and motor update, then camera late update). Where dynamic physics requires interpolation, use it consistently rather than coupling camera to an un-interpolated Rigidbody. The moving hazards must never push, rotate, or shake the camera when contact occurs; health receives the damage event independently.

**Near-view movement:** Monitor very close passes in Play Mode. Do not make hazard approach suddenly accelerate as a decorative effect. Avoid abrupt near-camera model popping and oversized occlusion; preserve honest hitboxes and risk. If geometry is visually disorienting at eye level, first adjust model size/contrast/pose and attack density, not hidden collision dimensions.

**Comfort settings UI:** At minimum expose mouse sensitivity, FOV, an explicit reduce-motion/comfortable-camera preset (the above defaults), and minimap scale. Keep settings available in pause menu. Do not automatically change user options on death/restart.

### 4.3 Eye-level requirement

All moving hazard centers originate at the **player camera's eye elevation at the moment they activate**, and initial attack direction is along the arena's horizontal XZ plane. When grounded, this is 1.65 m above the floor. Freeze their flight elevation after activation unless the hazard's documented behavior specifically authorizes vertical pursuit; *this rebuild's Cone steers in XZ only*, even if the player jumps. This preserves readable horizontal threat trajectories and avoids unexpected vertical camera-following. If moving the player's jump eye point during warning causes erratic vertical spawn elevations, use the **standing eye-elevation 1.65 m** as an Inspector-selectable experimental comparison, record which mode is tested, and seek human approval before changing the final rule.

## 5. Three hazard families

All hazards are spawned by one scheduler, registered as one world state, telegraphed in 3D and projected into 2D map space. Warning timers and active lifetimes pause with gameplay; player collisions use world colliders only. A hazard damages only once when contact is valid and is consumed/disabled immediately after a successful collision. Hazards neither push the camera nor independently animate the minimap.

| Type | Silhouette | Default movement | Speed | Lifetime | Warning |
|---|---|---|---:|---:|---:|
| **Cube / Linear** | Flat-faced cube | Fixed launch vector; no retargeting | 4.0 m/s | 7.0 s | 0.9 s |
| **Half-Moon / Targeting** | Physically crescent/half-moon outline | Snapshot player XZ at acquisition; travel on fixed shot vector | 5.0 m/s | 6.0 s | 1.2 s |
| **Cone / Homing** | Readable tapered cone, pointing toward travel | Continuously steer toward latest player XZ with turn cap | 2.8 m/s | 7.0 s | 0.9 s |

Cone max turning rate: **120° per second**. It must not snap orientation to a target without changing actual trajectory, and it must expire even if it has not hit the player. The targeting Half-Moon shall stop tracking immediately after commitment and remain baitable. Cube always continues in a straight line after launch.

**Spawning:** Use inner arena perimeter positions where possible, never within **3.5 m** of player. Telegraph at the actual attack entrance/location; reject invalid positions, delay spawn rather than teleport hazards through player, and constrain overlapping patterns so the player retains a viable dodge route. Every type has a unique visible warning and consistent matching minimap glyph. Spawn/destroy lifecycles must not persist through card selection, death or restart.

## 6. Health, upgrades, run states and wave schedule

### 6.1 Three-heart health

- Begin each attempt with **3 hearts**, represented as `♥ ♥ ♥` plus a color-independent numeric/shape indicator if enabled.
- Lose **exactly 1 heart** for each qualifying contact; grant **1.0 second** collision-damage immunity to prevent contact bursts from counting as multiple hits.
- `Spare Life` shield charges resolve *before* hearts: one charge absorbs one qualifying collision; the player also gets brief hit immunity after the shield is consumed.
- At zero hearts, emit one defeat transition, stop spawns and timer, clear active damaging hazards, show level reached/final hazard type, and offer immediate retry.
- Restart resets hearts to three, world player pose, level, timer, live hazards, warnings, buffs, card offers and map-upgrade state, **but not** the player's comfort settings.

### 6.2 Four-wave proof-of-fun trial

| Wave | Label | Duration (active only) | Active families | Max active | Learning goal |
|---|---|---:|---|---:|---|
| 1 | The Sweep | 20 s | Cube | 3 | Recognize steady linear paths |
| 2 | The Lock | 20 s | Cube + Half-Moon | 5 | Bait and evade target-snapshot shots |
| 3 | The Hunt | 20 s | All three | 6 | Evade continuous pursuit separately from fixed-target attacks |
| 4 | The Gauntlet | 25 s | All three | 8 | Master mixed hazards using chosen upgrades and map |

Total target **85 seconds active play**, plus decision/transition time. All values are prototype defaults. Between Waves 1, 2 and 3, freeze active time, despawn or safely park hazards, present three card options, then start the next wave only upon valid selection. Completing Wave 4 ends in `TRIAL COMPLETE` victory and a functional replay button; no new card after Wave 4.

### 6.3 Temporary card pool

| Card ID | Name | Offered effect | Cap / notes |
|---|---|---|---|
| C01 | Fleet Feet | +15% movement speed | Up to two selections; total capped at +30% |
| C02 | Spare Life | +1 one-hit shield charge | At most two held charges; does not replace heart count |
| C04 | Early Warning | +0.35 s advance notice on **future** hazards | Up to two selections, max +0.70 s |
| **C05** | **Heading Triangle** | **Upgrade map player icon from a dot into a triangle; its tip points exactly where the player faces** | One selection; temporary until retry; map/world simulation unchanged |

*The source GDD uses C03 for Stack Reveal and C04 for Early Warning. Experiment 1B retains C03 as a reserved future/QA-only upgrade, uses C04 for Early Warning, and adds C05 for Heading Triangle so telemetry cannot confuse map-upgrade behaviors.* Build a pool with the above four cards, allow stackable cards to recur only until their caps, and show **three eligible cards** at each selection. Guarantee C05 as one of the choices after Wave 1 so the human tester can immediately validate it; if skipped, prefer offering it again after Wave 2 or 3. A card can be chosen at most once per menu and must not appear after its cap. These are temporary effects, not account progression. Preserve C04 Stack Reveal only in a separate altitude QA fixture/future milestone.

### 6.4 State machine

`BOOT → READY → WAVE_1 → CARD_1 → WAVE_2 → CARD_2 → WAVE_3 → CARD_3 → WAVE_4 → VICTORY → RETRY`.

From any active wave: `VALID_HIT → HEART_LOSS → IMMUNITY → WAVE_RESUME`, or `ZERO_HEARTS → DEATH → RETRY`. All transitions idempotent. UI state does not advance hazard time. Death and victory cannot fire together. An intentional restart must cancel scheduled warnings and clear pool references and event listeners before reinitializing.

## 7. Tactical map and new orientation upgrade

### 7.1 Map behavior

- The 2D minimap remains **north-up**, where world `+Z` points toward the top of the map, and remains fixed during mouse turning. Do not rotate the entire minimap with camera yaw.
- Show the arena perimeter, player location, active hazards, warning hazards and basic hazard types. The simulation is always **one authoritative Unity 3D scene**; map elements must read those transforms each update.
- Keep M show/hide independent from earned card state. Hiding the map must not remove collision, warnings or stored upgrades. The selected player-icon appearance reappears when the map is shown again.
- The map must scale cleanly on 16:9 screens; recommended initial width **300 px at 1920×1080**, user adjustable, not a fixed hard-coded screen percentage.

### 7.2 Base player icon — before the upgrade

A **solid dot** marks the player's 2D XZ location. It displays *position only*: no arrow, triangular wedge, view cone, trail pointing to heading, rotating map, or other free direction-of-facing indicator. This explicitly replaces the GDD v1.0 baseline wedge for this experiment. Hazard direction telegraphs may still appear; the upgrade concerns only player heading.

### 7.3 Earned Heading Triangle — after card selection

When the player selects C05, replace the center dot with a clear triangular glyph. The **tip points along the player's current world forward direction projected onto XZ**. It does **not** point along current movement velocity or toward the next hazard. Consequently, a player standing still and moving the mouse must rotate the triangle, while a player strafing sideways with unchanged look direction must not rotate it.

Compute horizontal forward vector `f = normalize((camera.forward.x, camera.forward.z))` or from the authoritative yaw transform (exclude pitch). Convert to map rotation relative to north-up world coordinates using `atan2(f.x, f.z)`. In UI coordinate space, ensure `+Z` maps to the top of the minimap: at forward `+Z` the tip points **up**, at `+X` right, `−Z` down, `−X` left. Define visual angle signs explicitly to match chosen UI coordinate conventions; QA checks the visible result, not a particular mathematical API call.

The triangle shall remain legible at normal map scale (proposed **16–20 px height**) and shall update each rendered frame with camera orientation, without misleading interpolation lag. It must overlay hazards rather than vanish under a hazard icon. Base dot size initially **10–12 px**. Neither icon modifies player collision, actual rotation, enemy AI or target acquisition.

### 7.4 Projection invariants

For arena origin `(ox, oz)`, radius `R`, and map radius `rUI`:

- `u = (worldX − ox) / R`
- `v = (worldZ − oz) / R`
- `mapX = mapCenterX + u × rUI`
- `mapY = mapCenterY − v × rUI` when using conventional downward-positive UI coordinates

The negative Y term is important: world +Z must render upward. Sample player positions at the center and cardinal points; check map-world agreement. C05 modifies **only the player glyph presentation**, not map coordinates or gameplay simulation.

### 7.5 Future vertical stacking (not Experiment 1B P0)

GDD v1.0's highest-elevation hazard-icon priority and Stack Reveal upgrade remain documented for a future experiment with hazards at different elevations. The current four-wave test deliberately avoids that complexity by spawning moving hazards at eye level. Do not silently implement C05 as Stack Reveal or claim an altitude-overlap pass from only eye-level objects.

## 8. UI feedback and visual-safety settings

During play show three-heart meter and selected upgrades at top-left; wave and time at top-center; tactical map at top-right; static small crosshair at screen center. A useful brief first-run prompt is `WASD MOVE · MOUSE LOOK · SPACE JUMP · M MAP` with low-distraction fade. Menus use a separate input state with pointer freed and hazard simulation paused. Cards must show concrete effects, including `HEADING TRIANGLE — See which way you face on the tactical map`.

**Visual-safety minimum:** Do not flash full-screen red on damage; prefer a contained heart change plus short low-intensity edge feedback, without a camera jolt. No mandatory flickering, rapid object self-spin, strobe lighting, motion blur or rapid zooming. Use stable matte surfaces and distinct outlines. Do not render the entire ceiling as an overexposed white oval that dominates the upper viewpoint. Ensure map, reticle and UI remain high contrast but not painfully bright.

For evaluation, expose comfort options at runtime and in Inspector: FOV, mouse sensitivity, motion reduction preset (enabled by default), hazard self-spin 0, map scale, map opacity, brightness/contrast selection if implemented, and optional sound mute. Labels and symbols distinguish threats without reliance on color alone.

## 9. Unity implementation architecture and order

### 9.1 Suggested architecture

- `ExperimentBootstrap` — load validated configuration and scene references.
- `RunStateMachine` / `WaveScheduler` — one progression clock, four waves, pausing, retries and idempotent transitions.
- `FirstPersonPlayerMotor` / `CameraComfortController` — controlled movement and stable yaw/pitch camera.
- `PlayerHealthAndShield` — three-heart state, shield priority and immunity.
- `HazardRegistry` and reusable lifecycle/spawner — authoritative transforms and colliders, pooled cleanup.
- `LinearMovement`, `TargetSnapshotMovement`, `BoundedHomingMovement` — three independent movement strategies.
- `WorldToMapProjector`, `TacticalMapPresenter`, `PlayerMapMarker` — one read-only XZ projection, normal dot and upgraded triangle.
- `CardDefinition` / `CardSelectionController` / `MapUpgradeState` — data-driven upgrades with explicit caps.
- `ExperimentHUD`, `RunResultScreen`, `ComfortSettingsUI` — presentation and player options.
- `ExperimentMetrics`, `ExperimentQADriver` and EditMode/PlayMode test suites — verifiable behavior and comfort evidence.

Keep tunables in `ExperimentTuning` and `WaveSchedule` ScriptableObjects or Inspector-backed assets; designers must be able to adjust numbers without editing C#. A full visual level-editor tool is not a prerequisite for rebuilding this core loop.

### 9.2 Ordered implementation plan

**Gate A — Editor identity & isolation:** Inspect the actual Unity version, project root, scene, packages, current Git state and Unity MCP connection. Do not modify Team Soup / RogueDot files. If Editor tools cannot be reached, return `UNITY NOT VERIFIED`; offline source is not proof of a playable integration.

**Gate B — Camera & arena:** Implement the cylinder, 3.6 m diffuse ceiling, first-person controller and comfort settings. Perform a plain empty-room 60-second human look/move/jump check before implementing hazards.

**Gate C — Hazards & hearts:** Implement each hazard separately with actual collider and 3D warnings; verify three hearts and safe one-hit immunity; no visual self-spin.

**Gate D — Four-wave loop:** Configure 20/20/20/25 scheduling, hazard caps, three card choice screens, Wave 4 victory and clean retry.

**Gate E — Tactical map/card:** Implement north-up projection, dot baseline, C05 triangle transformation, yaw matching, hide/show and no additional simulation.

**Gate F — Comfort tuning & final QA:** Compare comfortable-camera conditions to the browser prototype qualitatively; record concrete results and unresolved issues. Only then consider art direction upgrades.

## 10. Acceptance matrix — mandatory

| ID | Scenario | Pass criterion |
|---|---|---|
| U01 | Start Unity scene | First-person cylindrical arena; correct standing eye; no unintended camera motion |
| U02 | Measure geometry | Player capsule 1.8 m; ceiling 3.6 m; light source does not overexpose whole view |
| U03 | Move, strafe, look, jump | Responsive collision-aware behavior; fixed horizon, no roll/bob/shake |
| U04 | Circle arena and face upward | No sudden FOV change, white-disk washout, camera clipping or stutter |
| U05 | Spawn Cube and change player direction | Cube retains fixed line; no decorative spin |
| U06 | Bait Half-Moon then dodge | Target captured once; trajectory does not follow late movement |
| U07 | Circle-strafe Cone | Cone curves at bounded 120°/s and expires within its lifetime |
| U08 | Spawn positions | Hazard center at required eye elevation; valid warning and safe minimum distance |
| U09 | Take one collision | Exactly 1 heart removed; 1 s further immunity; world camera remains stable |
| U10 | Take third unshielded valid hit | Zero hearts and one death/results event, then working restart |
| U11 | Choose Spare Life | First hit consumes shield before health; immunity applies |
| U12 | Finish first three waves | Correct three card menus; active gameplay time pauses; choices apply |
| U13 | Finish fourth wave | Trial Complete exactly once; no fourth card; full new attempt possible |
| U14 | Base minimap before C05 | Player position is **dot only**, no facing wedge or free direction cue |
| U15 | Acquire C05 Heading Triangle | Dot is replaced with a clearly visible triangle for rest of attempt |
| U16 | Rotate in place through cardinal yaw | Tip points +Z up, +X right, −Z down, −X left on north-up map |
| U17 | Strafe while holding yaw | Triangle remains pointing where camera faces, not in strafing direction |
| U18 | Look up/down without changing yaw | Triangle does not rotate from camera pitch |
| U19 | Hide/show map with M | Upgrade appearance persists; physics unaffected |
| U20 | Die/retry after card selection | Triangle and temporary cards reset; comfort options do not |
| U21 | Capture 60 s movement with several hazards | No mandatory spins/flash, no frame pacing defects that cause obvious camera jerks |
| U22 | Performance and repeated runs | Measure stable target 60 FPS on tested hardware; five retries without leaked warnings or listeners |
| U23 | Human comfort check | Record discomfort feedback after short look/move and hazard sessions; do not declare success if symptoms occur |
| U24 | Input/Unity evidence | Report actual scene/project root, Play Mode output, test result PASS/FAIL/NOT RUN, and known limitations |

### 10.1 Human comfort evaluation protocol

Start with an empty lit arena, then add one hazard class at a time, then combined waves. Use short, self-paced exposure (for example 30–60 seconds initially), allow testers to quit immediately and do not encourage them to continue while dizzy. Ask, using a 0–4 self-report scale (0 none, 4 severe), whether they experienced dizziness, nausea, eyestrain, disorientation, or a desire to look away, plus exactly what they were doing when it began. Capture the settings used, tested FPS and time.

**Suggested design gate:** If a tester experiences noticeable symptoms, log and investigate before adding stronger post-processing, spin or visual complexity. A lack of symptoms during a short test is only preliminary evidence, not proof that the game is universally comfortable. A map used as a tactical aid is positive; a map used *exclusively because the 3D view is intolerable* is a concern that should block visual-polish escalation.

### 10.2 Agent evidence

No claim of compiling, Play Mode success, test passing, shipping a build, Unity MCP connection, multiple independent agents or token counts without direct evidence. Record exact Unity version, runtime package configuration, scene name, human changes, modified files, known issues, tuning deltas, and how each human acceptance test was performed.

## 11. Final definition of done and future boundary

A human can open the isolated Unity project, move naturally around the cylinder without unwanted camera effects, distinguish and dodge the three moving hazard types, lose three hearts across distinct valid collisions, complete four waves, select meaningful temporary upgrades, opt into a **direction-indicating triangle** on the otherwise north-up map, and win or restart multiple times without leakage or desynchronization. The screen is readable in first person; a comfort test has been completed and any discomfort remains explicitly tracked rather than declared eliminated.

**After this gate:** Review video evidence and player feedback before deciding whether to reinstate elevated hazard stacks, expand to the capstone's seven-minute economy/narrative scope, introduce PSX-inspired art treatments, or adopt any of the separate Claude gap-review recommendations. These are subsequent product decisions, not silent consequences of this rebuild.

---

## Appendix A — Producer / Planning Agent handoff summary

**Mission:** Implement the **Death Debt Experiment 1B Unity Rebuild GDD v1.1** exactly as scoped. First verify the real Unity Editor identity and authorized isolated project. Build the player/camera/comfort foundation before the three hazard strategies; integrate four-wave scheduling and hearts, then the map's base dot and selectable Heading Triangle. Expose tuning in Inspector/ScriptableObjects. Test U01–U24, report actual evidence and no unsupported passes. Protect the original RogueDot project and assets. Do not implement the unapproved GDD Gap Resolution Plan, full debt economy, or entire four-trial game.

**Player-facing design principle:** The player must be able to dodge with their eyes in first-person and use the map to increase tactical awareness—not rely on the map because the first-person presentation is physically uncomfortable.
