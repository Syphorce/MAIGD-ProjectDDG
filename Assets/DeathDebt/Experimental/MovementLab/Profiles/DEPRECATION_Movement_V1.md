# Movement_V1 — deprecated for the TNC target path (TNC-NPC-004, 2026-11-28)

`Movement_V1.asset` (jump 0.65 m) is **deprecated for The Next Contestant target gameplay path** (`Scenes/Experimental Scenes/TNC_NPC001_ART03_Survival_Exp.unity`). The supported profile there is **`Movement_V2.asset`** (jump 1.4 m, walkable slope 72°), the verified Assignment #6 configuration (HCD Addendum 01 GD-13..15, DEVIATIONS DV-08).

The asset is kept, not deleted, for rollback and historical experiments. Remaining references (by design): the Movement Lab scene and `MovementLabBuilder` (sandbox profiles), and `Experimental/Contestants/Tests/PlayMode/Npc001MotorSeamTests.cs` (NPC-001 motor-seam regression test). The shared `FirstPersonPlayerMotor` class is NOT deprecated: the migration replaced the movement profile and added the existing third-person camera rig; it did not replace the motor.

Builders that write the target path's controller (`Npc001SceneBuilder.Wire`, `Npc004Builder.ApplyModernController`) now always write Movement_V2 + the third-person rig.
