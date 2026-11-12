#!/usr/bin/env python3
"""Minigame Contract content pipeline (Assignment #4).

Flow: read requirements + capability catalog + GDD/register sources -> DRAFT a record per target Contract from the
(stale) design-register text -> deterministic VALIDATOR (schema/feasibility/policy) -> CRITIC (copy/voice/honesty) ->
bounded REVISION from the findings -> accepted records + a review log. No model call happens at game time; the output
is plain JSON data for the shared MinigameContract tracker (runtime integration is a separate step).

Backends: 'builtin' (default) is deterministic and rule-based - it is NOT a language model. 'cmd' pipes
{"task","record","findings",...} JSON to an external command (for example a local LLM CLI) and expects a record back;
it is provided as a hook and has not been exercised in this repository's evidence.

Python standard library only.
"""
import argparse, copy, datetime, hashlib, json, math, pathlib, re, subprocess, sys

ROOT = pathlib.Path(__file__).resolve().parent
REPO = ROOT.parent.parent
SCHEMA_VERSION = "1.0"

CODE_FILES = [  # hashed into the run manifest so a record is tied to the source it was grounded against
    "Assets/DeathDebt/Scripts/Runtime/Player/PlayerHealth.cs",
    "Assets/DeathDebt/Scripts/Core/Health/HealthModel.cs",
    "Assets/DeathDebt/Scripts/Runtime/Player/FirstPersonPlayerMotor.cs",
    "Assets/DeathDebt/Scripts/Core/Economy/EconomyService.cs",
    "Assets/DeathDebt/Scripts/Runtime/Run/RunStateMachine.cs",
    "Assets/DeathDebt/Scripts/Core/Objectives/ObjectiveSpec.cs",
]


def sha256_bytes(b): return hashlib.sha256(b).hexdigest()
def sha256_file(p): return sha256_bytes(pathlib.Path(p).read_bytes())
def canon_json(o): return json.dumps(o, sort_keys=True, ensure_ascii=False, separators=(",", ":"))
def rec_hash(r): return sha256_bytes(canon_json(r).encode("utf-8"))
def norm(s): return re.sub(r"\s+", " ", s).strip().lower()


def finding(rule, severity, field, message, source):
    return {"rule": rule, "severity": severity, "field": field, "message": message, "source": source}


# ----------------------------------------------------------------------------- context
class Context:
    def __init__(self, root=ROOT, gdd_full=None):
        self.root = pathlib.Path(root)
        self.req = json.loads((self.root / "requirements.json").read_text(encoding="utf-8"))
        self.cat = json.loads((self.root / "capability_catalog.json").read_text(encoding="utf-8"))
        self.hashes = {}
        gdd = next(s for s in self.req["sources"] if s["id"] == "GDD")
        reg = next(s for s in self.req["sources"] if s["id"] == "REGISTER")
        ex = self.root / gdd["localExcerpts"]
        snap = self.root / reg["localSnapshot"]
        for label, path, want in (("gdd_excerpts", ex, gdd["localExcerptsSha256"]), ("register_snapshot", snap, reg["localSnapshotSha256"])):
            got = sha256_file(path)
            if got != want:
                raise SystemExit(f"SOURCE HASH MISMATCH for {label}: expected {want} got {got}. Refusing to generate.")
            self.hashes[label] = got
        self.gdd_text = norm(ex.read_text(encoding="utf-8"))
        self.gdd_full_checked = False
        if gdd_full and pathlib.Path(gdd_full).exists():
            data = pathlib.Path(gdd_full).read_bytes().replace(b"\r\n", b"\n")  # hash is over LF-normalized text
            got = sha256_bytes(data)
            if got != gdd["fullTextSha256"]:
                raise SystemExit(f"FULL GDD HASH MISMATCH: expected {gdd['fullTextSha256']} got {got}")
            self.gdd_text += " " + norm(data.decode("utf-8"))
            self.gdd_full_checked = True
            self.hashes["gdd_full_text"] = got
        self.register = json.loads(snap.read_text(encoding="utf-8"))
        self.hashes["requirements"] = sha256_file(self.root / "requirements.json")
        self.hashes["capability_catalog"] = sha256_file(self.root / "capability_catalog.json")
        self.code_hashes = {}
        for rel in CODE_FILES:
            p = REPO / rel
            self.code_hashes[rel] = sha256_file(p) if p.exists() else "MISSING"


# ----------------------------------------------------------------------------- canonical (requirement-derived) record
ORDINALS = {1: "first", 2: "second", 3: "third", 4: "fourth", 5: "fifth", 6: "sixth", 7: "seventh", 8: "eighth", 9: "ninth", 10: "tenth", 11: "eleventh"}


