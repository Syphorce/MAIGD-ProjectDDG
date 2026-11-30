using System.Collections.Generic;
using UnityEngine;

namespace DeathDebt.Experimental.Contestants
{
    /// <summary>
    /// TNC-NPC-007 Workstream A / P0-C — the post-qualification <b>Treasure Dig</b> arena behind a course's qualified pen.
    /// <para><b>Ownership.</b> The course's stage owner (<see cref="Level02Controller"/>) is the only caller: <see cref="ResetForAttempt"/> at
    /// every attempt start, <see cref="Tick"/> every live frame, <see cref="Close"/> when the stage leaves live play. Nothing here can
    /// change qualification (the arena is reachable only through the pen, and the qualification book is never touched).</para>
    /// <para><b>Rules (identical for the human and NPCs)</b> — <see cref="TreasureDigRules"/>: dig the topmost block of a column within
    /// <see cref="digRange"/> by holding for <see cref="digSeconds"/>; a chest is discovered when its column above is open; after
    /// <see cref="claimArmDelay"/> the first contestant to hold within range for <see cref="openSeconds"/> claims it, exactly once
    /// (rules + an activation <see cref="ContinuousCompetition.PickupLedger"/> + the economy's transaction id / the NPC purse key).
    /// The human holds Interact (E / gamepad West) while aiming at a block; an NPC "holds" while it stands in range of its chosen target.</para>
    /// <para><b>Geometry.</b> The block field is generated at run time (no 240 prefab objects): this transform is the field's front-left
    /// bottom corner, +x across the columns, +z along the rows, layer 0 on top. The field sits on a solid base at the module floor, so a
    /// dug hole is at most <c>layers × blockSize.y</c> deep and nothing here can trigger the course's edge or pit rules.</para>
    /// All numbers are TEMP (HCD tuning in the Inspector of the arena object inside the finish-module prefab).
    /// </summary>
    public class TreasureDig : MonoBehaviour
    {
        [Header("Field (TEMP)")]
        public int cols = 10;
        public int rows = 8;
        public int layers = 3;
        public Vector3 blockSize = new Vector3(1f, 0.5f, 1f);
        [Header("Chests (TEMP)")]
        [Range(5, 12)] public int chestCount = 6;
        [Tooltip("TNC-A7: chest values drawn from the A7 table ($500..$50,000 in $500 steps, weights ratio^(k-1); $50,000 rare) instead of by layer.")]
        public bool a7ValueTable;
        [Tooltip("TNC-A7: weight ratio of the chest value table (TEMP 0.955 → P($50,000) ≈ 0.048 % per chest).")]
        public double chestValueRatio = 0.955;
        [Tooltip("Final cash (before the usual automatic debt deduction) per chest depth layer; layer 0 never holds a chest.")]
        public long[] rewardByLayer = { 0, 6000, 12000 };
        [Header("Interaction (TEMP)")]
        public float digSeconds = 0.6f;
        [Tooltip("Max distance from the contestant's body centre to the target block centre.")]
        public float digRange = 2.4f;
        public float claimArmDelay = 0.75f;
        public float openSeconds = 1.0f;
        public float claimRangeHorizontal = 1.6f;
        public float claimRangeVertical = 2.6f;
        [Header("NPC policy (TEMP)")]
        [Tooltip("Base share of qualified NPCs that dig (the rest rest in the pen); objective attraction adds up to +0.35.")]
        [Range(0f, 1f)] public float npcParticipation = 0.6f;
        public float npcChestNoticeRadius = 9f;
        [Header("Presentation (set by the content tool)")]
        public Material topsoil, subsoil, deep, highlight, gold, coin;
        public GameObject chestPrefab, pickaxePrefab;
        public Transform entrancePoint, rampTop;
        public Vector3 chestModelScale = new Vector3(0.9f, 0.9f, 0.9f);

        // ---- runtime ----
        Level02Controller lv;
        ContestantDirector director;
        TreasureDigRules rules;
        readonly ContinuousCompetition.PickupLedger ledger = new ContinuousCompetition.PickupLedger();
        GameObject[] blockGo;
        Transform blocksRoot, fxRoot;
        readonly Dictionary<int, ChestView> chestViews = new Dictionary<int, ChestView>();
        readonly Dictionary<string, Work> work = new Dictionary<string, Work>();
        readonly Dictionary<string, Stat> stats = new Dictionary<string, Stat>();
        readonly Dictionary<string, Tool> tools = new Dictionary<string, Tool>();
        readonly List<Frag> frags = new List<Frag>();
        public bool IsOpen { get; private set; }
        public int Attempt { get; private set; }
        public TreasureDigRules Rules => rules;
        public ContinuousCompetition.PickupLedger Ledger => ledger;
        public readonly List<string> EventLog = new List<string>();
        LineRenderer aimBox, ring;
        int humanAim = -1;
        float stageClock;

        struct Work { public int cell; public int chest; public float t; public float lastTick; public float strikeT; }
        class Stat { public float arena, working, idle; public int blocks, chests; public long cash; public bool participates; public string state = ""; public Vector3 pos; }
        class ChestView { public GameObject root; public Transform lid; public Light glow; public GameObject shaft; public float openT = -1f; public TextMesh label; }
        class Tool { public GameObject go; public Transform pivot; public bool firstPerson; public float swing; }
        struct Frag { public Transform t; public Vector3 v; public float life, max; public Vector3 s0; }

        // =================================================================================================== lifecycle

