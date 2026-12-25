# Contract tests of 'concord mcp' (stdio JSON-RPC), every tool: schemas (required / optional, types, enums, minimums),
# plain error answers for bad input (no stack traces), conditional arguments, the "before records" answers, capped large
# outputs with their file, concurrency (calls at once, a ping during a long call, two capped answers of one tool, a
# duplicate id), cancel, the timeout, shutdown, and crash safety against malformed messages.
#
#   python -I tools/mcp_contract.py --rw WS --norec WS [--exe concord.exe] [--groups a,b] [--slow] [--json OUT]
#
# --rw: a WRITABLE COPY of a workspace that has run records (tools that write run there); --norec: a copy without
# records (state\plugin-census.json and the record files removed). Never point them at a workspace you use: calls
# write state there. Nothing here writes MO2 or starts the game: installs, live dump / apply and init with a real
# instance are only sent with arguments the server must refuse. --slow adds the before-records sweep over every tool
# (minutes: they share one workspace lock), the timeout test (~70 s) and the real large-output tool. Each check
# prints PASS or FAIL; FINDINGS.md numbers are given as F<n> where one check proves one finding. Exit 1 on a FAIL.
import argparse, atexit, json, os, re, shutil, subprocess, sys, tempfile, threading, time

ap = argparse.ArgumentParser()
ap.add_argument("--exe", default=os.path.join(os.path.dirname(os.path.abspath(__file__)), "..", "dist", "concord.exe"))
ap.add_argument("--rw", required=True)
ap.add_argument("--norec", required=True)
ap.add_argument("--groups", default="")
ap.add_argument("--slow", action="store_true")
ap.add_argument("--json")
opt = ap.parse_args()
EXE, RW, NOREC = os.path.abspath(opt.exe), os.path.abspath(opt.rw), os.path.abspath(opt.norec)
for w in (RW, NOREC):
    if not os.path.isfile(os.path.join(w, "workspace.json")): sys.exit(f"not a workspace: {w}")
if os.path.isfile(os.path.join(NOREC, "state", "plugin-census.json")): sys.exit(f"--norec has records: {NOREC}")
NOT_RUN = "'concord records' has not run"
results = []


def check(group, name, ok, detail="", finding=None):
    results.append({"group": group, "check": name, "ok": bool(ok), "detail": detail, "finding": finding})
    tag = "PASS" if ok else "FAIL"
    print(f"{tag} [{group}] {name}{'' if ok else f'  ({finding or ''}) ' + detail[:400]}", flush=True)
    return ok


def plain(text):
    """An answer a person reads: no stack trace, no .NET exception names."""
    return not re.search(r"^\s+at [\w.`<>]+\(|Exception\b|System\.[A-Z]\w+\.|Unhandled|JsonObject|JsonValue|node must be", text or "", re.M)


class Server:
    def __init__(self, env=None):
        # the per-command tools: their schemas are the contract the grouped tools build on (tools/mcp_groups.py)
        e = dict(os.environ, CONCORD_MCP_TOOLS="legacy", **(env or {}))
        self.p = subprocess.Popen([EXE, "mcp"], stdin=subprocess.PIPE, stdout=subprocess.PIPE, stderr=subprocess.PIPE, env=e)
        self.answers, self.lines, self.bad_lines, self.err = {}, [], [], []
        self.cv = threading.Condition()
        self.n = 1000
        threading.Thread(target=self._read, daemon=True).start()
        threading.Thread(target=self._read_err, daemon=True).start()
        r = self.request("initialize", {"protocolVersion": "2025-06-18", "capabilities": {}, "clientInfo": {"name": "contract", "version": "1"}})
        self.init = r
        self.notify("notifications/initialized")

    def _read(self):
        for raw in self.p.stdout:
            line = raw.decode("utf-8", "replace").rstrip("\n")
            with self.cv:
                self.lines.append((time.time(), line))
                try:
                    j = json.loads(line)
                    self.answers.setdefault(json.dumps(j.get("id")), []).append((time.time(), j))
                except ValueError:
                    self.bad_lines.append(line)
                self.cv.notify_all()

    def _read_err(self):
        for raw in self.p.stderr: self.err.append(raw.decode("utf-8", "replace"))

    def write(self, text):
        try:
            self.p.stdin.write((text + "\n").encode("utf-8")); self.p.stdin.flush(); return True
        except OSError:
            return False

    def next_id(self):
        self.n += 1
        return self.n

    def send(self, method, params=None, id=None):
        id = self.next_id() if id is None else id
        msg = {"jsonrpc": "2.0", "id": id, "method": method}
        if params is not None: msg["params"] = params
        self.write(json.dumps(msg))
        return id

    def notify(self, method, params=None):
        msg = {"jsonrpc": "2.0", "method": method}
        if params is not None: msg["params"] = params
        self.write(json.dumps(msg))

    def wait(self, id, timeout=600.0, count=1):
        key, until = json.dumps(id), time.time() + timeout
        with self.cv:
            while len(self.answers.get(key, [])) < count and time.time() < until and self.p.poll() is None:
                self.cv.wait(0.2)
            got = self.answers.get(key, [])
            return got[count - 1][1] if len(got) >= count else None

    def request(self, method, params=None, timeout=600.0):
        return self.wait(self.send(method, params), timeout)

    def call(self, name, args, timeout=900.0):
        t0 = time.time()
        r = self.request("tools/call", {"name": name, "arguments": args}, timeout)
        return r, time.time() - t0

    def alive(self):
        return self.p.poll() is None and (self.request("ping", None, 30) or {}).get("result") == {}

    def close(self, timeout=120):
        try: self.p.stdin.close()
        except OSError: pass
        try: self.p.wait(timeout)
        except subprocess.TimeoutExpired: self.p.kill(); self.p.wait(10)
        return self.p.returncode