def compose_text(ctx, cid):
    c = ctx.req["contracts"][cid]
    cap = ctx.cat["capabilities"][c["capability"]]
    if c["capability"] == "metric.hit_instances":
        body = cap["copy"].format(ord1=ORDINALS[c["target"] + 1])
    elif c["capability"] == "metric.health_loss_events":
        body = cap["copy"]
    elif c["capability"] == "modifier.stat_factor":
        body = cap["copy"].format(pct=round((1 - c["modifiers"][0]["factor"]) * 100))
    else:
        body = cap["copy"].format(pctLeft=round(c["modifiers"][0]["factor"] * 100))
    text = {"instruction": f'{c["tagline"]} {body}',
            "reward": ctx.cat["capabilities"]["reward.total_multiplier"]["copy"]}
    # copyOverride: human-edited wording kept in requirements.json (Contracts with no separate objective, where a miss IS a lost minigame)
    for k in ("instruction", "reward"):
        if k in (c.get("copyOverride") or {}): text[k] = c["copyOverride"][k]
    return text


def canonical_record(ctx, cid):
    c, g = ctx.req["contracts"][cid], ctx.req["global"]
    cap = ctx.cat["capabilities"][c["capability"]]
    objective = None
    if c["capability"].startswith("metric"):
        objective = {"capability": c["capability"], "eventSource": cap["eventSources"][0], "comparator": c["comparator"],
                     "target": c["target"], "counts": copy.deepcopy(c["counts"])}
        if "earlyAward" in c:
            objective["earlyAward"] = c["earlyAward"]
            objective["overTargetBehavior"] = c["overTargetBehavior"]
    mods = []
    for m in c["modifiers"]:
        e = {"stat": m["stat"], "slot": "contract_temp" if "contract_temp" in json.dumps(cap) else "runtime_spec",
             "factor": m["factor"], "basis": m["basis"]}
        if m["stat"] == "objective_start_time": e["slot"] = "runtime_spec"
        if m["basis"] == "height": e["velocityFactor"] = round(math.sqrt(m["factor"]), 6)
        mods.append(e)
    rec = {
        "schemaVersion": SCHEMA_VERSION, "id": cid, "title": c["title"], "text": compose_text(ctx, cid),
        "sourceRefs": list(c["sourceRefs"]),
        "objective": objective, "modifiers": mods,
        "modifierPolicy": ({"activation": "on_confirm", "stacking": "no_stack", "removalExits": list(g["modifierRemovalExits"]),
                            "positiveBuffsAllowed": True} if mods else None),
        "scope": copy.deepcopy(g["scope"]), "evaluation": copy.deepcopy(g["evaluation"]),
        "eligibility": {"excludedModes": list(g["mandatoryExcludedModes"]), "excludedObjectiveTypes": list(c["excludedObjectiveTypes"])},
        "reward": copy.deepcopy(g["reward"]),
        "support": {"authoring": "valid", "runtime": "not_integrated", "capabilityStatus": {c["capability"]: cap["status"], "reward.total_multiplier": "planned"}},
    }
    return rec


