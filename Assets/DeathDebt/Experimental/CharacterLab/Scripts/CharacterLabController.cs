#if UNITY_EDITOR || DEVELOPMENT_BUILD // lab review tool: compiled out of release players
using UnityEngine;
using UnityEngine.InputSystem;

namespace DeathDebt.Experimental
{
    /// <summary>
    /// Character Lab keys (lab only, TEMP): starts wearing <see cref="startIndex"/>; F1/F2 = previous/next candidate worn by the player,
    /// F3 = cycle the preview clip (Idle first). The worn body is a fresh instance under Player/PlayerBody.
    /// </summary>
    public class CharacterLabController : MonoBehaviour
    {
        public static readonly string[] PreviewStates = { "Idle", "Walk", "Jog", "JumpStart", "JumpLoop", "JumpLand" };

        public Transform bodySlot;
        public GameObject[] candidates;
        public string[] candidateIds;
        [Tooltip("Candidate worn on Play (the HCD-selected one).")]
        public int startIndex;
        [Tooltip("TNC-HAZLAB-01: on (default) = the player wears an R01–R10 candidate (F1/F2/F3 here). Off = another rig dresses the " +
                 "player (the Hazard Lab's PlayerCharacterRig wears a CV outfit), so this controller never fills Player/PlayerBody and " +
                 "leaves F1–F3 to that rig. The lineup is unaffected either way.")]
        public bool wearOnPlayer = true;

        public int Index { get; private set; }
        public PlayerBodyPresenter Current { get; private set; }
        int stateIndex;

        void Start()
        {
            if (wearOnPlayer) Wear(startIndex);
        }

        void Update()
        {
            var kb = Keyboard.current;
            if (!wearOnPlayer || kb == null || candidates == null || candidates.Length == 0) return;
            if (kb.f1Key.wasPressedThisFrame) Wear((Index + candidates.Length - 1) % candidates.Length);
            if (kb.f2Key.wasPressedThisFrame) Wear((Index + 1) % candidates.Length);
            if (kb.f3Key.wasPressedThisFrame && Current != null)
            {
                stateIndex = (stateIndex + 1) % PreviewStates.Length;
                Current.Play(PreviewStates[stateIndex]);
            }
        }

        public void Wear(int index)
        {
            if (Current != null)
            {
                Current.gameObject.SetActive(false); // Destroy is deferred to end of frame
                Destroy(Current.gameObject);
            }
            Index = index;
            stateIndex = 0;
            var go = Instantiate(candidates[index], bodySlot, false);
            go.name = candidates[index].name;
            Current = go.GetComponent<PlayerBodyPresenter>();
            Current.firstPerson = true;
            Debug.Log($"[CharacterLab] Wearing {(candidateIds != null && index < candidateIds.Length ? candidateIds[index] : go.name)}");
        }

        void OnGUI()
        {
            if (candidates == null || candidates.Length == 0) return;
            if (!wearOnPlayer)
            {
                GUI.Label(new Rect(10, 10, 900, 22), "Character Lab — lineup R01–R10 on display; the player wears a CV outfit (Hazard Lab panel on the right)");
                return;
            }
            string id = candidateIds != null && Index < candidateIds.Length ? candidateIds[Index] : candidates[Index].name;
            GUI.Label(new Rect(10, 10, 700, 22), $"Character Lab — {id}   [F1/F2 candidate, F3 clip: {PreviewStates[stateIndex]}]");
        }
    }
}
#endif
