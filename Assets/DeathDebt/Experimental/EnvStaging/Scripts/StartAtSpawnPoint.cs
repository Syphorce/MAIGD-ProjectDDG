using UnityEngine;

namespace DeathDebt.Experimental
{
    /// <summary>
    /// TNC-ENV-01 (QA D1): places the player at the restart point when the scene starts, so the first attempt starts where
    /// every retry does. The point itself stays authored in one place: <see cref="RestartController.spawnPoint"/>, which the
    /// MovementLab controller sets from its first station (<c>MovementV1_Staging/PlayerSpawn</c> in the staging slice).
    /// Runs after the default order so that controller has already chosen the station. Uses the motor's own Teleport.
    /// </summary>
    [DefaultExecutionOrder(1000)]
    [AddComponentMenu("Death Debt/Experimental/Start At Spawn Point (TNC-ENV-01)")]
    public class StartAtSpawnPoint : MonoBehaviour
    {
        public RestartController restart;
        public FirstPersonPlayerMotor player;

        /// <summary>True once the player was placed (tests / QA).</summary>
        public bool Placed { get; private set; }

        void Start()
        {
            if (restart == null || player == null || restart.spawnPoint == null) return;
            var p = restart.spawnPoint;
            player.Teleport(p.position, p.eulerAngles.y);
            Placed = true;
        }
    }
}
