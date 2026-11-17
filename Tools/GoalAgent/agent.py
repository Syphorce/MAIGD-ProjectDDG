#!/usr/bin/env python3
"""Goal-oriented coding agent (MAIGD Assignment #5) for The Next Contestant / Death Debt.

Loop: READ the GDD text and the profile's requirement records (each record cites a GDD passage that must be found)
-> SCAN the capstone code bodies and implementation evidence -> CLASSIFY every requirement
(verified | unverified | partial | missing | blocked | out-of-scope) -> GATE on prerequisites and authorization
-> SCORE the eligible gaps with a transparent weighted formula -> WRITE a focused change through a model writer
(Claude Code CLI, headless, all tools disabled) -> VALIDATE (offline compile / frozen tests / static integration
contract) -> RESCAN after every write and every repair -> bounded repairs, roll back the feature's own files if it
cannot be verified -> STOP when the run goal is met, or report blocked / no progress / budget / wall time.
Every decision is appended to <run>/events.jsonl; state is checkpointed in <run>/state.json (--resume).

Profiles: the default profile is this folder (the 2026-11-06 Minigame Contract run, kept unchanged in behaviour).
`--profile course` uses profiles/course/ (HCD Level Design #1 obstacle course, added 2026-11-15).

Host dependencies: Python 3 standard library, the `dotnet` SDK (compiles pure-C# code and frozen acceptance
harnesses outside Unity; compiles Unity runtime code against the Editor's own DLLs) and the Claude Code CLI
(env CLAUDE_CODE_EXECPATH, or `claude` on PATH) as the code-writing model. The agent never opens the Unity Editor;
Editor/Play Mode checks are supplied as external evidence files and verified by hash.

Usage: python -I Tools/GoalAgent/agent.py [--profile course] [--repo-root CAPSTONE] [--inputs-root DIR]
                                           [--dry-run] [--resume RUN_DIR] [--logs-root DIR]

Version history: 2.0 (2026-11-15 19:25, the generation run) -> 2.1 (2026-11-15 ~20:30): strict external-evidence receipts
(`verify_receipt`), explicit --repo-root / --inputs-root, `{inputs}` path tokens. Generation logic and scoring unchanged.
"""
import argparse, datetime, difflib, hashlib, json, math, os, pathlib, re, shutil, subprocess, sys, time

AGENT_VERSION = "goal-agent 2.1"
ROOT = pathlib.Path(__file__).resolve().parent
REPO = ROOT.parent.parent   # default: agent installed at <capstone>/Tools/GoalAgent; override with --repo-root
INPUTS = None               # package/author evidence inputs root; replaces "{inputs}" in profile paths
PROFILE = ROOT          # set by load_profile()
CFG, FEAT = {}, {}
SOURCES = {}            # name -> {"path", "sha256", "lines"}


def resolve(p):
    """Resolves a profile path: "{inputs}/..." -> under --inputs-root (or config inputsRoot); absolute paths unchanged."""
    p = str(p)
    if "{inputs}" in p:
        if INPUTS is None: raise SystemExit("profile path uses {inputs} but no --inputs-root was given and config has no inputsRoot: " + p)
        p = p.replace("{inputs}", str(INPUTS))
    return pathlib.Path(p)


def check_repo(repo):
    """The capstone must be a Unity project containing the Death Debt assets; otherwise refuse (never guess)."""
    if not ((repo / "Assets" / "DeathDebt").is_dir() and (repo / "ProjectSettings" / "ProjectVersion.txt").is_file()):
        raise SystemExit(f"not a Death Debt Unity project: {repo} (pass --repo-root <capstone folder that contains Assets/ and ProjectSettings/>)")


def sha(b): return hashlib.sha256(b).hexdigest()
def sha_file(p): return sha(pathlib.Path(p).read_bytes()) if pathlib.Path(p).exists() else "MISSING"
def now(): return datetime.datetime.now(datetime.timezone.utc).isoformat(timespec="seconds")


def load_profile(name):
    global PROFILE, CFG, FEAT
    PROFILE = ROOT if not name else ROOT / "profiles" / name
    CFG = json.loads((PROFILE / "config.json").read_text(encoding="utf-8"))
    FEAT = json.loads((PROFILE / "features.json").read_text(encoding="utf-8"))
    for f in FEAT["features"]:                       # legacy (Contracts) records -> generic fields
        if f.get("kind") == "core": f["kind"] = "logic"
        f.setdefault("ownedPrefix", FEAT.get("common", {}).get("ownedPrefix"))
        f.setdefault("authorized", True)
        f.setdefault("prerequisites", [])


