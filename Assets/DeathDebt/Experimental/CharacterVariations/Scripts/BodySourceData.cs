using UnityEngine;

namespace DeathDebt.Experimental
{
    /// <summary>Body area of a source triangle, read from the base model's palette cells.</summary>
    public enum BodyRegion : byte { Skin, Shirt, Pants, Hair, Eye }

    /// <summary>
    /// Generated, read-only copy of the base body mesh (Quaternius Animated Human, CC0) that garments are cut from: bind-pose
    /// vertices, bone weights, and per-triangle region and dominant bone. Body and hands below the neck are subdivided once so
    /// garment edges are finer than the source mesh. Produced by the builder; never edit by hand.
    /// Coordinates are bind space: +Y up, front is −X, the character's left is −Z.
    /// </summary>
    public class BodySourceData : ScriptableObject
    {
        [Tooltip("Model height in mesh units (bind pose); garment offsets in metres are scaled by height / targetHeightMetres.")]
        public float height;
        public float targetHeightMetres = 2f;
        public string[] boneNames;
        public Matrix4x4[] bindposes;

        public Vector3[] positions;
        [Tooltip("Normals averaged over every vertex sharing a position, used to push garment shells out without cracks.")]
        public Vector3[] smoothNormals;
        public BoneWeight[] weights;
        [Tooltip("Vertices sharing a position share an id (the source mesh is unwelded / flat shaded).")]
        public int[] weldIds;
        public int[] triangles;
        public BodyRegion[] triRegions;
        public byte[] triBones;

        public int TriangleCount => triangles.Length / 3;
        /// <summary>Mesh units per metre.</summary>
        public float UnitsPerMetre => height / targetHeightMetres;

        public int BoneIndex(string bone) => System.Array.IndexOf(boneNames, bone);
    }
}
