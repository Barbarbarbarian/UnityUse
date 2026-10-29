#!/usr/bin/env python3
"""MCP tools/list schema snapshot probe (stdlib only).

Spawns the UnityMcpServer over stdio, performs the MCP handshake, dumps every
tool's name + inputSchema to a canonical JSON file. Used as the contract gate
for the PascalCase-parameter migration (2026-10-29): the wire schema must be
byte-identical before/after; any drift (ours or an SDK upgrade's) fails the
diff.

Usage: python mcp-schema-snapshot.py <server-command...> <out.json>
"""
import json, subprocess, sys, threading

def main():
    *cmd, out_path = sys.argv[1:]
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
    with open(out_path, "w", encoding="utf-8") as f:
        json.dump({"tool_count": len(tools), "tools": tools}, f, indent=1, sort_keys=True)
    print(f"snapshot: {len(tools)} tools -> {out_path}")
    proc.kill()

if __name__ == "__main__":
    main()
