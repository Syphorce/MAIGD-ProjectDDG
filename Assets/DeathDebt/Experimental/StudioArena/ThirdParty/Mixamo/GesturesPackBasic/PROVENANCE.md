# Provenance — Mixamo "Gestures Pack Basic" (4 clips, EXPERIMENTAL / TEMP)

Imported 2026-11-18 for TNC-F06 (HCD-authorised targeted import of locally available Host gesture FBX files). Experimental only: used by the Host in `TNC_F06_StudioArena_Exp` through `Experimental/CinematicLab/Animation/CinematicLab_Host.controller`.

| File in this folder | Original on this machine | Original date | SHA-256 (byte-identical copy) | Clip | Controller state |
|---|---|---|---|---|---|
| `happy hand gesture.fbx` | `D:\3 - MAIGD\Animation Asset Packs\Gestures Pack Basic\happy hand gesture.fbx` | 2026-11-12 23:38 | a7c4966a7087dd899a605cc0d6c93672748ca37eb73b4f8cccffc5bdb6fb6207 | MX_HappyHandGesture (2.73 s) | Show_Welcome |
| `acknowledging.fbx` | same folder, `acknowledging.fbx` | 2026-11-12 23:38 | e64e4345508942ebe2f79c0b293742648d8e90c38d2beec1e38f342b43c54afc | MX_Acknowledging (1.57 s) | Show_Handoff |
| `head nod yes.fbx` | same folder, `head nod yes.fbx` | 2026-11-12 23:38 | 9ce15ad6e1b4e69833df0567911207b9f1b6152a3b54284b4f8348c52e1d2c1e | MX_HeadNodYes (2.40 s) | Show_Win |
| `thoughtful head shake.fbx` | same folder, `thoughtful head shake.fbx` | 2026-11-12 23:38 | 3d8ed4894faa43224295ad9ccef7be919f9e4594eea1beb82f2606ab55d5e574 | MX_ThoughtfulHeadShake (3.07 s) | Show_Lose |

Also previewed and NOT kept: `relieved sigh.fbx` (removed from the project after the preview; the original is untouched).

- Source: Adobe Mixamo, downloaded earlier into the HCD's local "Animation Asset Packs" folder. No download/licence record was found on this machine (F06-NEXT-04 audit). Licence: Mixamo is free to use (HCD statement, 2026-11-18). No Adobe download or account record is held in the repository; the account used is to be recorded here. Mixamo restricts redistributing the raw files, so this repository stays private and the raw FBX files are not published. Status: **licence basis recorded (free Mixamo); download record pending.**
- Originals were copied, not moved or modified. No other files from the pack were imported. Nothing was purchased.
- Import settings (per file): Rig = Humanoid, Avatar = Create From This Model (52 bones mapped, valid), no materials / cameras / lights / blend shapes; one clip per file (take `mixamo.com`, 30 fps), Loop Time off, root rotation / Y / XZ baked into pose (based on Original). The Host's Animator has Apply Root Motion OFF, so a clip cannot move him off his mark.
- No shared rig configuration, other controller, HostAudition controller or PerformanceSet was changed.
- To remove: delete this folder and the four `Show_*` states from `CinematicLab_Host.controller` (and point `Studio_ShowDirector`'s state names back to Idle/Talk/Welcome/Present).