# ----------------------------------------------------------------------------- drafter (naive, from register text)
class BuiltinGenerator:
    name = "builtin-rule-drafter"

    def __init__(self, ctx): self.ctx = ctx

    def draft(self, cid):
        row = self.ctx.register["rows"][cid]
        head = row[0].split("\n")
        title = head[0].replace(cid, "", 1).strip()
        tagline = head[1].strip().strip('"') if len(head) > 1 else ""
        behavior, metric, timing, events, reward, risk = row[2], row[3], row[4], row[5], row[6], row[7]
        full = " ".join(row)
        rec = {"schemaVersion": SCHEMA_VERSION, "id": cid, "title": title,
               "text": {"instruction": tagline, "reward": "Earn a 2x cash bonus on top of your payout."},
               "sourceRefs": [f"REGISTER:{cid}"]}
        # objective / modifier inference from the register wording
        if re.search(r"Damaged events", metric):
            m = re.search(r"equals (\d+)", metric)
            counts = {
                "guardAbsorb": False if re.search(r"Guard[- ]absorb\w* (hit )?(does|do) not count", events) else True,
                "sameStepUpgrade": "ignore_extra" if "Same-step" in events else "count_each",
                "postResolvePenalty": not re.search(r"Penalty damage after resolve does not count", events),
                "nonLiveDamage": "during Live" not in metric,
                "resetPerMinigame": bool(re.search(r"Reset at each minigame", events)),
            }
            rec["objective"] = {"capability": "metric.health_loss_events", "eventSource": "PlayerHealth.Damaged",
                                "comparator": "eq", "target": int(m.group(1)) if m else 0, "counts": counts}
            if "Over 5" in timing:
                rec["objective"]["earlyAward"] = False
                rec["objective"]["overTargetBehavior"] = "fail_minigame"
            rec["modifiers"] = []
            rec["modifierPolicy"] = None
        elif re.search(r"reduced by (\d+)%", behavior) or "Modifier" in metric:
            pct = int(re.search(r"reduced by (\d+)%", behavior).group(1))
            f = round(1 - pct / 100, 6)
            rec["objective"] = None
            rec["modifiers"] = [
                {"stat": "max_move_speed", "slot": "player.speedMultiplier", "factor": f, "basis": "value"},
                {"stat": "jump_height", "slot": "motor.jumpVelocityMultiplier", "factor": f, "basis": "velocity"}]
            rec["modifierPolicy"] = {"activation": "on_confirm" if "immediately upon confirming" in events else "unspecified",
                                     "stacking": "stack" if "stack" in risk else "no_stack",
                                     "removalExits": ["resolution"], "positiveBuffsAllowed": "do not count against" in events}
        else:
            rec["objective"] = None
            rec["modifiers"] = []
            rec["modifierPolicy"] = None
        rec["scope"] = {"kind": "minigame", "tracking": "live_start",
                        "confirmation": "intro_optional" if "confirming" in events else "auto_assigned",
                        "declineBehavior": "normal_play_normal_reward"}
        rec["evaluation"] = {"timing": "scope_end" if "scope end" in timing else "objective_result_boundary",
                             "requiresBaseSuccess": True,
                             "failure": "fail_minigame" if re.search(r"fail on any|fails at once", timing) else "forfeit_bonus_only"}
        rec["eligibility"] = {"excludedModes": [], "excludedObjectiveTypes": []}
        rec["reward"] = {"policy": "bonus_multiplier", "multiplier": 2.0, "basis": "base_gross_payout",
                         "preserveDebtAllocation": True, "singleTransaction": False, "interpretation": "2x_bonus_on_top",
                         "interpretationSource": "register cell 'R1 pending' + HCD note '2x cash reward'"}
        rec["support"] = {"authoring": "valid", "runtime": "not_integrated", "capabilityStatus": {}}
        return rec

    def revise(self, rec, findings):
        """Applies requirement-derived corrections at the exact field path of each blocking finding."""
        canon = canonical_record(self.ctx, rec["id"])
        out = copy.deepcopy(rec)
        applied = []
        for f in findings:
            path = f["field"]
            root = path.split(".")[0]
            target = root if root in ("text", "modifiers") else path
            if target in ("", None): continue
            if f["rule"] == "V-BATCH-DUP": continue
            if _path_exists(canon, target) or target == root:
                _set_path(out, target, copy.deepcopy(_get_path(canon, target)))
            else:
                _del_path(out, target)
            applied.append({"rule": f["rule"], "field": target})
        # structural fields derived from the capability follow whatever the objective/modifiers became
        out["support"] = copy.deepcopy(canon["support"]) if rec["support"] != canon["support"] and any(a["rule"] == "V-SUPPORT" for a in applied) else out["support"]
        return out, applied


class CommandGenerator(BuiltinGenerator):
    """Hook for an external model/command (see claude_cmd.py for the Claude CLI adapter)."""
    name = "external-command"

    def __init__(self, ctx, cmd): super().__init__(ctx); self.cmd = cmd

    def _call(self, payload):
        p = subprocess.run(self.cmd, input=json.dumps(payload), capture_output=True, text=True, shell=True, timeout=120)
        if p.returncode != 0: raise RuntimeError("generator command failed: " + p.stderr[-400:])
        return json.loads(p.stdout)

    def draft(self, cid):
        # Production generation starts from the reconciled requirements, never from the stale register draft.
        template = canonical_record(self.ctx, cid)
        template["text"] = {"instruction": "", "reward": ""}  # the model authors the copy; every other value is requirement-derived
        return self._call({"task": "draft", "id": cid, "requirements": {**self.ctx.req["contracts"][cid], "global": self.ctx.req["global"]},
                           "catalog": self.ctx.cat["capabilities"], "template": template,
                           "limits": {"maxInstructionChars": self.ctx.req["global"]["maxInstructionChars"]}})

    def revise(self, rec, findings):
        return self._call({"task": "revise", "record": rec, "findings": findings}), [{"rule": f["rule"], "field": f["field"]} for f in findings]


class ModelCritic:
    """Independent model review of copy (voice, truthfulness, incentives) through an external command.
    It is a separate execution from the generator. Findings are advisory input to the loop: the deterministic
    validator stays authoritative for every mechanical rule."""
    name = "external-command-critic"

    def __init__(self, ctx, cmd): self.ctx, self.cmd = ctx, cmd

    def facts(self, rec):
        g, c = self.ctx.req["global"], self.ctx.req["contracts"].get(rec.get("id"), {})
        cap = self.ctx.cat["capabilities"].get(c.get("capability"), {})
        return {"contract": c, "rewardRules": g["reward"], "failureRule": g["evaluation"], "excludedModes": g["mandatoryExcludedModes"],
                "capabilityCopyNote": cap.get("copy"), "allowedLore": g["allowedLoreTerms"], "maxInstructionChars": g["maxInstructionChars"]}

    def review(self, rec):
        p = subprocess.run(self.cmd, input=json.dumps({"task": "critique", "record": rec, "facts": self.facts(rec)}),
                           capture_output=True, text=True, shell=True, timeout=300)
        if p.returncode != 0: raise RuntimeError("critic command failed: " + p.stderr[-400:])
        j = json.loads(p.stdout)
        out = []
        for f in j.get("findings", []):
            sev = "block" if f.get("severity") == "block" else "info"
            out.append({"rule": "M-" + str(f.get("axis", "copy")).upper(), "severity": sev, "field": f.get("field") or "text",
                        "message": str(f.get("message", ""))[:600], "source": "model-critic"})
        return out, j.get("verdict")


