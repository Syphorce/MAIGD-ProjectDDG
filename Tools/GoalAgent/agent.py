#!/usr/bin/env python3
"""Goal-oriented coding agent for the Minigame Contract core (Assignment #5).

Loop: read requirements (features.json + frozen acceptance files) -> SCAN existing code (symbols + compile + frozen tests)
-> classify each feature missing | partial | verified | blocked -> gate on prerequisites -> SCORE eligible work -> WRITE a
focused change through a model writer (Claude Code CLI, headless) -> RESCAN after every write and every repair -> bounded
repairs -> roll back the feature's own files if it cannot be verified. Every decision is appended to events.jsonl.

Host dependencies: Python 3 standard library, `dotnet` SDK (compiles the pure-C# DeathDebt.Core + frozen acceptance
harness outside Unity) and the Claude Code CLI (env CLAUDE_CODE_EXECPATH) as the code-writing model. Unity Editor
checks are NOT available to this CLI agent; features that need them are reported `blocked`.

Usage: python -I Tools/GoalAgent/agent.py [--only F1,F3] [--dry-run] [--resume RUN_DIR] [--rollback-all RUN_DIR]
"""
import argparse, datetime, difflib, hashlib, json, os, pathlib, re, shutil, subprocess, sys, time

ROOT = pathlib.Path(__file__).resolve().parent
REPO = ROOT.parent.parent
CFG = json.loads((ROOT / "config.json").read_text(encoding="utf-8"))
FEAT = json.loads((ROOT / "features.json").read_text(encoding="utf-8"))
OWNED = FEAT["common"]["ownedPrefix"]
OWNED_DIR = REPO / OWNED


def sha(b): return hashlib.sha256(b).hexdigest()
def sha_file(p): return sha(pathlib.Path(p).read_bytes()) if pathlib.Path(p).exists() else "MISSING"
def now(): return datetime.datetime.now(datetime.timezone.utc).isoformat(timespec="seconds")


class Log:
    def __init__(self, run_dir):
        self.dir = run_dir; run_dir.mkdir(parents=True, exist_ok=True)
        (run_dir / "diffs").mkdir(exist_ok=True); (run_dir / "snapshots").mkdir(exist_ok=True); (run_dir / "writer").mkdir(exist_ok=True)
        self.f = open(run_dir / "events.jsonl", "a", encoding="utf-8")

    def ev(self, kind, **data):
        rec = {"ts": now(), "event": kind, **data}
        self.f.write(json.dumps(rec, ensure_ascii=False) + "\n"); self.f.flush()
        short = {k: v for k, v in data.items() if isinstance(v, (str, int, float, bool)) and len(str(v)) < 160}
        print(f"[{kind}] {short}")


# ------------------------------------------------------------------ frozen inputs
def check_frozen(log):
    frozen = json.loads((ROOT / "acceptance" / "FROZEN.json").read_text(encoding="utf-8"))
    bad = []
    for name, want in frozen["sha256"].items():
        got = sha_file(ROOT / "acceptance" / name)
        if got != want: bad.append({"file": name, "expected": want, "actual": got})
    log.ev("frozen_check", ok=not bad, files=len(frozen["sha256"]), mismatches=bad)
    if bad: raise SystemExit("FROZEN ACCEPTANCE FILE CHANGED - agent refuses to run (criteria must not be weakened): " + json.dumps(bad))


# ------------------------------------------------------------------ scan
def owned_files():
    return sorted(OWNED_DIR.rglob("*.cs")) if OWNED_DIR.exists() else []


def owned_hash():
    h = hashlib.sha256()
    for p in owned_files(): h.update(p.name.encode()); h.update(p.read_bytes())
    return h.hexdigest()


def symbols_present(symbols):
    src = "\n".join(p.read_text(encoding="utf-8", errors="replace") for p in owned_files())
    return {s: bool(re.search(rf"\b(class|enum|struct|interface)\s+{s}\b|\b{s}\s*\(", src)) for s in symbols}


