"""Llama una tool del MCP upjira sin depender de que la sesión de Claude Code haya cargado sus tools.

Se usa cuando el servicio responde en http://localhost:5100 pero las tools `upjira` no aparecen en la sesión
(el MCP se registró después de abrirla). Toma los headers de Jira de la salida de `claude mcp get upjira`, que
se pasa por la variable UPJIRA_CFG desde bash: el `claude` que resuelve cmd/Python puede ser otro perfil.

Uso (Git Bash):
    export UPJIRA_CFG="$(claude mcp get upjira)"
    python ~/.upjira/upjira-call.py weekly_hours '{"week":"19-10"}'
    python ~/.upjira/upjira-call.py create_subtask '{"parentIssueKey":"PROY-1","subtaskType":"An\\u00e1lisis (Subtarea)","summary":"..."}'

Acentos en los argumentos siempre como \\u00e1, \\u00e9, \\u00ed, \\u00f3, \\u00fa: la consola los rompe y Jira
rechaza el tipo de subtarea ("Especifica un tipo de incidencia válido") o guarda el nombre con caracteres raros.
"""
import json
import os
import sys
import urllib.request

sys.stdout.reconfigure(encoding="utf-8")

headers = {"Content-Type": "application/json; charset=utf-8", "Accept": "application/json, text/event-stream"}
for line in os.environ.get("UPJIRA_CFG", "").splitlines():
    line = line.strip()
    if line.startswith("X-Jira-"):
        name, _, value = line.partition(": ")
        headers[name] = value.strip()

body = {"jsonrpc": "2.0", "id": 1, "method": "tools/call",
        "params": {"name": sys.argv[1], "arguments": json.loads(sys.argv[2]) if len(sys.argv) > 2 else {}}}
request = urllib.request.Request("http://localhost:5100/mcp", data=json.dumps(body).encode("utf-8"), headers=headers)
raw = urllib.request.urlopen(request, timeout=300).read().decode("utf-8")
data = next(json.loads(line[6:]) for line in raw.splitlines() if line.startswith("data: "))
result = data.get("result", data)
print("\n".join(c.get("text", "") for c in result["content"]) if "content" in result else result)
