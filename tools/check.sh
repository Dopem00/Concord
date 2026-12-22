#!/usr/bin/env bash
# Build, tests and (optionally) the smoke runs, printing only what needs attention.
# Usage: tools/check.sh [--smoke WORKSPACE] [--mcp WORKSPACE]
#   build  - errors only, then "build ok (N warnings)"
#   tests  - FAIL lines and the count (Concord.Tests, then Concord.Desktop.Tests)
#   smoke  - every read-only command once; only crashes and changes against the last run (tools/smoke.sh)
#   mcp    - the MCP server over stdio; only problems (tools/mcp_smoke.py: per-command tools, tools/mcp_groups.py: the groups)
set -u
cd "$(dirname "$0")/.."
SMOKE="" MCP=""
while [ $# -gt 0 ]; do
  case "$1" in
    --smoke) SMOKE="$2"; shift 2 ;;
    --mcp) MCP="$2"; shift 2 ;;
    *) echo "usage: tools/check.sh [--smoke WORKSPACE] [--mcp WORKSPACE]"; exit 2 ;;
  esac
done

log=$(dotnet build Concord.sln -c Release -nologo -v q 2>&1); rc=$?
errors=$(printf '%s\n' "$log" | grep -E ': error ' | sort -u)
warnings=$(printf '%s\n' "$log" | grep -E ': warning ' | sort -u | wc -l)
if [ $rc -ne 0 ]; then
  printf '%s\n' "${errors:-$log}" | head -40
  echo "build FAILED"; exit 1
fi
echo "build ok ($warnings warnings)"

dotnet tests/Concord.Tests/bin/Release/net10.0/Concord.Tests.dll || exit 1
# the window host and bridge (Concord Desktop): its own runner, the test exe is also the fake concord.exe
tests/Concord.Desktop.Tests/bin/Release/net10.0-windows/win-x64/Concord.Desktop.Tests.exe || exit 1

[ -n "$SMOKE" ] && { tools/smoke.sh "$SMOKE" || exit 1; }
[ -n "$MCP" ] && { python tools/mcp_smoke.py "$MCP" || exit 1; python -I tools/mcp_groups.py "$MCP" || exit 1; }
exit 0