_check_cache = {}


def run_acceptance(feat, log):
    acc = ROOT / "acceptance" / feat["acceptance"]
    key = (feat["id"], owned_hash(), sha_file(acc))
    if key in _check_cache: return _check_cache[key]
    expected = len(re.findall(r"public static void T_", acc.read_text(encoding="utf-8")))
    art = pathlib.Path(CFG["logsRoot"]) / "artifacts"
    cmd = ["dotnet", "run", "--project", str(ROOT / CFG["dotnet"]["project"]), "--artifacts-path", str(art),
           f"-p:AccFiles={acc}", "--nologo", "-v", "q"]
    t0 = time.time()
    try:
        p = subprocess.run(cmd, capture_output=True, text=True, timeout=CFG["dotnet"]["timeoutSec"])
        out, rc = (p.stdout or "") + "\n" + (p.stderr or ""), p.returncode
    except subprocess.TimeoutExpired as e:
        out, rc = "TIMEOUT after %ss (a timeout is never PASS)" % CFG["dotnet"]["timeoutSec"], -1
    results = re.findall(r"^RESULT (\S+) (\S+) (PASS|FAIL)(?: (.*))?$", out, re.M)
    passed = sum(1 for r in results if r[2] == "PASS"); failed = [f"{r[1]}: {r[3]}" for r in results if r[2] == "FAIL"]
    errors = sorted(set(re.findall(r"error CS\d+: [^\r\n\[]+", out)))[:12]
    res = {"compiled": bool(results) or (rc == 0), "rc": rc, "passed": passed, "failed": failed, "expectedTests": expected,
           "compileErrors": errors, "seconds": round(time.time() - t0, 1), "tail": out[-2500:]}
    res["verified"] = rc == 0 and passed == expected and not failed
    log.ev("check", feature=feat["id"], compiled=res["compiled"], passed=passed, expected=expected, failed=len(failed), compileErrors=len(errors), seconds=res["seconds"])
    _check_cache[key] = res
    return res


def scan(log, only_check=None):
    feats, statuses = {f["id"]: f for f in FEAT["features"]}, {}
    for fid, f in feats.items():
        st = {"id": fid, "title": f["title"], "reason": ""}
        if f["kind"] == "unity-external":
            ev = ROOT / f["externalEvidence"]
            st["status"] = "verified" if ev.exists() else "blocked"
            st["reason"] = "external Unity check file present" if ev.exists() else "needs Unity Editor/MCP compile + play check; no Editor access from the CLI agent"
        else:
            syms = symbols_present(f["expectedSymbols"])
            st["symbols"] = syms
            if not any(syms.values()): st["status"] = "missing"; st["reason"] = "no expected symbol found"
            elif (only_check is None or fid in only_check) or any(k[0] == fid and k[1] == owned_hash() for k in _check_cache):
                chk = run_acceptance(f, log)
                st["check"] = {k: chk[k] for k in ("compiled", "passed", "expectedTests", "failed", "compileErrors")}
                st["status"] = "verified" if chk["verified"] else "partial"
                st["reason"] = "frozen acceptance passes" if chk["verified"] else "acceptance not satisfied"
            else:
                st["status"] = "partial"; st["reason"] = "symbols present, not yet checked"
        statuses[fid] = st
    for fid, f in feats.items():
        unmet = [p for p in f["prerequisites"] if statuses[p]["status"] != "verified"]
        statuses[fid]["unmetPrerequisites"] = unmet
        if unmet and statuses[fid]["status"] != "verified": statuses[fid]["blockedBy"] = unmet
    log.ev("scan", statuses={k: v["status"] for k, v in statuses.items()}, detail=statuses)
    return statuses


