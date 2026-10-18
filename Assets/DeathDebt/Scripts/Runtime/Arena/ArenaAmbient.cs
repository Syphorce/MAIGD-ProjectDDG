using UnityEngine;
using UnityEngine.Rendering;

namespace DeathDebt
{
    /// <summary>
    /// Sets the scene's ambient light probe directly so the arena's base brightness never depends
    /// on a stale or missing lighting bake. Flat ambient keeps walls readable; spot lights add shape.
    /// </summary>
    [ExecuteAlways]
    public class ArenaAmbient : MonoBehaviour
    {
        public Color ambientColor = new Color(0.78f, 0.78f, 0.80f);

        void OnEnable() => Apply();
        void OnValidate() => Apply();

        public void Apply()
        {
            var sh = new SphericalHarmonicsL2();
            sh.AddAmbientLight(ambientColor);
            RenderSettings.ambientMode = AmbientMode.Flat;
            RenderSettings.ambientLight = ambientColor;
            RenderSettings.ambientProbe = sh;
        }
    }
}
