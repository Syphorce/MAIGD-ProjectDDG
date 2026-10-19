using System;
using UnityEngine;

namespace DeathDebt
{
    /// <summary>
    /// Gate C's minimal attempt flow (GDD v1.1 §6.1): at zero hearts stop spawning, clear hazards, freeze the player,
    /// free the cursor and show results; R or Retry starts a clean attempt. Gate D's run state machine will absorb this.
    /// </summary>
    public class DefeatController : MonoBehaviour
    {
        public PlayerHealthAndShield health;
        public HazardRegistry registry;
        public HazardSpawner spawner;
        public RestartController restart;
        public InputRouter input;
        public FirstPersonPlayerMotor player;

        public float AttemptSeconds { get; private set; }
        public bool IsShowingResults { get; private set; }
        public HazardDefinition FinalHazard { get; private set; }

        public event Action<bool> ResultsChanged;

        void OnEnable()
        {
            health.Defeated += OnDefeated;
            restart.Restarted += OnRestarted;
        }

        void OnDisable()
        {
            health.Defeated -= OnDefeated;
            restart.Restarted -= OnRestarted;
        }

        void Update()
        {
            if (IsShowingResults)
            {
                if (input.MenuRestart.WasPressedThisFrame()) Retry();
                return;
            }
            AttemptSeconds += Time.deltaTime;
        }

        void OnDefeated(HazardDefinition finalHazard)
        {
            if (IsShowingResults) return;
            FinalHazard = finalHazard;
            spawner.spawningEnabled = false;
            registry.ClearAll();
            player.InputEnabled = false;
            input.SetMode(InputRouter.Mode.Menu);
            IsShowingResults = true;
            ResultsChanged?.Invoke(true);
        }

        public void Retry() => restart.Restart();

        void OnRestarted()
        {
            AttemptSeconds = 0f;
            FinalHazard = null;
            spawner.spawningEnabled = true;
            player.InputEnabled = true;
            input.SetMode(InputRouter.Mode.Gameplay);
            if (IsShowingResults)
            {
                IsShowingResults = false;
                ResultsChanged?.Invoke(false);
            }
        }
    }
}