def text_of(r):
    res = (r or {}).get("result") or {}
    return "".join(c.get("text", "") for c in res.get("content", []))


def is_tool_error(r):
    return bool(((r or {}).get("result") or {}).get("isError"))


def err_of(r):
    return ((r or {}).get("error") or {})


def children(marker, word):
    """Running concord.exe processes whose command line holds marker (a workspace path) and word (the command), by pid."""
    ps = ("Get-CimInstance Win32_Process -Filter \"name='concord.exe'\" | ForEach-Object { \"$($_.ProcessId)`t$($_.CommandLine)\" }")
    out = subprocess.run(["powershell", "-NoProfile", "-Command", ps], capture_output=True, text=True, timeout=60).stdout
    return [l.split("\t", 1)[0] for l in out.splitlines() if marker.lower() in l.lower() and f" {word} " in l.lower() and " mcp" not in l.lower()]


class HeldLock:
    """Holds <ws>\\state\\.write.lock as another writer would (Concord opens it with no sharing: any open handle blocks)."""
    def __init__(self, ws): self.path = os.path.join(ws, "state", ".write.lock")
    def __enter__(self):
        until = time.time() + 1200  # a Concord writer (a child of an earlier check) may hold it: wait for it
        while True:
            try:
                self.f = open(self.path, "a+b"); return self
            except PermissionError:
                if time.time() > until: raise
                time.sleep(1)
    def __exit__(self, *_): self.f.close()


FAST = 10  # seconds: what "refused at once" allows (a child that waits for the lock never answers in time)


groups = [g for g in opt.groups.split(",") if g]
def want(g): return not groups or g in groups


S = Server()
tools = {t["name"]: t for t in (S.request("tools/list") or {})["result"]["tools"]}
SCHEMA_TYPES = {"string", "boolean", "integer", "array"}

