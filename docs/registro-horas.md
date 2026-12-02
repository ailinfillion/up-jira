# Registro de horas de Claude Code y carga en Jira

Complemento local del `mcp-server` de UpJira. Registra solo, en segundo plano, en qué trabajaste con Claude Code
(sesiones y subagentes de cualquier proyecto de la PC) y arma una propuesta semanal de horas para Jira. Esa
propuesta la completás con tus notas y la cargás desde Claude con `/horas-jira`.

- **Registrar no gasta tokens.** El servicio lee los transcripts que Claude Code ya guarda en disco y no llama a ningún modelo.
- **Proponer gasta pocos tokens.** El cálculo lo hace el código y Claude solo muestra la tabla y aplica tus correcciones.
- **Nada se carga en Jira sin que lo confirmes.**

## Contenido

1. [Cómo funciona](#cómo-funciona)
2. [Instalación](#instalación)
3. [Uso diario: `/horas-jira`](#uso-diario-horas-jira) · [Libreta de trabajo (widget)](#libreta-de-trabajo-widget)
4. [Inicio de sprint: claves](#inicio-de-sprint-claves)
5. [Cómo se arma la propuesta](#cómo-se-arma-la-propuesta)
6. [Cómo se elige la clave Jira](#cómo-se-elige-la-clave-jira)
7. [Tools MCP](#tools-mcp)
8. [Configuración](#configuración)
9. [Datos guardados y privacidad](#datos-guardados-y-privacidad)
10. [Mantenimiento](#mantenimiento)
11. [Problemas frecuentes](#problemas-frecuentes)

La sincronización de estados está en [Actualizar estados](#actualizar-estados-fin-de-semana-o-de-sprint) y el
resumen para la reunión de cierre en [Review y planning: `/resumen-sprint`](#review-y-planning-resumen-sprint).

## Cómo funciona

```
~/.claude/projects/**/*.jsonl ──(cada 60 s, lectura incremental)──▶ TranscriptScanner
  (transcripts de Claude Code,                                          │
   sesiones + subagents/)                                               ▼
                                                           ~/.upjira/tracking.db (SQLite)
                                                                        │
Claude Code (cualquier proyecto) ──/horas-jira──▶ MCP upjira ───────────┤ weekly_hours, map_topic, ...
                                                  (localhost:5100/mcp)  │
                                                                        ▼
                                                     Jira Cloud (descuenta lo ya cargado,
                                                     busca candidatos, log_work al confirmar)
```

El servicio es el mismo `mcp-server` del repo, publicado en `%USERPROFILE%\.upjira\bin` y corriendo oculto en
`http://localhost:5100`. Claude Code lo tiene registrado como MCP global (`upjira`, scope user), así que sus tools
están disponibles en todos los proyectos.

Por cada sesión y día se guarda:

- **Tiempo activo**: suma de los huecos entre mensajes consecutivos de la sesión principal. Un hueco de más de 10 min se toma como inactividad y no suma.
- **Tokens**: entrada, salida y lectura de caché, deduplicados por `message.id`.
- **Tokens de subagentes**: se suman a la sesión padre. El tiempo de los subagentes no se cuenta, porque corren en paralelo a la sesión principal.
- **Proyecto**: la última carpeta del `cwd` de la sesión.
- **Rama git**: la rama en la que estaba la sesión.
- **Tema**: los primeros prompts, recortados y con secretos tapados.
- **Claves Jira** encontradas en la rama o en los prompts.

## Instalación

Requisitos: Windows, .NET SDK 10, Claude Code, y un API token de Atlassian
([id.atlassian.com → Security → API tokens](https://id.atlassian.com/manage-profile/security/api-tokens)).

### 1. Publicar y levantar el servicio

Desde la raíz del repo:

```powershell
powershell -ExecutionPolicy Bypass -File tracking\install.ps1 -Autostart
```

El script hace lo siguiente:

- Detiene el servicio si estaba corriendo.
- Publica `mcp-server` en `%USERPROFILE%\.upjira\bin`.
- Copia `start-upjira.ps1` a `%USERPROFILE%\.upjira`.
- Copia el comando `/horas-jira` a `~/.claude/commands/`.
- Con `-Autostart`, crea el acceso directo `UpJira.lnk` en la carpeta Inicio de Windows (`shell:startup`), así se levanta solo al iniciar sesión.
- Deja el servicio corriendo.

Sin `-Autostart`, después de cada reinicio hay que levantarlo a mano:

```powershell
powershell -ExecutionPolicy Bypass -File "$env:USERPROFILE\.upjira\start-upjira.ps1"
```

### 2. Registrar el MCP en Claude Code (una sola vez)

```powershell
claude mcp add --transport http --scope user upjira http://localhost:5100/mcp `
  --header "X-Jira-Site-Url: https://<tu-sitio>.atlassian.net" `
  --header "X-Jira-Email: <tu email de Atlassian>" `
  --header "X-Jira-Api-Token: <tu API token>"
```

El email es el de la cuenta de Atlassian, que no siempre coincide con el del correo de trabajo. Si da 401, probalo
primero con curl:

```bash
curl -s -o /dev/null -w "%{http_code}\n" -u "<email>:<token>" https://<tu-sitio>.atlassian.net/rest/api/3/myself
```

Sin los headers, el registro y la propuesta funcionan igual. Lo que no anda es descontar lo ya cargado, buscar
candidatos y cargar en Jira.

### 3. Verificar

```powershell
Get-NetTCPConnection -LocalPort 5100 -State Listen   # el servicio escucha
claude mcp list                                      # upjira: ✔ Connected
```

En una sesión **nueva** de Claude Code (el MCP y los comandos se cargan al iniciar), ejecutá `/horas-jira`.

## Uso diario: `/horas-jira`

| Comando | Qué hace |
|---|---|
| `/horas-jira` | Propuesta de la semana actual, de lunes a hoy |
| `/horas-jira -m 22-10 seguimiento incidente login, revisión de PR` | Agrega esas dos notas al 22/10 y muestra la propuesta |
| `/horas-jira -m 21-10 reunión sprint 1h30 -m 22-10 soporte prod 45m` | Varias fechas, con duración explícita |
| `/horas-jira -s 13-10` | Propuesta de otra semana (cualquier fecha dentro de ella) |
| `/horas-jira -k <claves pegadas>` | Registra las claves del sprint ([ver abajo](#inicio-de-sprint-claves)) |

Las notas son lo que anotaste en papel: trabajo que no pasó por Claude, como reuniones, seguimientos o soporte. Se
guardan en la base, y volver a pasar la misma nota no la duplica. Si una nota no dice duración, cuenta 1h.

### Ejemplo de salida

```
Semana 19/10–23/10 · objetivo 8h/día · Jira: descontado lo ya cargado
lun 19/10 · reg 1h 59m · Jira 0m · tok 1.2M (+sub 300k)
  5h 45m  PROY-1255  [bd] sync-users-worker — "definir job de sincronización…"
  1h      PROY-1257  [nota] consulta de logs
  1h 15m  ?          [bd] backend — cands: PROY-1253, PROY-1254
  ! ...
Tokens semana (sin lectura de caché): sync-users-worker 900k, up-jira 400k
```

- `reg` es el tiempo activo registrado ese día.
- `Jira` es lo que ya tenías cargado.
- `tok` son los tokens del día, y `+sub` los de subagentes.
- Cada fila tiene: tiempo a cargar, clave (`?` si no se pudo decidir), origen (`bd` = sesión registrada, `nota` = tu nota), proyecto o nota, y el tema.
- Las líneas `!` son avisos: día sin datos, notas sin actividad registrada, o Jira ya completo.

### Correcciones en la misma conversación

Después de ver la tabla, pedile cambios a Claude en lenguaje natural. Cada corrección vuelve a generar la propuesta:

- *"agregá seguimiento incidente login y revisión de PR el jueves"* → agrega notas a ese día.
- *"lo de backend va a PROY-1254"* → `map_topic`. Queda guardado para las próximas semanas.
- *"sacá la nota de soporte del martes"* → `remove_note`.
- *"¿dónde cargo lo de auditlogs?"* → `find_candidates`: busca en el sprint y en Jira, y muestra tipo, estado, responsable y la cadena de padres (subtarea ← historia ← épica).

### Cargar en Jira

Cuando la tabla esté bien, decí *"cargá"* o *"dale"*. Claude sigue siempre el mismo orden:

1. Crea las subtareas nuevas (`create_subtask`), con estimación igual a las horas que se le van a cargar.
2. Asigna cada tema a su subtarea (`map_topic`), lo que queda guardado para las próximas semanas.
3. Vuelve a generar la tabla y verifica que todas las filas tengan clave.
4. Carga cada fila con `log_work`, en su fecha y sin comentario. Las filas `?` no se cargan y Claude avisa cuáles quedaron afuera.
5. Verifica que cada día diga `Jira 8h`.
6. Borra las asignaciones de ceremonias (dailies, refinamiento, review, planning), porque cambian con cada sprint.
7. Propone actualizar los estados (ver más abajo) con los mismos nombres, claves y tipos.

Antes de cargar, la propuesta muestra cada destino con **nombre, clave y tipo de subtarea** (Análisis, Desarrollo,
Reunión, Testing), y las dudas como preguntas numeradas con opciones a)/b). El formato exacto está en
`tracking/horas-jira.md`.

### Actualizar estados (fin de semana o de sprint)

Después de cargar, o cuando quieras, decí *"actualizá estados"* (o corré `/horas-jira -e`). La regla es que lo que
tiene horas cargadas no puede quedar en backlog:

| Qué (solo si está en **Backlog**) | Estado final |
|---|---|
| Subtarea **a tu nombre** con horas en la semana, tipo **Desarrollo** | Código pendiente de aprobación (pasa por *En desarrollo*) |
| Subtarea a tu nombre con horas, tipo **Análisis** o **Reunión** | Finalizado (pasa por *En Progreso*) |
| Subtarea a tu nombre con horas, tipo Testing, Diseño, Bug o Riesgo | En Progreso (el cierre lo hacés vos a mano) |
| HU padre de esas subtareas | En Progreso |
| Ceremonias (dailies, refinamiento, review, planning) | No se tocan nunca: solo llevan horas, ni estado ni estimación |

Solo se avanza lo que está en Backlog: lo que ya está en curso o terminado no se mueve.

**Estimación original** (se pone *antes* de cambiar el estado: el flujo de Jira no ofrece *Finalizar* a una
subtarea mal estimada). Solo para subtareas trabajadas que no tienen estimación; la que ya tiene se respeta siempre.
La idea es que la suma de las estimaciones de las subtareas coincida, en lo posible, con la estimación de la HU:

1. Resto = estimación de la HU − estimaciones que ya tienen sus subtareas (de cualquier responsable).
2. Si hay resto, se reparte entre las subtareas a estimar en proporción a sus horas cargadas (tiempo empleado
   total de la subtarea), en cuartos de hora; el redondeo lo absorbe la de más horas.
3. Si la HU no tiene estimación, o ya está toda repartida (sub/sobreestimada en la planificación), cada subtarea
   recibe sus horas cargadas.

La propuesta dice en cada línea qué regla usó. Claude primero muestra la propuesta (la tool `sync_status` con
`apply` en falso, que no cambia nada) y recién aplica cuando confirmás. Avanza paso a paso por el flujo; si se
traba en algún estado, la línea sale con ✗ y se mueve a mano.

### Review y planning: `/resumen-sprint`

Para mostrar en la reunión de cierre de sprint. `/resumen-sprint` (sprint activo) o `/resumen-sprint 152`; `-t`
para solo texto. Solo lee Jira (tool `sprint_summary`), no cambia nada. Conviene correr antes `/horas-jira -e` para
que los estados estén al día.

- **Review — qué se hizo**: tus historias del sprint (asignadas a vos, más las de otros donde tenés subtareas con
  horas), agrupadas en *Terminadas*, *Mi parte terminada* (tus subtareas cerradas, la HU sigue abierta), *Código en
  aprobación* (HU en «Pendiente de aprobación» o tus subtareas en «Código pendiente de aprobación»), *En curso* y
  *Sin empezar*. Cada una con sus subtareas, estado, estimado/empleado de la HU y **tus** horas cargadas dentro de
  las fechas del sprint. Ceremonias aparte; horas en issues de otros proyectos (p. ej. día de estudio) en *Otros*.
- **Planning — qué sigue**: historias no terminadas (salvo las que ya tienen tu parte terminada), historias tuyas
  ya asignadas a sprints futuros o al backlog, y *Para conversar*: subtareas con más de 50 % de desvío sobre lo
  estimado, HU sin estimar y bloqueadas.
- **Página HTML** con la marca configurada en la sección `Report` (claro/oscuro, enlaces a Jira) en
  `%USERPROFILE%\.upjira\resumenes\<sprint>-<fecha>.html`; el comando la abre en el navegador. Es un archivo
  local con datos de tu Jira: no se versiona.

## Libreta de trabajo (widget)

Ventanita de escritorio para anotar en qué estuviste, como la libreta en papel: una nota por línea, agrupadas por
fecha. Se instala con `install.ps1` (acceso directo **Libreta** en el escritorio) y `start-upjira.ps1` la abre junto
con el servicio al iniciar Windows. Código: `widget/` (WPF, .NET 10).

```
┌─ Libreta de trabajo ─────── ⇱ ↻ ✕┐
│ ‹      09/11 – 15/11/2026  › Hoy Semana │
│ [12/11/2026] [¿En qué estuviste?      ] │
│ ── 12/11/2026 · jue ─────── Jira 0m     │
│ - Soporte Api Sigma: Caso BD sin espacio│
│ - Soporte 217: Análisis Bad Request     │
│ ── 11/11/2026 · mié ─────── Jira 8h ✓   │
└─────────────────────────────────────────┘
```

- **Escribir**: Enter guarda la nota en el día del selector (por defecto hoy). El guion inicial es opcional.
- **Editar / borrar**: doble clic en la nota (Enter guarda, Esc cancela); la ✕ aparece al pasar el mouse.
- **Navegar**: ‹ › por semana (lun–dom) o por mes (botón *Semana/Mes*); *Hoy* vuelve a la fecha actual.
- **Híbrida, escritorio o flotante** (botón ⇱/⇲ de la barra):
  - **Escritorio** (por defecto): pegada al fondo, detrás de las ventanas, sin ícono en la barra de tareas y visible
    con Win+D / *Mostrar escritorio* (la ventana pasa a ser propia de `Progman`, el escritorio de Windows). Al hacer
    clic en otra ventana vuelve al fondo; Esc en el campo de nota también.
  - **Flotante**: ventana normal con barra de tareas; 📌 la deja siempre encima de las demás.
  - **Ctrl+Alt+N** (en los dos modos): trae la libreta al frente con el cursor en el campo de nota. Si otra app ya
    usa el atajo, el pie de la libreta lo avisa.
- Posición, tamaño y preferencias quedan en
  `%USERPROFILE%\.upjira\widget.json`.
- **Jira Xh** al lado de cada fecha: lo cargado en Jira ese día según la última consulta (`weekly_hours`) o carga
  (`log_work`) hecha con UpJira. Verde con ✓ si llega a 8h. El widget no consulta Jira (no tiene el token).
- Las notas del `-m` de `/horas-jira` también se ven, en gris.

**Cómo las usa la carga semanal**: las notas de la libreta son **pista de tema, no suman tiempo**. `weekly_hours`
las muestra por día en una línea `libreta:` y Claude las usa para elegir la subtarea de las filas `?` y detectar
temas sin sesión registrada. Excepciones:
- Si la nota tiene duración escrita (`Refinamiento 1h45m`, `Reunión Visma 1h`), suma ese tiempo como una nota `-m`.
- Si el día no tiene sesiones registradas ni notas con tiempo, el día se reparte en partes iguales entre las notas
  de la libreta, con aviso para confirmar.

API local que usa el widget (solo `localhost`, exige el header `X-UpJira-Widget`):
`GET /api/notes?from=yyyy-MM-dd&to=yyyy-MM-dd` (máx. 62 días), `POST /api/notes {day, text}`,
`PUT /api/notes {day, oldText, text}`, `POST /api/notes/delete {day, text}`.

## Inicio de sprint: claves

Al empezar el sprint, pegá las claves con su título:

```
/horas-jira -k
PROY-1253 - Sincronización de usuarios - Creación repositorio
PROY-1254 - Sincronización de usuarios - Boilerplate
PROY-1255 - Sincronización de usuarios - Definición job
```

Con eso, las sesiones y notas se asignan solas por parecido de palabras con el título. Las claves quedan
registradas hasta que las reemplaces, y su prefijo (`PROY`) se suma a los proyectos válidos al detectar claves.

## Cómo se arma la propuesta

Para cada día hábil hasta hoy:

1. **Objetivo** = 8h − lo ya cargado en Jira ese día (si hay credenciales).
2. **Notas**: bloques fijos con su duración (`1h30`, `2h`, `45m`, `1.5h`), o 1h si no la dicen. Si las notas superan el objetivo, se achican proporcionalmente. Las de la libreta sin duración no suman: van en la línea `libreta:` (ver [Libreta de trabajo](#libreta-de-trabajo-widget)).
3. **Sesiones registradas**: el resto del objetivo se reparte en proporción al tiempo activo de cada sesión. El tiempo activo es un **peso**, no las horas a cargar, porque suele ser menor que el tiempo real (lectura, pruebas, reuniones).
4. Todo se redondea a 15 min, y el bloque más grande absorbe la diferencia para que el día sume exacto.
5. Los bloques con la misma clave se unen en una sola fila.

Sábados y domingos no se proponen. Si hubo actividad esos días, se muestra en una línea aparte.

## Cómo se elige la clave Jira

Para cada sesión o nota, se toma la clave de la primera fuente que la resuelva, en este orden:

1. **Rama git** con una clave (ej. `feature/PROY-1255-job`).
2. **Clave mencionada en los prompts** de la sesión o en el texto de la nota.
3. **Mapeo fijo** (`map_topic`): el proyecto, tema o nota contiene el texto mapeado.
4. **Parecido con los títulos del sprint**: palabras en común, pesando más las palabras poco frecuentes entre las claves.

Si hay empate o nada alcanza el umbral, la fila queda `?` con los mejores candidatos (`cands`). Se resuelve con un
`map_topic` o diciéndole a Claude dónde va.

Consejo: si un repo siempre va a la misma clave durante el sprint, mapealo una vez (*"sync-users-worker va a
PROY-1255"*).

## Tools MCP

Además de las tools de Jira originales del `mcp-server` (`search_issues`, `log_work`, etc.):

| Tool | Parámetros | Qué hace |
|---|---|---|
| `weekly_hours` | `week?` (fecha), `notes?` (`["dd-MM: texto"]`) | Guarda las notas y devuelve la propuesta de la semana |
| `remove_note` | `date`, `text?` | Borra las notas del día (todas, o las que contienen `text`) |
| `set_sprint_keys` | `text` | Registra claves `CLAVE-123 - título`, una por línea |
| `map_topic` | `pattern`, `issueKey?` | Fija texto → clave. Con `issueKey` vacío borra el mapeo |
| `find_candidates` | `text`, `maxResults?` | Candidatos con tipo, estado, responsable y padres |
| `sync_status` | `week?` (fecha), `apply?` (default falso) | Propone (o aplica) estados y estimaciones de la semana según las horas cargadas |
| `sprint_summary` | `sprint?` (número o nombre; default activo), `html?` (default verdadero) | Resumen de review/planning del sprint (solo lectura) y página HTML |

Las fechas aceptan `yyyy-MM-dd`, `dd-MM`, `dd/MM` y `dd-MM-yyyy`. Las tools devuelven texto compacto, no JSON, para
gastar menos tokens.

## Configuración

La configuración propia de cada usuario va en `%USERPROFILE%\.upjira\config.json` (fuera del repo; ejemplo completo
en [`tracking/config.example.json`](../tracking/config.example.json), y `install.ps1` lo copia si no existe). También
sirven variables de entorno con el formato `Tracking__<Clave>` / `Report__<Clave>`.

Sección `Tracking`:

| Clave | Default | Qué es |
|---|---|---|
| `ProjectsPath` | `~/.claude/projects` | Dónde están los transcripts de Claude Code |
| `DatabasePath` | `~/.upjira/tracking.db` | Base SQLite |
| `ScanIntervalSeconds` | `60` | Cada cuánto se leen los transcripts. Igual se leen al pedir la propuesta |
| `IdleGapMinutes` | `10` | Hueco máximo entre mensajes que cuenta como trabajo. Subilo (15-20) si el tiempo registrado queda bajo |
| `DefaultNoteMinutes` | `60` | Duración de una nota que no la dice |
| `DailyMinutes` | `480` | Objetivo diario |
| `JiraProjects` | `[]` | Prefijos válidos al detectar claves (ej. `["PROY"]`). Se suman los de las claves del sprint. El primero es el proyecto del resumen de sprint: **obligatorio para `sprint_summary`** |
| `ReportsPath` | `~/.upjira/resumenes` | Dónde `sprint_summary` guarda la página HTML |

Sección `Report` (aspecto de la página de `sprint_summary`; sin configurar, sale con un estilo neutro):

| Clave | Default | Qué es |
|---|---|---|
| `Title` | `Review y planning` | Título del encabezado |
| `BrandName` | vacío | Texto del encabezado si no hay logo (p. ej. el nombre de la empresa) |
| `LogoPath` | `~/.upjira/logo.png` | Logo (png, jpg o svg); se embebe en la página |
| `TeamName` / `TeamInitials` | vacío | Equipo y avatar a la derecha del encabezado |
| `AccentColor` / `AccentSoftColor` | azul | Color de acento y su fondo suave (tema claro) |
| `AccentColorDark` / `AccentSoftColorDark` | azul | Ídem para tema oscuro |
| `TitleFont` / `TextFont` | `system-ui` | Fuentes de títulos y texto |
| `FontsStylesheetUrl` | vacío | Hoja de estilos que carga las fuentes (p. ej. Google Fonts) |
| `FooterText` | `Datos de Jira · …` | Pie de página |

Las reglas de trabajo del equipo (ceremonias, dailies, tipos de subtarea, épicas con reparto mínimo) van en
`%USERPROFILE%\.upjira\reglas.md`: los comandos `/horas-jira` y `/resumen-sprint` lo leen si existe.

Después de cambiar la configuración, reiniciá el servicio (ver [Mantenimiento](#mantenimiento)).

## Datos guardados y privacidad

- Todo queda local en `%USERPROFILE%\.upjira\tracking.db`, incluidas las notas de la libreta y las horas de Jira por día que muestra el widget. No se envía nada a ningún servicio salvo las consultas a Jira.
- Del prompt se guarda un recorte de 120 caracteres por prompt y 400 por sesión y día.
- Antes de guardar se quitan los recordatorios del sistema y las etiquetas, y se tapa como `[…]` cualquier palabra de 25+ caracteres sin espacios (tokens, JWT, secretos). Las claves Jira se extraen antes de tapar.
- Los comandos locales (`/compact`, `/model`, etc.) no se guardan como tema.
- El API token de Jira no se guarda en la base. Vive en la configuración del MCP de Claude Code (`~/.claude.json`) y viaja en headers a `localhost`.

## Mantenimiento

| Tarea | Cómo |
|---|---|
| Actualizar tras cambios de código | `tracking\install.ps1` (detiene, publica y vuelve a levantar) |
| Reiniciar | `Stop-Process -Name UpJira.McpServer` y luego `start-upjira.ps1` |
| Ver logs | `%USERPROFILE%\.upjira\logs\out.log` y `err.log` |
| Cambiar el API token | `claude mcp remove upjira --scope user` y volver a hacer el `claude mcp add` del paso 2 |
| Empezar de cero el registro | Detener el servicio y borrar `tracking.db*`. Al levantar, relee todos los transcripts que sigan en disco |
| Quitar el inicio automático | Borrar `UpJira.lnk` de `shell:startup` |
| Desinstalar | Detener, `claude mcp remove upjira --scope user`, borrar `%USERPROFILE%\.upjira`, `~/.claude/commands/horas-jira.md` y `UpJira.lnk` |

Claude Code borra los transcripts viejos según su configuración (`cleanupPeriodDays`, 30 días por defecto). Lo que ya
se registró en la base no se pierde.

## Problemas frecuentes

- **`/horas-jira` no aparece o las tools `upjira` no existen**: abrí una sesión nueva de Claude Code. Verificá `claude mcp list` y que el servicio escuche en 5100.
  Si no querés reiniciar la sesión, Claude puede usar `~/.upjira/upjira-call.py` desde Git Bash
  (`export UPJIRA_CFG="$(claude mcp get upjira)"` y `python ~/.upjira/upjira-call.py <tool> '<json>'`).
  El `claude` que se abre desde cmd o Python puede ser otro perfil sin el MCP: por eso la config se pasa desde bash.
- **`create_subtask` responde "Especifica un tipo de incidencia válido"** o la subtarea queda con caracteres raros
  (`configuraci�n`): la consola rompió los acentos. Pasalos escapados en el JSON (`Análisis (Subtarea)`).
  Si ya quedó mal un nombre, se corrige desde Jira o con un `PUT /rest/api/3/issue/<clave>` cuyo cuerpo salga de un archivo.
- **`find_candidates` con una clave (`PROY-123`) no devuelve nada**: busca por texto. Para ver el tipo, el padre o el
  responsable de claves conocidas, usá `GET /rest/api/3/search/jql` con `fields=summary,issuetype,parent,status,assignee`.
- **`sync_status` dice ✗ quedó en «…»**: el flujo de la subtarea no ofreció el paso siguiente (p. ej. *Finalizar* aparece solo si la subtarea está bien estimada). Movela a mano desde Jira.
- **`sync_status` no encuentra una subtarea**: solo mira subtareas asignadas a vos con horas cargadas en esa semana (lun–vie). Revisá la semana y el responsable.
- **Sacaste una nota y el día volvió a sumar 8h**: es lo esperado. El código completa el día con las sesiones registradas.
- **`Jira: sin credenciales`**: el MCP se registró sin headers. Volvé a registrarlo (paso 2).
- **`Jira: no se pudo consultar (401)`**: email o token incorrectos. Probalos con el curl del paso 2.
- **Día con `reg` muy bajo**: es normal, porque el tiempo activo solo pesa en el reparto. Si querés que refleje más, subí `IdleGapMinutes`.
- **Sesiones abiertas en carpetas padre** (ej. `Proyectos`, `Tools`) aparecen como proyecto propio. Mapealas con `map_topic` o abrí Claude en la carpeta del repo.
- **Varias filas `?` con los mismos candidatos**: los títulos del sprint son muy parecidos entre sí. Usá `map_topic` por repo.
- **El conector Atlassian de claude.ai no anda**: no hace falta, porque Jira va por este MCP con API token. Con un proxy local (`ANTHROPIC_BASE_URL`) los conectores de claude.ai se desactivan.
