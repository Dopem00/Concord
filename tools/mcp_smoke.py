# Talks to 'concord mcp' over stdio: initialize, tools/list, a set of calls (good, bad and unknown input), every tool
# once with no arguments but the workspace. Prints only problems and a count. Usage: python tools/mcp_smoke.py WORKSPACE
import json, os, subprocess, sys

ws = sys.argv[1] if len(sys.argv) > 1 else sys.exit("usage: python tools/mcp_smoke.py WORKSPACE [EXE]")
# EXE: the build under test (a published dist\concord.exe, ...); default the Release build of this tree
exe = sys.argv[2] if len(sys.argv) > 2 else os.path.join(os.path.dirname(__file__), "..", "src", "Concord", "bin", "Release", "net10.0", "concord.exe")
# the per-command tools (the grouped ones list the same commands; tools/mcp_groups.py checks those)
p = subprocess.Popen([exe, "mcp"], stdin=subprocess.PIPE, stdout=subprocess.PIPE, stderr=subprocess.PIPE,
                     env=dict(os.environ, CONCORD_MCP_TOOLS="legacy"))
n = 0
problems = []


def send(method, params=None, notify=False):
    global n
    msg = {"jsonrpc": "2.0", "method": method}
    if params is not None: msg["params"] = params
    if not notify:
        n += 1
        msg["id"] = n
    p.stdin.write((json.dumps(msg) + "\n").encode())
    p.stdin.flush()
    return None if notify else json.loads(p.stdout.readline())


def raw(text):
    p.stdin.write((text + "\n").encode())
    p.stdin.flush()
    return json.loads(p.stdout.readline())


r = send("initialize", {"protocolVersion": "2025-06-18", "capabilities": {}, "clientInfo": {"name": "smoke", "version": "1"}})
if "result" not in r: problems.append(f"initialize: {r}")
send("notifications/initialized", notify=True)
tools = send("tools/list")["result"]["tools"]
calls = [("concord_status", {}), ("concord_facts", {"mods": ["Bug Fixes SSE"]}), ("concord_facts", {"mods": ["No Such Mod"]}),
         ("concord_map", {"action": "show", "mods": ["Bug Fixes SSE"]}), ("concord_nope", {}),
         ("concord_which", {"paths": ["scripts/ski_configbase.pex"]}), ("concord_rank", {"action": "status"}),
         ("concord_ask", {"action": "status"}), ("concord_strings", {"mod": "SkyrimNet", "limit": 3}),
         ("concord_chronicle", {"action": "compact", "step": "plan"}), ("concord_chronicle", {"action": "compact", "step": "check", "file": "nope.json"}),
         ("concord_cosave", {"save": "No Such Save"}), ("concord_decide", {"action": "queue", "mods": ["Bug Fixes SSE"]}),
         ("concord_decide", {"action": "queue", "all": True}), ("concord_decide", {"action": "answer", "file": "nope.txt", "dry_run": True}),
         ("concord_rank", {"action": "auto", "dry_run": True}), ("concord_bridge", {"action": "draft", "mods": ["SkyUI"]}),
         ("concord_rank", {"action": "propose", "file": "nope.json"}), ("concord_decide", {"action": "queue", "all": True, "batch": 40000})]
# deliberately bad input: these must answer with an "invalid params" error, not crash
bad = [("concord_rank", {}), ("concord_rank", {"action": 5}), ("concord_facts", {"mod": "x"}), ("concord_facts", {"mods": "Bug Fixes SSE"}),
       ("concord_map", {"action": "nonsense"})]
# every tool once with no arguments but the workspace (not the ones that write, run long or need the game)
for t0 in tools:
    if not t0["inputSchema"].get("required", []) and t0["name"] not in (
            "concord_init", "concord_inventory", "concord_deps", "concord_extract", "concord_records", "concord_menus",
            "concord_update", "concord_nexus", "concord_live", "concord_decide", "concord_deliver", "concord_bridge",
            "concord_chronicle", "concord_library", "concord_test",
            # list-wide or Nexus runs of batch 3 / batch 2 (minutes): the CLI smoke and their tests cover them
            "concord_papyrus_lint", "concord_assets", "concord_updates", "concord_deadkeys", "concord_release"):
        calls.append((t0["name"], {}))
calls += [(name, dict(args, bad=True)) for name, args in bad]
for name, args in calls:
    expect_error = args.pop("bad", False)
    if name != "concord_nope": args = dict(args, workspace=ws)
    r = send("tools/call", {"name": name, "arguments": args})
    res = r.get("result") or {}
    text = "".join(c.get("text", "") for c in res.get("content", []))
    shown = json.dumps({k: v for k, v in args.items() if k != "workspace"})
    # a tool error is an answer; a protocol error or a stack trace is a problem (an unknown tool may be a protocol error)
    if expect_error:
        if (r.get("error") or {}).get("code") != -32602: problems.append(f"{name} {shown}: expected invalid params, got {r}")
        continue
    # a tool that needs one of its arguments (McpServer.Needs) refuses a call with none at once - that is its answer
    err = r.get("error") or {}
    # (concord_patches says it in its own words: an action, or args=[...])
    if shown == "{}" and err.get("code") == -32602 and any(w in err.get("message", "") for w in ("this tool needs", "or args=[")): continue
    if (r.get("error") and name != "concord_nope") or "   at Concord" in text or "Unhandled" in text:
        problems.append(f"{name} {shown}: {r.get('error') or text.strip().splitlines()[-1][:200]}")
if "result" not in send("ping"): problems.append("ping: no result")
if "error" not in send("does/not/exist"): problems.append("unknown method: no error")
if "error" not in raw("{not json"): problems.append("bad json: no error")
p.stdin.close()
p.wait(30)
err = p.stderr.read().decode(errors="replace").strip()
if p.returncode != 0: problems.append(f"exit {p.returncode}")
if err: problems.append("stderr: " + err[:400])
for line in problems: print("PROBLEM " + line)
print(f"mcp: {len(tools)} tools, {len(calls)} calls, {len(problems)} problems")
sys.exit(1 if problems else 0)
