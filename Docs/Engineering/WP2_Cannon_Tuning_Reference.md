# WP2 placed cannons: tuning reference (first slice)

All values are **TEMP** (not HCD-approved). Change them in the Inspector, never on generated scene objects. Defaults below are what the shipped assets contain.

## Cannons are hazards (the designer workflow)

A **cannon hazard** is an ordinary `HazardDefinition` asset with its **Cannon Prefab** set, created exactly like `ConeHazard`. Three ship in `Settings/CannonHazards/`: `CannonCubeHazard` (twin barrel), `CannonHalfMoonHazard`, `CannonConeHazard`. Each starts as a copy of its family hazard (same speed, damage and warning, sharing the projectile and warning prefabs), so tune them independently.

1. Place a cannon (Level Editor ▸ `+ Floor Cannon` / `+ Wall Cannon`) and set its **Hazard** to a cannon hazard. That sets its model and family.
2. On a spawner, set **Hazard** to the same cannon hazard, in place of `CubeHazard`. The spawner fires from a placed cannon of that hazard automatically. The **Cannon** dropdown is optional and only pins one specific cannon.
3. A cannon hazard with no placed cannon is a validator error (it could never fire), and never falls back to a wall shot.

An ordinary hazard bound to a cannon still works (compatibility). Unbound ordinary hazards still fire from the wall, with a validator warning. Removing a cannon clears the bindings that pointed at it (undoable).

Cannon hazard assets live outside `Settings/Hazards` on purpose: the prefab builder names projectile prefabs by kind, so a second Cube-kind definition there would overwrite `Hazard_Cube.prefab`.

## Where things live

| What | Where | Owner |
|---|---|---|
| Cannon position, orientation, hazard (type), enabled | Level asset ▸ `cannons` list (Level Editor: Level ▸ Cannon nodes, `+ Floor Cannon` / `+ Wall Cannon`, Clone, Remove, Undo/Redo, Scene View handles) | Level |
| Which cannon fires an emitter | Automatic by hazard; optional pin: Level Editor ▸ Spawner ▸ **Cannon** dropdown (`LevelSpawner.cannonId`) | Level |
| Cannon model and projectile tuning | the cannon hazard asset (`Settings/CannonHazards/*.asset`, **Cannon Prefab**, speed, damage, warning time) | Per cannon hazard |
| Deploy, impact, knockback, knockdown numbers, model per family | `Assets/DeathDebt/Settings/CannonProfile_Default.asset` (`CannonProfile`) | Shared by every cannon |
| Per-family projectile reaction (default none) | `Settings/Hazards/*Hazard.asset` ▸ *Reaction* | Per hazard family |
| Projectile damage | existing `HazardDefinition.damage` / level `damageOverrides` | unchanged |
| Health, i-frames, guard | existing `PlayerHealth` (unchanged) | unchanged |

## CannonProfile fields (defaults)

| Field | Default | Unit | Meaning |
|---|---|---|---|
| cueLeadSeconds | 0.6 | s | Mount cue shows this long before the cannon starts to emerge |
| deploySeconds | 0.35 | s | Time to emerge. Shorter = faster impact |
| deployDistance | 1.1 | m | Travel along the mount +Y; the body starts this far inside the surface. Must exceed the tallest model (twin-barrel: 1.04 m) or the hidden top shows; was 1.0 until the concealment check caught it |
| retractSeconds | 0.5 | s | Retract along the same path |
| impactDamage | 25 | health | Through guard / invulnerability / death like any hit |
| minClosingSpeed | 0.5 | m/s | Body must approach the player at least this fast to count |
| knockdownClosingSpeed | 2.5 | m/s | At or above this, an accepted impact also requests knockdown |
| maxHitsPerActivation | 1 | hits | One impact per deployment regardless of colliders/frames |
| rehitCooldownSeconds | 1.0 | s | Only matters if maxHitsPerActivation > 1 |
| contactPadding | 0.05 | m | Extra size of the swept contact box around the visible body |
| knockbackSpeed / knockbackUpSpeed | 9 / 3 | m/s | Launch speeds (through the motor; walls and ceilings still block) |
| knockbackDamping | 8 | 1/s | How fast the horizontal knockback dies |
| separationSpeed | 3 | m/s | Push-out when an impact is rejected (no damage, no knockdown) |
| knockdownSeconds | 1.2 | s | Steering/jump lock; never restarted or extended while active |
| knockdownImmunitySeconds | 1.5 | s | After recovery; separate from health i-frames |
| aimHeight | 0.9 | m | Height above the feet projectiles aim at (never the camera) |

## HazardDefinition ▸ Reaction (default: all off)

`reactionKnockbackSpeed` 0 m/s, `reactionKnockbackDamping` 8, `requestsKnockdown` false, `reactionKnockdownSeconds` 1.2, `reactionKnockdownImmunitySeconds` 1.5. Leave at defaults for ordinary projectiles.

## Behavior notes

- Deploying is the only motion that can hit. An idle cannon is solid and harmless to touch or stand on.
- Fire never depends on player position. A shot waits only for its own cannon to finish deploying.
- Linear keeps its muzzle height; Half Moon snapshots the 3D body point at launch; Cone homes in 3D (turn rate and total speed unchanged).
- Knockdown has **no ragdoll**: a temporary steering lock only.
- Cannons retract along the same path at wave end, intermission and defeat. Retracting never hits.

## Warnings (3D, truthful)

- A cannon warning shows the mount cue plus a line from where the muzzle will be once deployed toward what the shot will launch at. It updates every frame until launch, and the barrel turns with it. Half Moon visibly tracks the player and then snapshots; Linear's line stays level at the muzzle height; Cone shows its initial heading.
- The line stops 1.2 m short of the target so it never fills the first-person view (code constant `HazardWarning.AimLineStopShort`, not a tuning field).

## Concealment and crush (diagnostics, not tuning)

- On build, each cannon checks that its hidden body is (1) fully below the surface and (2) not poking out behind a surface thinner than the buried depth. Problems go to the Console and `CannonMount.ConcealmentIssue`. In the current arena every cannon reports (2): the floor is 0.5 m and the wall segments are about 0.57 m, against a 1.11 m buried depth. That side is never visible to the player, so it is reported, not fixed.
- While a cannon moves, its collision with the player is suspended, and the cannon moves the player out through the motor, so walls and ceilings still block. A player who is boxed in and can't get clear is counted in `CannonMount.UnresolvedCrushes` and logged. Collision with that cannon stays off until they walk out. There is no damage beyond the one impact, no teleport and no push through walls.
