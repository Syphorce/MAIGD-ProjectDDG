using System;
using UnityEngine;

namespace DeathDebt
{
    /// <summary>
    /// Returns the player to the spawn pose. Later gates subscribe to <see cref="Restarted"/> to reset
    /// hearts, waves, hazards and cards. Comfort settings are deliberately not reset (GDD v1.1 §6.1).
    /// </summary>
    public class RestartController : MonoBehaviour
    {
        public InputRouter input;
        public FirstPersonPlayerMotor player;
        public Transform spawnPoint;

        public event Action Restarted;
        /// <summary>
        /// The gameplay R key restarts. The normal path turns it off so one key press can't abandon a run (that forfeits
        /// carried cash); the pause menu and the run result still restart.
        /// </summary>
        public bool GameplayKeyEnabled { get; set; } = true;

        void Update()
        {
            if (GameplayKeyEnabled && input.CurrentMode == InputRouter.Mode.Gameplay && input.Restart.WasPressedThisFrame())
                Restart();
        }

        /// <summary>G3: when set and false, restarting is refused (a run with an unsaved payout/bank can't be abandoned).</summary>
        public Func<bool> CanRestart { get; set; }

        public void Restart()
        {
            if (CanRestart != null && !CanRestart())
            {
                Debug.LogWarning("[RestartController] Restart refused: a commit is still being saved.");
                return;
            }
            player.Teleport(spawnPoint.position, spawnPoint.eulerAngles.y);
            Restarted?.Invoke();
        }
    }
}