        /// <summary>Attempt start (owner): rebuild the full field, seeded chests, fresh ledger. Closed until the first qualification.</summary>
        public void ResetForAttempt(Level02Controller owner, ContestantDirector d, int seed)
        {
            lv = owner; director = d;
            Attempt++;
            rules = new TreasureDigRules(cols, rows, layers);
            rules.PlaceChests(chestCount, seed, rewardByLayer);
            if (a7ValueTable)
            {
                // TNC-A7 slide 7: values from the weighted table, seeded per attempt (placement/depth unchanged; deeper is not richer).
                var vals = new ChestValueTable(chestValueRatio).DrawMany(seed * 7919 + 17, rules.chests.Count);
                for (int i = 0; i < rules.chests.Count; i++) rules.chests[i].reward = vals[i];
            }
            ledger.NewActivation();
            work.Clear(); stats.Clear(); EventLog.Clear();
            ClearTools();
            BuildField();
            IsOpen = false;
            humanAim = -1;
            if (aimBox != null) aimBox.enabled = false;
            if (ring != null) ring.enabled = false;
        }

        /// <summary>Owner: the first contestant qualified — the arena opens (it is physically reachable only through the pen).</summary>
        public void Open()
        {
            if (IsOpen || rules == null) return;
            IsOpen = true;
            Log($"opened: {rules.chests.Count} chests buried");
            director?.AddFeed("TREASURE DIG OPEN — qualified contestants: dig for buried chests!");
        }

        /// <summary>Owner: the stage left live play. Every pending dig / claim is cancelled, unclaimed chests are invalidated.</summary>
        public void Close(string why)
        {
            if (rules == null) return;
            bool was = IsOpen;
            IsOpen = false;
            work.Clear();
            ClearTools();
            foreach (var k in rules.chests) if (!k.Claimed) ledger.Invalidate(ChestKey(k));
            if (aimBox != null) aimBox.enabled = false;
            if (ring != null) ring.enabled = false;
            if (was) Log($"closed ({why}): {rules.RemovedCount} blocks dug, {rules.Discovered} chests found, {rules.ClaimedCount} claimed");
        }

        void OnDisable() { ClearTools(); }

        // =================================================================================================== geometry

        public Vector3 CellCenter(int idx)
        {
            rules.Coords(idx, out var c, out var r, out var l);
            return CellCenter(c, r, l);
        }
        public Vector3 CellCenter(int c, int r, int l) =>
            transform.TransformPoint(new Vector3((c + 0.5f) * blockSize.x, (layers - l - 0.5f) * blockSize.y, (r + 0.5f) * blockSize.z));
        public Vector3 ColumnTop(int c, int r) =>
            transform.TransformPoint(new Vector3((c + 0.5f) * blockSize.x, rules.SurfaceLayers(c, r) * blockSize.y, (r + 0.5f) * blockSize.z));
        public float FieldTopY => transform.position.y + layers * blockSize.y;

        /// <summary>True on the field or its walkway ring (the arena interior, 1.6 m margin, up to 4 m above the field top).</summary>
        public bool InArena(Vector3 p)
        {
            var l = transform.InverseTransformPoint(p);
            return l.x > -1.6f && l.x < cols * blockSize.x + 1.6f && l.z > -1.6f && l.z < rows * blockSize.z + 1.6f && l.y > -1f && l.y < layers * blockSize.y + 4f;
        }
        public bool OnField(Vector3 p, out int c, out int r)
        {
            var l = transform.InverseTransformPoint(p);
            c = Mathf.FloorToInt(l.x / blockSize.x); r = Mathf.FloorToInt(l.z / blockSize.z);
            return c >= 0 && c < cols && r >= 0 && r < rows;
        }

        void BuildField()
        {
            if (blocksRoot != null) Destroy(blocksRoot.gameObject);
            if (fxRoot == null) { fxRoot = new GameObject("TD_FX (runtime)").transform; fxRoot.SetParent(transform, false); }
            foreach (var v in chestViews.Values) if (v.root != null) Destroy(v.root);
            chestViews.Clear();
            foreach (var f in frags) if (f.t != null) Destroy(f.t.gameObject);
            frags.Clear();
            blocksRoot = new GameObject("TD_Blocks (runtime)").transform;
            blocksRoot.SetParent(transform, false);
            blockGo = new GameObject[rules.CellCount];
            var mesh = CubeMesh();
            for (int l = 0; l < layers; l++)
            {
                var mat = l == 0 ? topsoil : l == layers - 1 ? deep : subsoil;
                for (int r = 0; r < rows; r++)
                    for (int c = 0; c < cols; c++)
                    {
                        int idx = rules.Index(c, r, l);
                        var k = rules.ChestAt(c, r, l);
                        if (k != null) { BuildChest(k); continue; }
                        var go = new GameObject($"B{c}_{r}_{l}");
                        go.transform.SetParent(blocksRoot, false);
                        go.transform.position = CellCenter(c, r, l);
                        go.transform.rotation = transform.rotation;
                        go.transform.localScale = new Vector3(blockSize.x * 0.985f, blockSize.y * 0.985f, blockSize.z * 0.985f);
                        go.AddComponent<MeshFilter>().sharedMesh = mesh;
                        var mr = go.AddComponent<MeshRenderer>(); mr.sharedMaterial = mat;
                        var bc = go.AddComponent<BoxCollider>(); bc.size = new Vector3(1f / 0.985f, 1f / 0.985f, 1f / 0.985f);
                        blockGo[idx] = go;
                    }
            }
        }

        static Mesh cube;
        static Mesh CubeMesh()
        {
            if (cube != null) return cube;
            var tmp = GameObject.CreatePrimitive(PrimitiveType.Cube);
            cube = tmp.GetComponent<MeshFilter>().sharedMesh;
            Destroy(tmp);
            return cube;
        }