class Log:
    def __init__(self, run_dir):
        self.dir = run_dir; run_dir.mkdir(parents=True, exist_ok=True)
        for d in ("diffs", "snapshots", "writer"): (run_dir / d).mkdir(exist_ok=True)
        self.f = open(run_dir / "events.jsonl", "a", encoding="utf-8")

    def ev(self, kind, **data):
        rec = {"ts": now(), "event": kind, **data}
        self.f.write(json.dumps(rec, ensure_ascii=False) + "\n"); self.f.flush()
        short = {k: v for k, v in data.items() if isinstance(v, (str, int, float, bool)) and len(str(v)) < 160}
        print(f"[{kind}] {short}", flush=True)


# ------------------------------------------------------------------ 1. read the GDD and requirement sources
def read_sources(log):
    """Loads every configured source document (GDD export, approved order). Missing source = explicit gap."""
    for name, s in CFG.get("sources", {}).items():
        p = resolve(s["path"])
        if not p.exists():
            SOURCES[name] = None; log.ev("source_missing", source=name, path=str(p)); continue
        text = p.read_text(encoding="utf-8", errors="replace")
        SOURCES[name] = {"path": str(p), "sha256": sha(p.read_bytes()), "lines": text.splitlines()}
        log.ev("source_read", source=name, path=str(p), sha256=SOURCES[name]["sha256"], lines=len(SOURCES[name]["lines"]),
               origin=s.get("origin", ""))


def trace(f):
    """Finds each cited passage in its source. Returns (passages, problems). A requirement whose citation cannot be
    found is not traceable and is reported blocked rather than guessed."""
    out, problems = [], []
    for ref in f.get("sourceRefs", []):
        src = SOURCES.get(ref["source"])
        if not src: problems.append(f"source {ref['source']} not available"); continue
        idx = next((i for i, l in enumerate(src["lines"]) if ref["anchor"] in l), None)
        if idx is None: problems.append(f"anchor not found in {ref['source']}: {ref['anchor'][:60]}"); continue
        section = ""
        pat = CFG["sources"][ref["source"]].get("sectionPattern")
        if pat:
            for j in range(idx, -1, -1):
                if re.search(pat, src["lines"][j]): section = src["lines"][j].strip()[:120]; break
        text = src["lines"][idx].strip()
        out.append({"source": ref["source"], "line": idx + 1, "section": section, "sha256": sha(text.encode()), "text": text})
    return out, problems


def requirement_coverage(log):
    """Extraction pass: lists the normative statements (must/should/shall) in the configured GDD region and reports
    which ones the profile's requirement records cite. Uncited statements are listed, not silently dropped."""
    cov = CFG.get("coverage")
    if not cov or not SOURCES.get(cov["source"]): return
    lines = SOURCES[cov["source"]]["lines"]
    start = next((i for i, l in enumerate(lines) if cov["startAnchor"] in l), None)
    if start is None: log.ev("coverage", ok=False, reason="start anchor not found"); return
    cited = {r["anchor"] for f in FEAT["features"] for r in f.get("sourceRefs", []) if r["source"] == cov["source"]}
    stmts = []
    for i in range(start, len(lines)):
        l = lines[i].strip()
        if re.search(r"\b(must|should|shall)\b", l, re.I) and len(l) > 30:
            stmts.append({"line": i + 1, "cited": any(a in l for a in cited), "text": l[:200]})
    log.ev("coverage", ok=True, region=cov["startAnchor"], statements=len(stmts), cited=sum(s["cited"] for s in stmts),
           uncited=[s for s in stmts if not s["cited"]][:60], note=cov.get("note", ""))


# ------------------------------------------------------------------ frozen inputs
def check_frozen(log):
    fz = PROFILE / "acceptance" / "FROZEN.json"
    if not fz.exists(): log.ev("frozen_check", ok=True, files=0, note="profile has no frozen files"); return
    frozen = json.loads(fz.read_text(encoding="utf-8"))
    bad = []
    for name, want in frozen["sha256"].items():
        got = sha_file(PROFILE / "acceptance" / name)
        if got != want: bad.append({"file": name, "expected": want, "actual": got})
    log.ev("frozen_check", ok=not bad, files=len(frozen["sha256"]), mismatches=bad)
    if bad: raise SystemExit("FROZEN ACCEPTANCE FILE CHANGED - agent refuses to run (criteria must not be weakened): " + json.dumps(bad))


# ------------------------------------------------------------------ 2. scan the codebase
def scan_corpus():
    """Code bodies the agent reads: every .cs file under the profile's scan paths (no caches, binaries or Library)."""
    files = []
    for rel in CFG.get("scanPaths", [FEAT.get("common", {}).get("ownedPrefix", "")]):
        base = REPO / rel
        if base.exists(): files += [p for p in base.rglob("*.cs") if not any(x in p.parts for x in ("bin", "obj", "Library"))]
    return sorted(set(files))


def owned_files(f):
    d = REPO / f["ownedPrefix"]
    return sorted(d.rglob("*.cs")) if d.exists() else []