def _get_path(o, p):
    for k in p.split("."):
        o = o[int(k)] if isinstance(o, list) else o[k]
    return o


def _path_exists(o, p):
    try: _get_path(o, p); return True
    except (KeyError, IndexError, TypeError, ValueError): return False


def _set_path(o, p, v):
    ks = p.split(".")
    for k in ks[:-1]:
        o = o[int(k)] if isinstance(o, list) else o.setdefault(k, {})
    last = ks[-1]
    if isinstance(o, list): o[int(last)] = v
    else: o[last] = v


def _del_path(o, p):
    ks = p.split(".")
    try:
        for k in ks[:-1]: o = o[int(k)] if isinstance(o, list) else o[k]
        if isinstance(o, dict): o.pop(ks[-1], None)
    except (KeyError, IndexError, TypeError): pass


# ----------------------------------------------------------------------------- validator (deterministic)
REQUIRED_TOP = ["schemaVersion", "id", "title", "text", "sourceRefs", "objective", "modifiers", "modifierPolicy", "scope",
                "evaluation", "eligibility", "reward", "support"]


def validate(rec, ctx):
    F = []
    V = lambda rule, field, msg, sev="block": F.append(finding(rule, sev, field, msg, "validator"))
    req, g, cat = ctx.req, ctx.req["global"], ctx.cat["capabilities"]
    for k in REQUIRED_TOP:
        if k not in rec: V("V-SCHEMA", k, f"missing required field '{k}'")
    for k in rec:
        if k not in REQUIRED_TOP and k != "provenance": V("V-SCHEMA", k, f"unknown field '{k}'")
    if rec.get("schemaVersion") != SCHEMA_VERSION: V("V-SCHEMA", "schemaVersion", f"expected {SCHEMA_VERSION}")
    cid = rec.get("id")
    c = req["contracts"].get(cid)
    if not (isinstance(cid, str) and re.fullmatch(r"CC-\d\d", cid)) or c is None:
        V("V-ID", "id", f"'{cid}' is not a stable requirement ID"); return F
    if rec.get("title") != c["title"]:
        V("V-TITLE", "title", f"title '{rec.get('title')}' != requirement title '{c['title']}' (HCD naming; register title is stale)")
    # grounding
    refs = rec.get("sourceRefs") or []
    if set(refs) != set(c["sourceRefs"]):
        V("V-SRCREF", "sourceRefs", f"sourceRefs {refs} must equal the grounded set {c['sourceRefs']}")
    for ph in c["groundingPhrases"]:
        if norm(ph) not in ctx.gdd_text: V("V-GROUND", "sourceRefs", f"GDD grounding phrase not found: '{ph}'")
    # objective / capability
    obj = rec.get("objective")
    if c["capability"].startswith("metric"):
        if not isinstance(obj, dict): V("V-CAP", "objective", "a metric Contract needs an objective block")
        else:
            capname = obj.get("capability")
            if capname not in cat: V("V-CAP", "objective.capability", f"unknown capability '{capname}'")
            elif capname != c["capability"]: V("V-CAP", "objective.capability", f"capability '{capname}' != required '{c['capability']}'")
            capdef = cat.get(capname)
            if capdef:
                src = obj.get("eventSource")
                if src in capdef.get("unsafeSources", {}): V("V-SRC", "objective.eventSource", f"unsafe source '{src}': {capdef['unsafeSources'][src]}")
                elif src not in capdef["eventSources"]: V("V-SRC", "objective.eventSource", f"source '{src}' not in catalog {capdef['eventSources']}")
                lo, hi = capdef["targetRange"]
                if obj.get("comparator") not in capdef["comparators"]: V("V-PARAM", "objective.comparator", "comparator not allowed")
                if not isinstance(obj.get("target"), int) or not lo <= obj["target"] <= hi:
                    V("V-PARAM", "objective.target", f"target {obj.get('target')} outside catalog range [{lo},{hi}]")
                elif obj["target"] != c["target"]: V("V-PARAM", "objective.target", f"target {obj['target']} != HCD target {c['target']}")
            counts = obj.get("counts") or {}
            for k, want in c["counts"].items():
                if counts.get(k) != want: V("V-COUNT", f"objective.counts.{k}", f"counts.{k}={counts.get(k)!r} but requirement says {want!r}")
            for k in counts:
                if k not in c["counts"]: V("V-COUNT", f"objective.counts.{k}", f"unknown counting rule '{k}'")
            if "earlyAward" in c:
                if obj.get("earlyAward") != c["earlyAward"]: V("V-COUNT", "objective.earlyAward", "an 'exactly N' Contract must not award early")
                if obj.get("overTargetBehavior") != c["overTargetBehavior"]:
                    V("V-EVAL", "objective.overTargetBehavior", f"over-target must be '{c['overTargetBehavior']}' (HCD-3: a failed Contract never fails the minigame)")
    elif obj is not None: V("V-CAP", "objective", "a modifier Contract must not carry a counter objective")
    # modifiers
    mods = rec.get("modifiers")
    want_mods = c["modifiers"]
    if not isinstance(mods, list) or len(mods) != len(want_mods): V("V-MOD", "modifiers", f"expected {len(want_mods)} modifier(s)")
    else:
        for i, (m, w) in enumerate(zip(mods, want_mods)):
            statdef = cat.get(c["capability"], {}).get("stats", {}).get(w["stat"], {})
            forb = cat.get(c["capability"], {}).get("forbiddenSlots", {})
            if m.get("stat") != w["stat"]: V("V-MOD", f"modifiers.{i}.stat", f"stat must be {w['stat']}")
            if m.get("slot") in forb: V("V-MOD", f"modifiers.{i}.slot", f"forbidden slot '{m['slot']}': {forb[m['slot']]}")
            elif m.get("slot") != statdef.get("slot"): V("V-MOD", f"modifiers.{i}.slot", f"slot must be '{statdef.get('slot')}'")
            lo, hi = statdef.get("factorRange", [0, 1])
            f = m.get("factor")
            if not isinstance(f, (int, float)) or not lo <= f <= hi: V("V-PARAM", f"modifiers.{i}.factor", f"factor {f} outside [{lo},{hi}]")
            elif abs(f - w["factor"]) > 1e-9: V("V-PARAM", f"modifiers.{i}.factor", f"factor {f} != HCD factor {w['factor']}")
            if m.get("basis") != w["basis"]: V("V-MOD", f"modifiers.{i}.basis", f"basis must be '{w['basis']}' (a velocity cut is not a height cut)")
            if w["basis"] == "height":
                vf = m.get("velocityFactor")
                if not isinstance(vf, (int, float)) or abs(vf - math.sqrt(w["factor"])) > 1e-5:
                    V("V-MOD", f"modifiers.{i}.velocityFactor", f"jump launch velocity factor must be sqrt({w['factor']})={math.sqrt(w['factor']):.6f}, got {vf}")
    pol = rec.get("modifierPolicy")
    if want_mods:
        if not isinstance(pol, dict): V("V-MOD", "modifierPolicy", "modifier Contract needs a modifierPolicy")
        else:
            if pol.get("activation") != "on_confirm": V("V-MOD", "modifierPolicy.activation", "modifier must apply on confirm (before Live)")
            if pol.get("stacking") != "no_stack": V("V-MOD", "modifierPolicy.stacking", "one active Contract must not stack its penalty")
            missing = [e for e in g["modifierRemovalExits"] if e not in (pol.get("removalExits") or [])]
            if missing: V("V-MOD", "modifierPolicy.removalExits", f"modifier must be removed on every exit; missing {missing}")
            if pol.get("positiveBuffsAllowed") is not True: V("V-MOD", "modifierPolicy.positiveBuffsAllowed", "positive buffs must not invalidate completion")
    elif pol is not None: V("V-MOD", "modifierPolicy", "no modifiers, so no modifierPolicy")
    # scope / evaluation
    for k, want in g["scope"].items():
        if (rec.get("scope") or {}).get(k) != want: V("V-SCOPE", f"scope.{k}", f"scope.{k}={(rec.get('scope') or {}).get(k)!r}, required {want!r}")
    ev = rec.get("evaluation") or {}
    for k, want in g["evaluation"].items():
        if ev.get(k) != want:
            rule = "V-EVAL"
            V(rule, f"evaluation.{k}", f"evaluation.{k}={ev.get(k)!r}, required {want!r}" + (" (HCD-3: failure forfeits only the bonus)" if k == "failure" else ""))
    # eligibility (HCD-1, HCD-5)
    el = rec.get("eligibility") or {}
    for m in g["mandatoryExcludedModes"]:
        if m not in (el.get("excludedModes") or []): V("V-ELIG", "eligibility.excludedModes", f"must exclude mode '{m}' (HCD-5: no Contract in the Finale)")
    for t in c["excludedObjectiveTypes"]:
        if t not in (el.get("excludedObjectiveTypes") or []): V("V-ELIG", "eligibility.excludedObjectiveTypes", f"must exclude objective type '{t}' (HCD-1)")
    # reward
    rw, want = rec.get("reward") or {}, g["reward"]
    for k, w in want.items():
        if rw.get(k) != w: V("V-REWARD", f"reward.{k}", f"reward.{k}={rw.get(k)!r}, required {w!r}")
    txt = (rec.get("text") or {}).get("reward", "")
    if re.search(r"\b2x\b[^.]*\bbonus\b|on top of|\bextra\b|\+\s*2x|\b3x\b|triple", txt, re.I):
        V("V-REWARD-WORDING", "text", f"reward copy implies more than 2x TOTAL: '{txt}'")
    if not re.search(r"\b2x\b", txt) or not re.search(r"total|doubled|\b2x the (normal|usual|regular) payout", txt, re.I):
        V("V-REWARD-WORDING", "text", "reward copy must state 2x TOTAL (or 'doubled')")
    # support honesty
    sup = rec.get("support") or {}
    if sup.get("authoring") != "valid": V("V-SUPPORT", "support.authoring", "authoring support must be 'valid' for an accepted record")
    if sup.get("runtime") not in ("not_integrated", "integrated_untested"):
        V("V-SUPPORT", "support.runtime", "runtime support may not be claimed as tested/verified without runtime evidence")
    wantstat = {c["capability"]: cat[c["capability"]]["status"], "reward.total_multiplier": "planned"}
    if sup.get("capabilityStatus") != wantstat: V("V-SUPPORT", "support.capabilityStatus", f"capabilityStatus must mirror the catalog: {wantstat}")
    return F


