using UnityEngine;
using UnityEngine.InputSystem;

namespace DeathDebt
{
    /// <summary>
    /// Editor-only Preview Game overlay (Gate G4, D5): a bottom bar reading "PREVIEW · name · UNSAVED DRAFT", and F10 to
    /// return. The clickable Return button lives in the pause menu (<see cref="ExperimentHudView"/>). Created by
    /// <see cref="LevelLaunch"/> only while previewing, so normal runs and builds never show it.
    /// </summary>
    public class PreviewBanner : MonoBehaviour
    {
        public string levelName = "";

        GUIStyle label;

        void Update()
        {
            var kb = Keyboard.current;
            if (kb != null && kb.f10Key.wasPressedThisFrame) LevelLaunch.RequestReturn();
        }

        /// <summary>Banner text; a long name is shortened with "…" so "UNSAVED DRAFT" always fits in <paramref name="maxWidth"/>.</summary>
        public static string Text(string name, GUIStyle style, float maxWidth)
        {
            string Make(string n) => $"PREVIEW · {n} · UNSAVED DRAFT   ·   F10 or pause menu to return";
            string text = Make(name);
            for (int keep = name.Length - 1; keep > 0 && style.CalcSize(new GUIContent(text)).x > maxWidth; keep--)
                text = Make(name.Substring(0, keep) + "…");
            return text;
        }

        void OnGUI()
        {
            label ??= new GUIStyle(GUI.skin.label) { alignment = TextAnchor.MiddleCenter, fontStyle = FontStyle.Bold, fontSize = 14, wordWrap = false };
            const float h = 30f, pad = 16f, margin = 12f;
            float maxText = Screen.width - 2f * (margin + pad);
            string text = Text(levelName, label, maxText);
            float w = Mathf.Min(label.CalcSize(new GUIContent(text)).x, maxText) + 2f * pad;
            var r = new Rect((Screen.width - w) * 0.5f, Screen.height - h - margin, w, h);
            GUI.Box(r, GUIContent.none);
            GUI.Label(r, text, label);
        }
    }
}