def owned_hash(f):
    h = hashlib.sha256()
    for p in owned_files(f): h.update(p.name.encode()); h.update(p.read_bytes())
    return h.hexdigest()


def corpus_hash():
    h = hashlib.sha256()
    for p in scan_corpus(): h.update(str(p).encode()); h.update(p.read_bytes())
    return h.hexdigest()


def symbols_present(symbols, corpus_text):
    return {s: bool(re.search(rf"\b(class|enum|struct|interface)\s+{s}\b|\b{s}\s*\(", corpus_text)) for s in symbols}


_check_cache = {}


def run_cmd(cmd, timeout):
    t0 = time.time()
    try:
        p = subprocess.run(cmd, capture_output=True, text=True, timeout=timeout)
        out, rc = (p.stdout or "") + "\n" + (p.stderr or ""), p.returncode
    except subprocess.TimeoutExpired:
        out, rc = "TIMEOUT after %ss (a timeout is never PASS)" % timeout, -1
    return out, rc, round(time.time() - t0, 1)


def check_logic(f, log):
    """Pure-C# feature: compile with the frozen harness and run its frozen acceptance tests (dotnet, no Unity)."""
    acc = PROFILE / "acceptance" / f["acceptance"]
    key = (f["id"], corpus_hash(), sha_file(acc))
    if key in _check_cache: return _check_cache[key]
    expected = len(re.findall(r"public static void T_", acc.read_text(encoding="utf-8")))
    art = pathlib.Path(CFG["logsRoot"]) / "artifacts"
    d = CFG["dotnet"]
    cmd = ["dotnet", "run", "--project", str(PROFILE / d["project"]), "--artifacts-path", str(art), f"-p:AccFiles={acc}",
           f"-p:RepoAssets={REPO / 'Assets' / 'DeathDebt'}", f"-p:RepoCore={REPO / 'Assets' / 'DeathDebt' / 'Scripts' / 'Core'}", "--nologo", "-v", "q"]
    out, rc, secs = run_cmd(cmd, d["timeoutSec"])
    results = re.findall(r"^RESULT (\S+) (\S+) (PASS|FAIL)(?: (.*))?$", out, re.M)
    passed = sum(1 for r in results if r[2] == "PASS"); failed = [f"{r[1]}: {r[3]}" for r in results if r[2] == "FAIL"]
    errors = sorted(set(re.findall(r"error CS\d+: [^\r\n\[]+", out)))[:12]
    res = {"compiled": bool(results) or rc == 0, "rc": rc, "passed": passed, "failed": failed, "expectedTests": expected,
           "compileErrors": errors, "seconds": secs, "tail": out[-2500:]}
    res["verified"] = rc == 0 and passed == expected and not failed
    log.ev("check", feature=f["id"], checkKind="logic", compiled=res["compiled"], passed=passed, expected=expected, failed=len(failed),
           compileErrors=len(errors), seconds=secs)
    _check_cache[key] = res
    return res


def check_unity_code(f, log):
    """Unity runtime feature: offline compile of the whole kit against Unity's own DLLs, plus a static integration
    contract read from the code bodies (required calls into the verified logic, forbidden placeholders).
    Runtime behaviour is NOT proven here; that is the separate Play Mode evidence requirement."""
    key = (f["id"], corpus_hash())
    if key in _check_cache: return _check_cache[key]
    uc = CFG["unityCompile"]
    art = pathlib.Path(CFG["logsRoot"]) / "artifacts_unity"
    cmd = ["dotnet", "build", str(PROFILE / uc["project"]), "--artifacts-path", str(art), "--nologo", "-v", "q", f"-p:Repo={REPO}"]
    if uc.get("unityManaged"): cmd.append(f"-p:UnityManaged={uc['unityManaged']}")
    out, rc, secs = run_cmd(cmd, uc["timeoutSec"])
    errors = sorted(set(re.findall(r"error CS\d+: [^\r\n\[]+", out)))[:12]
    body = "\n".join(p.read_text(encoding="utf-8", errors="replace") for p in owned_files(f))
    missing = [p for p in f.get("requiredPatterns", []) if not re.search(p, body)]
    forbidden = [p for p in f.get("forbiddenPatterns", []) if re.search(p, body)]
    res = {"compiled": rc == 0 and not errors, "rc": rc, "compileErrors": errors, "contractMissing": missing,
           "contractForbidden": forbidden, "seconds": secs, "tail": out[-2000:], "passed": 0, "failed": [], "expectedTests": 0}
    res["verified"] = res["compiled"] and not missing and not forbidden
    log.ev("check", feature=f["id"], checkKind="unity-code", compiled=res["compiled"], compileErrors=len(errors),
           contractMissing=len(missing), contractForbidden=len(forbidden), seconds=secs)
    _check_cache[key] = res
    return res


def check(f, log):
    return check_logic(f, log) if f["kind"] == "logic" else check_unity_code(f, log)


