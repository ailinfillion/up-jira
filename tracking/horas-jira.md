---
description: Propuesta semanal de carga de horas en Jira a partir de las sesiones registradas y tus notas
argument-hint: "[-m dd-MM frase, frase] [-s dd-MM] | [-k <claves del sprint>] | [-e]"
---

Argumentos: $ARGUMENTS

Usá solo las tools del MCP `upjira`. La propuesta ya viene calculada por código: no la recalcules ni la reescribas.
**Reglas del equipo:** si existe `~/.upjira/reglas.md`, leelo primero (proyecto Jira, ceremonias, dailies, tipos de
subtarea, estados, casos especiales). Esas reglas mandan sobre los ejemplos de este archivo; donde no digan nada, usá
los ejemplos. Si existe `~/.claude/guias/upjira.md`, leé su sección **Destinos habituales** antes de investigar en Jira:
ahí están las subtareas que ya se usaron por tema; reusalas sin volver a buscarlas.

0. **Si las tools `upjira` no están en la sesión** pero `curl -s localhost:5100/health` responde: no pidas reiniciar,
   usá `~/.upjira/upjira-call.py` desde Git Bash (`export UPJIRA_CFG="$(claude mcp get upjira)"` una vez y
   `python ~/.upjira/upjira-call.py <tool> '<json>'`). Acentos en el JSON como `á`/`ó`, nunca literales.
1. Interpretá los argumentos:
   - `-m <dd-MM> <frases>`: cada frase separada por coma es una nota de ese día → `notes: ["dd-MM: frase", ...]`.
     Puede haber varios `-m`.
   - `-s <dd-MM>`: otra semana → `week`.
   - `-k <texto>`: claves del sprint pegadas → llamá `set_sprint_keys` con ese texto antes del paso 2.
   - `-e`: solo actualizar estados de la semana (`-s` indica cuál) → saltar directo al paso 9.
2. Llamá `weekly_hours` (con `notes`/`week` si corresponde) y mostrá la salida tal cual, en un bloque de código.
   La línea `libreta:` de cada día son las notas que el usuario escribió en el widget de escritorio: **no suman
   tiempo**, dicen en qué trabajó. Usalas como primera fuente para resolver filas `?` (paso 3) y, si nombran un tema
   sin sesión ni fila (ej. "Soporte facturación"), preguntá cuánto tiempo le corresponde en vez de ignorarlo.
3. Filas `?`: resolvelas **en una sola tanda** y mostrá directamente la propuesta (paso 6) y las preguntas (paso 7):
   - Primero los *Destinos habituales* de la guía (si el tema ya tiene subtarea abierta, va ahí sin preguntar).
   - Lo que falte: `get_my_issues` + **una** consulta a Jira con tipo, padre y responsable de esas claves
     (`search_issues` no trae padre ni tipo: usá REST `GET /rest/api/3/search/jql?jql=key in (...)&fields=summary,issuetype,parent,status,assignee`
     con el email/token de `claude mcp get upjira`) + `get_subtasks` de las HU candidatas. `find_candidates` solo
     para temas sin pista; no le pases claves (`PROY-123` no devuelve nada).
   - Ceremonias del sprint: la consulta de `reglas.md`; si no hay, `search_issues` con
     `project = <PROYECTO> AND summary ~ "<N° sprint>"` y los nombres típicos (daily, refinamiento, review, planning).
4. Correcciones del usuario en la conversación:
   - "agregá X el jueves" → `weekly_hours` con `notes: ["<dd-MM del jueves>: X"]` y mostrá la tabla nueva.
   - "X va a PROY-123" → `map_topic(pattern: X, issueKey: PROY-123)` y volvé a llamar `weekly_hours`.
   - "sacá la nota X" / "eso no se carga" → `remove_note`. El código completa el día con lo registrado: avisalo.
   - Repartir horas de una nota entre varias subtareas → `remove_note` de la original y notas nuevas con duración
     (`"22-10: definicion job de sincronizacion 1h"`).