# ---------------------------------------------------------------- protocol
if want("protocol"):
    G = "protocol"
    init = (S.init or {}).get("result") or {}
    check(G, "initialize answers a known protocol, the server name and instructions",
          init.get("protocolVersion") == "2025-06-18" and init.get("serverInfo", {}).get("name") == "concord" and len(init.get("instructions", "")) > 50, json.dumps(init)[:300])
    r = S.request("initialize", {"protocolVersion": "1999-01-01"})
    check(G, "an unknown protocol version gets the newest known", ((r or {}).get("result") or {}).get("protocolVersion") == "2025-06-18", json.dumps(r)[:200])
    check(G, "ping", (S.request("ping") or {}).get("result") == {})
    r = S.request("does/not/exist")
    check(G, "an unknown method is -32601", err_of(r).get("code") == -32601, json.dumps(r))
    r = S.request("tools/call", {"name": "concord_nope", "arguments": {}})
    check(G, "an unknown tool is -32602 naming it", err_of(r).get("code") == -32602 and "concord_nope" in err_of(r).get("message", ""), json.dumps(r))
    S.write("{not json")
    time.sleep(1)
    check(G, "a line that is no JSON gets -32700 and the server lives", any('"code":-32700' in l for _, l in S.lines) and S.alive())
    # malformed messages: each must get a plain error (or no answer for a notification), and the server must live on
    # codes: the error codes it must get; set(): no answer at all (a notification); None: any plain answer
    INVALID, PARAMS = {-32600}, {-32602}
    malformed = [
        ("a batch (array)", '[{"jsonrpc":"2.0","id":9001,"method":"ping"}]', "F3", INVALID),
        ("a bare string", '"hello"', "F3", INVALID),
        ("a bare number", "42", "F3", INVALID),
        ("null", "null", "F3", INVALID),
        ("a number as method", '{"jsonrpc":"2.0","id":9002,"method":5}', "F1", INVALID),
        ("params as a string", '{"jsonrpc":"2.0","id":9003,"method":"tools/call","params":"x"}', "F2", PARAMS),
        ("a number as tool name", '{"jsonrpc":"2.0","id":9004,"method":"tools/call","params":{"name":5}}', "F2", PARAMS),
        ("a number as protocolVersion", '{"jsonrpc":"2.0","id":9005,"method":"initialize","params":{"protocolVersion":5}}', "F2", None),
        ("cancel with params as a list", '{"jsonrpc":"2.0","method":"notifications/cancelled","params":[1]}', "F3", set()),
        ("an object as id", '{"jsonrpc":"2.0","id":{"a":1},"method":"ping"}', "F4", INVALID),
        ("arguments as a list", '{"jsonrpc":"2.0","id":9006,"method":"tools/call","params":{"name":"concord_status","arguments":["x"]}}', "F4", PARAMS),
    ]
    for what, line, f, codes in malformed:
        if S.p.poll() is not None: S = Server()
        before = len(S.lines)
        S.write(line)
        time.sleep(0.8)
        new = [l for _, l in S.lines[before:]]
        alive = S.alive()
        answers = [json.loads(l) for l in new if l.startswith("{")]
        bad = [a for a in answers if a.get("error") and (a["error"].get("code") == -32603 or not plain(a["error"].get("message", "")))]
        ran = [a for a in answers if "result" in a and "content" in (a.get("result") or {})]
        right = codes is None or (not answers if codes == set() else any((a.get("error") or {}).get("code") in codes for a in answers))
        check(G, f"malformed message: {what} -> {'no answer' if codes == set() else 'a plain error'}, the server lives",
              alive and not bad and not ran and right,
              f"alive={alive} answers={new[:2]} stderr={''.join(S.err)[-300:]}", f)
    S.err.clear()
    # tools/list shape
    check(G, "tools/list: 43 tools or more, unique names", len(tools) >= 43, str(len(tools)))
    for name, t in tools.items():
        s = t.get("inputSchema") or {}
        props, req = s.get("properties") or {}, s.get("required") or []
        probs = []
        if s.get("type") != "object": probs.append("type not object")
        if not t.get("description") or len(t["description"]) < 20: probs.append("no description")
        # init makes one; release check scans the files it is given ("no workspace needed", its description)
        if "workspace" not in props and name not in ("concord_init", "concord_release"): probs.append("no workspace argument")
        for r_ in req:
            if r_ not in props: probs.append(f"required '{r_}' not a property")
        for pn, p in props.items():
            if p.get("type") not in SCHEMA_TYPES: probs.append(f"{pn}: type {p.get('type')}")
            if not p.get("description"): probs.append(f"{pn}: no description")
            if p.get("type") == "array" and (p.get("items") or {}).get("type") != "string": probs.append(f"{pn}: items")
            if "enum" in p and (p.get("type") != "string" or not p["enum"]): probs.append(f"{pn}: enum on a non-string")
        check("schema", f"{name}: inputSchema is well formed", not probs, "; ".join(probs))

# ---------------------------------------------------------------- schema: every tool, every argument
# The documented value lists (from the descriptions): each must be an enum the server enforces (F5).
ENUMS = {
    ("concord_ignore", "action"): "list add remove", ("concord_report", "kind"): "early ingame configs gameini",
    ("concord_skyrimnet", "action"): "layers prompts turns recall world worldcheck actions triggers awareness usage audit",
    ("concord_skyrimnet", "verdict"): "fits bends contradicts", ("concord_ask", "action"): "status answer show",
    ("concord_decide", "action"): "auto queue answer status check put show", ("concord_deliver", "action"): "build install verify install-test",
    ("concord_bridge", "action"): "status check use drop draft migrate build install-test install", ("concord_bridge", "op"): "use drop",
    ("concord_rules", "action"): "status show check off on", ("concord_rules", "file"): "general jobs ranking questions bridge-guards",
    ("concord_test", "action"): "plan export check record", ("concord_test", "result"): "passed failed blocked partial",
    ("concord_update", "action"): "status renames accept", ("concord_redo", "action"): "add list show check import drop",
    ("concord_chronicle", "action"): "status check use drop draft build install-test install compact", ("concord_chronicle", "step"): "plan check put",
    ("concord_crashes", "verdict"): "harmless understood fixed open", ("concord_live", "action"): "status dump apply",
    ("concord_map", "action"): "status auto plan links check expand put show draft name", ("concord_map", "tier"): "recheck deep light code auto",
    ("concord_library", "action"): "status export match decisions-status decisions-export decisions-match",
    ("concord_rank", "action"): "status auto draft propose check put show",
}
MINIMUM = {("concord_strings", "limit"): 1, ("concord_decide", "batch"): 1, ("concord_map", "batch"): 1, ("concord_map", "next"): 1,
           ("concord_chronicle", "keep"): 0, ("concord_live", "wait"): 1}