# ------------------------------------------------------------------ scoring / selection
def score(f, st, feats):
    unlocks = sum(1 for g in feats if f["id"] in g["prerequisites"])
    gap = {"missing": 3, "partial": 2}.get(st["status"], 0)
    inputs = {"priority": 5 - f["hcdRank"], "unlocks": unlocks, "gap": gap, "effortHours": f["effortHours"]}
    return 10 * inputs["priority"] + 6 * unlocks + 4 * gap - f["effortHours"], inputs


def select(statuses, failed, log, only=None):
    feats = FEAT["features"]; cands, rejected = [], []
    for f in feats:
        st = statuses[f["id"]]
        why = None
        if only and f["id"] not in only: why = "not in --only"
        elif f["kind"] != "core": why = "kind " + f["kind"]
        elif f["id"] in failed: why = "failed earlier (bounded repairs exhausted)"
        elif st["status"] not in ("missing", "partial"): why = "status " + st["status"]
        elif st["unmetPrerequisites"]: why = "unmet prerequisites " + str(st["unmetPrerequisites"])
        if why: rejected.append({"id": f["id"], "why": why}); continue
        s, inp = score(f, st, feats)
        cands.append({"id": f["id"], "score": s, "inputs": inp, "hcdRank": f["hcdRank"]})
    cands.sort(key=lambda c: (-c["score"], c["hcdRank"], c["id"]))
    log.ev("selection", candidates=cands, ineligible=rejected, formula=FEAT["scoring"]["formula"],
           chosen=cands[0]["id"] if cands else None,
           rationale=("highest score among eligible; ties by lower HCD rank then id" if cands else "nothing eligible"))
    return cands[0]["id"] if cands else None


# ------------------------------------------------------------------ writer
FILE_RE = re.compile(r"=== FILE: (.+?) ===\r?\n(.*?)\r?\n=== END FILE ===", re.S)


def build_prompt(f, feedback):
    acc = (ROOT / "acceptance" / f["acceptance"]).read_text(encoding="utf-8")
    ctx = "\n\n".join(f"--- {p} (existing, read-only context) ---\n" + (REPO / p).read_text(encoding="utf-8")[:6000] for p in CFG["contextFiles"])
    existing = "\n\n".join(f"--- {p.relative_to(REPO).as_posix()} (current content) ---\n" + p.read_text(encoding="utf-8") for p in owned_files()) or "(none yet)"
    parts = [
        "You are the code-writing step of a goal-oriented coding agent for a Unity 6 game (The Next Contestant). You cannot run tools; answer with code files only.",
        f"FEATURE {f['id']}: {f['title']}", "COMMON RULES: " + FEAT["common"]["language"], "NAMESPACE: " + FEAT["common"]["namespace"],
        "SPEC:\n" + f["spec"], "FROZEN ACCEPTANCE TESTS (must pass unchanged; never edit tests):\n" + acc,
        "EXISTING CONTEXT:\n" + ctx, "EXISTING FILES IN THE FEATURE FOLDER:\n" + existing]
    if feedback: parts.append("YOUR PREVIOUS ATTEMPT FAILED. Fix it without weakening the tests. Compiler/test output:\n" + feedback)
    parts.append(f"OUTPUT FORMAT: for each file write exactly\n=== FILE: {OWNED}<Name>.cs ===\n<complete file content>\n=== END FILE ===\nOnly paths under {OWNED} are accepted. Return complete files (replacements for any existing file you change). No prose outside file blocks.")
    return "\n\n".join(parts)


