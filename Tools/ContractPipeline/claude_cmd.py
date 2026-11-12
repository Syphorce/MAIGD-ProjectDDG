"""Command adapter: routes contractgen's --backend cmd / --critic-cmd hooks to the authenticated Claude Code CLI.

Reads one JSON payload on stdin ({"task": "draft"|"revise"|"critique", ...}) and writes one JSON object on stdout.
Every call is a SEPARATE `claude -p` execution with no shared session, so the critic never sees the generator's
conversation, only the candidate record and the rules. Prompts, raw CLI output, model, cost and timing are saved
under $CG_TRANSCRIPT_DIR (one numbered file set per call) so the evidence is real and inspectable.

No API key is handled here: it uses whatever login the CLI already has (env CLAUDE_CODE_EXECPATH or `claude` on PATH).
"""
import hashlib, json, os, pathlib, re, shutil, subprocess, sys, time

MODEL = os.environ.get("CG_MODEL", "sonnet")
TIMEOUT = int(os.environ.get("CG_TIMEOUT", "240"))
DENY = "Bash,Edit,Write,Read,Glob,Grep,WebFetch,WebSearch,Task"

SYSTEM_GENERATOR = (
    "You are the copywriter/data-author step of a content pipeline for a Unity game, The Next Contestant: a dark game-show "
    "survival game. The in-fiction voice is a showy, slightly menacing Host who runs it for cameras, the audience and the "
    "Investors. Use only that lore (Host, cameras, audience, Investors, contestant). You cannot run tools. "
    "Reply with ONE JSON object only: no prose, no code fences.")
SYSTEM_CRITIC = (
    "You are an independent critic of Contract copy for a Unity game, The Next Contestant (dark game-show survival, a showy Host, "
    "cameras, audience, Investors). You did not write the candidate and you have no access to the author's reasoning. "
    "You review only: (1) VOICE - fits the Host/game-show tone, no off-lore invention; (2) TRUTHFULNESS - the player-visible text "
    "states exactly what the rules do, with no unstated or false mechanics; (3) INCENTIVES - the text does not mislead a player "
    "into a bad choice, hide a risk, or promise something the reward rules do not give. Mechanical/schema checks belong to a "
    "separate deterministic validator, so do not police JSON structure. Reply with ONE JSON object only: no prose, no code fences.")


def claude_exe():
    exe = os.environ.get("CLAUDE_CODE_EXECPATH") or shutil.which("claude")
    if not exe:
        raise SystemExit("Claude Code CLI not found (set CLAUDE_CODE_EXECPATH or put `claude` on PATH)")
    return exe


def run_model(system, prompt, tag):
    exe = claude_exe()
    cmd = [exe, "-p", "--model", MODEL, "--output-format", "json", "--max-turns", "1", "--disallowedTools", DENY,
           "--append-system-prompt", system]
    t0 = time.time()
    p = subprocess.run(cmd, input=prompt, capture_output=True, text=True, encoding="utf-8", timeout=TIMEOUT, cwd=os.environ.get("TEMP", "."))
    secs = round(time.time() - t0, 1)
    d = os.environ.get("CG_TRANSCRIPT_DIR")
    n = None
    if d:
        dd = pathlib.Path(d); dd.mkdir(parents=True, exist_ok=True)
        n = len(list(dd.glob("call*_prompt.txt"))) + 1
        (dd / f"call{n:02d}_prompt.txt").write_text(f"[system]\n{system}\n\n[user]\n{prompt}", encoding="utf-8")
        (dd / f"call{n:02d}_raw.json").write_text(p.stdout or "", encoding="utf-8")
    try:
        j = json.loads(p.stdout)
    except Exception:
        raise RuntimeError("CLI returned non-JSON: " + ((p.stdout or p.stderr) or "")[:300])
    if j.get("is_error"):
        raise RuntimeError("CLI error: " + str(j.get("result"))[:300])
    if d:
        meta = {"call": n, "task": tag, "model": MODEL, "seconds": secs, "costUsd": j.get("total_cost_usd"),
                "outputTokens": (j.get("usage") or {}).get("output_tokens"),
                "promptSha256": hashlib.sha256(prompt.encode()).hexdigest()}
        with open(pathlib.Path(d) / "calls.jsonl", "a", encoding="utf-8") as f:
            f.write(json.dumps(meta) + "\n")
    return j.get("result", "") or ""


