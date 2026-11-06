#if UNITY_EDITOR || DEVELOPMENT_BUILD // lab review tool: compiled out of release players
using UnityEngine;
using UnityEngine.InputSystem;

namespace DeathDebt.Experimental
{
    /// <summary>
    /// Play Mode review controls for CharacterVariationGallery (developer review tool, TEMP; not gameplay).
    /// ←/→ select · 1 front overview · 2 three-quarter overview · 3/4/5 close-up front / three-quarter / side ·
    /// Q/E (or right-drag) turn the selected character, R resets it · M / Shift+M next / previous motion · H panel.
    /// Every character runs the shared CharacterLocomotion controller through its <see cref="CharacterLocomotionAnimator"/>; the
    /// gallery feeds it simulated motion (speeds, jump arc and gravity match production) instead of a player.
    /// The panel edits a temporary copy of the selected preset; preset assets and prefabs are never changed from here.
    /// </summary>
    public class CharacterGalleryController : MonoBehaviour
    {
        public enum Motion { Idle, Walk, Jog, Run, Backward, Strafe, Directions, Circle, Jump, RunningJump, Fall }

        [Tooltip("Characters in display order (the approved shortlist).")]
        public CharacterAppearance[] characters;
        public Camera frontCamera, threeQuarterCamera, inspectCamera;
        public float turnSpeed = 120f;
        [Tooltip("Every character is shown at this skull height (m), the same as the Movement Lab body (HCD 2026-10-29: 2.0 m).")]
        public float displayHeight = 2.0f;

        [Header("Simulated motion (TEMP; mirrors production PlayerMovement)")]
        public float runSpeed = 6.5f;
        public float jumpHeight = 0.65f;
        public float gravity = 20f;
        public float fallHeight = 2.5f;

        public int Selected { get; private set; }
        public Motion Current { get; private set; }
        CharacterAppearancePreset working;
        CharacterLocomotionAnimator[] drivers;
        TextMesh[] labels;
        Vector3[] basePositions;
        float motionTime, airTime, height, verticalSpeed;
        bool airborne;
        int view;
        bool showPanel = true;

        void Start()
        {
            drivers = new CharacterLocomotionAnimator[characters.Length];
            basePositions = new Vector3[characters.Length];
            for (int i = 0; i < characters.Length; i++)
            {
                drivers[i] = characters[i].GetComponent<CharacterLocomotionAnimator>();
                basePositions[i] = characters[i].transform.position;
            }
            SetView(0);
            StartCoroutine(FitAfterFirstPose());
        }

        // On the first frame the Animators have not posed yet (bind pose stands lower than idle), so measure one frame later.
        System.Collections.IEnumerator FitAfterFirstPose()
        {
            yield return null;
            foreach (var c in characters)
                CharacterScale.FitHeight(c.GetComponentInChildren<Animator>(), c.transform, displayHeight);
        }

        void Update()
        {
            var kb = Keyboard.current;
            if (kb != null && characters != null && characters.Length > 0) HandleKeys(kb);
            Simulate(Time.deltaTime);
            if (view >= 2) FrameSelected();
        }

        void HandleKeys(Keyboard kb)
        {
            if (kb.rightArrowKey.wasPressedThisFrame) Select((Selected + 1) % characters.Length);
            if (kb.leftArrowKey.wasPressedThisFrame) Select((Selected + characters.Length - 1) % characters.Length);
            if (kb.digit1Key.wasPressedThisFrame) SetView(0);
            if (kb.digit2Key.wasPressedThisFrame) SetView(1);
            if (kb.digit3Key.wasPressedThisFrame) SetView(2);
            if (kb.digit4Key.wasPressedThisFrame) SetView(3);
            if (kb.digit5Key.wasPressedThisFrame) SetView(4);
            if (kb.mKey.wasPressedThisFrame)
            {
                int n = System.Enum.GetValues(typeof(Motion)).Length;
                SetMotion((Motion)(((int)Current + (kb.shiftKey.isPressed ? n - 1 : 1)) % n));
            }
            if (kb.hKey.wasPressedThisFrame) showPanel = !showPanel;

            var t = characters[Selected].transform;
            float turn = (kb.eKey.isPressed ? 1f : 0f) - (kb.qKey.isPressed ? 1f : 0f);
            var mouse = Mouse.current;
            if (mouse != null && mouse.rightButton.isPressed) turn -= mouse.delta.ReadValue().x * 0.3f;
            if (turn != 0f) t.Rotate(0f, turn * turnSpeed * Time.deltaTime, 0f, Space.World);
            if (kb.rKey.wasPressedThisFrame) t.rotation = Quaternion.Euler(0f, 180f, 0f);
        }

        public void Select(int index)
        {
            Selected = index;
            working = null;
            Isolate();
            if (view >= 2) FrameSelected();
        }

        /// <summary>0 front overview, 1 three-quarter overview, 2/3/4 close-up front / three-quarter / side.</summary>
        public void SetView(int v)
        {
            view = v;
            if (frontCamera != null) frontCamera.enabled = v == 0;
            if (threeQuarterCamera != null) threeQuarterCamera.enabled = v == 1;
            if (inspectCamera != null) inspectCamera.enabled = v >= 2;
            Isolate();
            if (v >= 2) FrameSelected();
        }

