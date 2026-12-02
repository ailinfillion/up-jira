# UpJira

Carga de horas en Jira Cloud por lenguaje natural. Escribís algo como *"hoy 3h en PROJ-123 arreglando el bug de
login"* y un agente con Claude (usando MCP) busca el issue en Jira y carga el worklog por vos.

## Arquitectura

```
web/         React + Vite + MUI (chat, login propio, conexión con Jira) — servido por nginx en Docker
api/         ASP.NET Core — login propio (email/password + JWT), orquesta el loop de
             tool-use de Claude, EF Core + SQL Server
mcp-server/  ASP.NET Core — servidor MCP (HTTP/SSE) que expone tools de Jira
             (search_issues, get_my_issues, get_projects, log_work, get_my_worklogs; sync_status para estados;
             sprint_summary para la review/planning)
             + API local /api/notes para la libreta
widget/      WPF (.NET 10) — libreta de trabajo de escritorio: notas por día que /horas-jira usa como pista
             (ver docs/registro-horas.md#libreta-de-trabajo-widget)
```

Flujo: `web` → JWT propio → `api` (`ChatController`) → Claude (Messages API, tool use) →
`mcp-server` (por HTTP, con el API token de Jira del usuario en headers) → Jira Cloud REST API.

Cada usuario se crea una cuenta en la app (email/password) y por separado conecta su Jira pegando
su propio **API token** de Atlassian (Settings → Conexión con Jira). El backend lo guarda
**encriptado** (ASP.NET Data Protection) por usuario en SQL Server, así cada request a Jira se
hace con los permisos de quien está usando la app — no hay una cuenta compartida, y no hace falta
registrar ninguna app OAuth en Atlassian.

---

## Opción A — Todo con Docker (recomendado para levantarlo en otra máquina)

Un solo `docker-compose.yml` levanta los 4 servicios: SQL Server, mcp-server, api, y web (servido
por nginx, que proxea `/api/*` a la api — así el frontend no necesita saber IPs ni puertos, todo
queda en el mismo origen).

**Requisitos en la otra máquina:** solo Docker + Docker Compose. Nada de .NET ni Node instalado.

```bash
git clone <este-repo>
cd upjira
cp .env.example .env
# editá .env: contraseña de SQL, tu Claude API key, y un JWT signing key random (32+ caracteres)
docker compose up -d --build
```

La api aplica las migraciones de EF Core sola al arrancar (`Database.Migrate()` en `Program.cs`),
no hace falta correr nada a mano.

Abrí **http://localhost:8080** (o `http://IP-DE-LA-MAQUINA:8080` si es otra máquina en la red).
Creá una cuenta, conectá tu Jira (URL del sitio + email + API token), y listo.

Puertos publicados: `8080` (web/nginx), `5209` (api, útil para debug directo), `5100` (mcp-server,
ídem), `1433` (SQL Server). Si vas a exponer esto más allá de tu red local, poné algo delante
(reverse proxy con TLS) — tal como está, todo es HTTP plano.

Variables en `.env` (ver `.env.example`):