def evidence_status(f):
    """Existing (hand-built) requirement: verified only if prior test evidence names the required passing tests AND
    the source files are byte-identical to the version that evidence was produced for (manifest hash)."""
    ev = f["evidence"]; notes = []
    xml = resolve(ev["testResultsXml"])
    if not xml.exists(): return False, ["evidence file missing: " + str(xml)]
    txt = xml.read_text(encoding="utf-8", errors="replace")
    for t in ev["mustPass"]:
        if not re.search(rf'<test-case [^>]*name="{re.escape(t)}"[^>]*result="Passed"', txt): notes.append("no passing result for " + t)
    mp = resolve(ev["sourceManifest"])
    man = mp.read_text(encoding="utf-8", errors="replace") if mp.exists() else ""
    if not man: notes.append("source manifest missing: " + str(mp))
    for rel in ev["sourceFiles"]:
        m = re.search(r"^([0-9a-f]{64}) \*\.?/?" + re.escape(rel) + r"\s*$", man, re.M)
        cur = sha_file(REPO / rel)
        if not m: notes.append("no manifest hash for " + rel)
        elif m.group(1) != cur: notes.append(f"source changed since evidence: {rel}")
    return not notes, notes


def verify_receipt(receipt_path, requirement_id, required_sources, scene_rel, repo):
    """Strict check of an externally supplied Unity evidence receipt (v2.1). What is required comes from the caller
    (trusted profile configuration), never from the entries the receipt chooses to list:
      - the receipt file exists and is a JSON object;
      - "requirement" equals requirement_id and "result" is exactly "PASS";
      - "sourceSha256" is a non-empty map that covers EVERY path in required_sources, and each hash equals the current
        bytes of that file in the capstone (a changed or missing source -> not verified);
      - "scene" equals scene_rel and "sceneSha256" equals the current bytes of that scene.
    Returns (ok, reason). A PASS here means "Engineering-supplied runtime evidence matches these exact bytes"; it is not
    independent runtime QA."""
    p = pathlib.Path(receipt_path)
    if not required_sources: return False, "profile defines no generated sources for this requirement (refusing to verify)"
    if not scene_rel: return False, "profile defines no externalScene for this requirement (refusing to verify)"
    if not p.is_file(): return False, f"no external Unity evidence receipt at {p} (needs the Unity Editor owner: scene wiring + Play Mode run)"
    try: j = json.loads(p.read_text(encoding="utf-8"))
    except Exception as e: return False, f"receipt is not valid JSON: {type(e).__name__}: {str(e)[:120]}"
    if not isinstance(j, dict): return False, "receipt is not a JSON object"
    if j.get("requirement") != requirement_id: return False, f"receipt is for requirement {j.get('requirement')!r}, expected {requirement_id!r}"
    if j.get("result") != "PASS": return False, "receipt result is " + repr(j.get("result"))
    hashes = j.get("sourceSha256")
    if not isinstance(hashes, dict) or not hashes: return False, "receipt has no sourceSha256 map"
    missing = [rel for rel in required_sources if rel not in hashes]
    if missing: return False, "receipt does not cover required generated source(s): " + ", ".join(missing)
    for rel in required_sources:
        cur = sha_file(pathlib.Path(repo) / rel)
        if cur == "MISSING": return False, "required generated source is missing from the capstone: " + rel
        if hashes[rel] != cur: return False, "source changed since the receipt was produced: " + rel
    if j.get("scene") != scene_rel: return False, f"receipt scene {j.get('scene')!r} is not the configured scene {scene_rel!r}"
    cur_scene = sha_file(pathlib.Path(repo) / scene_rel)
    if cur_scene == "MISSING": return False, "configured scene is missing from the capstone: " + scene_rel
    if j.get("sceneSha256") != cur_scene: return False, "scene changed since the receipt was produced (or receipt has no sceneSha256): " + scene_rel
    return True, "externally supplied Engineering Unity evidence PASS for the current generated sources and scene (hash-checked; not independent QA)"


def required_generated_sources(f):
    """Every generated source file the external requirement depends on: owned files of all writable prerequisites,
    transitively. Derived from trusted profile configuration."""
    feats = {x["id"]: x for x in FEAT["features"]}; out, seen, stack = [], set(), list(f["prerequisites"])
    while stack:
        fid = stack.pop()
        if fid in seen: continue
        seen.add(fid); g = feats[fid]; stack += g["prerequisites"]
        if g["kind"] in ("logic", "unity-code"):
            files = owned_files(g)
            if not files: out.append(g["ownedPrefix"] + "<no generated file yet>")
            out += [p.relative_to(REPO).as_posix() for p in files]
    return sorted(set(out))


def external_status(f):
    p = resolve(f["externalEvidence"])
    if not p.is_absolute():
        p = PROFILE / p if (PROFILE / p).exists() else pathlib.Path(CFG["logsRoot"]) / p
    return verify_receipt(p, f["id"], required_generated_sources(f), f.get("externalScene"), REPO)


