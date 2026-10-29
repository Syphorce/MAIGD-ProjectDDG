using UnityEngine;
using UnityEngine.InputSystem;

namespace DeathDebt.Experimental
{
    /// <summary>
    /// Play Mode review controls for CharacterVariationGallery (review tool, TEMP; not gameplay).
    /// ←/→ select a character · 1 front overview · 2 three-quarter overview · 3 close-up front · 4 close-up three-quarter ·
    /// Q/E (or right-drag) turn the selected character, R resets it · A cycles the preview clip (Idle/Walk/Jog) on everyone.
    /// The panel edits a temporary copy of the selected preset; preset assets and prefabs are never changed from here.
    /// </summary>
    public class CharacterGalleryController : MonoBehaviour
    {
        public static readonly string[] PreviewStates = { "Idle", "Walk", "Jog" };

        [Tooltip("Characters in concept-sheet order (01–20).")]
        public CharacterAppearance[] characters;
        public Camera frontCamera, threeQuarterCamera, inspectCamera;
        public float turnSpeed = 120f;

        public int Selected { get; private set; }
        public int StateIndex { get; private set; }
        CharacterAppearancePreset working;
        int view;
        bool showPanel = true;

        void Start() => SetView(0);

        void Update()
        {
            var kb = Keyboard.current;
            if (kb == null || characters == null || characters.Length == 0) return;
            if (kb.rightArrowKey.wasPressedThisFrame) Select((Selected + 1) % characters.Length);
            if (kb.leftArrowKey.wasPressedThisFrame) Select((Selected + characters.Length - 1) % characters.Length);
            if (kb.digit1Key.wasPressedThisFrame) SetView(0);
            if (kb.digit2Key.wasPressedThisFrame) SetView(1);
            if (kb.digit3Key.wasPressedThisFrame) SetView(2);
            if (kb.digit4Key.wasPressedThisFrame) SetView(3);
            if (kb.aKey.wasPressedThisFrame) PlayAll((StateIndex + 1) % PreviewStates.Length);
            if (kb.hKey.wasPressedThisFrame) showPanel = !showPanel;

            var t = characters[Selected].transform;
            float turn = (kb.eKey.isPressed ? 1f : 0f) - (kb.qKey.isPressed ? 1f : 0f);
            var mouse = Mouse.current;
            if (mouse != null && mouse.rightButton.isPressed) turn -= mouse.delta.ReadValue().x * 0.3f;
            if (turn != 0f) t.Rotate(0f, turn * turnSpeed * Time.deltaTime, 0f, Space.World);
            if (kb.rKey.wasPressedThisFrame) t.rotation = Quaternion.Euler(0f, 180f, 0f);
            if (view >= 2) FrameSelected();
        }

        public void Select(int index)
        {
            Selected = index;
            working = null;
            if (view >= 2) FrameSelected();
        }

        /// <summary>0 front overview, 1 three-quarter overview, 2 close-up front, 3 close-up three-quarter.</summary>
        public void SetView(int v)
        {
            view = v;
            if (frontCamera != null) frontCamera.enabled = v == 0;
            if (threeQuarterCamera != null) threeQuarterCamera.enabled = v == 1;
            if (inspectCamera != null) inspectCamera.enabled = v >= 2;
            if (v >= 2) FrameSelected();
        }

        void FrameSelected()
        {
            if (inspectCamera == null) return;
            var target = characters[Selected].transform.position + Vector3.up * 1.05f;
            var dir = view == 3 ? Quaternion.Euler(0f, 35f, 0f) * Vector3.back : Vector3.back;
            inspectCamera.transform.position = target + dir * 3.6f + Vector3.up * 0.2f;
            inspectCamera.transform.LookAt(target);
        }

        public void PlayAll(int state)
        {
            StateIndex = state;
            foreach (var c in characters)
            {
                var anim = c != null ? c.GetComponentInChildren<Animator>() : null;
                if (anim != null) anim.CrossFadeInFixedTime(PreviewStates[state], 0.2f);
            }
        }

        // ---------- Minimal appearance panel ----------

        static T Next<T>(T v) where T : System.Enum
        {
            var values = (T[])System.Enum.GetValues(typeof(T));
            return values[(System.Array.IndexOf(values, v) + 1) % values.Length];
        }

        static Wear NextWear(Wear w) => w switch
        {
            Wear.Clean => Wear.Faded, Wear.Faded => Wear.Dirty, Wear.Dirty => Wear.Muddy, Wear.Muddy => Wear.Bloodstained,
            Wear.Bloodstained => Wear.Dirty | Wear.Scuffed, _ => Wear.Clean,
        };

        void Edit(System.Action<CharacterAppearancePreset> change)
        {
            var c = characters[Selected];
            if (working == null) working = Instantiate(c.preset);
            change(working);
            c.Apply(working);
        }

        void OnGUI()
        {
            if (characters == null || characters.Length == 0) return;
            var c = characters[Selected];
            var shown = working != null ? working : c.preset;
            GUI.Label(new Rect(10, 6, 900, 22),
                $"Character Variation Gallery — selected {c.preset.id:00} {c.preset.displayName}   clip: {PreviewStates[StateIndex]}   " +
                "[←/→ select · 1/2 overview · 3/4 close-up · Q/E turn · R reset · A clip · H panel]");
            if (!showPanel) return;

            GUILayout.BeginArea(new Rect(10, 30, 250, 520), GUI.skin.box);
            GUILayout.Label("Select");
            for (int row = 0; row < 4; row++)
            {
                GUILayout.BeginHorizontal();
                for (int col = 0; col < 5; col++)
                {
                    int i = row * 5 + col;
                    if (i < characters.Length && GUILayout.Button((i + 1).ToString("00"), GUILayout.Width(40))) Select(i);
                }
                GUILayout.EndHorizontal();
            }
            GUILayout.Label("Preview (temporary copy)");
            Row($"Jacket: {shown.jacket}", () => Edit(p => p.jacket = Next(p.jacket)));
            Row($"Sleeves: {shown.sleeves}", () => Edit(p => p.sleeves = Next(p.sleeves)));
            Row($"Shirt: {shown.shirt}", () => Edit(p => p.shirt = Next(p.shirt)));
            Row($"Trousers: {shown.pants}", () => Edit(p => p.pants = Next(p.pants)));
            Row($"Knees: {shown.knees}", () => Edit(p => p.knees = Next(p.knees)));
            Row($"Left shoe: {shown.leftShoe}", () => Edit(p => p.leftShoe = Next(p.leftShoe)));
            Row($"Right shoe: {shown.rightShoe}", () => Edit(p => p.rightShoe = Next(p.rightShoe)));
            Row($"Left sock: {shown.leftSock}", () => Edit(p => p.leftSock = Next(p.leftSock)));
            Row($"Right sock: {shown.rightSock}", () => Edit(p => p.rightSock = Next(p.rightSock)));
            Row($"Jacket wear: {shown.jacketWear}", () => Edit(p => p.jacketWear = NextWear(p.jacketWear)));
            Row($"Trouser wear: {shown.pantsWear}", () => Edit(p => p.pantsWear = NextWear(p.pantsWear)));
            if (GUILayout.Button("Reset to preset"))
            {
                working = null;
                c.Apply(c.preset);
            }
            GUILayout.EndArea();
        }

        static void Row(string label, System.Action onClick)
        {
            if (GUILayout.Button(label)) onClick();
        }
    }
}