def call_writer(prompt, log, call_no):
    exe = os.environ.get(CFG["claudeExeEnv"]) or shutil.which("claude")
    if not exe: raise SystemExit("Claude Code CLI not found (env CLAUDE_CODE_EXECPATH)")
    w = CFG["writer"]
    cmd = [exe, "-p", "--model", w["model"], "--output-format", "json", "--max-turns", str(w["maxTurns"]), "--disallowedTools", w["disallowedTools"]]
    t0 = time.time()
    p = subprocess.run(cmd, input=prompt, capture_output=True, text=True, timeout=w["timeoutSec"], cwd=os.environ.get("TEMP", "."))
    (log.dir / "writer" / f"call{call_no:02d}_prompt.txt").write_text(prompt, encoding="utf-8")
    (log.dir / "writer" / f"call{call_no:02d}_raw.json").write_text(p.stdout or "", encoding="utf-8")
    try: j = json.loads(p.stdout)
    except Exception: raise RuntimeError("writer returned non-JSON: " + (p.stdout or p.stderr)[:300])
    text = j.get("result", "") or ""
    cost = j.get("total_cost_usd", 0.0)
    log.ev("writer_call", call=call_no, seconds=round(time.time() - t0, 1), costUsd=cost, outputTokens=(j.get("usage") or {}).get("output_tokens"), isError=j.get("is_error"), model=w["model"], promptSha256=sha(prompt.encode()))
    return text, cost


def apply_files(text, fid, log, n):
    files = FILE_RE.findall(text)
    if not files: return None, "writer returned no file blocks"
    written = []
    for path, body in files:
        path = path.strip().replace("\\", "/")
        if not path.startswith(OWNED) or ".." in path or not path.endswith(".cs"):
            return None, f"rejected path outside the feature folder: {path}"
        body = re.sub(r"^```[a-z]*\r?\n|\r?\n```\s*$", "", body.strip()) + "\n"
        dest = REPO / path; before = dest.read_text(encoding="utf-8") if dest.exists() else None
        dest.parent.mkdir(parents=True, exist_ok=True); dest.write_text(body, encoding="utf-8", newline="\n")
        diff = "".join(difflib.unified_diff((before or "").splitlines(True), body.splitlines(True), "a/" + path, "b/" + path))
        (log.dir / "diffs" / f"{fid}_w{n}_{pathlib.Path(path).name}.diff").write_text(diff, encoding="utf-8")
        written.append({"path": path, "created": before is None, "sha256": sha(body.encode()), "addedLines": sum(1 for l in diff.splitlines() if l.startswith("+") and not l.startswith("+++")),
                        "removedLines": sum(1 for l in diff.splitlines() if l.startswith("-") and not l.startswith("---"))})
    log.ev("write", feature=fid, attempt=n, files=written)
    return written, None


# ------------------------------------------------------------------ rollback
def snapshot(fid, log):
    snap = {}
    for p in owned_files(): snap[p.relative_to(REPO).as_posix()] = p.read_text(encoding="utf-8")
    (log.dir / "snapshots" / f"{fid}_before.json").write_text(json.dumps(snap), encoding="utf-8")
    return snap


def rollback(snap, log, fid):
    for p in owned_files():
        rel = p.relative_to(REPO).as_posix()
        if rel not in snap: p.unlink()
    for rel, body in snap.items(): (REPO / rel).write_text(body, encoding="utf-8", newline="\n")
    log.ev("rollback", feature=fid, restoredFiles=len(snap), note="only files inside the feature folder; pre-existing work untouched")