def scan(log, only_check=None):
    corpus = scan_corpus()
    corpus_text = "\n".join(p.read_text(encoding="utf-8", errors="replace") for p in corpus)
    feats, statuses = {f["id"]: f for f in FEAT["features"]}, {}
    for fid, f in feats.items():
        st = {"id": fid, "title": f["title"], "kind": f["kind"], "reason": ""}
        passages, problems = trace(f)
        st["trace"] = [{k: p[k] for k in ("source", "line", "section", "sha256")} for p in passages]
        if not f["authorized"]:
            st["status"] = "out-of-scope"; st["reason"] = f.get("scopeNote", "not authorized")
        elif problems:
            st["status"] = "blocked"; st["reason"] = "requirement not traceable: " + "; ".join(problems)
        elif f["kind"] == "blocked":
            st["status"] = "blocked"; st["reason"] = f.get("blockedReason", "blocked")
        elif f["kind"] == "existing":
            syms = symbols_present(f["expectedSymbols"], corpus_text); st["symbols"] = syms
            ok, notes = evidence_status(f)
            if not all(syms.values()): st["status"] = "missing"; st["reason"] = "expected code not found (not agent-writable)"
            elif ok: st["status"] = "verified"; st["reason"] = "code present; prior passing tests apply to these exact source bytes"
            else: st["status"] = "unverified"; st["reason"] = "; ".join(notes)
        elif f["kind"] == "unity-external":
            ok, why = external_status(f)
            st["status"] = "verified" if ok else "blocked"; st["reason"] = why
        else:
            syms = symbols_present(f["expectedSymbols"], corpus_text); st["symbols"] = syms
            if not any(syms.values()): st["status"] = "missing"; st["reason"] = "no expected symbol found in the scanned code"
            elif (only_check is None or fid in only_check) or any(k[0] == fid for k in _check_cache):
                chk = check(f, log)
                st["check"] = {k: chk.get(k) for k in ("compiled", "passed", "expectedTests", "failed", "compileErrors", "contractMissing", "contractForbidden")}
                st["status"] = "verified" if chk["verified"] else "partial"
                st["reason"] = "checks pass" if chk["verified"] else "checks not satisfied"
            else:
                st["status"] = "unverified"; st["reason"] = "symbols present, not yet checked"
        statuses[fid] = st
    for fid, f in feats.items():
        unmet = [p for p in f["prerequisites"] if statuses[p]["status"] != "verified"]
        statuses[fid]["unmetPrerequisites"] = unmet
    log.ev("scan", files=len(corpus), corpusSha256=sha(corpus_text.encode()), statuses={k: v["status"] for k, v in statuses.items()}, detail=statuses)
    return statuses


# ------------------------------------------------------------------ 3. priority scoring / selection
GAP = {"missing": 3, "partial": 2, "unverified": 1}


def score(f, st):
    feats = FEAT["features"]
    unlocks = sum(1 for g in feats if f["id"] in g["prerequisites"])
    gap = GAP.get(st["status"], 0)
    w = FEAT.get("scoring", {}).get("weights")
    if not w:   # legacy Contracts formula (2026-11-06), unchanged
        inputs = {"priority": 5 - f["hcdRank"], "unlocks": unlocks, "gap": gap, "effortHours": f["effortHours"]}
        return 10 * inputs["priority"] + 6 * unlocks + 4 * gap - f["effortHours"], inputs
    inputs = dict(f["scoreInputs"]); inputs.update({"unlocks": unlocks, "gap": gap})
    parts = {k: round(w[k] * inputs[k], 2) for k in w}
    return round(sum(parts.values()), 2), {"inputs": inputs, "weighted": parts}


def select(statuses, failed, log):
    cands, ineligible = [], []
    for f in FEAT["features"]:
        st = statuses[f["id"]]
        if st["status"] == "verified": continue
        s, detail = score(f, st) if (f.get("scoreInputs") or f.get("hcdRank")) else (None, {})
        why = None
        if st["status"] == "out-of-scope": why = "outside the authorized scope: " + st["reason"]
        elif st["status"] == "blocked": why = "blocked: " + st["reason"]
        elif f["kind"] not in ("logic", "unity-code"): why = f"kind {f['kind']} is not agent-writable"
        elif f["id"] in failed: why = "failed earlier (bounded repairs exhausted)"
        elif st["unmetPrerequisites"]: why = "dependency gate: prerequisites not verified " + str(st["unmetPrerequisites"])
        row = {"id": f["id"], "status": st["status"], "score": s, "detail": detail}
        if why: row["why"] = why; ineligible.append(row); continue
        cands.append(row)
    risk = lambda r: r["detail"].get("inputs", {}).get("changeRisk", 0)
    cands.sort(key=lambda c: (-c["score"], risk(c), c["id"]))
    rationale = "nothing eligible"
    if cands:
        rationale = "highest score among eligible gaps; ties -> lower change risk, then id"
        if len(cands) > 1: rationale += f"; {cands[0]['id']} {cands[0]['score']} vs next {cands[1]['id']} {cands[1]['score']}"
    log.ev("selection", candidates=cands, ineligible=ineligible, formula=FEAT.get("scoring", {}).get("formula"),
           chosen=cands[0]["id"] if cands else None, rationale=rationale)
    return cands[0]["id"] if cands else None