# what one value needs besides (F7): each must be refused at once by the server, naming the missing argument
NEEDS = [
    ("concord_ask", {"action": "answer"}, "id"), ("concord_ask", {"action": "answer", "id": "q"}, "value"),
    ("concord_decide", {"action": "check"}, "file"), ("concord_decide", {"action": "put"}, "file"), ("concord_decide", {"action": "answer"}, "file"),
    ("concord_decide", {"action": "queue"}, "mods"), ("concord_decide", {"action": "show"}, "mods"),
    ("concord_deliver", {"action": "install"}, "to"),
    ("concord_rules", {"action": "off", "id": "B11"}, "file"), ("concord_rules", {"action": "on", "file": "general"}, "id"),
    ("concord_test", {"action": "check"}, "id"), ("concord_test", {"action": "record", "id": "x"}, "result"),
    ("concord_chronicle", {"action": "use"}, "ids"), ("concord_chronicle", {"action": "drop", "ids": []}, "ids"),
    ("concord_chronicle", {"action": "draft"}, "mod"), ("concord_chronicle", {"action": "compact", "step": "check"}, "file"),
    ("concord_bridge", {"action": "use"}, "ids"), ("concord_bridge", {"action": "migrate", "op": "use"}, "ids"),
    ("concord_map", {"action": "check"}, "file"), ("concord_map", {"action": "put"}, "file"), ("concord_map", {"action": "expand"}, "file"),
    ("concord_map", {"action": "name"}, "file"), ("concord_map", {"action": "show"}, "mods"), ("concord_map", {"action": "draft"}, "mods"),
    ("concord_rank", {"action": "propose"}, "file"), ("concord_rank", {"action": "draft"}, "jobs"),
    ("concord_crashes", {"verdict": "harmless"}, "number"), ("concord_skyrimnet", {"action": "worldcheck", "key": "k"}, "verdict"),
    ("concord_live", {"action": "apply"}, "file"), ("concord_ignore", {"action": "add"}, "mods"), ("concord_ignore", {"action": "remove", "mods": []}, "mods"),
    ("concord_dossier", {}, "mods"), ("concord_controls", {}, "mods"), ("concord_which", {}, "paths"), ("concord_pex", {"scripts": []}, "scripts"),
]
BAD_VALUE = {"string": 5, "boolean": "yes", "integer": "3", "array": "x"}

if want("schema"):
    G = "schema"
    for name, t in tools.items():
        props, req = t["inputSchema"].get("properties", {}), t["inputSchema"].get("required", [])
        base = {r_: (["x"] if props[r_]["type"] == "array" else props[r_].get("enum", ["x"])[0] if props[r_]["type"] == "string" else 1) for r_ in req}
        if name == "concord_init": base["instance"] = os.path.join(RW, "no-such-instance")
        for r_ in req:
            a = dict(base); a.pop(r_)
            r = S.request("tools/call", {"name": name, "arguments": a}, 30)
            e = err_of(r)
            check(G, f"{name}: missing '{r_}' is -32602 naming it", e.get("code") == -32602 and f"'{r_}'" in e.get("message", "") and plain(e.get("message", "")), json.dumps(r)[:300])
        r = S.request("tools/call", {"name": name, "arguments": dict(base, nosucharg=1)}, 30)
        e = err_of(r)
        check(G, f"{name}: an unknown argument is -32602 and lists the known ones",
              e.get("code") == -32602 and "nosucharg" in e.get("message", "") and all(p in e.get("message", "") for p in props), json.dumps(r)[:300])
        for pn, p in props.items():
            r = S.request("tools/call", {"name": name, "arguments": dict(base, **{pn: BAD_VALUE[p["type"]]})}, 30)
            e = err_of(r)
            check(G, f"{name}: '{pn}' of the wrong type is -32602 in plain words",
                  e.get("code") == -32602 and f"'{pn}'" in e.get("message", "") and plain(e.get("message", "")) and " a integer" not in e.get("message", ""),
                  json.dumps(r)[:300], "F13" if " a integer" in e.get("message", "") else None)
            if p["type"] == "integer":
                r = S.request("tools/call", {"name": name, "arguments": dict(base, **{pn: 1.5})}, 30)
                check(G, f"{name}: '{pn}' = 1.5 is -32602", err_of(r).get("code") == -32602, json.dumps(r)[:200])
            if p["type"] == "array":
                r = S.request("tools/call", {"name": name, "arguments": dict(base, **{pn: ["ok", 5]})}, 30)
                check(G, f"{name}: '{pn}' with a number item is -32602", err_of(r).get("code") == -32602, json.dumps(r)[:200])
    for (name, pn), values in ENUMS.items():
        p = tools[name]["inputSchema"]["properties"][pn]
        check(G, f"{name}: '{pn}' declares its values as an enum", sorted(p.get("enum") or []) == sorted(values.split()),
              f"enum={p.get('enum')}", "F5")
        # a bad value must be refused by the server itself, at once (the child would wait for the workspace lock first)
        args = {pn: "bogus", "workspace": RW}
        for r_ in tools[name]["inputSchema"].get("required", []):
            if r_ != pn: args[r_] = tools[name]["inputSchema"]["properties"][r_].get("enum", ["status"])[0]
        with HeldLock(RW):
            r, secs = S.call(name, args, timeout=FAST)
        e = err_of(r)
        check(G, f"{name}: {pn}='bogus' is refused at once (-32602) and lists the values",
              e.get("code") == -32602 and all(v in e.get("message", "") for v in values.split()[:3]),
              f"{secs:.1f}s {json.dumps(r)[:300] if r else 'no answer in time (waited for the workspace lock)'}", "F5")
    for (name, pn), mn in MINIMUM.items():
        p = tools[name]["inputSchema"]["properties"][pn]
        args = {pn: mn - 1, "workspace": RW}
        for r_ in tools[name]["inputSchema"].get("required", []):
            args[r_] = tools[name]["inputSchema"]["properties"][r_].get("enum", ["SkyrimNet"])[0] if r_ != "scripts" else ["x"]
        if name == "concord_live": args["action"] = "apply"  # never a real dump: apply without a file is refused too
        with HeldLock(RW):
            r, secs = S.call(name, args, timeout=FAST)
        check(G, f"{name}: '{pn}' = {mn - 1} is refused (minimum {mn})", p.get("minimum") == mn and err_of(r).get("code") == -32602,
              f"minimum={p.get('minimum')} {json.dumps(r)[:250] if r else 'no answer in time'}", "F6")
    for name, a, need in NEEDS:
        with HeldLock(RW):
            r, secs = S.call(name, dict(a, workspace=RW), timeout=FAST)
        e = err_of(r)
        ok = e.get("code") == -32602 and f"'{need}'" in e.get("message", "") and plain(e.get("message", ""))
        check(G, f"{name} {json.dumps(a)}: refused at once, names '{need}'", ok,
              f"{secs:.1f}s {json.dumps(r)[:300] if r else 'no answer in time (waited for the workspace lock)'}", "F7")

