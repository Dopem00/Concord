# Checks the grouped MCP surface of 'concord mcp' over stdio: tools/list (groups), actions and their argument checks,
# help, the old per-command names, short answers + detail=full, background jobs (wait, cancel, the log message), progress
# notifications, resources, and asking the user (elicitation: a client that can and one that cannot). Writes nothing
# outside the workspace: every install / apply is declined or left unconfirmed. Prints only problems and a count.
# Usage: python -I tools/mcp_groups.py WORKSPACE [EXE]
import json, os, re, subprocess, sys, threading, time, queue

ws = sys.argv[1] if len(sys.argv) > 1 else sys.exit("usage: python -I tools/mcp_groups.py WORKSPACE [EXE]")
exe = sys.argv[2] if len(sys.argv) > 2 else os.path.join(os.path.dirname(os.path.abspath(__file__)), "..", "src", "Concord", "bin", "Release", "net10.0", "concord.exe")
problems, checks = [], 0


def check(name, ok, detail=""):
    global checks
    checks += 1
    if not ok: problems.append(f"{name}: {detail[:400]}")


class Server:
    """One 'concord mcp' with a reader thread: answers by id, notifications and server requests in their own queues.
    elicit: None = the client cannot ask the user; else a function (params) -> result for elicitation/create."""

    def __init__(self, elicit=None):
        self.p = subprocess.Popen([exe, "mcp"], stdin=subprocess.PIPE, stdout=subprocess.PIPE, stderr=subprocess.DEVNULL)
        self.answers, self.notes, self.n, self.elicit, self.asked = {}, queue.Queue(), 0, elicit, []
        self.lock = threading.Lock()
        threading.Thread(target=self.read, daemon=True).start()
        caps = {"elicitation": {}} if elicit else {}
        r = self.request("initialize", {"protocolVersion": "2025-06-18", "capabilities": caps, "clientInfo": {"name": "groups", "version": "1"}})
        self.init = r.get("result", {})
        self.send({"jsonrpc": "2.0", "method": "notifications/initialized"})

    def send(self, msg):
        with self.lock:
            self.p.stdin.write((json.dumps(msg) + "\n").encode()); self.p.stdin.flush()

    def read(self):
        for line in self.p.stdout:
            m = json.loads(line)
            if "method" in m and "id" in m:  # a server request: elicitation
                self.asked.append(m)
                res = self.elicit(m["params"]) if self.elicit else None
                self.send({"jsonrpc": "2.0", "id": m["id"], "result": res} if res else
                          {"jsonrpc": "2.0", "id": m["id"], "error": {"code": -32601, "message": "no elicitation"}})
            elif "method" in m: self.notes.put(m)
            else: self.answers[m.get("id")] = m

    def request(self, method, params=None, timeout=600):
        self.n += 1
        i = self.n
        msg = {"jsonrpc": "2.0", "id": i, "method": method}
        if params is not None: msg["params"] = params
        self.send(msg)
        end = time.time() + timeout
        while i not in self.answers and time.time() < end: time.sleep(0.05)
        return self.answers.pop(i, {"error": {"message": "no answer in time"}})

    def call(self, name, args, meta=None):
        params = {"name": name, "arguments": dict(args)}
        if meta: params["_meta"] = meta
        r = self.request("tools/call", params)
        text = "".join(c.get("text", "") for c in (r.get("result") or {}).get("content", []))
        return r, text

    def close(self):
        self.p.stdin.close(); self.p.wait(timeout=60)


s = Server()
tools = {t["name"]: t for t in s.request("tools/list")["result"]["tools"]}
check("tools/list: the 11 groups", sorted(tools) == sorted(["concord_workspace", "concord_scan", "concord_look", "concord_logs", "concord_skyrimnet",
                                                          "concord_decisions", "concord_map", "concord_ship", "concord_update", "concord_release",
                                                          "concord_steward"]), str(sorted(tools)))
size = len(json.dumps(list(tools.values()), separators=(",", ":")))
# 33,000 since the SkySteward merge (stewardmerge1221): catalog, author and the patches actions add ~515 characters to
# main's 31,819. Provisional: Grok p336/p337/p341 asked for one decision for all Steward lanes (raise, or a group of their own)
# 34,000 for 0.2.0 (lead 21 Dec): the 0.2.0 fixes + the Performance-mode actions put tools/list at ~33,400; in 0.2.1 the
# SkySteward actions move into their own group and the cap goes back down (ROADMAP).
# 33,000 again in 0.2.1 (concord021): concord_steward holds patches / catalog / author / installs, and the texts every
# group repeats (detail, background, confirm, the help line) are shorter: 32,945 with the health check in.
# concord-next (concord_next_merge): with the write side (fixit, mo2 set/undo/changes) and ESLifier in, 34,254; a group's
# description names another command without its sub-actions (the action enum lists them), ESLifier's options are one
# args, and a few repeated texts are shorter: 32,825. McpGroupsTests.Tools_list_stays_under_33000_characters checks it too.
check("tools/list under 33,000 characters", size < 33_000, str(size))
check("capabilities: tools, resources, logging", all(k in s.init.get("capabilities", {}) for k in ("tools", "resources", "logging")), json.dumps(s.init))
for name, t in tools.items():
    acts = t["inputSchema"]["properties"]["action"]["enum"]
    check(f"{name}: action required + help", t["inputSchema"]["required"] == ["action"] and "help" in acts, json.dumps(acts))
    check(f"{name}: no duplicate action", len(acts) == len(set(acts)), json.dumps(acts))
    for a in acts:  # every action has help text
        r, text = s.call(name, {"action": "help", "topic": a})
        check(f"{name} help {a}", "result" in r and "no action" not in text and len(text) > 20, text or json.dumps(r))

