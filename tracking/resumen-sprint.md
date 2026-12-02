---
description: Resumen del sprint para la review y la planning (historias, horas, qué sigue), con página HTML para proyectar
argument-hint: "[número de sprint, ej. 152] [-t solo texto]"
---

Argumentos: $ARGUMENTS

Usá solo las tools del MCP `upjira`. El resumen ya viene armado por código con datos de Jira: no lo recalcules ni
lo reescribas, y no cambia nada en Jira. Si existe `~/.upjira/reglas.md` (reglas del equipo), tenelo en cuenta
para los comentarios del paso 4.

0. **Si las tools `upjira` no están en la sesión** pero `curl -s localhost:5100/health` responde: usá
   `~/.upjira/upjira-call.py` desde Git Bash (`export UPJIRA_CFG="$(claude mcp get upjira)"` una vez y
   `python ~/.upjira/upjira-call.py sprint_summary '{"sprint":"152"}'`).
1. Argumentos: un número o nombre de sprint → `sprint` (sin nada: el sprint activo, el que se está cerrando);
   `-t` → `html: false`.
2. Llamá `sprint_summary` y mostrá el texto tal cual (es markdown: no lo metas en un bloque de código).
3. Si devolvió una línea `html: <ruta>`, abrí ese archivo en el navegador (`start "" "<ruta>"` desde PowerShell o
   `cmd //c start "" "<ruta>"` desde Git Bash) y decí la ruta completa.
4. Debajo, como mucho 3 líneas: lo que convenga resolver antes de la reunión según "Para conversar" (p. ej.
   subtareas en Backlog con horas → ofrecer `/horas-jira -e`; HU sin estimación → estimarla en Jira).
   No propongas cambios en Jira sin que el usuario los pida.
