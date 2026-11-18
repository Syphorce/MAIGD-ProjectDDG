# Provenance — Synty POLYGON Horror Asylum, targeted import (5 files), TNC-F06F07 arena candidate

Imported 2026-11-18 by Claude (TNC-F06F07, work order section 6: "Use owned Synty Prototype, Horror Carnival, and Horror Asylum assets").
Experimental, candidate-owned folder. Not approved for shipping.

Source package (unchanged): `D:\3 - MAIGD\Synty Assets\POLYGON_Horror_Asylum_Unity_2022_3_v1_1_2.unitypackage` (219,317,218 bytes; SHA-256 in the evidence folder `import_provenance\asylum_package_sha256.txt`).
Method: only these GUID entries were read from the package (Python `tarfile`, no Unity package import); each file keeps its **original Synty GUID** (copied with its original `.meta`). No GUID collides with the project.

| File | Original package path | GUID |
|---|---|---|
| `SM_Prop_Bench_01_Damaged_01.prefab` | Assets/Synty/PolygonHorrorAsylum/Prefabs/Props/ | 7db890d4cd7539249bda4d544550fc0f |
| `SM_Prop_Bench_01_Damaged_01.fbx` | Assets/Synty/PolygonHorrorAsylum/Models/ | 920249c48349d3743a574740c8cb22ab |
| `SM_Prop_Sign_Warning_01.prefab` | Assets/Synty/PolygonHorrorAsylum/Prefabs/Props/ | eef32bbcf418d094c979e432c5276ed4 |
| `SM_Prop_Sign_Warning_01.fbx` | Assets/Synty/PolygonHorrorAsylum/Models/ | 3a25484fb99b3884bb7b688f2dab571e |
| `SM_Prop_Sign_Warning_01_Convex.asset` | Assets/Synty/PolygonHorrorAsylum/Models/Collision/Convex/ | 58ee6c20d1dde5c4485d0346808655e4 |

Dependencies resolved to assets already in the project: material `PolygonHorrorAsylum_01_A.mat` (GUID 200558591697c304996ee7760b4a455d, in `The Next Contestant Synty Export/Source/PolygonHorrorAsylum/Materials/Alts/`), shader `Generic_Basic.shadergraph`.
Not imported (would need further materials/textures): `SM_Prop_Debris_Pile_01` (Dust_01.mat), `SM_Env_Rubble_01` (Rubble_01.mat), theatre seating, blood decals — recorded as gaps.

Licence: Synty One Time Purchase Licence. Proof: Synty Store invoice **SS-439135**, issue date 30 Oct 2026, line item *POLYGON - Horror Asylum*, quantity 1, paid. The invoice is held outside this repository with the other receipts. Status: **licence proof on file (invoice).** Synty's terms still apply: source files must not be shared outside the team. This repository is private and team-only.

To remove: delete this folder (and its .meta); the candidate builder then reports the missing prefabs and skips nothing silently — re-run it only after removing the `Arena_Wear` Asylum entries.