5. Regla de destino: lo asignado al usuario se carga siempre en **subtareas** (si la clave es una historia/tarea,
   buscar su subtarea con `get_subtasks` o proponer `create_subtask`). Excepción: ceremonias (dailies, refinamiento,
   review, planning) van en su issue de ceremonia, no en subtareas.
   - **Tipo de subtarea según la actividad** (los nombres reales: `get_subtask_types` y `reglas.md`). Ejemplo:
     reunión → *Reunión*; análisis, soporte, caso, seguimiento de ticket → *Análisis*; desarrollo/configuración →
     *Desarrollo*; pruebas formales → *Testing*. Si la subtarea existente es de otro tipo, de otra persona o está
     finalizada, no se reutiliza: proponer una nueva del tipo correcto.
   - Casos especiales del equipo (épicas con reparto mínimo de horas, etc.): los de `reglas.md`.
6. **Formato de la propuesta de destino** (debajo de la salida de `weekly_hours`), una tabla por día:
   `| Horas | Tema | Subtarea (tipo) | HU |`. Toda subtarea o HU se muestra **siempre con nombre + clave**, nunca
   la clave sola: `«Definición del job de sincronización» (PROY-1283 · Desarrollo)` y HU
   `«Sincronización de usuarios» (PROY-1253)`. Subtarea a crear: `🆕 «nombre propuesto» (Tipo)`. Ceremonias
   (dailies, refinamiento, review y planning): **nunca subtarea**; la columna Subtarea va **vacía (`—`)** y el issue
   de ceremonia va en la columna **HU**: `«Dailies Sprint 150» (PROY-1257)`. Se cargan directo en ese issue, sin
   `create_subtask`. Dailies: según `reglas.md` (ejemplo: 15m por día hábil, salvo el día de review y planning); si
   el usuario no las nombra, preguntar. Marcá con ❓N las filas que dependen de una pregunta.
7. **Formato de las preguntas** (al final, numeradas, solo lo que el usuario tiene que decidir):
   ```
   N. <tema> — <horas totales> (<días>)
      a) <propuesta recomendada: subtarea «nombre» (clave · tipo) o 🆕 «nombre» (tipo)> — HU «nombre» (clave)
      b) <alternativa, mismo formato>
   ```
   Si no se responde, se toma la opción a). Nunca preguntar con solo un ID de Jira.
8. **Carga** solo con confirmación explícita ("cargá", "dale"), en este orden y sin pasos intermedios:
   1. `create_subtask` de cada 🆕 con `estimate` = total de horas que se le van a cargar en la semana.
   2. `map_topic` de cada tema a su subtarea (patrón corto que aparezca en la nota o el nombre del repo de las filas `bd`).
   3. `weekly_hours` otra vez: todas las filas con clave y coincidentes con lo aprobado. Si alguna no, corregir antes.
   4. `log_work` por fila: fecha de la fila, tiempo de la primera columna, sin `comment`. Filas `?` no se cargan: avisá.
      No llames `get_hours_logged_on_date`: `weekly_hours` ya descuenta lo cargado.
   5. `weekly_hours` final: cada día debe llegar al objetivo diario. Una línea por día con lo cargado.
   6. Borrá los `map_topic` de ceremonias (`dailies`, `refinamiento`, `review`, `planning`): son del sprint actual.
   7. Actualizá **Destinos habituales** en `~/.claude/guias/upjira.md` con las subtareas nuevas o usadas.
9. **Estados y estimación** (tool `sync_status`; también cuando el usuario dice "actualizá estados"). Alcance: **solo
   subtareas a nombre del usuario** con horas en la semana y sus HU padre; **nunca ceremonias** (solo llevan horas: ni
   estado ni estimación). Solo se mueve lo que está en **Backlog**. Flujo de ejemplo (el que implementa la tool; los
   nombres de tu Jira en `reglas.md`): Desarrollo → Código pendiente de aprobación; Análisis y Reunión → Finalizado;
   Testing/Diseño/Bug/Riesgo → En Progreso; HU → En Progreso. La estimación original va antes del cambio de estado: la
   existente se respeta; la subtarea trabajada sin estimación recibe el resto de la HU (estimación HU − lo ya estimado
   en sus subtareas) repartido por horas cargadas, o sus horas cargadas si la HU no tiene estimación o ya está
   repartida. La tool lo calcula: no recalcular.
   1. `sync_status` con `apply: false` (default) y mostrá la propuesta tal cual, con nombre + clave + tipo.
   2. Solo con confirmación explícita, `sync_status` con `apply: true` y el mismo `week`. Informá las líneas con ✗
      (el flujo se trabó en un estado) para que el usuario las mueva a mano.
   Al terminar la carga del paso 8, ofrecé este paso en una línea; no lo apliques sin confirmar.
