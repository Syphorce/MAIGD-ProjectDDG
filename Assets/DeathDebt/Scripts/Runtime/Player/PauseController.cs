using System;
using UnityEngine;

namespace DeathDebt
{
    /// <summary>
    /// Escape pauses: simulation time stops, the player stops reading input, the cursor is freed and
    /// the Menu input map takes over (GDD v1.1 §8). Escape or Resume continues; R or Restart restarts.
    /// </summary>
    public class PauseController : MonoBehaviour
    {
        public InputRouter input;
        public FirstPersonPlayerMotor player;
        public RestartController restart;

        public bool IsPaused { get; private set; }
        /// <summary>Set by the run while a card menu is open: Escape (Menu map) then opens the pause/comfort menu on top.</summary>
        public bool AllowPauseFromMenu { get; set; }
        /// <summary>Closing raises this with false after restoring gameplay defaults; owners of other menus re-apply theirs.</summary>
        public event Action<bool> PausedChanged;

        void Update()
        {
            if (!IsPaused)
            {
                if (input.Pause.WasPressedThisFrame() || (AllowPauseFromMenu && input.MenuResume.WasPressedThisFrame()))
                    SetPaused(true);
            }
            else if (input.MenuResume.WasPressedThisFrame()) SetPaused(false);
            else if (input.MenuRestart.WasPressedThisFrame()) RestartFromMenu();
        }

        public void SetPaused(bool paused)
        {
            if (paused == IsPaused) return;
            IsPaused = paused;
            Time.timeScale = paused ? 0f : 1f;
            player.InputEnabled = !paused;
            input.SetMode(paused ? InputRouter.Mode.Menu : InputRouter.Mode.Gameplay);
            PausedChanged?.Invoke(paused);
        }

        public void RestartFromMenu()
        {
            SetPaused(false);
            restart.Restart();
        }

        // Never leave the Editor (or a test run) with time frozen.
        void OnDestroy() => Time.timeScale = 1f;
    }
}
