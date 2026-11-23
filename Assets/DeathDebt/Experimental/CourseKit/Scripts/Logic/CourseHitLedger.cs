using System.Collections.Generic;

namespace DeathDebt.Experimental.CourseKit
{
    /// <summary>
    /// TNC-LEP-003 Gate 2 (ADR 05 Phase 1, HCD B-3): identity of one hazard activation, carried on a course impact.
    /// <see cref="source"/> = the emitting piece (e.g. its instance id), <see cref="lane"/> = a sub-emitter inside it
    /// (H10 tile group, H09 piston), <see cref="activation"/> = a counter that only ever increases for that (source, lane)
    /// within a play session (it is NOT reset by course/lab resets, so a reset can never make an old key look new or a new
    /// key look old). <see cref="IsValid"/> false = an un-keyed impact: behaviour exactly as before Phase 1.
    /// </summary>
    public struct CourseHitKey
    {
        public int source;
        public int lane;
        public long activation;
        public bool valid;

        public bool IsValid { get { return valid; } }

        public static CourseHitKey For(int source, int lane, long activation)
        {
            return new CourseHitKey { source = source, lane = lane, activation = activation, valid = true };
        }

        public override string ToString()
        {
            return valid ? "src " + source + " lane " + lane + " act " + activation : "unkeyed";
        }
    }

    /// <summary>
    /// TNC-LEP-003 Gate 2 (ADR 05 Phase 1): once-per-activation filter for keyed course impacts. Pure logic, one per
    /// receiving actor. A keyed impact is accepted at most once per (source, lane, activation): a second contact in the same
    /// activation (trigger Enter + Stay, tile seams, both piston jaws, several ragdoll colliders) is a duplicate.
    /// Only impacts that actually had an effect are recorded (<see cref="Record"/>), so a contact the actor ignored
    /// (e.g. post-recovery immunity) does not use up the activation.
    /// Course-scoped by design: it does not touch Health semantics, other hit paths or production code.
    /// </summary>
    public sealed class CourseHitLedger
    {
        readonly Dictionary<long, long> lastAccepted = new Dictionary<long, long>();

        /// <summary>Keyed impacts rejected as duplicates since the last <see cref="Clear"/>.</summary>
        public int Duplicates { get; private set; }
        /// <summary>Keyed impacts recorded since the last <see cref="Clear"/>.</summary>
        public int Recorded { get; private set; }
        /// <summary>(source, lane) pairs currently tracked.</summary>
        public int Count { get { return lastAccepted.Count; } }

        static long Slot(CourseHitKey k)
        {
            return ((long)k.source << 32) ^ (uint)k.lane;
        }

        /// <summary>True when this keyed impact was already accepted in this activation (or an older one). Un-keyed: false.</summary>
        public bool IsDuplicate(CourseHitKey key)
        {
            if (!key.IsValid) return false;
            long last;
            return lastAccepted.TryGetValue(Slot(key), out last) && key.activation <= last;
        }

        /// <summary>Checks and counts a duplicate. Returns true when the impact may proceed.</summary>
        public bool Admit(CourseHitKey key)
        {
            if (!IsDuplicate(key)) return true;
            Duplicates++;
            return false;
        }

        /// <summary>Marks the activation as used after the impact had an effect. Un-keyed: no-op.</summary>
        public void Record(CourseHitKey key)
        {
            if (!key.IsValid) return;
            long slot = Slot(key), last;
            if (!lastAccepted.TryGetValue(slot, out last) || key.activation > last) lastAccepted[slot] = key.activation;
            Recorded++;
        }

        public void Clear()
        {
            lastAccepted.Clear();
            Duplicates = 0;
            Recorded = 0;
        }
    }
}