def validate_batch(records):
    F = []
    seen_text, seen_sig = {}, {}
    for r in records:
        t = norm((r.get("text") or {}).get("instruction", ""))
        s = canon_json({k: r.get(k) for k in ("objective", "modifiers")})
        for table, key, label in ((seen_text, t, "instruction text"), (seen_sig, s, "objective/modifier signature")):
            if key in table: F.append(finding("V-BATCH-DUP", "block", "text", f"{r['id']} duplicates {table[key]} ({label})", "validator"))
            else: table[key] = r["id"]
    return F


# ----------------------------------------------------------------------------- critic (copy / voice / honesty)
def critic(rec, ctx):
    F = []
    C = lambda rule, sev, field, msg: F.append(finding(rule, sev, field, msg, "critic"))
    g = ctx.req["global"]
    t = rec.get("text") or {}
    ins, rwd = t.get("instruction", ""), t.get("reward", "")
    cid, c = rec.get("id"), ctx.req["contracts"].get(rec.get("id"), {})
    if len(ins) > g["maxInstructionChars"]: C("C-LENGTH", "block", "text", f"instruction is {len(ins)} chars (limit {g['maxInstructionChars']}); players read this at a glance in Intro")
    for term in g["unsupportedLoreTerms"]:
        if re.search(rf"\b{term}\b", ins + " " + rwd): C("C-LORE", "block", "text", f"unsupported lore term '{term}' (GDD names only Host, Investors, cameras, audience)")
    if re.search(r"\b(safe|easy|guarantee[sd]?|can't fail|no risk|risk-free|survivable)\b", ins + " " + rwd, re.I):
        C("C-GUARANTEE", "block", "text", "copy invents a guarantee (safe/easy/survivable); HCD permits CC-02 to be risky")
    if not re.search(r"normal|usual|regular", rwd, re.I):
        C("C-REWARD-FAIL", "block", "text", "reward copy must say what happens if the Contract is missed (paid normally); failure forfeits only the bonus")
    if rec.get("objective") is None and re.search(r"paid normally|paid as usual|pays? out as usual|pays? normally|regular amount|(still|also) (get|receive|keep) your (normal|usual|regular) pay", rwd, re.I):
        # CC-04/CC-05 have no separate objective: missing the Contract IS losing the minigame, which pays nothing and keeps the usual penalty.
        C("C-REWARD-LOSS", "block", "text", "this Contract has no separate objective: losing it is losing the minigame, so the copy must not promise normal pay on a miss; say the usual minigame penalty applies")
    cap = c.get("capability", "")
    if cap == "metric.hit_instances":
        if not re.search(r"guard", ins, re.I): C("C-RULE-GUARD", "block", "text", "CC-02 copy must say Guard-absorbed hits count; otherwise players misread the rule")
        if not re.search(rf"\b{c['target'] + 1}\b|{ORDINALS[c['target'] + 1]}|one more|another|too many|more than", ins, re.I): C("C-RULE-OVER", "block", "text", "CC-02 copy must say a hit past the target forfeits the bonus")
        if not re.search(r"exactly", ins, re.I): C("C-RULE-EXACT", "block", "text", "CC-02 copy must say 'exactly'")
        C("C-RISK-NOTE", "info", "text", "CC-02 may be unsurvivable from low Health/Guard states. HCD explicitly permits optional risk, so this is recorded, not rejected.")
    if cap == "metric.health_loss_events" and not re.search(r"guard", ins, re.I):
        C("C-RULE-GUARD", "block", "text", "CC-01 copy must say a Guard-absorbed hit does not break the Contract (counting rule is player-visible)")
    if cap == "modifier.stat_factor":
        if not (re.search(r"speed", ins, re.I) and re.search(r"jump", ins, re.I)): C("C-RULE-STATS", "block", "text", "CC-04 copy must name both affected stats")
        if not re.search(r"10\s*%|90\s*%", ins): C("C-RULE-PCT", "block", "text", "CC-04 copy must state the size of the reduction (10%)")
    if rec.get("title") != c.get("title"):
        C("C-REGISTER-CONFLICT", "info", "title", "register title/wording is stale vs authorization; requirements.json wins")
    return F


