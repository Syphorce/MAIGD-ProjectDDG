using UnityEngine;

namespace DeathDebt.Experimental
{
    /// <summary>
    /// TNC-ENV-03: applies <see cref="MissionHub"/>'s HUD wording right after the shared HUD presenters write their generic
    /// path wording in Update (late execution order), so the mission header / result titles are correct at every point of
    /// the frame, not only after LateUpdate. Added at run time by MissionHub; no scene wiring. Scene-specific, experimental.
    /// </summary>
    [DefaultExecutionOrder(1000)]
    [AddComponentMenu("")]
    public class MissionHudCopy : MonoBehaviour
    {
        public MissionHub hub;

        void Update() { if (hub != null) hub.ApplyHudCopyNow(); }
    }
}
