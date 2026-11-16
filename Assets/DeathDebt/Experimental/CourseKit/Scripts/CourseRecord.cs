using System;
using System.Collections.Generic;
using UnityEngine;

namespace DeathDebt.Experimental.CourseKit
{
    /// <summary>
    /// Saved description of a hand-built course (written by the editor menu). Data only: nothing reads it at runtime.
    /// </summary>
    public sealed class CourseRecord : ScriptableObject
    {
        public string courseName;
        public string scenePath;
        public string sceneGuid;
        public string savedUtc;
        public string unityVersion;
        public CourseRuleset ruleset;
        [Tooltip("Set by the Human Creative Director only. The exporter always writes PENDING.")]
        public string hcdApprovalState = "PENDING";
        public List<ModuleRecord> modules = new List<ModuleRecord>();
        [Tooltip("Authoring-check issues at the time of saving.")]
        public List<string> warnings = new List<string>();
        [TextArea] public string notes;

        public string ToJson()
        {
            return JsonUtility.ToJson(this, true);
        }
    }

    [Serializable]
    public class ModuleRecord
    {
        public string moduleId, displayName, revision;
        public int order;
        public bool isStart, isFinish;
        public Vector3 position, eulerAngles, boundsCenter, boundsSize;
        public Vector3 entryPosition, exitPosition;
        public float entryYaw, exitYaw;
        public string requiredAbilities;
        public string checkpointId;
        public string sphere;
        public string sphereNote;
        public List<PieceRecord> pieces = new List<PieceRecord>();
    }

    [Serializable]
    public class PieceRecord
    {
        public string pieceId;
        public string type;
        /// <summary>Hierarchy path in the scene.</summary>
        public string path;
        /// <summary>JsonUtility dump of the piece's serialized fields.</summary>
        public string settingsJson;
    }
}