# ----------------------------------------------------------------------------- loop
def run_pipeline(ctx, gen, targets=None, max_rounds=None, model_critic=None):
    targets = targets or ctx.req["batchTargets"]
    max_rounds = ctx.req["maxRevisionRounds"] if max_rounds is None else max_rounds
    results = {}
    for cid in targets:
        rec = gen.draft(cid)
        history, status = [], "failed"
        for rnd in range(max_rounds + 1):
            vf, cf = validate(rec, ctx), critic(rec, ctx)
            mf, verdict = ([], None)
            # The model critic reviews only candidates that already pass the mechanical validator, so its findings concern copy.
            if model_critic is not None and not [f for f in vf if f["severity"] == "block"]:
                mf, verdict = model_critic.review(rec)
            blocking = [f for f in vf + cf + mf if f["severity"] == "block"]
            entry = {"round": rnd, "candidateSha256": rec_hash(rec), "candidate": copy.deepcopy(rec) if rnd == 0 else None,
                     "validatorFindings": vf, "criticFindings": cf, "modelCriticFindings": mf, "modelCriticVerdict": verdict,
                     "blocking": len(blocking)}
            history.append(entry)
            if not blocking: status = "accepted"; break
            if rnd == max_rounds: break
            rec, applied = gen.revise(rec, blocking)
            entry["revisionApplied"] = applied
        results[cid] = {"status": status, "record": rec, "history": history}
    accepted = [r["record"] for r in results.values() if r["status"] == "accepted"]
    batch = validate_batch(accepted)
    for f in batch:
        cid = f["message"].split()[0]
        results[cid]["status"] = "failed"
        results[cid]["history"][-1].setdefault("batchFindings", []).append(f)
    return results