# ---------------------------------------------------------------- runtime errors: bad values the CLI must answer plainly
RUNTIME = [
    ("concord_strings", {"mod": "No Such Mod"}, "No Such Mod", None), ("concord_keys", {"file": r"C:\no\such\file.ini"}, "file.ini", "F16"),
    ("concord_status", {"workspace": r"C:\no\such\workspace"}, "workspace", None), ("concord_init", {"instance": r"C:\no\such\instance"}, "instance", None),
    ("concord_dossier", {"mods": ["No Such Mod"]}, "No Such Mod", None), ("concord_facts", {"mods": ["No Such Mod"]}, "No Such Mod", None),
    ("concord_sheet", {"mods": ["No Such Mod"]}, "No Such Mod", None), ("concord_controls", {"mods": ["No Such Mod"]}, "No Such Mod", None),
    ("concord_pex", {"scripts": ["NoSuchScriptXyz"]}, "NoSuchScriptXyz", None), ("concord_papyrus", {"log": r"C:\no\such.log"}, "such.log", None),
    ("concord_cosave", {"save": "No Such Save"}, "No Such Save", None), ("concord_crashes", {"since": "not a date"}, "not a date", None),
    ("concord_crashes", {"dir": r"C:\no\such\dir"}, "such", "F15"), ("concord_verify", {"my_games": r"C:\no\such\mygames"}, "mygames", "F15"),
    ("concord_skyrimnet", {"action": "usage", "skse_logs": r"C:\no\such\skse"}, "skse", "F15"),
    ("concord_test", {"action": "check", "id": "x", "since": "yesterday"}, "yesterday", None),
    ("concord_rules", {"action": "off", "file": "general", "id": "NO_SUCH_RULE"}, "NO_SUCH_RULE", None),
    ("concord_ask", {"action": "answer", "id": "no.such.question", "value": "x"}, "no.such.question", None),
    ("concord_decide", {"action": "check", "file": r"C:\no\such.json"}, "such.json", None),
    ("concord_rank", {"action": "check", "file": r"C:\no\such.json"}, "such.json", None),
    ("concord_map", {"action": "check", "file": r"C:\no\such.json"}, "such.json", "F18"),
    ("concord_chronicle", {"action": "compact", "step": "check", "file": r"C:\no\such.json"}, "such.json", None),
    ("concord_skyrimnet", {"action": "worldcheck", "key": "nokey", "verdict": "fits"}, "nokey", None),
    ("concord_crashes", {"verdict": "harmless", "number": "99999"}, "99999", None),
    ("concord_deliver", {"action": "verify", "to": "No Such Profile"}, "No Such Profile", None),
    ("concord_which", {"under": "no/such/prefix"}, "", None), ("concord_strings", {"mod": "SkyrimNet", "filter": "zzqqxxnotthere"}, "", None),
]
if want("runtime"):
    G = "runtime"
    for name, a, mention, f in RUNTIME:
        args = dict(a) if "workspace" in a or name == "concord_init" else dict(a, workspace=RW)
        r, secs = S.call(name, args, timeout=300)
        tx = text_of(r) or err_of(r).get("message", "")
        if mention == "":  # nothing found is an answer, not an error
            check(G, f"{name} {json.dumps(a)}: nothing found is answered plainly", r and not err_of(r) and plain(tx), f"{secs:.1f}s {tx[:300]}")
            continue
        ok = r is not None and (is_tool_error(r) or err_of(r).get("code") == -32602) and plain(tx) and mention.lower() in tx.lower() \
            and "Could not find a part of the path" not in tx
        check(G, f"{name} {json.dumps(a)}: an error in plain words naming '{mention}'", ok, f"{secs:.1f}s isError={is_tool_error(r)} {tx[:300]}", f)