# ------------------------------------------------------------------ main loop
def main(argv=None):
    ap = argparse.ArgumentParser()
    ap.add_argument("--only", default=None); ap.add_argument("--dry-run", action="store_true"); ap.add_argument("--resume", default=None)
    a = ap.parse_args(argv)
    only = set(a.only.split(",")) if a.only else None
    run_dir = pathlib.Path(a.resume) if a.resume else pathlib.Path(CFG["logsRoot"]) / ("run_" + datetime.datetime.now(datetime.timezone.utc).strftime("%Y%m%dT%H%M%SZ"))
    log = Log(run_dir)
    state_path = run_dir / "state.json"
    state = json.loads(state_path.read_text()) if state_path.exists() else {"calls": 0, "cost": 0.0, "failed": [], "attempts": {}}
    t_start = time.time()
    log.ev("start", agent="goal-agent 1.0", repo=str(REPO), dryRun=a.dry_run, resumed=bool(a.resume),
           sourceHashes={"features.json": sha_file(ROOT / "features.json"), "config.json": sha_file(ROOT / "config.json"),
                         "frozen": sha_file(ROOT / "acceptance" / "FROZEN.json"),
                         "generatedContracts": {p.name: sha_file(p) for p in sorted((ROOT.parent / "ContractPipeline" / "output" / "generated").glob("*.json"))},
                         "HealthModel.cs": sha_file(REPO / "Assets/DeathDebt/Scripts/Core/Health/HealthModel.cs")},
           limits=CFG["limits"], preexistingOwnedFiles=[p.name for p in owned_files()])
    check_frozen(log)
    lim = CFG["limits"]
    stop_reason = None
    while True:
        statuses = scan(log)
        fid = select(statuses, state["failed"], log, only)
        if fid is None: stop_reason = "no eligible work"; break
        if a.dry_run: stop_reason = "dry run (selection only)"; break
        if time.time() - t_start > lim["maxWallSeconds"]: stop_reason = "wall-time limit"; break
        f = next(x for x in FEAT["features"] if x["id"] == fid)
        snap = snapshot(fid, log); feedback = None; verified = False
        for attempt in range(lim["maxRepairsPerFeature"] + 1):
            if state["calls"] >= lim["maxWriterCalls"] or state["cost"] >= lim["maxCostUsd"]: stop_reason = "writer call/cost budget exhausted"; break
            state["calls"] += 1
            try: text, cost = call_writer(build_prompt(f, feedback), log, state["calls"])
            except Exception as e:
                log.ev("writer_error", feature=fid, error=str(e)[:300]); feedback = "writer error: " + str(e)[:300]; continue
            state["cost"] += cost
            written, err = apply_files(text, fid, log, attempt)
            if err: log.ev("write_rejected", feature=fid, attempt=attempt, reason=err); feedback = err; continue
            chk_statuses = scan(log, only_check={fid})  # rescan after every write
            chk = run_acceptance(f, log)
            if chk["verified"]: verified = True; break
            feedback = ("compile errors:\n" + "\n".join(chk["compileErrors"]) if chk["compileErrors"] else "") + "\nfailing tests:\n" + "\n".join(chk["failed"]) + "\n\ntail:\n" + chk["tail"][-1800:]
            log.ev("repair_needed", feature=fid, attempt=attempt, failing=len(chk["failed"]), compileErrors=len(chk["compileErrors"]))
        state_path.write_text(json.dumps(state), encoding="utf-8")
        if stop_reason:
            if not verified: rollback(snap, log, fid)
            break
        if verified: log.ev("feature_verified", feature=fid, attempts=attempt + 1)
        else:
            rollback(snap, log, fid); state["failed"].append(fid); log.ev("feature_failed", feature=fid, reason="bounded repairs exhausted; feature files rolled back")
        state_path.write_text(json.dumps(state), encoding="utf-8")
    final = scan(log)
    core = [f["id"] for f in FEAT["features"] if f["kind"] == "core"]
    ok = all(final[c]["status"] == "verified" for c in core)
    outcome = "CORE_VERIFIED_UNITY_WIRING_BLOCKED" if ok else "INCOMPLETE"
    log.ev("finish", outcome=outcome, stopReason=stop_reason, statuses={k: v["status"] for k, v in final.items()}, writerCalls=state["calls"],
           costUsd=round(state["cost"], 4), wallSeconds=round(time.time() - t_start, 1), failedFeatures=state["failed"], humanIntervention="none during this run")
    print("OUTCOME:", outcome, {k: v["status"] for k, v in final.items()}, "calls=", state["calls"], "cost=", round(state["cost"], 3))
    return 0 if ok else 1


if __name__ == "__main__":
    sys.exit(main())