        void BuildChest(TreasureDigRules.Chest k)
        {
            var v = new ChestView();
            var root = new GameObject($"TD_Chest {k.id} (layer {k.layer}, ${k.reward:N0})");
            root.transform.SetParent(blocksRoot, false);
            var center = CellCenter(k.col, k.row, k.layer);
            root.transform.position = center - transform.up * (blockSize.y * 0.5f);
            root.transform.rotation = transform.rotation;
            // a solid cell (stand on it like a block) …
            var bc = root.AddComponent<BoxCollider>();
            bc.center = new Vector3(0f, blockSize.y * 0.5f, 0f); bc.size = new Vector3(blockSize.x, blockSize.y, blockSize.z);
            // … holding a chest model (hidden by the opaque blocks above until dug)
            if (chestPrefab != null)
            {
                var m = Instantiate(chestPrefab, root.transform);
                m.name = "Chest model";
                foreach (var col in m.GetComponentsInChildren<Collider>()) Destroy(col);
                m.transform.localPosition = Vector3.zero; m.transform.localRotation = Quaternion.identity;
                m.transform.localScale = chestModelScale;
                foreach (var t in m.GetComponentsInChildren<Transform>()) if (t.name.Contains("_Lid")) v.lid = t;
                if (gold != null) foreach (var mr in m.GetComponentsInChildren<MeshRenderer>()) if (mr.name.Contains("_Latch") || mr.name.Contains("Trim")) mr.sharedMaterial = gold;
            }
            else
            {
                var body = GameObject.CreatePrimitive(PrimitiveType.Cube); Destroy(body.GetComponent<Collider>());
                body.transform.SetParent(root.transform, false); body.transform.localPosition = new Vector3(0f, 0.18f, 0f); body.transform.localScale = new Vector3(0.8f, 0.36f, 0.55f);
                if (gold != null) body.GetComponent<MeshRenderer>().sharedMaterial = gold;
                var lid = GameObject.CreatePrimitive(PrimitiveType.Cube); Destroy(lid.GetComponent<Collider>());
                var hinge = new GameObject("Lid hinge").transform; hinge.SetParent(root.transform, false); hinge.localPosition = new Vector3(0f, 0.36f, -0.27f);
                lid.transform.SetParent(hinge, false); lid.transform.localPosition = new Vector3(0f, 0.05f, 0.27f); lid.transform.localScale = new Vector3(0.82f, 0.1f, 0.57f);
                if (gold != null) lid.GetComponent<MeshRenderer>().sharedMaterial = gold;
                v.lid = hinge;
            }
            v.root = root;
            chestViews[k.id] = v;
        }

        // =================================================================================================== tick

        /// <summary>Owner tick (live stage frames only). <paramref name="clock"/> = stage seconds.</summary>
        public void Tick(float clock, float dt)
        {
            stageClock = clock;
            TickFx(dt);
            if (!IsOpen || rules == null || director == null) return;
            TickHuman(dt);
            TickNpcs(dt);
            TickChestViews(dt);
        }

        Stat StatOf(string who) { if (!stats.TryGetValue(who, out var s)) { s = new Stat(); stats[who] = s; } return s; }

        void TickHuman(float dt)
        {
            var h = director.human;
            bool canWork = h != null && lv.HumanQualified && !director.humanHealth.IsDefeated && InArena(h.transform.position);
            if (h != null && lv.HumanQualified) { var s = StatOf(Level02Controller.HumanId); s.participates = true; if (InArena(h.transform.position)) s.arena += dt; }
            humanAim = -1;
            TreasureDigRules.Chest chest = null;
            if (canWork)
            {
                var body = BodyCenter(h.transform);
                chest = NearestClaimable(body, true);
                if (chest == null) humanAim = AimCell(body);
            }
            bool hold = canWork && h.input != null && h.input.Interact != null && h.input.Interact.IsPressed();
            var target = chest != null ? -1 : humanAim;
            // QA/evidence autopilot only (no real player input exists): the human's Veteran brain plans like an NPC and its ready
            // plan stands in for holding Interact. A real player always goes through the Interact branch above.
            var auto = canWork && director.HumanAutopilotActive ? h.GetComponent<ContestantBrain>() : null;
            if (auto != null && auto.Navigator != null)
            {
                var plan = auto.Navigator.DigPlan;
                hold = false;
                if (plan.active && (plan.chest != null || plan.cell >= 0))
                {
                    var body = BodyCenter(h.transform);
                    bool ready = plan.chest != null ? InClaimRange(body, plan.chest) && rules.Claimable(plan.chest, stageClock, claimArmDelay) : InDigRange(body, plan.cell) && rules.CanDig(plan.cell);
                    if (ready) { hold = true; chest = plan.chest; target = plan.chest != null ? -1 : plan.cell; humanAim = target; }
                }
            }
            if (hold && (chest != null || target >= 0)) DoWork(Level02Controller.HumanId, h.transform, target, chest, dt, true);
            else { work.Remove(Level02Controller.HumanId); SetTool(Level02Controller.HumanId, h != null ? h.transform : null, canWork, false, true); }
            if (canWork && !hold && h.Velocity.magnitude < 0.25f) StatOf(Level02Controller.HumanId).idle += dt;
            UpdateAimPresentation(chest, target);
        }

