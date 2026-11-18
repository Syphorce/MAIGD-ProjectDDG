# Provenance — Cheering While Sitting (3 clips), TNC-F06F07 audience candidate

Imported 2026-11-18 by Claude (TNC-F06F07, authorised by the HCD work order "TNC F06–F07", section 5 "Animation import and audition").
Experimental, candidate-owned. Not approved for shipping.

| File in this folder | Original (unchanged) | Bytes | SHA-256 (original = copy) |
|---|---|---|---|
| `Cheering While Sitting - 1- Low.fbx` | `D:\3 - MAIGD\Animation Asset Packs\Cheering While Sitting - 1- Low.fbx` (file date 2026-11-12 23:51) | 2,200,032 | 5a512e9d1fb86784854fab272b69ea1600b66f232d2a5f60752377ee35b1a2a6 |
| `Cheering While Sitting - 2 - Medium.fbx` | same folder (2026-11-12 23:52) | 2,123,280 | 2a317885ef95791b40906e3ba49cbcca7095cb6d9cd8e5ed66c0fb413e506b45 |
| `Cheering While Sitting - 3 - High.fbx` | same folder (2026-11-12 23:53) | 2,208,912 | cb49d9137827e31466e0b4e01a4a63704d0e47dd514a59f18fd135f159d1d4ad |

**Source / licence:** the files carry Mixamo bone names (`mixamorig:`) and the `mixamo.com` take. No download record, receipt or licence file exists beside them or in the original zips on this machine (also recorded by F06-NEXT-04 and F06-COMPLETE). Mixamo is free to use (HCD statement, 2026-11-18). No Adobe download or account record is held in the repository; the account used is to be recorded here. Mixamo restricts redistributing the raw files, so this repository stays private and the raw FBX files are not published. Status: **licence basis recorded (free Mixamo); download record pending.**

**Import settings:** Humanoid, avatar created from this model (valid), no materials / cameras / lights / blend shapes / visibility; one clip each from the `mixamo.com` take (60 fps): `MX_CheerSit_Low` 2.067 s, `MX_CheerSit_Medium` 2.2 s, `MX_CheerSit_High` 2.667 s; **Loop Time on** (held for the reaction length), root rotation / height / XZ baked into pose (Original).

**Used by:** `../../Animation/Audience_Spectator.controller` states `Cheer_Low` (intro), `Cheer_Medium` (hand-off welcome; some spectators' win), `Cheer_High` (win).

**Audition (preview scene, 3 audience models, bench top 0.45 m):** seated fit correct; thigh midpoints 0.425–0.433 m (seat set to 0.43 m); hips XZ sway 0.10–0.18 m inside the clip; loop seam (pose distance end vs start) ≤ 0.006 m. Frames: `TNC-F06F07-AUDARENA_2026-11-18\captures\audience_preview\`. "Low" is a small seated cheer, **not** applause.

**To remove:** delete this folder (and its .meta), then remove the three `Cheer_*` states from `Audience_Spectator.controller` (or set the StudioAudience state names to `Sit_Talk`).
