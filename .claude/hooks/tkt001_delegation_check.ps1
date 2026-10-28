# TKT-001 delegation check (Claude Code PreToolUse hook, matcher "Agent|Task").
# Blocks an agent delegation whose prompt has no valid TKT-001 declaration line.
# Policy: Docs/Governance/TKT-001_Technical_Knowledge_Transfer.md, Appendix A.
# Exit 0 = allow. Exit 2 = block; stderr is shown to the delegating agent.
# Exit 1 = hook error; Claude Code reports it and lets the call proceed (fail-open, visible).

$ErrorActionPreference = 'Stop'
[Console]::InputEncoding = [System.Text.Encoding]::UTF8
[Console]::OutputEncoding = [System.Text.Encoding]::UTF8

try {
    $payload = [Console]::In.ReadToEnd() | ConvertFrom-Json
} catch {
    [Console]::Error.WriteLine("TKT-001 hook: could not parse hook input; delegation NOT checked. $_")
    exit 1
}

if ($payload.tool_name -notin @('Agent', 'Task')) { exit 0 }

$prompt = [string]$payload.tool_input.prompt
if ([string]::IsNullOrWhiteSpace($prompt)) { exit 0 }

# One declaration line, optionally prefixed by list/quote/bold markup:
#   TKT-001: REQUIRED (Light|Standard|Full)
#   TKT-001: DEFERRED - <outstanding item>      (dash, en/em dash or colon)
#   TKT-001: N/A - <reason of at least 8 characters>
# En/em dashes built from code points: Windows PowerShell 5.1 misreads non-ASCII in BOM-less scripts.
$dashes = [string][char]0x2013 + [char]0x2014
$sep = '(?:\s*[-:' + $dashes + ']+\s*)'
$declaration = '(?im)^[\s>*\-]*\**TKT-001\**:\**\s*(?:(?<kind>REQUIRED)\s*\(\s*(?:Light|Standard|Full)\s*\)|(?<kind>DEFERRED|N/A)' + $sep + '\S.{7,})'
$match = [regex]::Match($prompt, $declaration)

$policyPath = 'Docs/Governance/TKT-001_Technical_Knowledge_Transfer.md'

if (-not $match.Success) {
    [Console]::Error.WriteLine(@"
TKT-001: delegation blocked. The agent prompt has no valid TKT-001 declaration line.
Add exactly one of these lines to the prompt (see $policyPath, Appendix A):
  TKT-001: REQUIRED (Light | Standard | Full)   + tell the agent to read $policyPath and return the six-question handoff
  TKT-001: DEFERRED - <emergency fix; outstanding item ID and owner>
  TKT-001: N/A - <reason the work is not substantive, e.g. read-only research>
"@)
    exit 2
}

# REQUIRED/DEFERRED delegations must point the subagent at the policy, since it does not inherit context.
if ($match.Groups['kind'].Value -ne 'N/A' -and $prompt.IndexOf('TKT-001_Technical_Knowledge_Transfer.md', [StringComparison]::OrdinalIgnoreCase) -lt 0) {
    [Console]::Error.WriteLine("TKT-001: delegation blocked. A $($match.Groups['kind'].Value.ToUpper()) delegation must tell the subagent to read $policyPath; subagents do not inherit conversation context.")
    exit 2
}

exit 0
