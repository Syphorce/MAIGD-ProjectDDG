using System;
using UnityEngine;

namespace DeathDebt
{
    /// <summary>
    /// Per-attempt tactical-map upgrades (GDD v1.1 §7.3). Gate D stores the C05 Heading Triangle choice and resets it on
    /// retry; the Gate E map presenter reads it to swap the player dot for the triangle. Never touches simulation.
    /// </summary>
    public class MapUpgradeState : MonoBehaviour
    {
        public RestartController restart;

        public bool HeadingTriangle { get; private set; }
        public event Action Changed;

        void OnEnable() { if (restart != null) restart.Restarted += ResetForAttempt; }
        void OnDisable() { if (restart != null) restart.Restarted -= ResetForAttempt; }

        public void UnlockHeadingTriangle()
        {
            if (HeadingTriangle) return;
            HeadingTriangle = true;
            Changed?.Invoke();
        }

        public void ResetForAttempt()
        {
            if (!HeadingTriangle) return;
            HeadingTriangle = false;
            Changed?.Invoke();
        }
    }
}
