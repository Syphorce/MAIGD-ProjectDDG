using System;
using UnityEngine;

namespace DeathDebt
{
    /// <summary>
    /// A cannon placed in a level: where it is, which way it emerges, which family it fires. This record is the
    /// single source of truth; the visible cannon in the scene is generated from it. The mount frame is
    /// (<see cref="position"/>, <see cref="mountEuler"/>): its local +Y is the emergence direction, perpendicular to
    /// the surface it sits in (0,0,0 = floor cannon pointing up; a wall cannon has +Y pointing out of the wall into the arena).
    /// </summary>
    [Serializable]
    public class PlacedCannon
    {
        public string cannonId = "";
        public bool enabled = true;
        public string label = "Cannon";
        [Tooltip("Family this cannon fires. Random waves pick uniformly among enabled cannons of the family.")]
        public HazardKind family = HazardKind.Cube;
        [Tooltip("World position of the mount point on the surface (meters). Y is authored, never reset.")]
        public Vector3 position;
        [Tooltip("Mount orientation, degrees. Local +Y = out of the surface. Floor = (0,0,0). A wall facing +X into the arena = (0,0,-90).")]
        public Vector3 mountEuler;

        public Quaternion Rotation => Quaternion.Euler(mountEuler);
        public Vector3 Normal => Rotation * Vector3.up;
    }
}