W = {"workspace": ws}
# argument checks: before any process starts, as -32602
bad = [("concord_look", {"action": "nonsense"}), ("concord_look", {"action": "which"}), ("concord_look", {"action": "which", "scripts": ["x"]}),
       ("concord_decisions", {"action": "ask answer", "id": "q"}), ("concord_logs", {"action": "crashes", "verdict": "harmless"}),
       ("concord_look", {"action": "report", "kind": "early"}), ("concord_look", {"action": "which", "detail": "all"}),
       ("concord_look", {"action": "which", "paths": ["x"], "confirm": "me"}), ("concord_look", {}), ("concord_nope", {"action": "x"})]
for name, args in bad:
    r, _ = s.call(name, dict(args, **W))
    check(f"refused at once: {name} {json.dumps(args)}", (r.get("error") or {}).get("code") == -32602, json.dumps(r))

# a name that is a group and an old tool, without an action: the old tool's default (skyrimnet audit)
r, text = s.call("concord_skyrimnet", dict(W))
check("concord_skyrimnet without action = the old tool", "result" in r and "content library" in text, text[:300] or json.dumps(r))

# grouped calls and the old names give the same command
r1, t1 = s.call("concord_look", dict(W, action="which", paths=["scripts/ski_configbase.pex"]))
r2, t2 = s.call("concord_which", dict(W, paths=["scripts/ski_configbase.pex"]))
# the "changed since this tool's last answer" line differs between two calls in a row (the second says "no change")
since = re.compile(r"Since this tool's last answer here \([^)]*\):[^\n]*(?:\n  [+-] [^\n]*)*\n*")
# and the note that another Concord command writes the workspace (a live list: a writer can start between the two calls)
writer = re.compile(r"Note: (?:job|another Concord command)[^\n]* is still writing this workspace\.[^\n]*\n*")
t1, t2 = writer.sub("", since.sub("", t1)), writer.sub("", since.sub("", t2))
check("which: group = old name", t1 == t2 and not r1["result"]["isError"], t1[:300] + " | " + t2[:300])
check("which: the second answer says what changed since the first", "Since this tool's last answer here" in s.call("concord_which", dict(W, paths=["scripts/ski_configbase.pex"]))[1],
      "no since-last line")
for name, args in [("concord_look", {"action": "report configs"}), ("concord_look", {"action": "report"}),
                   ("concord_skyrimnet", {"action": "layers"}), ("concord_skyrimnet", {"action": "skyrimnet usage"}),
                   ("concord_update", {"action": "status", "no_extract": True}), ("concord_workspace", {"action": "status"}),
                   ("concord_workspace", {"action": "ignore list"}), ("concord_workspace", {"action": "ignore"}),
                   ("concord_logs", {"action": "ledger show"}), ("concord_map", {"action": "map status"}), ("concord_map", {"action": "rank status"}),
                   ("concord_decisions", {"action": "ask status"}), ("concord_decisions", {"action": "rules status"})]:
    r, text = s.call(name, dict(args, **W))
    check(f"runs: {name} {json.dumps(args)}", "result" in r and "Traceback" not in text and "Unhandled exception" not in text, text or json.dumps(r))
    check(f"short: {name} {json.dumps(args)}", len(text) < 1_500 + 900, str(len(text)))

# short by default, full on request
r, short = s.call("concord_look", dict(W, action="strings", mod="SkyrimNet", limit=2000))
r2, full = s.call("concord_look", dict(W, action="strings", mod="SkyrimNet", limit=2000, detail="full"))
check("summary: cut with the file named", "characters cut - the full output:" in short and len(short) < 1_500 + 500, short[-600:])
check("full: up to 20,000", len(full) > 5_000 and len(full) < 20_600, str(len(full)))