        /// <summary>The human's target: the diggable block nearest the camera's aim ray (within range of the body). 1P and 3P alike.</summary>
        int AimCell(Vector3 body)
        {
            var cam = Camera.main;
            if (cam == null) return -1;
            var ray = new Ray(cam.transform.position, cam.transform.forward);
            int best = -1; float bestD = float.MaxValue;
            var hits = Physics.RaycastAll(ray, 9f, ~0, QueryTriggerInteraction.Ignore);
            foreach (var hit in hits)
            {
                if (hit.collider == null || hit.collider.transform.parent != blocksRoot) continue;
                int idx = System.Array.IndexOf(blockGo, hit.collider.gameObject);
                if (idx < 0 || !rules.CanDig(idx) || Vector3.Distance(body, CellCenter(idx)) > digRange) continue;
                if (hit.distance < bestD) { bestD = hit.distance; best = idx; }
            }
            if (best >= 0) return best;
            // the ray hit an undiggable block (one with soil on top of it): offer the diggable block above it if in range
            foreach (var hit in hits)
            {
                if (hit.collider == null || hit.collider.transform.parent != blocksRoot) continue;
                int idx = System.Array.IndexOf(blockGo, hit.collider.gameObject);
                if (idx < 0) continue;
                rules.Coords(idx, out var c, out var r, out _);
                int top = rules.TopDiggable(c, r);
                if (top >= 0 && Vector3.Distance(body, CellCenter(top)) <= digRange) return top;
            }
            return -1;
        }

        static Vector3 BodyCenter(Transform t) => t.position + Vector3.up * 0.9f;

        public TreasureDigRules.Chest NearestClaimable(Vector3 body, bool armedOnly)
        {
            TreasureDigRules.Chest best = null; float bd = float.MaxValue;
            foreach (var k in rules.chests)
            {
                if (!k.discovered || k.Claimed || armedOnly && !rules.Claimable(k, stageClock, claimArmDelay)) continue;
                if (!InClaimRange(body, k)) continue;
                float d = Vector3.Distance(body, ChestTop(k));
                if (d < bd) { bd = d; best = k; }
            }
            return best;
        }
        public Vector3 ChestTop(TreasureDigRules.Chest k) => CellCenter(k.col, k.row, k.layer) + transform.up * (blockSize.y * 0.5f);
        public bool InClaimRange(Vector3 body, TreasureDigRules.Chest k)
        {
            var top = ChestTop(k);
            var d = body - top;
            return new Vector2(d.x, d.z).magnitude <= claimRangeHorizontal && Mathf.Abs(d.y) <= claimRangeVertical;
        }
        public bool InDigRange(Vector3 body, int idx) => idx >= 0 && Vector3.Distance(body, CellCenter(idx)) <= digRange;

        /// <summary>One frame of holding the work input on a block or chest (the single rule path for the human and every NPC).</summary>
        void DoWork(string who, Transform body, int cell, TreasureDigRules.Chest chest, float dt, bool human)
        {
            var bc = BodyCenter(body);
            if (chest != null ? !InClaimRange(bc, chest) || !rules.Claimable(chest, stageClock, claimArmDelay) : !rules.CanDig(cell) || !InDigRange(bc, cell))
            { work.Remove(who); SetTool(who, body, true, false, human); return; }
            int key = chest != null ? -chest.id : cell;
            work.TryGetValue(who, out var w);
            if ((w.chest != 0 ? -w.chest : w.cell) != key || stageClock - w.lastTick > 0.25f) w = new Work { cell = cell, chest = chest != null ? chest.id : 0, t = 0f, strikeT = 0f };
            w.t += dt; w.lastTick = stageClock; w.strikeT += dt;
            var s = StatOf(who); s.working += dt;
            SetTool(who, body, true, true, human);
            float dig = human ? HumanDigSeconds : digSeconds; // TNC-FINAL-001: Mining Speed card (human only; NPC timing unchanged)
            float need = chest != null ? openSeconds : dig;
            if (chest == null && w.strikeT >= dig * 0.5f) { w.strikeT = 0f; Strike(CellCenter(cell), false); }
            if (w.t >= need)
            {
                work.Remove(who);
                if (chest != null) Claim(who, chest);
                else Dig(who, cell);
                return;
            }
            work[who] = w;
        }

        /// <summary>The human's dig time after the Mining Speed card (equals <see cref="digSeconds"/> with no pick).</summary>
        float HumanDigSeconds => A7CardMath.DigSeconds(digSeconds, A7Economy.Human.miningSpeedPercent);

        void Dig(string who, int cell)
        {
            // TNC-FINAL-001 Multi-Block card (human only): extra eligible neighbours are chosen BEFORE the primary is removed, by a pure
            // deterministic helper that never selects a chest cell. Each goes through the same removal as the primary.
            List<int> extras = who == Level02Controller.HumanId && A7Economy.Human.extraBlocks > 0
                ? A7MultiBlock.SelectExtra(rules, cell, A7Economy.Human.extraBlocks) : null;
            RemoveBlock(who, cell);
            if (extras != null) foreach (var idx in extras) if (rules.CanDig(idx)) RemoveBlock(who, idx);
        }

        void RemoveBlock(string who, int cell)
        {
            var pos = CellCenter(cell);
            var found = rules.Remove(cell, stageClock);
            var go = blockGo[cell];
            if (go != null) { go.GetComponent<Collider>().enabled = false; frags.Add(new Frag { t = go.transform, v = Vector3.zero, life = 0f, max = 0.18f, s0 = go.transform.localScale }); blockGo[cell] = null; }
            Strike(pos, true);
            StatOf(who).blocks++;
            foreach (var other in new List<string>(work.Keys)) if (work[other].cell == cell && work[other].chest == 0) work.Remove(other); // shared terrain: their target is gone
            foreach (var k in found) Discover(k, who);
        }

