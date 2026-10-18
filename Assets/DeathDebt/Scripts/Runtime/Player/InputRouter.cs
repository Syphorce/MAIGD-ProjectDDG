using UnityEngine;
using UnityEngine.InputSystem;

namespace DeathDebt
{
    /// <summary>
    /// Owns a runtime copy of <c>DeathDebtControls</c> and switches between the Gameplay map
    /// (cursor locked) and the Menu map (cursor free). Gameplay and menus never read input at the same time.
    /// </summary>
    [DefaultExecutionOrder(-90)] // actions exist before the motor's first Update
    public class InputRouter : MonoBehaviour
    {
        public enum Mode { Gameplay, Menu }

        public InputActionAsset actionsAsset;

        InputActionAsset runtimeActions;
        InputActionMap gameplay, menu;

        public Mode CurrentMode { get; private set; }

        public InputAction Move { get; private set; }
        public InputAction LookMouse { get; private set; }
        public InputAction LookStick { get; private set; }
        public InputAction Jump { get; private set; }
        public InputAction Pause { get; private set; }
        public InputAction ToggleMap { get; private set; }
        public InputAction Restart { get; private set; }
        public InputAction MenuResume { get; private set; }
        public InputAction MenuRestart { get; private set; }

        void Awake()
        {
            runtimeActions = Instantiate(actionsAsset);
            gameplay = runtimeActions.FindActionMap("Gameplay", throwIfNotFound: true);
            menu = runtimeActions.FindActionMap("Menu", throwIfNotFound: true);
            Move = gameplay.FindAction("Move", true);
            LookMouse = gameplay.FindAction("LookMouse", true);
            LookStick = gameplay.FindAction("LookStick", true);
            Jump = gameplay.FindAction("Jump", true);
            Pause = gameplay.FindAction("Pause", true);
            ToggleMap = gameplay.FindAction("ToggleMap", true);
            Restart = gameplay.FindAction("Restart", true);
            MenuResume = menu.FindAction("Resume", true);
            MenuRestart = menu.FindAction("Restart", true);
        }

        void OnEnable() => SetMode(Mode.Gameplay);
        void OnDisable() => runtimeActions.Disable();
        void OnDestroy() => Destroy(runtimeActions);

        public void SetMode(Mode mode)
        {
            CurrentMode = mode;
            bool play = mode == Mode.Gameplay;
            if (play) { menu.Disable(); gameplay.Enable(); }
            else { gameplay.Disable(); menu.Enable(); }
            Cursor.lockState = play ? CursorLockMode.Locked : CursorLockMode.None;
            Cursor.visible = !play;
        }
    }
}