def extract_json(text):
    t = re.sub(r"^```[a-zA-Z]*\s*|\s*```\s*$", "", text.strip())
    try:
        return json.loads(t)
    except Exception:
        pass
    a, b = t.find("{"), t.rfind("}")
    if a >= 0 and b > a:
        return json.loads(t[a:b + 1])
    raise ValueError("no JSON object in model reply: " + text[:200])


def draft(p):
    prompt = (
        f"Author the Contract record {p['id']} for the game.\n\n"
        "A Contract is an optional per-minigame challenge the player accepts or declines in the Intro. Winning the minigame AND the "
        "Contract pays 2x the TOTAL ordinary payout; missing the Contract just forfeits the bonus (normal pay). The Contract never "
        "fails the minigame.\n\n"
        "REQUIREMENTS (authoritative; do not contradict):\n" + json.dumps(p["requirements"], indent=1) + "\n\n"
        "CAPABILITY CATALOG (what the game supports; use only these capabilities, event sources and slots):\n" + json.dumps(p["catalog"], indent=1)[:9000] + "\n\n"
        "TEMPLATE (structure and values already derived from the requirements; keep every non-text value exactly as given):\n" + json.dumps(p["template"], indent=1) + "\n\n"
        f"YOUR JOB: return the complete record as JSON, identical in structure to the template, with `text.instruction` and `text.reward` "
        f"written by you. Rules for the copy: instruction at most {p['limits']['maxInstructionChars']} characters; state the rule exactly "
        "as the requirements and catalog `copy` notes describe it (including Guard handling where it matters and what a sixth hit does for "
        "CC-02); reward text must say the payout is doubled in TOTAL (2x total, never 'on top of') and that a missed Contract is paid "
        "normally; second person, punchy Host voice; no invented guarantees ('safe', 'easy'); no lore beyond Host, cameras, audience, "
        "Investors, contestant.")
    return extract_json(run_model(SYSTEM_GENERATOR, prompt, "draft"))


def revise(p):
    prompt = (
        "Revise this Contract record. A deterministic validator and an independent critic returned the BLOCKING findings below. "
        "Fix every one, change nothing else, and keep every non-text value exactly as it is unless a finding names it.\n\n"
        "RECORD:\n" + json.dumps(p["record"], indent=1) + "\n\nBLOCKING FINDINGS:\n" + json.dumps(p["findings"], indent=1) +
        "\n\nReturn the complete corrected record as ONE JSON object.")
    return extract_json(run_model(SYSTEM_GENERATOR, prompt, "revise"))


def critique(p):
    prompt = (
        "Review this Contract candidate's player-facing copy.\n\n"
        "WHAT THE RULES ACTUALLY DO (ground truth):\n" + json.dumps(p["facts"], indent=1) + "\n\n"
        "CANDIDATE:\n" + json.dumps(p["record"]["text"], indent=1) + " (title: " + p["record"].get("title", "") + ")\n\n"
        "Severity: use \"block\" only when the copy states or implies something false, hides a rule or risk the player needs, promises "
        "something the rules do not give, or breaks the Host/game-show voice or lore. Use \"info\" for taste. If the copy is fine, "
        "return no block findings.\n"
        "Return exactly: {\"verdict\": \"accept\"|\"revise\", \"findings\": [{\"axis\": \"voice\"|\"truthfulness\"|\"incentives\", "
        "\"severity\": \"block\"|\"info\", \"field\": \"text\", \"message\": \"...\"}]}")
    return extract_json(run_model(SYSTEM_CRITIC, prompt, "critique"))


def main():
    p = json.load(sys.stdin)
    out = {"draft": draft, "revise": revise, "critique": critique}[p["task"]](p)
    sys.stdout.write(json.dumps(out))


if __name__ == "__main__":
    main()