        void Discover(TreasureDigRules.Chest k, string who)
        {
            Log($"chest {k.id} discovered by {who} (layer {k.layer}, ${k.reward:N0}); claimable in {claimArmDelay:0.00} s by anyone in range");
            director.AddFeed($"TREASURE FOUND! Chest {k.id} uncovered — race to claim it");
            if (who == Level02Controller.HumanId) director.Announce("TREASURE UNCOVERED! Hold E / ▢ at the chest to claim it", 2.5f);
            if (chestViews.TryGetValue(k.id, out var v))
            {
                var lg = new GameObject("Discovery light"); lg.transform.SetParent(v.root.transform, false); lg.transform.localPosition = new Vector3(0f, 1.4f, 0f);
                v.glow = lg.AddComponent<Light>(); v.glow.type = LightType.Point; v.glow.color = new Color(1f, 0.82f, 0.3f); v.glow.range = 4f; v.glow.intensity = 3f; v.glow.shadows = LightShadows.None;
                var shaft = GameObject.CreatePrimitive(PrimitiveType.Cylinder); Destroy(shaft.GetComponent<Collider>());
                shaft.name = "Discovery shaft"; shaft.transform.SetParent(v.root.transform, false);
                shaft.transform.localPosition = new Vector3(0f, 2.2f, 0f); shaft.transform.localScale = new Vector3(0.35f, 2f, 0.35f);
                if (highlight != null) shaft.GetComponent<MeshRenderer>().sharedMaterial = highlight;
                v.shaft = shaft;
            }
            OnDiscovered?.Invoke(this, k, who);
        }

        void Claim(string who, TreasureDigRules.Chest k)
        {
            if (!ledger.TryClaim(ChestKey(k), who, true) || !rules.TryClaim(k, who, stageClock, claimArmDelay)) { Log($"claim of chest {k.id} by {who} refused (already {k.claimedBy ?? "invalid"})"); return; }
            foreach (var other in new List<string>(work.Keys))
                if (work[other].chest == k.id)
                {
                    // QA P07 F06 (fixed in CP1r2; the CP1r1 branch in DoWork was unreachable because the entry is removed here):
                    // every other contestant who was mid-hold on this chest is logged as having lost it
                    if (other != who && work[other].t > 0f) Log($"claim of chest {k.id} by {other} lost to {who} after {work[other].t:0.00}s of {openSeconds:0.00}s");
                    work.Remove(other);
                }
            long credited = 0;
            // TNC-A7 (slide 8): Treasure Boost raises the VALUE the human is awarded (chest availability and odds are unchanged).
            long award = who == Level02Controller.HumanId ? EconomyBoosts.Apply(k.reward, A7Economy.Human.treasurePercent) : k.reward;
            Transform winner = null;
            if (who == Level02Controller.HumanId)
            {
                credited = director.CreditHumanCash($"treasure:{(director.run != null && director.run.Session != null ? director.run.Session.RunId : "run")}:{lv.courseId}:{Attempt}:{ledger.Activation}:{k.id}", award, $"TREASURE chest {k.id}");
                winner = director.human != null ? director.human.transform : null;
            }
            else
                foreach (var a in director.Roster) if (a.DisplayName == who) { credited = director.CreditNpcCash(a, $"treasure:{lv.courseId}:{Attempt}:{ledger.Activation}:{k.id}", award, $"TREASURE chest {k.id}"); winner = a.transform; break; }
            LastAward = award;
            var s = StatOf(who); s.chests++; s.cash += credited;
            Log($"chest {k.id} CLAIMED by {who}: value {k.reward}, credited {credited}");
            // TNC-A7 slide 7: the chest feed lives on the LEFT (max 4 lines, 3 s each) and the winner gets an unmistakable cash award.
            TncNotificationStack.Push("chest-" + lv.courseId + "-" + k.id, $"{(who == Level02Controller.HumanId ? "YOU" : who)} · CHEST +${award:N0}", TncNotificationStack.Kind.Chest);
            if (winner != null) TncCashAwardPop.Spawn(winner.position + Vector3.up * 2.2f, award, award >= 25000);
            TncCompetitionAudio.Play(TncCompetitionAudio.Cue.CrowdCheer);
            if (chestViews.TryGetValue(k.id, out var v))
            {
                v.openT = 0f;
                if (v.glow != null) { v.glow.intensity = 6f; v.glow.range = 6f; }
                if (v.shaft != null) Destroy(v.shaft);
                CoinBurst(ChestTop(k));
                var lbl = new GameObject("Reward label"); lbl.transform.SetParent(v.root.transform, false); lbl.transform.localPosition = new Vector3(0f, 1.2f, 0f);
                v.label = lbl.AddComponent<TextMesh>(); v.label.text = $"+${award:N0}"; v.label.characterSize = 0.12f; v.label.fontSize = 64; v.label.anchor = TextAnchor.MiddleCenter;
                v.label.color = new Color(1f, 0.85f, 0.2f); v.label.fontStyle = FontStyle.Bold;
            }
            OnClaimed?.Invoke(this, k, who);
        }

        string ChestKey(TreasureDigRules.Chest k) => $"chest-{k.id}";
        /// <summary>TNC-A7 QA: the last chest award (after the human's Treasure Boost).</summary>
        public long LastAward { get; private set; }

        // =================================================================================================== NPCs

        void TickNpcs(float dt)
        {
            foreach (var a in director.Roster)
            {
                if (a == null || !a.InRoster || !a.Alive || !a.Qualified) { if (a != null) SetTool(a.DisplayName, null, false, false, false); continue; }
                var s = StatOf(a.DisplayName);
                s.participates = Participates(a);
                if (a.Brain != null) { s.state = (a.Brain.Navigator != null ? a.Brain.Navigator.State : "") + " / " + a.Brain.Reason; s.pos = transform.InverseTransformPoint(a.transform.position); }
                bool inside = InArena(a.transform.position);
                if (inside) s.arena += dt;
                var plan = a.Brain != null && a.Brain.Navigator != null ? a.Brain.Navigator.DigPlan : default;
                bool canWork = inside && !a.IsDown && plan.active;
                if (canWork && (plan.chest != null || plan.cell >= 0))
                {
                    var body = BodyCenter(a.transform);
                    bool ready = plan.chest != null ? InClaimRange(body, plan.chest) && rules.Claimable(plan.chest, stageClock, claimArmDelay) : InDigRange(body, plan.cell) && rules.CanDig(plan.cell);
                    if (ready) { DoWork(a.DisplayName, a.transform, plan.cell, plan.chest, dt, false); continue; }
                }
                work.Remove(a.DisplayName);
                SetTool(a.DisplayName, a.transform, canWork, false, false);
                if (a.Motor != null && a.Motor.Velocity.magnitude < 0.25f) s.idle += dt;
            }
        }