# ---------------------------------------------------------------- before records
# from the instructions: what runs before records (code-only), what refuses
RUN_BEFORE = [("concord_setup", {}), ("concord_dlls", {}), ("concord_papyrus", {}), ("concord_crashes", {}), ("concord_cosave", {}),
              ("concord_which", {"paths": ["scripts/ski_configbase.pex"]}), ("concord_strings", {"mod": "SkyrimNet", "limit": 2}),
              ("concord_keys", {"file": os.path.join(NOREC, "workspace.json")}), ("concord_pex", {"scripts": ["SKI_ConfigBase"]}),
              ("concord_report", {"kind": "configs"}), ("concord_skyrimnet", {"action": "usage"}), ("concord_skyrimnet", {"action": "recall"}),
              ("concord_skyrimnet", {"action": "worldcheck"}), ("concord_rank", {"action": "status"}), ("concord_decide", {"action": "status"}),
              ("concord_ask", {"action": "status"}), ("concord_rules", {"action": "status"}), ("concord_library", {"action": "status"}),
              ("concord_ignore", {}), ("concord_status", {})]
RUN_BEFORE_SLOW = [("concord_sheet", {}), ("concord_verify", {}), ("concord_report", {"kind": "gameini"}), ("concord_audio", {}), ("concord_loot", {}),
                   ("concord_hotkeys", {}), ("concord_skyrimnet", {"action": "layers"}), ("concord_skyrimnet", {"action": "world"}),
                   ("concord_skyrimnet", {"action": "prompts"}), ("concord_skyrimnet", {"action": "turns"}), ("concord_skyrimnet", {"action": "audit"}),
                   ("concord_deliver", {"action": "build"}), ("concord_hccheck", {"errors_only": True})]
REFUSE_BEFORE = [("concord_profile", {}), ("concord_facts", {}), ("concord_facts", {"mods": ["SkyrimNet"]}), ("concord_jobs", {}),
                 ("concord_dossier", {"mods": ["SkyrimNet"]}), ("concord_controls", {"mods": ["SkyrimNet"]}), ("concord_map", {"action": "status"}),
                 ("concord_map", {"action": "show", "mods": ["SkyrimNet"]}), ("concord_rank", {"action": "draft", "jobs": ["hud"]}),
                 ("concord_rank", {"action": "auto", "dry_run": True}), ("concord_decide", {"action": "auto", "dry_run": True}),
                 ("concord_report", {"kind": "early"}), ("concord_report", {"kind": "ingame"}), ("concord_library", {"action": "match"}),
                 ("concord_skyrimnet", {"action": "actions"}), ("concord_skyrimnet", {"action": "triggers"}), ("concord_skyrimnet", {"action": "awareness"}),
                 ("concord_bridge", {"action": "status"}), ("concord_chronicle", {"action": "status"}), ("concord_test", {"action": "plan"}),
                 ("concord_update", {"action": "status", "no_extract": True})]
if want("norecords"):
    G = "norecords"
    instr = ((S.init or {}).get("result") or {}).get("instructions", "")
    sweep = RUN_BEFORE + (RUN_BEFORE_SLOW if opt.slow else [])
    # side by side, as a client would; the workspace lock serialises the writers
    ids = {}
    for name, a in sweep + REFUSE_BEFORE:
        ids[S.send("tools/call", {"name": name, "arguments": dict(a, workspace=NOREC)})] = (name, a)
    for id_, (name, a) in ids.items():
        r = S.wait(id_, 1800)
        tx = text_of(r)
        short = name.replace("concord_", "")
        label = f"{name} {json.dumps(a)}"
        if (name, a) in REFUSE_BEFORE:
            check(G, f"{label}: refuses with the records message", is_tool_error(r) and NOT_RUN in tx and "run 'concord records'" in tx and plain(tx), tx[:300])
        else:
            check(G, f"{label}: runs before records", r is not None and not is_tool_error(r) and plain(tx), tx[:300])
            # the grouped server's instructions say it once for all ("Before records, the actions that read no plugin
            # records run and say what they leave out") instead of naming each tool
            check(G, f"{label}: the instructions name it among the tools that run before records",
                  re.search(rf"\b{re.escape(short)}\b", instr) is not None or short == "status" or (a.get("action") == "status") or
                  "the actions that read no plugin records run" in instr, "", "F14")
            if NOT_RUN in tx:
                check(G, f"{label}: says once what waits for records", tx.count("note: " + NOT_RUN) <= 1, tx[:300])