| Variable | Qué es |
|---|---|
| `SQL_SA_PASSWORD` | Password del usuario `sa` de SQL Server |
| `CLAUDE_API_KEY` | API key de [console.anthropic.com](https://console.anthropic.com) |
| `CLAUDE_MODEL` | Modelo a usar (default `claude-sonnet-5`) |
| `JWT_SIGNING_KEY` | Clave random, mínimo 32 caracteres, para firmar los JWT de sesión |
| `FRONTEND_URL` | Origen del frontend, para CORS (no crítico ya que nginx proxea same-origin) |

Para actualizar tras un cambio de código: `docker compose up -d --build`.
Para bajar todo (y borrar los volúmenes, o sea la DB): `docker compose down -v`.

## Opción B — Modo desarrollo (sin Docker, corriendo cada servicio suelto)

Útil si estás tocando código y querés hot-reload.

### Prerrequisitos

- .NET SDK 10
- Node.js 20+
- Docker, solo para SQL Server (`docker compose up -d sqlserver`) — o una instancia propia
- Una API key de Claude

### 1. Levantar SQL Server

```bash
docker compose up -d sqlserver
```

### 2. Configurar secretos del backend (`api/`)

No pongas claves reales en `appsettings.json`. Usá `dotnet user-secrets`:

```bash
cd api
dotnet user-secrets init
dotnet user-secrets set "Claude:ApiKey" "TU_ANTHROPIC_API_KEY"
dotnet user-secrets set "Jwt:SigningKey" "una-clave-random-de-al-menos-32-caracteres"
```

### 3. Crear la base de datos

```bash
cd api
dotnet ef database update
```

(La migración inicial ya está generada en `api/Data/Migrations/`. También se aplica sola al
arrancar la api, así que este paso es opcional.)

### 4. Correr los tres servicios

En tres terminales separadas, desde la raíz del repo:

```bash
# Terminal 1 — servidor MCP (expone las tools de Jira)
cd mcp-server && dotnet run

# Terminal 2 — backend (orquesta Claude + MCP)
cd api && dotnet run

# Terminal 3 — frontend
cd web && npm install && npm run dev
```

Abrí [http://localhost:5173](http://localhost:5173).

---

## Registro de sesiones de Claude Code y propuesta semanal (`mcp-server/Tracking`)

El `mcp-server` también corre un servicio en segundo plano (`TranscriptScanner`) que cada 60 s lee los
transcripts locales de Claude Code (`~/.claude/projects/**/*.jsonl`, incluidos subagentes) y guarda en SQLite
(`~/.upjira/tracking.db`), por sesión y día: tiempo activo (huecos de más de 10 min entre mensajes no suman),
tokens (deduplicados por `message.id`), tokens de subagentes, tema (primeros prompts, con secretos tapados) y
claves Jira encontradas en la rama git o en los prompts. No llama a ningún modelo: registrar no gasta tokens.

Tools nuevas (devuelven texto compacto; el cálculo lo hace el código):

| Tool | Qué hace |
|---|---|
| `weekly_hours` | Propuesta lun-vie: 8h/día menos lo ya cargado en Jira, repartidas entre notas del usuario y sesiones registradas (redondeo 15 min) |
| `set_sprint_keys` | Registra las claves del sprint ("CLAVE - título") para asignar sesiones/notas por parecido de palabras |
| `map_topic` | Fija "texto → clave" (repo, tema o nota) para las próximas propuestas |
| `find_candidates` | Candidatos de clave con tipo, estado, responsable y cadena de padres (subtarea ← tarea ← épica) |
| `remove_note` | Borra notas de un día |

Instalación rápida (Windows): `powershell -ExecutionPolicy Bypass -File tracking\install.ps1 -Autostart` publica el
servicio en `%USERPROFILE%\.upjira`, lo deja corriendo en `http://localhost:5100`, lo agrega al inicio de Windows e
instala el comando `/horas-jira`. Después se registra el MCP global con
`claude mcp add --transport http --scope user upjira http://localhost:5100/mcp` más los headers de Jira.

**Guía completa** (instalación, uso de `/horas-jira`, cómo se arma la propuesta, configuración, privacidad,
mantenimiento y problemas frecuentes): [docs/registro-horas.md](docs/registro-horas.md).

## Notas / limitaciones conocidas

- El key ring de ASP.NET Data Protection (con el que se encriptan los API tokens de Jira en la
  DB) se persiste sin encriptar en disco (`api/keys/` local, o el volumen `upjira-api-keys` en
  Docker) — es el comportamiento default fuera de Azure/IIS. Quien tenga acceso a ese volumen
  podría leer la clave. Para un despliegue más allá de tu equipo, sumar
  `.ProtectKeysWithCertificate(...)` en `Program.cs`.
- `Microsoft.OpenApi` 2.0.0 (dependencia transitiva del template de ASP.NET Core para generar el
  doc de OpenAPI en desarrollo) tiene un advisory de severidad alta (ReDoS) sin una versión
  parcheada compatible con este SDK todavía. No se usa en producción (solo `app.MapOpenApi()` en
  `Development`), pero si te importa, sacá `builder.Services.AddOpenApi()` / `app.MapOpenApi()`
  de `api/Program.cs`.
- El historial que se muestra en el chat es la conversación completa (`ChatMessage` en SQL
  Server), no una vista directa de los worklogs de Jira. Para eso el asistente tiene la tool
  `get_my_worklogs`, que podés pedirle explícitamente ("¿cuántas horas cargué esta semana?").
- Las contraseñas de la app se guardan con PBKDF2-SHA256 (210k iteraciones) — ver
  `api/Services/PasswordHasher.cs`. No hay recuperación de contraseña ni verificación de email
  todavía; para un uso más allá de tu equipo interno, es lo primero que habría que sumar.