# ------------------------------------------------------------------ 4. code-writing step
FILE_RE = re.compile(r"=== FILE: (.+?) ===\r?\n(.*?)\r?\n=== END FILE ===", re.S)


def build_prompt(f, feedback):
    limit = CFG.get("contextCharLimit", 6000)
    passages, _ = trace(f)
    gdd = "\n".join(f"[{p['source']} line {p['line']}{' | ' + p['section'] if p['section'] else ''}]\n{p['text']}" for p in passages) or "(none)"
    ctx_files = f.get("contextFiles", CFG.get("contextFiles", []))
    ctx = "\n\n".join(f"--- {p} (existing, read-only context) ---\n" + (REPO / p).read_text(encoding="utf-8")[:limit] for p in ctx_files)
    for pre in f["prerequisites"]:
        pf = next(x for x in FEAT["features"] if x["id"] == pre)
        if pf["kind"] in ("logic", "unity-code"):
            for p in owned_files(pf): ctx += f"\n\n--- {p.relative_to(REPO).as_posix()} (verified prerequisite {pre}, read-only) ---\n" + p.read_text(encoding="utf-8")
    existing = "\n\n".join(f"--- {p.relative_to(REPO).as_posix()} (current content) ---\n" + p.read_text(encoding="utf-8") for p in owned_files(f)) or "(none yet)"
    common = FEAT.get("common", {})
    parts = [
        "You are the code-writing step of a goal-oriented coding agent for a Unity 6 game (The Next Contestant). You cannot run tools; answer with code files only.",
        f"FEATURE {f['id']}: {f['title']}",
        "GDD / APPROVED ORDER PASSAGES THIS FEATURE MUST SATISFY (verbatim):\n" + gdd,
        "COMMON RULES: " + f.get("language", common.get("language", "")), "NAMESPACE: " + f.get("namespace", common.get("namespace", "")),
        "SPEC:\n" + f["spec"]]
    if f["kind"] == "logic":
        parts.append("FROZEN ACCEPTANCE TESTS (must pass unchanged; never edit tests):\n" + (PROFILE / "acceptance" / f["acceptance"]).read_text(encoding="utf-8"))
    else:
        parts.append("VALIDATION: the file is compiled against the Unity 6 Editor DLLs together with the whole kit; the code must also match these "
                     "regular expressions: " + json.dumps(f.get("requiredPatterns", [])) + " and must NOT match: " + json.dumps(f.get("forbiddenPatterns", [])))
    parts += ["EXISTING CONTEXT:\n" + (ctx or "(none)"), "EXISTING FILES IN THE FEATURE FOLDER:\n" + existing]
    if feedback: parts.append("YOUR PREVIOUS ATTEMPT FAILED. Fix it without weakening the tests or the contract. Compiler/test output:\n" + feedback)
    own = f["ownedPrefix"]
    parts.append(f"OUTPUT FORMAT: for each file write exactly\n=== FILE: {own}<Name>.cs ===\n<complete file content>\n=== END FILE ===\nOnly paths under {own} are accepted. Return complete files (replacements for any existing file you change). No prose outside file blocks.")
    return "\n\n".join(parts)


def call_writer(prompt, log, call_no):
    exe = os.environ.get(CFG["claudeExeEnv"]) or shutil.which("claude")
    if not exe: raise SystemExit("Claude Code CLI not found (env CLAUDE_CODE_EXECPATH)")
    w = CFG["writer"]
    cmd = [exe, "-p", "--model", w["model"], "--output-format", "json", "--max-turns", str(w["maxTurns"]), "--disallowedTools", w["disallowedTools"]]
    t0 = time.time()
    (log.dir / "writer" / f"call{call_no:02d}_prompt.txt").write_text(prompt, encoding="utf-8")
    p = subprocess.run(cmd, input=prompt, capture_output=True, text=True, timeout=w["timeoutSec"], cwd=os.environ.get("TEMP", "."), encoding="utf-8")
    (log.dir / "writer" / f"call{call_no:02d}_raw.json").write_text(p.stdout or "", encoding="utf-8")
    try: j = json.loads(p.stdout)
    except Exception: raise RuntimeError("writer returned non-JSON: " + (p.stdout or p.stderr or "")[:300])
    text = j.get("result", "") or ""
    cost = j.get("total_cost_usd", 0.0) or 0.0
    u = j.get("usage") or {}
    log.ev("writer_call", call=call_no, seconds=round(time.time() - t0, 1), costUsd=cost, inputTokens=u.get("input_tokens"),
           outputTokens=u.get("output_tokens"), isError=j.get("is_error"), model=w["model"], promptSha256=sha(prompt.encode()))
    return text, cost