# ---------------------------------------------------------------- large outputs
# a default (summary) cut adds "; detail=full shows up to 20,000" after the file
CAP_RE = re.compile(r"\n\n\[\.\.\. ([\d,]+) characters cut - the full output: (.+?)(?:; detail=full shows up to 20,000)? \.\.\.\]\n\n")
# the freshness stamp ("[data] workspace ...", batch 2) follows the cut answer: not part of the command's output
def unstamped(tx): return re.sub(r"\n\n\[data\] workspace [^\n]*\s*$", "", tx)
if want("large"):
    G = "large"
    fx = tempfile.mkdtemp(prefix="concord-contract-")
    atexit.register(shutil.rmtree, fx, ignore_errors=True)
    def fixture(name, obj):
        path = os.path.join(fx, name)
        with open(path, "w", encoding="utf-8") as f: json.dump(obj, f, ensure_ascii=False)
        return path
    big = fixture("big.json", {f"k{i:05d}": "v" * 40 for i in range(2500)})
    r, _ = S.call("concord_keys", {"file": big, "workspace": RW, "detail": "full"})
    tx = unstamped(text_of(r))
    m = CAP_RE.search(tx)
    check(G, "an answer over 20,000 characters is capped near 20,000 and says where the rest is", m is not None and len(tx) < 20_000 + 400, f"len={len(tx)}")
    if m:
        path = m.group(2)
        full = open(path, encoding="utf-8", newline="").read() if os.path.isfile(path) else ""
        head, tail = tx[:m.start()], tx[m.end():]
        check(G, "the named file holds the whole output", full.startswith("k00000 = ") and full.rstrip().endswith("v" * 40) and len(full) > 100_000, f"{path} len={len(full)}")
        # the server trims the answer's trailing whitespace before the stamp: compare both without it
        fr, tr = full.rstrip(), tail.rstrip()
        check(G, "the answer keeps the start and the end of it", full.startswith(head) and fr.endswith(tr), "")
        check(G, "the cut count is right", int(m.group(1).replace(",", "")) == len(fr) - len(head) - len(tr), f"{m.group(1)} vs {len(fr) - len(head) - len(tr)}")
        check(G, "keys (no workspace of its own) keeps its overflow out of any workspace",
              not os.path.normcase(path).startswith(os.path.normcase(RW)) and "concord" in path.lower(), path, "F12")
    # an astral character exactly at the cut
    sur = fixture("surrogate.json", {"a": "x" * 13995 + "\U0001F600" + "y" * 30000 + "\U0001F600" + "z" * 5998})
    r, _ = S.call("concord_keys", {"file": sur, "workspace": RW, "detail": "full"})
    tx = text_of(r)
    check(G, "a cut never splits a surrogate pair (no U+FFFD, no lone surrogate)",
          r is not None and not err_of(r) and "\ufffd" not in tx and not re.search("[\ud800-\udfff]", tx),
          f"len={len(tx)} fffd={tx.count(chr(0xFFFD))} err={err_of(r)}", "F11")
    # two capped answers of one tool at once: each must point at its own text
    big2 = fixture("big2.json", {f"z{i:05d}": "w" * 40 for i in range(2500)})
    i1 = S.send("tools/call", {"name": "concord_keys", "arguments": {"file": big, "workspace": RW, "detail": "full"}})
    i2 = S.send("tools/call", {"name": "concord_keys", "arguments": {"file": big2, "workspace": RW, "detail": "full"}})
    r1, r2 = S.wait(i1, 120), S.wait(i2, 120)
    ok = True
    for r, first in ((r1, "k00000 = "), (r2, "z00000 = ")):
        m = CAP_RE.search(text_of(r))
        p = m.group(2) if m else ""
        # a repeated call's answer starts with the since-last line (round 3, McpServer.SinceLast): the text follows it
        body = re.sub(r"\ASince this tool's last answer here [^\n]*\n(?:  [+-] [^\n]*\n)*\n?", "",
                      open(p, encoding="utf-8", newline="").read()) if m and os.path.isfile(p) else ""
        ok &= body.startswith(first)
    check(G, "two capped answers of one tool at once each name a file with their own text", ok,
          f"{CAP_RE.search(text_of(r1)).group(2) if CAP_RE.search(text_of(r1)) else '-'} / {CAP_RE.search(text_of(r2)).group(2) if CAP_RE.search(text_of(r2)) else '-'}", "F10")
    if opt.slow:
        r, secs = S.call("concord_which", {"under": "scripts", "workspace": RW, "detail": "full"})
        tx = unstamped(text_of(r))
        m = CAP_RE.search(tx)
        check(G, "a real big answer (which under=scripts) is capped with its file", m is not None and os.path.isfile(m.group(2)) and len(tx) < 20_400,
              f"{secs:.1f}s len={len(tx)}")

