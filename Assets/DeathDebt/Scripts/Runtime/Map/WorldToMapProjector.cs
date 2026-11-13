using UnityEngine;

namespace DeathDebt
{
    /// <summary>
    /// The one read-only XZ projection from the 3D world to the north-up tactical map (GDD v1.1 §7.4), in UI
    /// coordinates where +y points down: u = (x − ox)/R, v = (z − oz)/R, mapX = cx + u·r, mapY = cy − v·r,
    /// so world +Z draws upward. Pure: it never touches simulation.
    /// </summary>
    public static class WorldToMapProjector
    {
        public static Vector2 ToMap(Vector3 world, Vector2 originXZ, float arenaRadius, Vector2 mapCenter, float mapRadius)
        {
            float u = (world.x - originXZ.x) / arenaRadius;
            float v = (world.z - originXZ.y) / arenaRadius;
            return new Vector2(mapCenter.x + u * mapRadius, mapCenter.y - v * mapRadius);
        }

        /// <summary>
        /// Rectangular variant for scene maps (<see cref="SceneMapDefinition"/>): <paramref name="worldXZ"/> is the mapped world
        /// area (x = min X, y = min Z, width along X, height along Z); <paramref name="mapSize"/> is the drawn map in pixels.
        /// North-up like <see cref="ToMap"/>: world min X → left edge, world max Z → top edge (UI +y points down).
        /// </summary>
        public static Vector2 ToMapRect(Vector3 world, Rect worldXZ, Vector2 mapSize)
        {
            float u = (world.x - worldXZ.xMin) / worldXZ.width;
            float v = (world.z - worldXZ.yMin) / worldXZ.height;
            return new Vector2(u * mapSize.x, (1f - v) * mapSize.y);
        }

        /// <summary>
        /// Facing yaw in degrees clockwise from north (+Z), from the forward vector projected onto XZ — pitch is
        /// excluded (§7.3: f = normalize(forward.x, forward.z), angle = atan2(f.x, f.z)). Straight up/down returns 0.
        /// </summary>
        public static float HeadingDegrees(Vector3 forward)
        {
            if (forward.x * forward.x + forward.z * forward.z < 1e-10f) return 0f;
            return Mathf.Atan2(forward.x, forward.z) * Mathf.Rad2Deg;
        }

        /// <summary>
        /// Unit vector on the map (+y down) for a heading: 0° → up (0, −1), 90° → right, 180° → down, −90° → left.
        /// </summary>
        public static Vector2 HeadingToMapDirection(float headingDegrees)
        {
            float a = headingDegrees * Mathf.Deg2Rad;
            return new Vector2(Mathf.Sin(a), -Mathf.Cos(a));
        }
    }
}