        /// <summary>Deterministic per contestant and attempt: some qualified NPCs choose not to dig (they stay qualified, resting in the pen).</summary>
        public bool Participates(ContestantAgent a)
        {
            float p = Mathf.Clamp01(npcParticipation + 0.35f * a.Traits.objectiveAttraction);
            uint h = (uint)(a.Index * 2654435761u) ^ (uint)(Attempt * 40503) ^ 0x9e3779b9u;
            h ^= h >> 15; h *= 2246822519u; h ^= h >> 13;
            return (h % 1000) / 1000f < p;
        }

        /// <summary>NPC planning helper (no hidden information: only exposed/discovered chests and visible column heights).
        /// Picks a column to dig: near, not contested by other planners, with personal noise. Returns the cell or -1.</summary>
        public int PickColumn(ContestantAgent a, Vector3 pos, System.Random rng, int avoidCell)
        {
            int best = -1; float bs = float.MaxValue;
            var taken = new HashSet<int>();
            foreach (var o in director.Roster)
                if (o != a && o.Brain != null && o.Brain.Navigator != null && o.Brain.Navigator.DigPlan.active && o.Brain.Navigator.DigPlan.cell >= 0)
                { rules.Coords(o.Brain.Navigator.DigPlan.cell, out var oc, out var orr, out _); taken.Add(orr * cols + oc); }
            for (int r = 0; r < rows; r++)
                for (int c = 0; c < cols; c++)
                {
                    int top = rules.TopDiggable(c, r);
                    if (top < 0 || top == avoidCell) continue;
                    var ct = ColumnTop(c, r);
                    float score = Vector3.Distance(new Vector3(pos.x, 0f, pos.z), new Vector3(ct.x, 0f, ct.z));
                    if (taken.Contains(r * cols + c)) score += 6f;
                    foreach (var t in taken) { int tc = t % cols, tr = t / cols; if (Mathf.Abs(tc - c) <= 1 && Mathf.Abs(tr - r) <= 1) score += 1.5f; }
                    score += (float)rng.NextDouble() * 4f * (0.5f + (a != null ? a.Traits.decisionNoise : 0.3f)); // a == null: the QA autopilot human
                    score -= 0.6f * (layers - rules.SurfaceLayers(c, r)); // keep digging an opened column (deeper = closer to a possible chest)
                    if (score < bs) { bs = score; best = top; }
                }
            return best;
        }

        /// <summary>The nearest uncovered, unclaimed chest within the notice radius (any contestant can see an open chest).</summary>
        public TreasureDigRules.Chest NoticedChest(Vector3 pos)
        {
            TreasureDigRules.Chest best = null; float bd = npcChestNoticeRadius;
            foreach (var k in rules.chests)
            {
                if (!k.discovered || k.Claimed) continue;
                float d = Vector3.Distance(pos, ChestTop(k));
                if (d < bd) { bd = d; best = k; }
            }
            return best;
        }

        /// <summary>No hive mind: how many OTHER contestants already pursue this chest from closer than <paramref name="pos"/>.
        /// An NPC joins a race only while fewer than its personal limit (1–2 by greed) are ahead of it.</summary>
        public int PursuersAhead(TreasureDigRules.Chest k, ContestantAgent me, Vector3 pos)
        {
            float mine = Vector3.Distance(pos, ChestTop(k));
            int n = 0;
            foreach (var o in director.Roster)
                if (o != me && o.Brain != null && o.Brain.Navigator != null && o.Brain.Navigator.DigPlan.chest == k && Vector3.Distance(o.transform.position, ChestTop(k)) < mine) n++;
            var h = director.human;
            if (h != null && lv.HumanQualified && Vector3.Distance(h.transform.position, ChestTop(k)) < mine && InClaimRange(BodyCenter(h.transform), k)) n++;
            return n;
        }

        /// <summary>Where to stand to work on a cell: beside the column, on the side facing the contestant.</summary>
        public Vector3 StandPointFor(Vector3 pos, Vector3 target, float offset)
        {
            var d = pos - target; d.y = 0f;
            if (d.sqrMagnitude < 0.01f) d = -transform.forward;
            return target + d.normalized * offset;
        }

        // =================================================================================================== presentation