# ---------------------------------------------------------------- concurrency, cancel, shutdown
if want("concurrency"):
    G = "concurrency"
    ids = [S.send("tools/call", {"name": "concord_status", "arguments": {"workspace": RW}}),
           S.send("tools/call", {"name": "concord_which", "arguments": {"paths": ["scripts/ski_configbase.pex"], "workspace": RW}}),
           S.send("tools/call", {"name": "concord_keys", "arguments": {"file": os.path.join(RW, "workspace.json")}}), S.send("ping")]
    rs = [S.wait(i, 300) for i in ids]
    check(G, "four requests at once: each answered once, under its own id", all(rs) and all(len(S.answers[json.dumps(i)]) == 1 for i in ids)
          and "workspace" in text_of(rs[0]) and "WINS" in text_of(rs[1]) and "profile = " in text_of(rs[2]), "")
    check(G, "every line on stdout is one whole JSON message", not S.bad_lines, str(S.bad_lines[:2]))
    with HeldLock(NOREC):
        slow = S.send("tools/call", {"name": "concord_ignore", "arguments": {"workspace": NOREC}})  # a writer: waits for the lock
        time.sleep(3)
        t0 = time.time()
        pong = S.request("ping", None, 10)
        check(G, "a ping is answered while a call is running", (pong or {}).get("result") == {} and time.time() - t0 < 5, "")
        r = S.call("concord_which", {"paths": ["scripts/ski_configbase.pex"], "workspace": RW}, timeout=60)[0]
        check(G, "a read-only call on the same workspace is not held up by a writer", "WINS" in text_of(r), text_of(r)[:200])
        # a second call with an id that is still running
        S.send("tools/call", {"name": "concord_ignore", "arguments": {"workspace": NOREC}}, id=slow)
        time.sleep(2)
        got = S.answers.get(json.dumps(slow), [])
        check(G, "a second call with an id still running is refused at once", len(got) == 1 and err_of(got[0][1]).get("code") == -32600,
              json.dumps([g[1] for g in got])[:300], "F9")
        before = children(NOREC, "ignore")
        S.notify("notifications/cancelled", {"requestId": slow, "reason": "contract test"})
        time.sleep(4)
        after = children(NOREC, "ignore")
    time.sleep(2)
    got = S.answers.get(json.dumps(slow), [])
    # on a server with F9 the duplicate id took the first call's token: the cancel stops the wrong child
    check(G, "a cancelled call gets no answer", not [g for g in got if "result" in g[1]], json.dumps([g[1] for g in got])[:300], "F9")
    check(G, "a cancelled call's concord child is gone within 4 s", len(before) >= 1 and not after, f"before={before} after={after}", "F9")
    check(G, "the server lives after a cancel", S.alive())
    # two writers at once on one workspace: both finish
    a1 = S.send("tools/call", {"name": "concord_ignore", "arguments": {"workspace": RW}})
    a2 = S.send("tools/call", {"name": "concord_ignore", "arguments": {"workspace": RW}})
    r1, r2 = S.wait(a1, 300), S.wait(a2, 300)
    check(G, "two writers of one workspace at once both finish", r1 and r2 and not is_tool_error(r1) and not is_tool_error(r2), text_of(r2)[:200])
    # shutdown: stdin closes while a call waits; the call is answered, then the server ends with 0
    S2 = Server()
    with HeldLock(NOREC):
        pending = S2.send("tools/call", {"name": "concord_ignore", "arguments": {"workspace": NOREC}})
        time.sleep(2)
        S2.p.stdin.close()
        time.sleep(2)
    code = S2.close(120)
    check(G, "closing stdin: the running call is answered, then the server exits 0", S2.wait(pending, 1) is not None and code == 0, f"exit={code}")

if want("timeout") and opt.slow:
    G = "timeout"
    T = Server({"CONCORD_MCP_TIMEOUT_MIN": "1"})
    with HeldLock(NOREC):
        r, secs = T.call("concord_ignore", {"workspace": NOREC}, timeout=150)
        left = children(NOREC, "ignore")
    tx = text_of(r)
    check(G, "a call past the timeout is stopped and says so", is_tool_error(r) and "the timeout" in tx and 55 < secs < 100, f"{secs:.0f}s {tx[-200:]}")
    check(G, "the stopped call's child is gone", not left, str(left))
    T.close()

code = S.close()
stderr = "".join(S.err)
check("protocol", "the server ends with exit 0 and nothing on stderr", code == 0 and not stderr.strip(), f"exit={code} {stderr[:300]}")
fails = [r for r in results if not r["ok"]]
print(f"\nmcp contract: {len(tools)} tools, {len(results)} checks, {len(fails)} failed"
      + (f" (findings: {', '.join(sorted({r['finding'] for r in fails if r['finding']}))})" if fails else ""))
if opt.json:
    with open(opt.json, "w", encoding="utf-8") as f: json.dump({"exe": EXE, "results": results}, f, indent=1)
sys.exit(1 if fails else 0)
