# Death Debt Level Editor: Designer Guide

This guide is for designers. You don't need to write any C#. The editor is developer-only and works inside the Unity Editor.

## 1. Open the editor

1. **Death Debt ▸ Level Editor Scene ▸ Open (create if missing).** This opens `Level Editor.unity`, a top-down view of the arena.
2. **Death Debt ▸ Level Editor.** This opens the Level Editor window. Dock it beside the Scene View.
3. Pick a level in the **Level** field, or press **New**.

All levels live in `Assets/DeathDebt/Levels/`. `Level_Exp1B_FourWave` is the original four-wave trial. Edit a **Duplicate** of it rather than the original.

## 2. How a level is built

```
Level        name, rules, card menus (Power-Ups)
└─ Wave      how long it lasts (Active Seconds), its hazard cap (Max Active), and its Mode
   └─ Group  a Start Time and an optional cap of its own
      └─ Spawner   one hazard fired from a wall bearing: when, how often, which way
```

- **Wave Mode**
  - **Random**: the original behavior. Every *Spawn Interval*, the wave fires a hazard picked from its *Families*, entering at a random wall bearing. Nothing is placed, so the Scene View and timeline show no spawners. The inspector shows a blue note for this.
  - **Authored**: only your spawners fire. You see them all in the Scene View and on the timeline.
  - **Mixed**: both run together under one wave cap.
- **Convert to Authored** (in the blue note on a Random wave) switches the wave to Authored. If the wave has no spawners yet, it adds a *Converted* group with one spawner per family:
  - the spawners are spaced evenly around the wall;
  - their start times are staggered;
  - each one keeps its family's share of the random rate;
  - each turns by 137.5° after every shot (*Angular Sweep*), so entries spread around the wall the way random ones do.

  It's a starting point to edit from. Undo (Ctrl+Z) reverses it, and nothing is saved until you press **Save**.
- **Power-Ups** (on the Level): there is one card menu between each pair of waves. You set which cards may appear, which are guaranteed, and how many are offered. These use the existing card assets; no new card effects are added.

## 3. Placing spawners (directions)

- The **bearing** is in degrees, clockwise from north, seen from above: **0° = north (+Z)**, **90° = east (+X)**, 180° = south, 270° = west. In the top-down view, north is up. This is the Unity XZ floor plane, with Y up.
- Drag the spawner handle on the arena wall in the Scene View, or type a **Bearing Degrees** value.
- **Aim** controls which way the hazard travels:
  - *Toward Center*: straight through the middle. *Aim Degrees* is ignored.
  - *Heading Angle*: *Aim Degrees* is the absolute travel direction.
  - *Aim Offset Degrees*: inward, turned by *Aim Degrees*.

## 4. Timing a spawner

All times are in seconds from the group's *Start Time*.

| Field | Meaning |
|---|---|
| Delay | when the first shot fires |
| Interval | the time between shots |
| Count | how many shots. **0** means "keep firing until Duration ends" |
| Duration | stop this long after the first shot. 0 means use Count only |
| Angular Sweep Per Shot | degrees added to the bearing after every shot |
| Speed / Warning Duration / Lifetime | overrides; 0 means use the hazard's own value |

**Greyed fields** have no effect with the current settings. A short note under each one says why. You can still edit them. Common cases:
- *Aim Degrees* is greyed while Aim is *Toward Center*.
- *Angular Sweep* and *Interval* are greyed when the spawner fires only once. Use Count 2 or more, or Count 0 with a Duration.
- On Authored waves, *Spawn Interval*, *First Spawn Delay* and *Families* are greyed, because only Random and Mixed waves use them.

**Repeating a pattern (a loop):** there's no "repeat group" setting yet; it's deferred to a later milestone. Use one of these instead:
- Set **Count 0** with an **Interval** and a **Duration** (add a sweep for a pinwheel). For example, four spawners at 0/90/180/270° with Count 0, Interval 2, Duration 18 and Sweep 15° make a rotating pinwheel.
- Or **Clone** a group and give the copy a later Start Time.

## 5. Live preview