        void SetTool(string who, Transform body, bool show, bool swinging, bool human)
        {
            if (!show || body == null)
            {
                if (tools.TryGetValue(who, out var old)) { if (old.go != null) Destroy(old.go); tools.Remove(who); }
                return;
            }
            bool fp = human && !ThirdPerson();
            if (!tools.TryGetValue(who, out var t) || t.go == null || t.firstPerson != fp)
            {
                if (t != null && t.go != null) Destroy(t.go);
                t = new Tool { firstPerson = fp };
                var pivot = new GameObject($"TD_Tool {who}").transform;
                if (fp && Camera.main != null) { pivot.SetParent(Camera.main.transform, false); pivot.localPosition = new Vector3(0.32f, -0.28f, 0.55f); }
                else { pivot.SetParent(body, false); pivot.localPosition = new Vector3(0.35f, 1.35f, 0.15f); }
                pivot.localRotation = Quaternion.identity;
                GameObject model;
                if (pickaxePrefab != null) { model = Instantiate(pickaxePrefab, pivot); foreach (var c in model.GetComponentsInChildren<Collider>()) Destroy(c); }
                else
                {
                    model = new GameObject("Pickaxe (primitive)"); model.transform.SetParent(pivot, false);
                    var handle = GameObject.CreatePrimitive(PrimitiveType.Cylinder); Destroy(handle.GetComponent<Collider>()); handle.transform.SetParent(model.transform, false);
                    handle.transform.localScale = new Vector3(0.05f, 0.4f, 0.05f); handle.transform.localPosition = new Vector3(0f, 0f, 0.4f); handle.transform.localRotation = Quaternion.Euler(90f, 0f, 0f);
                    var head = GameObject.CreatePrimitive(PrimitiveType.Cube); Destroy(head.GetComponent<Collider>()); head.transform.SetParent(model.transform, false);
                    head.transform.localScale = new Vector3(0.06f, 0.08f, 0.5f); head.transform.localPosition = new Vector3(0f, 0f, 0.8f); head.transform.localRotation = Quaternion.Euler(0f, 90f, 0f);
                }
                model.transform.localPosition = pickaxePrefab != null ? new Vector3(0f, 0f, 0.1f) : Vector3.zero;
                model.transform.localRotation = pickaxePrefab != null ? Quaternion.Euler(0f, 0f, 90f) : Quaternion.identity;
                model.transform.localScale = Vector3.one * (fp ? 0.6f : 1f);
                t.go = pivot.gameObject; t.pivot = pivot;
                tools[who] = t;
            }
            // procedural swing: raise and strike, two strikes per dig hold (matches the Strike() cadence)
            if (swinging) t.swing += Time.deltaTime / Mathf.Max(0.1f, digSeconds * 0.5f); else t.swing = Mathf.MoveTowards(t.swing, Mathf.Floor(t.swing), Time.deltaTime * 2f);
            float ph = t.swing - Mathf.Floor(t.swing);
            float ang = swinging ? (ph < 0.6f ? Mathf.Lerp(20f, -70f, ph / 0.6f) : Mathf.Lerp(-70f, 70f, (ph - 0.6f) / 0.4f)) : 25f;
            t.pivot.localRotation = Quaternion.Euler(ang, fp ? -10f : 0f, 0f);
        }

        bool ThirdPerson()
        {
            var rig = director != null && director.human != null ? director.human.GetComponentInChildren<ThirdPersonCameraRig>(true) : null;
            if (rig == null) rig = FindFirstObjectByType<ThirdPersonCameraRig>();
            return rig != null && rig.IsThirdPerson;
        }

        void ClearTools() { foreach (var t in tools.Values) if (t.go != null) Destroy(t.go); tools.Clear(); }

        void UpdateAimPresentation(TreasureDigRules.Chest chest, int cell)
        {
            if (aimBox == null) aimBox = NewLine("TD_AimHighlight", 0.035f, 16);
            if (ring == null) ring = NewLine("TD_ProgressRing", 0.06f, 33);
            bool show = chest != null || cell >= 0;
            aimBox.enabled = show;
            if (!show) { ring.enabled = false; return; }
            Vector3 c = chest != null ? ChestTop(chest) - transform.up * (blockSize.y * 0.5f) : CellCenter(cell);
            var e = new Vector3(blockSize.x * 0.52f, blockSize.y * 0.52f, blockSize.z * 0.52f);
            var pts = new Vector3[16];
            int[] path = { 0, 1, 2, 3, 0, 4, 5, 1, 5, 6, 2, 6, 7, 3, 7, 4 };
            Vector3 Corner(int i) => c + transform.rotation * new Vector3((i & 1) == (i >> 1 & 1) ? -e.x : e.x, i >= 4 ? e.y : -e.y, (i >> 1 & 1) == 0 ? -e.z : e.z);
            for (int i = 0; i < 16; i++) pts[i] = Corner(path[i]);
            aimBox.positionCount = 16; aimBox.SetPositions(pts);
            float p = 0f;
            if (work.TryGetValue(Level02Controller.HumanId, out var w)) p = Mathf.Clamp01(w.t / (w.chest != 0 ? openSeconds : HumanDigSeconds));
            ring.enabled = p > 0f;
            if (p > 0f)
            {
                int n = Mathf.Max(2, Mathf.CeilToInt(32 * p) + 1);
                ring.positionCount = n;
                var top = c + transform.up * (e.y + 0.25f);
                for (int i = 0; i < n; i++) { float a = i / 32f * Mathf.PI * 2f; ring.SetPosition(i, top + transform.rotation * new Vector3(Mathf.Sin(a) * 0.45f, 0f, Mathf.Cos(a) * 0.45f)); }
            }
        }

        LineRenderer NewLine(string n, float w, int count)
        {
            var go = new GameObject(n); go.transform.SetParent(fxRoot != null ? fxRoot : transform, false);
            var l = go.AddComponent<LineRenderer>();
            l.useWorldSpace = true; l.widthMultiplier = w; l.positionCount = count; l.numCornerVertices = 0;
            l.sharedMaterial = highlight; l.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off; l.receiveShadows = false;
            l.startColor = l.endColor = new Color(1f, 0.85f, 0.2f);
            return l;
        }

