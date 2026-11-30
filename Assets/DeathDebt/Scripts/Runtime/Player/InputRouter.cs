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
        /// <summary>READY → Wave 1 (click, Space or gamepad South).</summary>
        public InputAction Begin { get; private set; }
        /// <summary>G3: E or gamepad West/X (reward chest; GDD §4.2 Interact).</summary>
        public InputAction Interact { get; private set; }
        /// <summary>MOVE-V1 (lab locomotion; nothing reads these unless the profile turns V1 on): Left Shift hold.</summary>
        public InputAction SprintHold { get; private set; }
        /// <summary>MOVE-V1: gamepad L3 sprint latch (toggle).</summary>
        public InputAction SprintToggle { get; private set; }
        /// <summary>MOVE-V1: C / Left Ctrl / gamepad East (crouch; P05 slide shares it, DR-06).</summary>
        public InputAction Crouch { get; private set; }
        /// <summary>MOVE-V1: V / R3 first/third-person view (lab only, DR-06).</summary>
        public InputAction View { get; private set; }
        public InputAction MenuResume { get; private set; }
        public InputAction MenuRestart { get; private set; }
        /// <summary>Card choice keys 1/2/3 (Menu map; cards are chosen with the pointer free).</summary>
        public InputAction[] MenuCards { get; private set; }
        /// <summary>Intermission shortcuts (G2): keys 4 and 5, H (Heal) and Enter (Continue).</summary>
        public InputAction MenuChoice4 { get; private set; }
        public InputAction MenuChoice5 { get; private set; }
        /// <summary>TNC-FINAL-001 (D-A7-07): key 6 (Save in the opt-in three-offer layout). Null if the asset predates the binding.</summary>
        public InputAction MenuChoice6 { get; private set; }
        public InputAction MenuHeal { get; private set; }
        public InputAction MenuContinue { get; private set; }
        /// <summary>TNC-FINAL-001 A02 (HCD-approved): explicit shop Continue, C or gamepad North (Y / Triangle). Read only by the
        /// intermission; never owned by a focused UI button (unlike Enter). Null if the asset predates the binding.</summary>
        public InputAction MenuShopContinue { get; private set; }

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
            Begin = gameplay.FindAction("Begin", true);
            Interact = gameplay.FindAction("Interact", true);
            SprintHold = gameplay.FindAction("SprintHold", false);
            SprintToggle = gameplay.FindAction("SprintToggle", false);
            Crouch = gameplay.FindAction("Crouch", false);
            View = gameplay.FindAction("View", false);
            MenuResume = menu.FindAction("Resume", true);
            MenuRestart = menu.FindAction("Restart", true);
            MenuCards = new[] { menu.FindAction("Card1", true), menu.FindAction("Card2", true), menu.FindAction("Card3", true) };
            MenuChoice4 = menu.FindAction("Choice4", true);
            MenuChoice5 = menu.FindAction("Choice5", true);
            MenuChoice6 = menu.FindAction("Choice6", false);
            MenuHeal = menu.FindAction("Heal", true);
            MenuContinue = menu.FindAction("Continue", true);
            MenuShopContinue = menu.FindAction("ShopContinue", false);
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
