using System.Collections.Generic;
using UnityEngine;

namespace DeathDebt.Experimental.HostAudition
{
    /// <summary>Every inventoried Synty character, in a stable order. Built by HostAuditionBuilder; editable in the Inspector.</summary>
    [CreateAssetMenu(menuName = "Death Debt/Host Audition/Roster")]
    public class HostAuditionRoster : ScriptableObject
    {
        public List<HostCandidate> candidates = new List<HostCandidate>();
    }
}