def selftest_probes(ctx, base):
    """Negative probes mutated from an ACCEPTED record. Each must be rejected by the named rule."""
    def mut(fn, cid="CC-01"):
        r = copy.deepcopy(base[cid]); fn(r); return r
    probes = [
        ("finale-eligible record", "V-ELIG", mut(lambda r: r["eligibility"].update(excludedModes=[]))),
        ("unknown capability (CC-03 cannon touches)", "V-CAP", mut(lambda r: r["objective"].update(capability="metric.distinct_cannon_touches"))),
        ("raw Damaged event source for CC-02", "V-SRC", mut(lambda r: r["objective"].update(eventSource="PlayerHealth.Damaged"), "CC-02")),
        ("3x reward policy", "V-REWARD", mut(lambda r: r["reward"].update(multiplier=3.0))),
        ("reward copy '+2x bonus on top'", "V-REWARD-WORDING", mut(lambda r: r["text"].update(reward="Earn a 2x bonus on top of your payout."))),
        ("failure fails the minigame", "V-EVAL", mut(lambda r: r["evaluation"].update(failure="fail_minigame"))),
        ("runtime claimed verified", "V-SUPPORT", mut(lambda r: r["support"].update(runtime="verified"))),
        ("CC-04 writes speedMultiplier", "V-MOD", mut(lambda r: r["modifiers"][0].update(slot="player.speedMultiplier"), "CC-04")),
        ("CC-04 jump uses 0.9 velocity", "V-MOD", mut(lambda r: r["modifiers"][1].update(velocityFactor=0.9), "CC-04")),
        ("unknown field", "V-SCHEMA", mut(lambda r: r.update(bonusLevel=2))),
        ("unsupported lore (critic)", "C-LORE", mut(lambda r: r["text"].update(instruction="The Warden loves a spotless act."))),
        ("guarantee copy (critic)", "C-GUARANTEE", mut(lambda r: r["text"].update(instruction=r["text"]["instruction"] + " It's an easy win."), "CC-02")),
    ]
    out = []
    for name, rule, rec in probes:
        fs = validate(rec, ctx) + critic(rec, ctx)
        hit = [f for f in fs if f["rule"] == rule and f["severity"] == "block"]
        out.append({"probe": name, "expectedRule": rule, "rejected": bool(hit), "messages": [f["message"] for f in hit][:2]})
    dup = copy.deepcopy(base["CC-01"]); dup["id"] = "CC-02"
    bf = validate_batch([base["CC-01"], dup])
    out.append({"probe": "duplicate record in batch", "expectedRule": "V-BATCH-DUP", "rejected": bool(bf), "messages": [f["message"] for f in bf][:2]})
    return out


