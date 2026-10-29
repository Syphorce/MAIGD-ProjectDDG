using System.Collections;
using DeathDebt.Experimental;
using UnityEngine;

namespace DeathDebt.Environment
{
    /// <summary>
    /// Environment staging only (Gate H, TEMP): runs the approved character beside the production
    /// <see cref="HazardQASpawner"/>. <see cref="PlayerCharacterRig"/>'s review hotkeys (F1–F6: outfit, skin, hair, inspection view)
    /// collide with the QA hazard keys (F1–F6), so once the rig has dressed the player this disables the rig and takes over
    /// its one gameplay duty: snapping the body to standing on restart. The rig itself is not modified.
    /// Requires the rig's inspection view to start Off (the inspection camera is only driven while the rig is enabled).
    /// </summary>
    public class StagingCharacterBinding : MonoBehaviour
    {
        public PlayerCharacterRig rig;
        public RestartController restart;

        IEnumerator Start()
        {
            yield return null; // the rig's Start (which wears the outfit) has run by now
            if (rig != null) rig.enabled = false;
        }

        void OnEnable()
        {
            if (restart != null) restart.Restarted += OnRestarted;
        }

        void OnDisable()
        {
            if (restart != null) restart.Restarted -= OnRestarted;
        }

        void OnRestarted()
        {
            if (rig != null && rig.Driver != null) rig.Driver.SnapToStanding();
        }
    }
}
