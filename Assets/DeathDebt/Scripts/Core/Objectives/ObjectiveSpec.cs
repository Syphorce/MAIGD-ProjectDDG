using System;
using System.Collections.Generic;

namespace DeathDebt.Core.Objectives
{
    /// <summary>Authored objective parameters (GDD 5.2). Plain data; Validate() lists problems.</summary>
    [Serializable]
    public class ObjectiveSpec
    {
        public ObjectiveType type;
        /// <summary>Live time limit. Combination may use 0 = no overall limit if every child has its own.</summary>
        public double timeLimitSeconds;
        /// <summary>Collection: distinct items needed.</summary>
        public int requiredCount = 1;
        /// <summary>Collection: allowed item ids. Empty = any distinct item id counts.</summary>
        public List<string> itemIds = new List<string>();
        /// <summary>AreaControl: seconds needed inside the zone(s).</summary>
        public double requiredSeconds;
        public AreaControlMode areaMode;
        /// <summary>AreaControl: counted zone ids. Empty = any zone counts.</summary>
        public List<string> zoneIds = new List<string>();
        public CombinationOrder order;
        public List<ObjectiveSpec> children = new List<ObjectiveSpec>();

        public List<string> Validate()
        {
            var errors = new List<string>();
            Check(this, "objective", errors);
            return errors;
        }

        private static bool Bad(double v)
        {
            return double.IsNaN(v) || double.IsInfinity(v);
        }

        private static void Check(ObjectiveSpec s, string path, List<string> errors)
        {
            if (!Enum.IsDefined(typeof(ObjectiveType), s.type))
            {
                errors.Add(path + ": unknown objective type " + (int)s.type);
                return;
            }
            if (s.itemIds == null) { errors.Add(path + ": itemIds is null"); return; }
            if (s.zoneIds == null) { errors.Add(path + ": zoneIds is null"); return; }
            if (s.children == null) { errors.Add(path + ": children is null"); return; }

            if (Bad(s.timeLimitSeconds)) errors.Add(path + ": timeLimitSeconds is NaN or Infinity");
            if (Bad(s.requiredSeconds)) errors.Add(path + ": requiredSeconds is NaN or Infinity");
            bool limitOk = !Bad(s.timeLimitSeconds);

            if (s.type != ObjectiveType.Combination && limitOk && s.timeLimitSeconds <= 0)
                errors.Add(path + ": timeLimitSeconds must be > 0");

            if (s.type == ObjectiveType.Collection)
            {
                if (s.requiredCount < 1) errors.Add(path + ": requiredCount must be >= 1");
                else if (s.itemIds.Count > 0 && s.requiredCount > s.itemIds.Count)
                    errors.Add(path + ": requiredCount " + s.requiredCount + " is greater than itemIds.Count " + s.itemIds.Count);
            }

            if (s.type == ObjectiveType.AreaControl && !Bad(s.requiredSeconds))
            {
                if (s.requiredSeconds <= 0) errors.Add(path + ": requiredSeconds must be > 0");
                else if (limitOk && s.requiredSeconds > s.timeLimitSeconds)
                    errors.Add(path + ": requiredSeconds is greater than timeLimitSeconds");
            }

            if (s.type == ObjectiveType.Combination)
            {
                if (limitOk && s.timeLimitSeconds < 0) errors.Add(path + ": timeLimitSeconds must be >= 0");
                if (s.children.Count < 2) errors.Add(path + ": Combination needs at least 2 children");
                for (int i = 0; i < s.children.Count; i++)
                {
                    ObjectiveSpec c = s.children[i];
                    string cp = path + ".children[" + i + "]";
                    if (c == null) { errors.Add(cp + ": child is null"); continue; }
                    if (c.type == ObjectiveType.Combination)
                    {
                        errors.Add(cp + ": a Combination child may not be a Combination");
                        continue;
                    }
                    if (limitOk && !Bad(c.timeLimitSeconds))
                    {
                        if (s.timeLimitSeconds > 0 && c.timeLimitSeconds > s.timeLimitSeconds)
                            errors.Add(cp + ": child limit exceeds the Combination limit");
                        if (s.timeLimitSeconds == 0 && c.timeLimitSeconds <= 0)
                            errors.Add(cp + ": Combination has no limit, so every child needs its own limit");
                    }
                    Check(c, cp, errors);
                }
            }
        }
    }
}