# background job: started at once, answer through jobs, a log message when it ends
r, text = s.call("concord_logs", dict(W, action="papyrus", background=True))
jid = text.split("background job ")[1].split(":")[0] if "background job " in text else None
check("background: a job id at once", jid is not None, text)
check("background: says the results are not ready and how to wait", "NOT ready yet" in text and "wait=" in text, text)
if jid:
    r, text = s.call("concord_workspace", {"action": "jobs", "id": jid, "wait": 300})
    check("jobs id= wait=: the answer", jid in text and "done" in text and "papyrus" in text.lower(), text[:600])
    end = time.time() + 10
    seen = False
    while time.time() < end and not seen:
        try: seen = s.notes.get(timeout=1).get("method") == "notifications/message"
        except queue.Empty: pass
    check("background: a log message when it ended", seen)
    r, text = s.call("concord_workspace", {"action": "jobs"})
    check("jobs: lists it", jid in text, text)
r, text = s.call("concord_logs", dict(W, action="hooks", background=True))
jid2 = text.split("background job ")[1].split(":")[0] if "background job " in text else None
if jid2:
    r, text = s.call("concord_workspace", {"action": "cancel", "id": jid2})
    check("cancel: stops it", "cancelled" in text, text)
    r, text = s.call("concord_workspace", {"action": "jobs", "id": jid2, "wait": 30})
    check("cancelled job ends", "cancelled" in text, text[:400])
r, text = s.call("concord_workspace", {"action": "jobs", "id": "j999"})
check("jobs: unknown id is an error answer", r["result"]["isError"], text)

# progress notifications while a call runs
while not s.notes.empty(): s.notes.get()
r, text = s.call("concord_logs", dict(W, action="hooks", background=False), meta={"progressToken": "p1"})
got = []
while not s.notes.empty(): got.append(s.notes.get())
check("progress: notes with the token", any(m["method"] == "notifications/progress" and m["params"]["progressToken"] == "p1" for m in got) or text.count("\n") < 3,
      json.dumps(got[:3]))

# resources
tpl = s.request("resources/templates/list")["result"]["resourceTemplates"]
check("resource templates: 5", sorted(t["name"] for t in tpl) == ["crash", "ledger", "mod", "plugin", "session"], json.dumps(tpl))
for uri, want in [("concord://mod/Bug%20Fixes%20SSE", "Bug Fixes SSE"), ("concord://plugin/Update.esm", "Update.esm"),
                  ("concord://crash/1", "## 1."), ("concord://ledger/2026-12-18", ""), ("concord://session/1", "")]:
    r = s.request("resources/read", {"uri": uri})
    text = "".join(c.get("text", "") for c in (r.get("result") or {}).get("contents", []))
    check(f"resource {uri}", "result" in r and want in text and len(text) > 20, json.dumps(r)[:400])
    check(f"resource {uri} names the workspace read", text.startswith("workspace read: "), text[:200])
for uri in ["concord://nope/x", "concord://ledger/yesterday", "concord://plugin/No Such.esp"]:
    r = s.request("resources/read", {"uri": uri})
    text = "".join(c.get("text", "") for c in (r.get("result") or {}).get("contents", []))
    check(f"resource refused: {uri}", (r.get("error") or {}).get("code") == -32002 or "not a plugin" in text, json.dumps(r)[:300])

# a write outside the workspace without elicitation: the question comes back, nothing runs
r, text = s.call("concord_ship", dict(W, action="deliver install", to="Concord Groups Check"))
check("no elicitation: install asks first", "Nothing was done" in text and "confirm=" in text and not r["result"]["isError"], text)
# the caller cannot approve on its own: any confirm= but the printed token gets the question again (never run here)
r, text = s.call("concord_ship", dict(W, action="deliver install", to="Concord Groups Check", confirm="the user, in chat"))
check("no elicitation: a self-made confirm= is refused", "Nothing was done" in text and ("only the token" in text or "does not take a yes" in text), text)
r, text = s.call("concord_ship", dict(W, action="deliver install", to="Concord Groups Check", confirm="ok-0000000000"))
check("no elicitation: an unknown token is refused", "Nothing was done" in text, text)
r, text = s.call("concord_decisions", dict(W, action="ask user"))
check("no elicitation: ask user relays", "no open questions" in text or "cannot ask the user" in text, text)
s.close()

# a client that can ask the user, and says no
e = Server(elicit=lambda p: {"action": "accept", "content": {"approve": False}} if "approve" in p["requestedSchema"]["properties"] else {"action": "decline"})
r, text = e.call("concord_ship", dict(W, action="deliver install", to="Concord Groups Check"))
check("elicitation: the user is asked", len(e.asked) == 1 and e.asked[0]["method"] == "elicitation/create", json.dumps(e.asked))
check("elicitation: a no stops it", "did not approve" in text, text)
r, text = e.call("concord_decisions", dict(W, action="ask user"))
check("elicitation: ask user declined stores nothing", "no open questions" in text or "did not answer" in text, text)
e.close()

for p_ in problems: print("PROBLEM", p_)
print(f"mcp groups: {len(tools)} tools, {size:,} characters, {checks} checks, {len(problems)} problems")
sys.exit(1 if problems else 0)