def apply_files(text, f, log, n):
    files = FILE_RE.findall(text)
    if not files: return None, "writer returned no file blocks"
    own, written = f["ownedPrefix"], []
    for path, _ in files:          # validate every path before writing anything
        path = path.strip().replace("\\", "/")
        if not path.startswith(own) or ".." in path or not path.endswith(".cs"):
            return None, f"rejected path outside the feature folder: {path}"
    for path, body in files:
        path = path.strip().replace("\\", "/")
        body = re.sub(r"^```[a-z]*\r?\n|\r?\n```\s*$", "", body.strip()) + "\n"
        dest = REPO / path; before = dest.read_text(encoding="utf-8") if dest.exists() else None
        dest.parent.mkdir(parents=True, exist_ok=True); dest.write_text(body, encoding="utf-8", newline="\n")
        diff = "".join(difflib.unified_diff((before or "").splitlines(True), body.splitlines(True), "a/" + path, "b/" + path))
        (log.dir / "diffs" / f"{f['id']}_w{n}_{pathlib.Path(path).name}.diff").write_text(diff, encoding="utf-8")
        written.append({"path": path, "created": before is None, "unchanged": before == body, "sha256": sha(body.encode()),
                        "addedLines": sum(1 for l in diff.splitlines() if l.startswith("+") and not l.startswith("+++")),
                        "removedLines": sum(1 for l in diff.splitlines() if l.startswith("-") and not l.startswith("---"))})
    log.ev("write", feature=f["id"], attempt=n, files=written)
    return written, None


# ------------------------------------------------------------------ rollback (feature folder only)
def snapshot(f, log):
    snap = {p.relative_to(REPO).as_posix(): p.read_text(encoding="utf-8") for p in owned_files(f)}
    (log.dir / "snapshots" / f"{f['id']}_before.json").write_text(json.dumps(snap), encoding="utf-8")
    return snap


def rollback(snap, log, f):
    for p in owned_files(f):
        rel = p.relative_to(REPO).as_posix()
        if rel not in snap: p.unlink()
    for rel, body in snap.items(): (REPO / rel).write_text(body, encoding="utf-8", newline="\n")
    log.ev("rollback", feature=f["id"], restoredFiles=len(snap), note="only files inside the feature folder; pre-existing work untouched")


# ------------------------------------------------------------------ 5. iteration loop
def goal_met(statuses):
    goal = CFG.get("goal")
    return bool(goal) and all(statuses[g]["status"] == "verified" for g in goal)