        /// <summary>Close-ups hide the other characters, which would otherwise stand between the side camera and the selected one.</summary>
        void Isolate()
        {
            // The white CV labels seen edge-on from the side camera read as white streaks on the trousers (QA D-V4).
            if (labels == null) labels = FindObjectsByType<TextMesh>(FindObjectsSortMode.None);
            foreach (var l in labels)
                if (l != null) l.GetComponent<MeshRenderer>().forceRenderingOff = view >= 2;
            for (int i = 0; i < characters.Length; i++)
                foreach (var r in characters[i].GetComponentsInChildren<Renderer>())
                    r.forceRenderingOff = view >= 2 && i != Selected;
        }

        /// <summary>Follows the selected character's simulated height so jumps and falls stay in frame.</summary>
        void FrameSelected()
        {
            if (inspectCamera == null) return;
            var target = basePositions[Selected] + Vector3.up * (1.0f + height);
            float yaw = view == 3 ? 35f : view == 4 ? 90f : 0f;
            var dir = Quaternion.Euler(0f, yaw, 0f) * Vector3.back;
            inspectCamera.transform.position = target + dir * 3.6f + Vector3.up * 0.2f;
            inspectCamera.transform.LookAt(target);
        }

        /// <summary>Starts a motion on every character from a standing pose.</summary>
        public void SetMotion(Motion m)
        {
            Current = m;
            motionTime = 0f;
            airborne = false;
            height = 0f;
            verticalSpeed = 0f;
            foreach (var d in drivers)
                if (d != null) d.SnapToStanding();
        }

        float JumpSpeed => Mathf.Sqrt(2f * gravity * jumpHeight);

        /// <summary>Advances the simulated mover and feeds every character's adapter (local velocity; z is the character's forward).</summary>
        void Simulate(float dt)
        {
            if (drivers == null || dt <= 0f) return;
            motionTime += dt;
            Vector3 v = Vector3.zero;
            switch (Current)
            {
                case Motion.Walk: v.z = CharacterLocomotionAnimator.WalkSpeed; break;
                case Motion.Jog: v.z = CharacterLocomotionAnimator.JogSpeed; break;
                case Motion.Run: v.z = runSpeed; break;
                case Motion.Backward: v.z = -CharacterLocomotionAnimator.JogSpeed; break;
                case Motion.Strafe: v.x = (Mathf.Repeat(motionTime, 4f) < 2f ? 1f : -1f) * CharacterLocomotionAnimator.JogSpeed; break;
                case Motion.Directions:
                {
                    int leg = (int)(motionTime / 1.5f) % 4; // forward, right, back, left
                    v = Quaternion.Euler(0f, leg * 90f, 0f) * Vector3.forward * CharacterLocomotionAnimator.JogSpeed;
                    break;
                }
                case Motion.Circle:
                    v.z = CharacterLocomotionAnimator.JogSpeed;
                    for (int i = 0; i < characters.Length; i++) characters[i].transform.Rotate(0f, 90f * dt, 0f, Space.World);
                    break;
                case Motion.RunningJump: v.z = runSpeed; break;
            }

            if (Current == Motion.Jump || Current == Motion.RunningJump)
            {
                if (!airborne && motionTime >= 0.9f) { airborne = true; verticalSpeed = JumpSpeed; motionTime = 0f; }
            }
            else if (Current == Motion.Fall)
            {
                if (!airborne && motionTime >= 1.6f) { airborne = true; height = fallHeight; verticalSpeed = 0f; motionTime = 0f; }
            }
            if (airborne)
            {
                verticalSpeed -= gravity * dt;
                height += verticalSpeed * dt;
                if (height <= 0f) { height = 0f; airborne = false; motionTime = 0f; }
            }
            v.y = airborne ? verticalSpeed : 0f;

            for (int i = 0; i < characters.Length; i++)
            {
                if (drivers[i] != null) drivers[i].SetPreviewMotion(v, !airborne);
                characters[i].transform.position = basePositions[i] + Vector3.up * height;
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

        /// <summary>Changes the selected character's temporary preset copy and re-dresses it (outfit, skin and hair are independent fields).</summary>
        public void Edit(System.Action<CharacterAppearancePreset> change)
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
            string state = drivers != null && drivers[Selected] != null ? drivers[Selected].StateName : "-";
            GUI.Label(new Rect(10, 6, 1100, 22),
                $"Character Animation Gallery — CV{c.preset.id:00} {c.preset.displayName}   motion: {Current}   state: {state}   " +
                "[←/→ select · 1/2 overview · 3/4/5 close-up front/¾/side · Q/E turn · R reset · M motion · H panel]");
            if (!showPanel) return;

            GUILayout.BeginArea(new Rect(10, 30, 260, 640), GUI.skin.box);
            GUILayout.Label("Select");
            GUILayout.BeginHorizontal();
            for (int i = 0; i < characters.Length; i++)
                if (GUILayout.Button(characters[i].preset.id.ToString("00"), GUILayout.Width(31))) Select(i);
            GUILayout.EndHorizontal();
            GUILayout.Label("Motion (all characters)");
            Row($"Motion: {Current}  (M)", () => SetMotion((Motion)(((int)Current + 1) % System.Enum.GetValues(typeof(Motion)).Length)));
            GUILayout.Label("Head (keeps the outfit)");
            Row($"Skin: {shown.skin}", () => Edit(p => p.skin = Next(p.skin)));
            Row($"Hair: {shown.hair}", () => Edit(p => p.hair = Next(p.hair)));
            Row($"Hair colour: {shown.hairColor}", () => Edit(p => p.hairColor = Next(p.hairColor)));
            GUILayout.Label("Outfit preview (temporary copy)");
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
#endif
