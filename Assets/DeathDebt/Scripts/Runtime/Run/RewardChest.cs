using UnityEngine;

namespace DeathDebt
{
    /// <summary>
    /// The physical reward chest (GDD Rev 2 §5.4.1; greybox, G3_UX_Spec §5). Placement and timing come from the normal
    /// path's <see cref="RewardChestSettings"/>: it stands at its arena position from its minigame's intro until that
    /// minigame resolves. In range, a fresh Interact press (E / gamepad West) asks the run to claim it; the run grants one
    /// free eligible temporary card, once per run. The visual swaps to open on claim and resets for the next run.
    /// </summary>
    public class RewardChest : MonoBehaviour
    {
        public RunStateMachine run;
        public InputRouter input;
        public Transform player;
        [Tooltip("Greybox chest material (set by Death Debt ▸ G3 ▸ Wire Meta Loop Into Active Scene).")]
        public Material chestMaterial;
        [Header("Optional visual model (ART-03). Visual only: the claim logic, collider and interaction are unchanged.")]
        [Tooltip("Replaces the greybox cubes. Needs a child whose name contains 'Lid' (pivot at its hinge). Empty = greybox cubes.")]
        public GameObject modelPrefab;
        [Tooltip("Material applied to every renderer of the model instance.")]
        public Material modelMaterial;
        [Min(0.1f)] public float modelScale = 1.45f;
        Transform modelRoot, modelLid;
        [Tooltip("Ignore Interact for this long after the chest first becomes usable, so a held key never claims (GDD §4.2.1).")]
        [Min(0f)] public float armSeconds = 0.35f;

        Transform body, lid;
        float usableSince = -1f;

        /// <summary>The chest is standing in the arena this frame.</summary>
        public bool IsPresent { get; private set; }
        /// <summary>The chest has been claimed this run (shown open).</summary>
        public bool IsOpen { get; private set; }
        /// <summary>The player is close enough to open it, and it is still closed and claimable.</summary>
        public bool PlayerInRange { get; private set; }

        void Awake() => BuildVisual();

        void BuildVisual()
        {
            if (body != null) return;
            body = Part("ChestBody", new Vector3(0f, 0.4f, 0f), new Vector3(1.4f, 0.8f, 1f));
            lid = Part("ChestLid", new Vector3(0f, 0.92f, 0f), new Vector3(1.5f, 0.24f, 1.1f));
            var col = gameObject.AddComponent<BoxCollider>(); // blocks the player like a prop; hazards ignore it
            col.center = new Vector3(0f, 0.5f, 0f);
            col.size = new Vector3(1.4f, 1f, 1f);
            if (modelPrefab != null)
            {
                foreach (var r in new[] { body, lid }) r.GetComponent<Renderer>().enabled = false;
                var inst = Instantiate(modelPrefab, transform);
                inst.name = "ChestModel";
                inst.transform.localPosition = Vector3.zero;
                inst.transform.localRotation = Quaternion.identity;
                inst.transform.localScale = Vector3.one * modelScale;
                foreach (var c in inst.GetComponentsInChildren<Collider>(true)) Destroy(c);
                foreach (var r in inst.GetComponentsInChildren<Renderer>(true))
                {
                    if (modelMaterial == null) break;
                    var m = new Material[r.sharedMaterials.Length];
                    for (int i = 0; i < m.Length; i++) m[i] = modelMaterial;
                    r.sharedMaterials = m;
                }
                modelRoot = inst.transform;
                foreach (var t in inst.GetComponentsInChildren<Transform>(true))
                    if (t != inst.transform && t.name.Contains("Lid")) { modelLid = t; break; }
            }
            SetVisible(false);
        }

        Transform Part(string partName, Vector3 localPos, Vector3 scale)
        {
            var go = GameObject.CreatePrimitive(PrimitiveType.Cube);
            go.name = partName;
            Destroy(go.GetComponent<Collider>());
            go.transform.SetParent(transform, false);
            go.transform.localPosition = localPos;
            go.transform.localScale = scale;
            if (chestMaterial != null) go.GetComponent<Renderer>().sharedMaterial = chestMaterial;
            return go.transform;
        }

        void SetVisible(bool on)
        {
            if (body.gameObject.activeSelf != on) body.gameObject.SetActive(on);
            if (lid.gameObject.activeSelf != on) lid.gameObject.SetActive(on);
            if (modelRoot != null && modelRoot.gameObject.activeSelf != on) modelRoot.gameObject.SetActive(on);
            var col = GetComponent<BoxCollider>();
            if (col != null) col.enabled = on;
        }

        void Update()
        {
            var cs = run != null ? run.ChestSettings : null;
            var s = run != null ? run.Session : null;
            bool inWindow = cs != null && s != null && !s.IsTerminal && s.Index == cs.minigameNumber - 1
                            && (run.State == RunState.Intro || run.State == RunState.Wave);
            IsPresent = inWindow;
            IsOpen = inWindow && s.HasClaimedChest(cs.chestId);
            SetVisible(IsPresent);
            if (!IsPresent) { PlayerInRange = false; usableSince = -1f; return; }

            transform.position = new Vector3(cs.position.x, 0f, cs.position.y);
            // Open state: the lid stands up behind the box (instant swap, no animation).
            lid.localPosition = IsOpen ? new Vector3(0f, 1.25f, -0.55f) : new Vector3(0f, 0.92f, 0f);
            lid.localRotation = IsOpen ? Quaternion.Euler(-70f, 0f, 0f) : Quaternion.identity;
            if (modelLid != null) modelLid.localRotation = IsOpen ? Quaternion.Euler(-70f, 0f, 0f) : Quaternion.identity;

            Vector3 d = player.position - transform.position;
            d.y = 0f;
            PlayerInRange = !IsOpen && run.ChestClaimable && d.magnitude <= cs.interactRadius;
            if (!PlayerInRange) { usableSince = -1f; return; }
            if (usableSince < 0f) usableSince = Time.unscaledTime;
            if (Time.unscaledTime - usableSince < armSeconds) return;
            if (input.CurrentMode == InputRouter.Mode.Gameplay && input.Interact.WasPressedThisFrame()) run.ClaimChest(out _);
        }
    }
}
