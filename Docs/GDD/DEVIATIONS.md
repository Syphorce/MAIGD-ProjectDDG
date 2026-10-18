# Creator-approved deviations from GDD v1.1

The GDD text is not edited by agents. When the creator approves a change during implementation, it is recorded here and referenced from the affected tuning field. Each entry is a candidate for the next GDD revision.

| ID | Date | GDD ref | GDD v1.1 says | Implemented | Reason / evidence |
|---|---|---|---|---|---|
| DV-01 | 2026-10-18 | §3 Arena table ("Ceiling") | Ceiling Y = 3.6 m, exactly 2 × standing player height | Ceiling Y = **12.6 m** (`ExperimentTuning.ceilingHeight`). Lights kept at 3.3 m (`lightHeight`) so floor illumination is unchanged. | Creator's first empty-room comfort check (Gate B): low ceiling at 70° FOV felt nauseating (self-report 1/4, mild). Creator tried 12.6 m in Play Mode and chose it as the default. |
| DV-02 | 2026-10-18 | §3 Arena / §3.1 readability (not specified) | No static props specified | **Static visual anchors**: four matte wall markers at N/E/S/W (north twice as tall — distinct by shape, not color) at eye height; four 0.9 m floor pillars (r 0.35 m) on the diagonals at 6 m from center, below eye-level hazard paths. | Creator suspects the absence of focus points contributes to discomfort. Pillars block the player but stay below the eye-level hazard band (§4.3) and outside the 3.5 m spawn-safety radius (§5). |

Comfort effect of DV-01/DV-02 has **not** been measured yet; re-run the §10.1 check with them in place.