def main(argv=None):
    ap = argparse.ArgumentParser(description="Minigame Contract content pipeline")
    ap.add_argument("--out", default=str(ROOT / "output"), help="output directory (generated records + review log)")
    ap.add_argument("--gdd-full", default=None, help="optional flattened full GDD text; verified against the recorded sha256")
    ap.add_argument("--backend", choices=["builtin", "cmd"], default="builtin")
    ap.add_argument("--cmd", default=None, help="command for --backend cmd")
    ap.add_argument("--critic-cmd", default=None, help="command for an independent model critic (separate execution from the generator)")
    ap.add_argument("--fixture-critic", action="store_true", help="after the run, send a clearly labeled INVALID fixture to the model critic to show rejection")
    ap.add_argument("--targets", nargs="*", default=None)
    ap.add_argument("--max-rounds", type=int, default=None)
    a = ap.parse_args(argv)
    ctx = Context(gdd_full=a.gdd_full)
    gen = CommandGenerator(ctx, a.cmd) if a.backend == "cmd" else BuiltinGenerator(ctx)
    mcritic = ModelCritic(ctx, a.critic_cmd) if a.critic_cmd else None
    results = run_pipeline(ctx, gen, a.targets, a.max_rounds, mcritic)
    out = pathlib.Path(a.out); (out / "generated").mkdir(parents=True, exist_ok=True)
    ok = [cid for cid, r in results.items() if r["status"] == "accepted"]
    # A full batch needs the configured minimum; an explicit --targets run needs every requested target.
    need = ctx.req["minimumValidOutputs"] if not a.targets else len(results)
    for cid in ok:
        rec = copy.deepcopy(results[cid]["record"])
        rec["provenance"] = {"generator": gen.name, "pipelineVersion": "1.0.0", "requirementsVersion": ctx.req["requirementsVersion"],
                             "catalogVersion": ctx.cat["catalogVersion"], "requirementsSha256": ctx.hashes["requirements"],
                             "catalogSha256": ctx.hashes["capability_catalog"], "revisionRounds": len(results[cid]["history"]) - 1,
                             "generated": True}
        (out / "generated" / f"{cid}.json").write_text(json.dumps(rec, indent=2, ensure_ascii=False) + "\n", encoding="utf-8")
    # The negative probes mutate accepted CC-01/CC-02/CC-04 records, so they only run when all three are in this run.
    probe_base = {cid: results[cid]["record"] for cid in ok}
    probes = selftest_probes(ctx, probe_base) if len(ok) == len(results) and ok and {"CC-01", "CC-02", "CC-04"} <= set(probe_base) else []
    log = {"pipeline": "contractgen 1.0.0", "backend": gen.name, "startedUtc": datetime.datetime.now(datetime.timezone.utc).isoformat(timespec="seconds"),
           "sourceHashes": ctx.hashes, "gddFullTextChecked": ctx.gdd_full_checked, "codeSourceHashes": ctx.code_hashes, "modelCritic": mcritic.name if mcritic else None,
           "contracts": {cid: {"status": r["status"], "rounds": len(r["history"]) - 1, "history": r["history"]} for cid, r in results.items()},
           "negativeProbes": probes,
           "outcome": "PASS" if len(ok) >= need and len(ok) == len(results) else "FAIL"}
    if a.fixture_critic and mcritic and ok:
        # FIXTURE: hand-written invalid copy, NOT produced by any model. Shows the model critic rejects a bad candidate.
        fx = copy.deepcopy(results[ok[0]]["record"])
        fx["text"] = {"instruction": "Easy money: nothing can hurt you in this act, the Warden guarantees it.",
                      "reward": "Win and we pay you 3x on top of everything. You can't lose."}
        fmf, fverdict = mcritic.review(fx)
        log["invalidFixtureReview"] = {"label": "HAND-WRITTEN INVALID FIXTURE, not model-generated", "record": fx, "modelCriticVerdict": fverdict,
                                       "modelCriticFindings": fmf, "rejected": any(f["severity"] == "block" for f in fmf)}
    (out / "review_log.json").write_text(json.dumps(log, indent=2, ensure_ascii=False) + "\n", encoding="utf-8")
    print(f"backend={gen.name} accepted={len(ok)}/{len(results)} (need {need}) probes_rejected={sum(p['rejected'] for p in probes)}/{len(probes)}")
    for cid, r in results.items():
        print(f"  {cid}: {r['status']} after {len(r['history']) - 1} revision round(s); round-0 blocking findings={r['history'][0]['blocking']}")
    print("OUTCOME:", log["outcome"])
    return 0 if log["outcome"] == "PASS" and all(p["rejected"] for p in probes) else 1


if __name__ == "__main__":
    sys.exit(main())
