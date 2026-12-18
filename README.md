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
| Wowhead | `/wowhead` | Expands `[bracketed]` names and pasted Wowhead links into WoW: Forever tooltips |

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

You can also paste a Wowhead link and the bot replies with the same tooltip, e.g. `https://www.wowhead.com/forever/item=19019/thunderfury-blessed-blade-of-the-windseeker`. Supported links are `wowhead.com/item=ID`, `quest=`, `npc=`, `object=`, `spell=`, `zone=`, `achievement=`, `currency=` and `faction=`, with or without `/forever/` and with or without a trailing name slug. Links for other game versions (`/classic/`, `/wotlk/`, ...) and non-entity pages such as guides are ignored. Links and `[bracketed]` names share a limit of 3 tooltips per message.

#### Previewing Wowhead tooltips without Discord

`tools/BallouBot.Tools.WowheadPreview` runs the bot's real tooltip formatting and renders the embed as an HTML page that mimics Discord's look (quality colour border, icon, coloured ANSI text). No bot token needed.

```bash
# Render the saved samples in tools/BallouBot.Tools.WowheadPreview/samples/*.json (offline)
dotnet run --project tools/BallouBot.Tools.WowheadPreview

# Render a specific sample file
dotnet run --project tools/BallouBot.Tools.WowheadPreview -- path/to/sample.json

# Fetch real tooltips from Wowhead by name
dotnet run --project tools/BallouBot.Tools.WowheadPreview -- --live "Thunderfury" "Lazy Peons"

# Preview what the bot posts when someone pastes a Wowhead link
dotnet run --project tools/BallouBot.Tools.WowheadPreview -- --link https://www.wowhead.com/forever/item=19019
```

Run these from the repo root. You only need the .NET 10 SDK (`--live` also needs internet). Note the `--` before the tool's own options; without it `dotnet` tries to read them as its own flags.

Options:
- `--no-open` skips launching the browser.
- `--out file.html` chooses the output path (default `wowhead-preview.html` in the current directory, git-ignored).
- `--live` searches by name the way the bot does, so a short name like `Thunderfury` may match a spell instead of the sword. Use the full name for a specific item.

Iterating on the look:
1. Edit `src/modules/BallouBot.Modules.Wowhead/Handlers/WowheadMessageHandler.cs` (`FormatTooltipForDiscord` for the text, `BuildEmbed` for title, colour and thumbnail).
2. Re-run the command (it rebuilds automatically) and refresh the browser tab. The formatted text is also printed to the console.

Testing your own tooltip: copy `samples/thunderfury.json`, edit its fields (`type`, `id`, `name`, `quality` 0-7, `icon`, `tooltipHtml`), and pass the file path as shown above. Quality 0-7 maps to Poor, Common, Uncommon, Rare, Epic, Legendary, Artifact and Heirloom colours.

The HTML is an approximation of Discord, so do a final check in Discord itself. Formatting logic is also covered by the automated Wowhead tests (`dotnet test --project tests/BallouBot.Modules.Wowhead.Tests/BallouBot.Modules.Wowhead.Tests.csproj`).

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

