using UnityEngine;

namespace DeathDebt.Experimental.Contestants
{
    /// <summary>
    /// TNC-A7 (slide 3): a tutorial prompt trigger placed in a module prefab. When the HUMAN (never an NPC) first comes within
    /// <see cref="radius"/> of it during a live race, the presenter shows the action's prompt with the ACTUAL keyboard and gamepad
    /// bindings read from the active Input System actions (never hard-coded). Each action is taught once per run, in course order.
    /// </summary>
    public class TncTutorialMark : MonoBehaviour
    {
        public enum Action { MoveSprint, Jump, CrouchSlide, Interact }
        public Action action = Action.Jump;
        [Tooltip("Metres (horizontal) at which the prompt appears for the human.")]
        [Min(0.5f)] public float radius = 6f;
        [Tooltip("Seconds the prompt stays (it also clears once the taught action is performed).")]
        [Min(1f)] public float seconds = 5f;
    }
}
