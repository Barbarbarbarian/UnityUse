#!/usr/bin/env python3
"""MCP tools/list schema snapshot probe (stdlib only).

Spawns the UnityMcpServer over stdio, performs the MCP handshake, dumps every
tool's name + inputSchema to a canonical JSON file. Used as the contract gate
for the PascalCase-parameter migration (2026-10-29): the wire schema must be
byte-identical before/after; any drift (ours or an SDK upgrade's) fails the
diff.

Usage: python mcp-schema-snapshot.py [--check BASELINE] <server-command...> <out.json>

--check BASELINE: after capturing, deep-compare the live snapshot against the
committed baseline (the frozen 1.0 contract, NU-72). Exit 1 with a drift
summary on any difference (tool added/removed/renamed, inputSchema changed).
"""
import json, os, subprocess, sys, threading

def main():
    argv = sys.argv[1:]
    check_baseline = None
    if len(argv) >= 2 and argv[0] == "--check":
        check_baseline = argv[1]
        argv = argv[2:]
    *cmd, out_path = argv
    proc = subprocess.Popen(cmd, stdin=subprocess.PIPE, stdout=subprocess.PIPE,
                            stderr=subprocess.DEVNULL, text=True, encoding="utf-8")
    responses = {}

    def reader():
        for line in proc.stdout:
            line = line.strip()
            if not line:
                continue
            try:
                msg = json.loads(line)
            except json.JSONDecodeError:
                continue
            if "id" in msg:
                responses[msg["id"]] = msg

    t = threading.Thread(target=reader, daemon=True)
    t.start()

    def send(obj):
        proc.stdin.write(json.dumps(obj) + "\n")
        proc.stdin.flush()

    def wait(rid):
        import time
        for _ in range(200):  # 20s
            if rid in responses:
                return responses[rid]
            time.sleep(0.1)
        raise TimeoutError(f"no response for id={rid}")

    send({"jsonrpc": "2.0", "id": 1, "method": "initialize", "params": {
        "protocolVersion": "2025-03-26", "capabilities": {},
        "clientInfo": {"name": "schema-probe", "version": "0"}}})
    wait(1)
    send({"jsonrpc": "2.0", "method": "notifications/initialized"})
    send({"jsonrpc": "2.0", "id": 2, "method": "tools/list"})
    result = wait(2)["result"]

    tools = sorted(
        ({"name": t["name"], "inputSchema": t.get("inputSchema", {})} for t in result["tools"]),
        key=lambda t: t["name"])
    out_dir = os.path.dirname(os.path.abspath(out_path))
    os.makedirs(out_dir, exist_ok=True)   # fresh CI checkouts have no Temp/ — create on demand
    with open(out_path, "w", encoding="utf-8") as f:
        json.dump({"tool_count": len(tools), "tools": tools}, f, indent=1, sort_keys=True)
    print(f"snapshot: {len(tools)} tools -> {out_path}")
    proc.kill()

    if check_baseline:
        with open(check_baseline, encoding="utf-8") as f:
            base = json.load(f)
        drifts = []
        base_names = {t["name"] for t in base["tools"]}
        cur_names = {t["name"] for t in tools}
        for n in sorted(base_names - cur_names):
            drifts.append(f"tool '{n}' in baseline but missing from server (removed/renamed?)")
        for n in sorted(cur_names - base_names):
            drifts.append(f"tool '{n}' on server but not in baseline (new/renamed?)")
        base_by = {t["name"]: t for t in base["tools"]}
        for t in tools:
            if t["name"] in base_by and t["inputSchema"] != base_by[t["name"]]["inputSchema"]:
                drifts.append(f"inputSchema changed for '{t['name']}'")
        if base.get("tool_count") != len(tools):
            drifts.append(f"tool_count: baseline {base.get('tool_count')} vs live {len(tools)}")
        if drifts:
            for d in drifts:
                print(f"DRIFT: {d}")
            print(f"FAIL: {len(drifts)} schema drift finding(s) — the wire schema is a frozen 1.0 contract (NU-72); re-shoot the baseline ONLY for intentional changes")
            sys.exit(1)
        print(f"schema check OK: {len(tools)} tools match baseline")

if __name__ == "__main__":
    main()