- The Scene View shows the wave that contains your selection:
  - spawner handles and the arcs they sweep;
  - each hazard's path;
  - "ghost" hazards at the current timeline time.
- The **timeline** under the inspector shows:
  - each spawner's shots;
  - warning windows;
  - delayed or skipped shots.
  
  Drag to scrub through time, ▶ plays it, and **Top-down** / **Perspective** move the camera.
- The badge says how far you can trust the preview:
  - **EXACT**: paths and timing will match the game.
  - **INDICATIVE**: Half-Moon and Cone hazards react to the player. Their paths are shown for the **dummy player** (draggable, or circling), and real timing can shift when the player is close or the cap is full. Paths for these hazards are drawn **dashed**; exact paths are **solid**.
- If a value is broken (for example a giant Duration), the preview pauses and the status bar says why. Fix the error and it resumes.

## 6. Warnings and errors

The list under the timeline shows problems. Click one to jump to it.

- **✖ Errors block ▶ Preview Game** (and the real run). For example: a missing hazard, a negative or not-a-number value, an unsupported game mode, an Authored wave with no spawners, or a level saved by a newer editor version.
- **⚠ Warnings never block.** For example:
  - a spawner near a compass marker;
  - entries too close together;
  - shots after the wave ends;
  - more hazards at once than the wave cap.
  
  The status bar says **"Valid, ready to launch"** when only warnings remain.
- **About the cap warning:** when the cap is full, an authored shot waits up to *Authored Max Wait Seconds* (default 2 s, under Rules) for room and is then skipped. Shots never spill into the next wave and never burst all at once. Raise the wave's *Max Active*, or spread the spawners out, if you want every shot to fire.

## 7. Preview Game and Return

1. Press **▶ Preview Game**. The real arena runs your *unsaved* draft, with real collisions, health, cards, death and win. A bar at the bottom reads `PREVIEW · <name> · UNSAVED DRAFT`. A very long name is shortened with "…" so the "UNSAVED DRAFT" part always shows.
2. To come back, press **F10** at any time, or open the pause menu (**Esc**) and click **Return to Editor (F10)**. The Level Editor window's **■ Return** button also works.
3. The editor comes back with your edits, selection, timeline time and camera view. **Preview never saves.** The level file on disk is untouched.

## 8. Saving, and your safety net

| Button | What it does |
|---|---|
| **Save** | Writes the draft into the level file. This is the only button that changes the file you opened. Closing the window with unsaved changes asks whether to Save. |
| **Save As…** | Writes the draft to a *new* level file (new IDs) and keeps editing the new file. The original file is unchanged. Use this to "save a copy with my changes". |
| **Revert** | Throws away unsaved changes and keeps your selection. |
| **Duplicate** | Copies the *saved* file (not your unsaved changes; it asks first). The copy gets new IDs, so editing it never touches the original. Hazard and card definitions stay shared. |
| **New** | Creates a level with one Authored wave, ready to edit. |

- The toolbar shows **● unsaved** while you have changes.
- **Undo/Redo** (Ctrl+Z / Ctrl+Y) work for every edit.
- **Crash or force-quit:** your unsaved draft is mirrored to `Library/DeathDebt/LevelDrafts/` about every half second. Next time you open that level, Unity asks **"Unsaved draft found — Recover / Discard"**.
- **Normal close with unsaved changes:** Unity asks whether to Save. If you choose *Discard*, the draft is gone.
- If a draft file is damaged, the editor keeps it as `*.corrupt`, opens the saved level instead, and says so in the status bar.
- If the level file was deleted while you were editing, the toolbar says **level file missing**. Use **Save As** to keep your work.
- The Library mirror is a safety net, not storage. Always **Save** to keep a level.

## 9. Quick checklist for a new level

1. **New** (or **Duplicate** the four-wave level).
2. Add waves (select the Level, then **Add**), groups and spawners. Set the bearings, timing and hazards.
3. Watch the Scene View and timeline. Clear all ✖ errors.
4. **▶ Preview Game**, play, then **Return** (F10).
5. **Save**.