def main(argv=None):
    ap = argparse.ArgumentParser()
    ap.add_argument("--profile", default=None); ap.add_argument("--dry-run", action="store_true")
    ap.add_argument("--resume", default=None); ap.add_argument("--logs-root", default=None)
    ap.add_argument("--repo-root", default=None, help="capstone Unity project folder (default: two levels above this file)")
    ap.add_argument("--inputs-root", default=None, help="folder holding the profile's {inputs} files (GDD export, prior evidence, receipts)")
    a = ap.parse_args(argv)
    global REPO, INPUTS
    REPO = pathlib.Path(a.repo_root).resolve() if a.repo_root else REPO
    check_repo(REPO)
    load_profile(a.profile)
    if a.inputs_root or CFG.get("inputsRoot"): INPUTS = pathlib.Path(a.inputs_root or CFG["inputsRoot"]).resolve()
    if a.logs_root: CFG["logsRoot"] = a.logs_root
    run_dir = pathlib.Path(a.resume) if a.resume else pathlib.Path(CFG["logsRoot"]) / ("run_" + datetime.datetime.now(datetime.timezone.utc).strftime("%Y%m%dT%H%M%SZ"))
    log = Log(run_dir)
    state_path = run_dir / "state.json"
    state = json.loads(state_path.read_text()) if state_path.exists() else {"calls": 0, "cost": 0.0, "failed": [], "iterations": 0}
    t_start = time.time()
    log.ev("start", agent=AGENT_VERSION, profile=a.profile or "contracts (default)", repo=str(REPO), inputsRoot=str(INPUTS), agentFile=str(pathlib.Path(__file__).resolve()),
           dryRun=a.dry_run, resumed=bool(a.resume),
           sourceHashes={"agent.py": sha_file(__file__), "features.json": sha_file(PROFILE / "features.json"), "config.json": sha_file(PROFILE / "config.json"),
                         "frozen": sha_file(PROFILE / "acceptance" / "FROZEN.json")},
           limits=CFG["limits"], goal=CFG.get("goal"))
    read_sources(log); requirement_coverage(log); check_frozen(log)
    lim = CFG["limits"]; stop_reason = None
    while True:
        statuses = scan(log)
        if goal_met(statuses): stop_reason = "goal met: every goal requirement verified"; break
        fid = select(statuses, state["failed"], log)
        if fid is None: stop_reason = "no eligible work (remaining goal items blocked or gated)"; break
        if a.dry_run: stop_reason = "dry run (selection only)"; break
        if time.time() - t_start > lim["maxWallSeconds"]: stop_reason = "wall-time limit"; break
        if state["iterations"] >= lim.get("maxIterations", 99): stop_reason = "iteration cap"; break
        state["iterations"] += 1
        f = next(x for x in FEAT["features"] if x["id"] == fid)
        snap = snapshot(f, log); feedback = None; verified = False; last_hash = owned_hash(f)
        for attempt in range(lim["maxRepairsPerFeature"] + 1):
            if state["calls"] >= lim["maxWriterCalls"] or state["cost"] >= lim["maxCostUsd"]: stop_reason = "writer call/cost budget exhausted"; break
            state["calls"] += 1
            try: text, cost = call_writer(build_prompt(f, feedback), log, state["calls"])
            except Exception as e:
                log.ev("writer_error", feature=fid, error=str(e)[:300]); feedback = "writer error: " + str(e)[:300]; continue
            state["cost"] += cost
            written, err = apply_files(text, f, log, attempt)
            if err: log.ev("write_rejected", feature=fid, attempt=attempt, reason=err); feedback = err; continue
            if attempt > 0 and owned_hash(f) == last_hash:
                log.ev("no_progress", feature=fid, attempt=attempt, note="repair produced byte-identical files"); break
            last_hash = owned_hash(f)
            scan(log, only_check={fid})            # rescan after every write, including repairs
            chk = check(f, log)
            if chk["verified"]: verified = True; break
            feedback = ("compile errors:\n" + "\n".join(chk["compileErrors"]) if chk["compileErrors"] else "") + \
                       ("\nfailing tests:\n" + "\n".join(chk["failed"]) if chk.get("failed") else "") + \
                       ("\nmissing required patterns: " + json.dumps(chk.get("contractMissing")) if chk.get("contractMissing") else "") + \
                       ("\nforbidden patterns present: " + json.dumps(chk.get("contractForbidden")) if chk.get("contractForbidden") else "") + \
                       "\n\ntail:\n" + chk["tail"][-1800:]
            log.ev("repair_needed", feature=fid, attempt=attempt, failing=len(chk.get("failed") or []), compileErrors=len(chk["compileErrors"]))
        state_path.write_text(json.dumps(state), encoding="utf-8")
        if stop_reason:
            if not verified: rollback(snap, log, f)
            break
        if verified: log.ev("feature_verified", feature=fid, attempts=attempt + 1)
        else:
            rollback(snap, log, f); state["failed"].append(fid); log.ev("feature_failed", feature=fid, reason="bounded repairs exhausted or no progress; feature files rolled back")
        state_path.write_text(json.dumps(state), encoding="utf-8")
    final = scan(log)
    writable = [f["id"] for f in FEAT["features"] if f["kind"] in ("logic", "unity-code") and f["authorized"]]
    if goal_met(final): outcome = "GOAL_MET"
    elif CFG.get("goal") and all(final[g]["status"] == "verified" or next(x for x in FEAT["features"] if x["id"] == g)["kind"] == "unity-external" for g in CFG["goal"]):
        outcome = "GENERATED_AND_VALIDATED__UNITY_EVIDENCE_PENDING"
    elif not CFG.get("goal") and all(final[c]["status"] == "verified" for c in writable): outcome = "CORE_VERIFIED_UNITY_WIRING_BLOCKED"
    else: outcome = "INCOMPLETE"
    log.ev("finish", outcome=outcome, stopReason=stop_reason, statuses={k: v["status"] for k, v in final.items()}, writerCalls=state["calls"],
           costUsd=round(state["cost"], 4), wallSeconds=round(time.time() - t_start, 1), iterations=state["iterations"], failedFeatures=state["failed"],
           humanIntervention="not measured (the loop never asks for human input; any human action must be recorded outside the agent)")
    state_path.write_text(json.dumps(state), encoding="utf-8")
    (run_dir / "final_statuses.json").write_text(json.dumps(final, indent=1), encoding="utf-8")
    print("OUTCOME:", outcome, "|", stop_reason, {k: v["status"] for k, v in final.items()}, "calls=", state["calls"], "cost=", round(state["cost"], 3))
    return 0 if outcome in ("GOAL_MET", "CORE_VERIFIED_UNITY_WIRING_BLOCKED") else 1


if __name__ == "__main__":
    sys.exit(main())