        void Strike(Vector3 at, bool removal)
        {
            int n = removal ? 7 : 3;
            for (int i = 0; i < n; i++)
            {
                var go = GameObject.CreatePrimitive(PrimitiveType.Cube); Destroy(go.GetComponent<Collider>());
                go.name = "TD_Fragment"; go.transform.SetParent(fxRoot, true);
                go.transform.position = at + transform.up * (blockSize.y * 0.5f) + Random.insideUnitSphere * 0.2f;
                float s = Random.Range(0.08f, removal ? 0.22f : 0.14f);
                go.transform.localScale = Vector3.one * s;
                go.transform.rotation = Random.rotation;
                go.GetComponent<MeshRenderer>().sharedMaterial = i % 3 == 0 && subsoil != null ? subsoil : topsoil;
                var v = new Vector3(Random.Range(-1.6f, 1.6f), Random.Range(2f, 3.8f), Random.Range(-1.6f, 1.6f));
                frags.Add(new Frag { t = go.transform, v = v, life = 0f, max = Random.Range(0.5f, 0.9f), s0 = go.transform.localScale });
            }
            OnStrike?.Invoke(this, at, removal);
        }

        void CoinBurst(Vector3 at)
        {
            for (int i = 0; i < 14; i++)
            {
                var go = GameObject.CreatePrimitive(PrimitiveType.Cylinder); Destroy(go.GetComponent<Collider>());
                go.name = "TD_Coin"; go.transform.SetParent(fxRoot, true);
                go.transform.position = at + Vector3.up * 0.3f;
                go.transform.localScale = new Vector3(0.16f, 0.015f, 0.16f);
                go.transform.rotation = Random.rotation;
                go.GetComponent<MeshRenderer>().sharedMaterial = coin != null ? coin : gold;
                frags.Add(new Frag { t = go.transform, v = new Vector3(Random.Range(-1.5f, 1.5f), Random.Range(3f, 5f), Random.Range(-1.5f, 1.5f)), life = 0f, max = Random.Range(0.9f, 1.4f), s0 = go.transform.localScale });
            }
        }

        void TickFx(float dt)
        {
            for (int i = frags.Count - 1; i >= 0; i--)
            {
                var f = frags[i];
                if (f.t == null) { frags.RemoveAt(i); continue; }
                f.life += dt;
                if (f.v != Vector3.zero) { f.v += Physics.gravity * dt; f.t.position += f.v * dt; f.t.Rotate(400f * dt, 300f * dt, 0f, Space.Self); }
                float k = Mathf.Clamp01(f.life / f.max);
                f.t.localScale = f.s0 * (f.v == Vector3.zero ? 1f - k : 1f - k * k);
                if (f.life >= f.max) { Destroy(f.t.gameObject); frags.RemoveAt(i); continue; }
                frags[i] = f;
            }
        }

        void TickChestViews(float dt)
        {
            foreach (var kv in chestViews)
            {
                var v = kv.Value;
                if (v.openT >= 0f && v.openT < 1f)
                {
                    v.openT = Mathf.Min(1f, v.openT + dt / 0.5f);
                    if (v.lid != null) v.lid.localRotation = Quaternion.Euler(-105f * Mathf.SmoothStep(0f, 1f, v.openT), 0f, 0f);
                }
                if (v.label != null)
                {
                    v.label.transform.localPosition += Vector3.up * dt * 0.4f;
                    var cam = Camera.main;
                    if (cam != null) v.label.transform.rotation = Quaternion.LookRotation(v.label.transform.position - cam.transform.position);
                }
                if (v.shaft != null) v.shaft.transform.Rotate(0f, 90f * dt, 0f);
            }
        }

        // =================================================================================================== events + evidence

        /// <summary>Presentation hooks (audio, crowd, HUD) — raised only from the authoritative rule path above.</summary>
        public static event System.Action<TreasureDig, TreasureDigRules.Chest, string> OnDiscovered, OnClaimed;
        public static event System.Action<TreasureDig, Vector3, bool> OnStrike;

        void Log(string s) { if (EventLog.Count < 300) EventLog.Add($"[{stageClock,6:0.0}s] {s}"); }

        public string Report()
        {
            if (rules == null) return "Treasure Dig: not active\n";
            var sb = new System.Text.StringBuilder();
            int part = 0, total = 0; float arena = 0f, workS = 0f, idle = 0f;
            foreach (var kv in stats) { total++; if (kv.Value.participates) part++; arena += kv.Value.arena; workS += kv.Value.working; idle += kv.Value.idle; }
            sb.Append($"Treasure Dig {lv?.courseId} attempt {Attempt}: field {cols}×{rows}×{layers} = {rules.CellCount} cells, {rules.chests.Count} chests; dug {rules.RemovedCount}, discovered {rules.Discovered}, claimed {rules.ClaimedCount} (ledger claims {ledger.Claims}, refused {ledger.Refused})\n");
            sb.Append($"  qualified contestants seen {total}, participating {part}; arena {arena:0}s, working {workS:0}s, idle-in-place {idle:0}s (contestant-seconds)\n");
            foreach (var k in rules.chests) sb.Append($"  chest {k.id} c{k.col} r{k.row} layer {k.layer} ${k.reward:N0}: {(k.Claimed ? "claimed by " + k.claimedBy : k.discovered ? "uncovered, unclaimed" : "buried")}\n");
            sb.Append("  who | joins | arena s | working s | idle s | blocks | chests | cash | last state @ field-local pos\n");
            foreach (var kv in stats)
                sb.Append($"  {kv.Key} | {(kv.Value.participates ? "yes" : "no")} | {kv.Value.arena:0.0} | {kv.Value.working:0.0} | {kv.Value.idle:0.0} | {kv.Value.blocks} | {kv.Value.chests} | {kv.Value.cash} | {kv.Value.state} @ ({kv.Value.pos.x:0.0}, {kv.Value.pos.y:0.0}, {kv.Value.pos.z:0.0})\n");
            foreach (var e in EventLog) sb.Append("  ").Append(e).Append('\n');
            return sb.ToString();
        }
    }
}
