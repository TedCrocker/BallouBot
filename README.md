# BallouBot

A modular Discord bot built with **.NET 10**, **Discord.Net**, **EF Core (SQLite)** and **Serilog**. It runs as a .NET Worker Service, and features are delivered as drop-in modules.

## Features (Modules)

| Module | Command | What it does |
|---|---|---|
| Welcome | `/welcome` | Auto-welcomes new members (plain text or embed) |
| Random Richard | `/richard` | DMs users about random famous Richards |
| Gif | `/findgif` | Search GIFs (Tenor, Giphy, RedGifs) and post them |
| Fact Check | `/factcheck` | AI-powered fact-checking of messages from watched users |
| Help | `/balloubot help` | Lists all modules and commands |
| Error Notify | `/balloubot errornotify @user` | DMs admins when the bot hits errors |
| Wowhead | `/wowhead` | Expands `[bracketed]` names into WoW: Forever tooltips |

---

## Initial Setup

### 1. Prerequisites

- [.NET 10 SDK](https://dotnet.microsoft.com/download)
- A Discord account and a server where you have **Administrator** (or Manage Server) permissions
- Git

### 2. Clone and build

```bash
git clone git@github.com:TedCrocker/BallouBot.git
cd BallouBot
dotnet build
```

### 3. Create a Discord application and bot

1. Open the [Discord Developer Portal](https://discord.com/developers/applications) and click **New Application**.
2. Go to **Bot** -> **Reset Token** and copy the token. **Never commit or share it.**
3. Under **Privileged Gateway Intents**, enable:
   - **Server Members Intent** (needed for welcome messages)
   - **Message Content Intent** (needed for Fact Check and Wowhead)
4. Go to **OAuth2 -> URL Generator**:
   - Scopes: `bot`, `applications.commands`
   - Bot permissions: View Channels, Send Messages, Send Messages in Threads, Embed Links, Read Message History, Use Slash Commands
5. Open the generated URL and add the bot to your (test) server.

More detail: [docs/SETUP.md](docs/SETUP.md).

### 4. Provide the bot token

Pick one (do not put a real token in the tracked `appsettings.json`):

```bash
# User secrets (recommended for development)
cd src/BallouBot.Host
dotnet user-secrets init
dotnet user-secrets set "Discord:Token" "YOUR_BOT_TOKEN_HERE"
```

```powershell
# Or environment variable (PowerShell)
$env:Discord__Token = "YOUR_BOT_TOKEN_HERE"
```

```bash
# Or environment variable (Linux/macOS)
export Discord__Token="YOUR_BOT_TOKEN_HERE"
```

The database defaults to a local SQLite file (`Data Source=balloubot.db`, see `appsettings.json`). Migrations are applied automatically on startup.

### 5. Run

```bash
cd src/BallouBot.Host
dotnet run
```

You should see log lines like `BallouBot connected to Discord.` and `All modules initialized. N module(s) loaded.`

> Global slash commands can take a while (up to an hour) to appear the first time. Restarting the bot or Discord (Ctrl+R) can help.

### Running with Docker (optional)

```bash
export DISCORD_TOKEN="YOUR_BOT_TOKEN_HERE"
docker compose up -d
```

`docker-compose.yml` pulls the image from GHCR; uncomment the `build:` section to build locally from the `Dockerfile`. Data and logs are stored in named volumes. See [docs/DEPLOYMENT.md](docs/DEPLOYMENT.md).

---

## Trying Out the Features (for testers)

Ideally use a throwaway server with the bot invited. Configuration commands are admin-only and respond ephemerally (only you see the reply).

Start with `/balloubot help` to see everything that is loaded.

### Welcome
```
/welcome channel #general
/welcome message Welcome to {server}, {user}! You are member #{membercount}.
/welcome preview
/welcome embed          (toggle embed mode)
/welcome color FF5733
/welcome title Greetings!
/welcome toggle         (enable/disable)
```
Then join the server with an alt account (or have a friend join) to see the real welcome message.

### Random Richard
```
/richard toggle
/richard preview        (sends you one Richard DM)
/richard send           (force-sends one to a random eligible user)
/richard frequency ...
/richard whitelist ...  /richard blacklist ...  /richard mode ...
/richard status
```
Make sure DMs from server members are enabled, or set `/richard fallback-channel`.

### Gif
```
/findgif config provider source:Tenor
/findgif config apikey key:YOUR_PROVIDER_KEY
/findgif config preview-count count:5
/findgif config status
/findgif search query:cats
```
You need an API key for the chosen provider (Tenor/Google, Giphy, etc.). Search shows a preview you can browse before posting.

### Fact Check
Requires an AI provider key (OpenAI, Anthropic, Google Gemini, or Azure OpenAI).
```
/factcheck provider name:OpenAI
/factcheck apikey key:YOUR_KEY
/factcheck model name:gpt-4o-mini
/factcheck endpoint url:...           (Azure OpenAI only)
/factcheck watch user:@someone
/factcheck channel channel:#general   (optional restriction)
/factcheck cooldown seconds:30
/factcheck toggle
/factcheck status
```
Then have the watched user post a factual claim in the monitored channel; the bot replies when the claim is judged false or misleading. Use `/factcheck list` and `/factcheck unwatch` to manage the watch list.

### Wowhead
```
/wowhead channel target:#wow
/wowhead toggle
/wowhead status
/wowhead lookup name:Thunderfury
/wowhead webhook url:<webhook-url>    (or "clear")
```
Then post a message like `Anyone have [Thunderfury, Blessed Blade of the Windseeker]?` in the configured channel to see the tooltip expansion.

### Error Notify
```
/balloubot errornotify user:@admin
```
The chosen admin receives a DM when the bot logs an error.

---

## Running the Automated Tests

Tests use [TUnit](https://tunit.dev/).

```bash
dotnet test                                                                                          # everything
dotnet test --project tests/BallouBot.Modules.Welcome.Tests/BallouBot.Modules.Welcome.Tests.csproj   # one project
```

See [docs/INTEGRATION_TESTING.md](docs/INTEGRATION_TESTING.md) for the integration tests.

## Project Layout

```
src/BallouBot.Core/      Interfaces, attributes, entities
src/BallouBot.Data/      EF Core DbContext and migrations (SQLite)
src/BallouBot.Host/      Entry point, hosted service, module loader
src/modules/             Module implementations (BallouBot.Modules.*)
tests/                   TUnit test projects
docs/                    Setup, deployment, module development, integration testing
```

To add a feature, see [docs/MODULE_DEVELOPMENT.md](docs/MODULE_DEVELOPMENT.md).

## Troubleshooting

- **"Discord bot token is not configured"** - set `Discord:Token` (step 4).
- **Slash commands don't appear** - wait for propagation, restart the bot, and confirm the invite included `applications.commands`.
- **Missing Access / Permissions** - re-check the invite permissions and the bot's role position.
- **Welcome/fact-check not firing** - confirm the privileged intents are enabled in the Developer Portal.

