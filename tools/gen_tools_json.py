"""Writes the window's tools.data.js from tools.json (Your tools page; the window has no fetch, so the list is a script).

    python -I tools/gen_tools_json.py [--check]

--check: exit 1 when tools.data.js is not what tools.json gives (the tests run this too).
"""
import json
import pathlib
import sys

HERE = pathlib.Path(__file__).resolve().parent.parent / "src" / "Concord.Desktop" / "web" / "js" / "pages" / "tools"
HEAD = ("// Generated from tools.json by gen_tools_json.py (do not edit by hand; edit tools.json's source and re-run).\n"
        "window.Concord = window.Concord || {};\n"
        "window.Concord.TOOLS_DATA = ")


def render() -> str:
    data = json.loads((HERE / "tools.json").read_text(encoding="utf-8"))
    return HEAD + json.dumps(data, indent=2, ensure_ascii=False) + ";\n"


def main(argv) -> int:
    out = HERE / "tools.data.js"
    text = render()
    if "--check" in argv:
        # a checkout may turn the line ends into CRLF
        same = out.exists() and out.read_text(encoding="utf-8").replace("\r\n", "\n") == text
        print("tools.data.js matches tools.json" if same else "tools.data.js is out of date: run python -I tools/gen_tools_json.py")
        return 0 if same else 1
    out.write_text(text, encoding="utf-8", newline="\n")
    print(f"wrote {out}")
    return 0


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))
