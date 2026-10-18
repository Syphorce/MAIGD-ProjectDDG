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

        void Update()
        {
            if (input.CurrentMode == InputRouter.Mode.Gameplay && input.Restart.WasPressedThisFrame())
                Restart();
        }

        public void Restart()
        {
            player.Teleport(spawnPoint.position, spawnPoint.eulerAngles.y);
            Restarted?.Invoke();
        }
    }
}
