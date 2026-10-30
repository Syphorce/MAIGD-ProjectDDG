# WP2 placed cannons: tuning reference (first slice)

All values are **TEMP** (not HCD-approved). Change them in the Inspector, never on generated scene objects. Defaults below are what the shipped assets contain.

## Where things live

| What | Where | Owner |
|---|---|---|
| Cannon position, orientation, family, enabled | Level asset ▸ `cannons` list (Level Editor: Level ▸ Cannon nodes, `+ Floor Cannon` / `+ Wall Cannon`, Clone, Remove, Undo/Redo, Scene View handles) | Level |
| Which cannon fires an emitter | Level Editor ▸ Spawner ▸ **Cannon** dropdown (`LevelSpawner.cannonId`); empty = legacy wall emitter (validator warning) | Level |
| Deploy, impact, knockback, knockdown numbers, model per family | `Assets/DeathDebt/Settings/CannonProfile_Default.asset` (`CannonProfile`) | Shared by every cannon |
| Per-family projectile reaction (default none) | `Settings/Hazards/*Hazard.asset` ▸ *Reaction* | Per hazard family |
| Projectile damage | existing `HazardDefinition.damage` / level `damageOverrides` | unchanged |
| Health, i-frames, guard | existing `PlayerHealth` (unchanged) | unchanged |

## CannonProfile fields (defaults)

| Field | Default | Unit | Meaning |
|---|---|---|---|
| cueLeadSeconds | 0.6 | s | Mount cue shows this long before the cannon starts to emerge |
| deploySeconds | 0.35 | s | Time to emerge. Shorter = faster impact |
| deployDistance | 1.0 | m | Travel along the mount +Y; the body starts this far inside the surface |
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
