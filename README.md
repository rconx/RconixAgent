<p align="center">
  <a href="https://rconix.gg">
    <picture>
      <source media="(prefers-color-scheme: dark)" srcset=".github/assets/logo-dark.svg">
      <img src=".github/assets/logo-light.svg" alt="Rconix" width="320">
    </picture>
  </a>
</p>

<h3 align="center">CS2 admin panel plugin for CounterStrikeSharp</h3>

<p align="center">
  The official CounterStrikeSharp plugin for <a href="https://rconix.gg">Rconix</a>, the web admin panel for Counter-Strike 2 servers: web RCON, bans across all your servers, admin roles, performance monitoring and player analytics.
</p>

<p align="center">
  <a href="https://rconix.gg"><b>Website</b></a> ·
  <a href="https://github.com/rconx/RconixAgent/releases/latest"><b>Download</b></a> ·
  <a href="#quick-start"><b>Quick start</b></a> ·
  <a href="#in-game-commands"><b>Commands</b></a>
</p>

---

## What is Rconix?

Rconix is a **web admin panel for Counter-Strike 2 (CS2) servers**. Running a CS2 community usually means switching between RCON tools, admin plugins, log files, spreadsheets and Discord. **Rconix puts all of that in one place.** Monitor your servers, investigate players, enforce bans across every server, manage your admins and see which servers keep players coming back. It's free for one server.

This plugin is the **Rconix Agent**. Install it on each CS2 server and that server appears in your Rconix admin panel. The agent opens an **outbound** connection to Rconix, so you don't need to open a port, expose RCON or change your firewall. Rconix works with your existing host. It doesn't replace it.

### Operate: know what's happening, then act

- Live status for every server: players, map, CT/T score, round, uptime and installed plugins.
- CPU, memory, network, player ping and **tick time** (average, p99, late ticks) for each server.
- A **web RCON console** in the browser, with live output.
- **Change maps** from the dashboard, including Steam Workshop maps.
- A project overview that flags servers needing attention: offline, overloaded or slow.

### Moderate: one player history, one ban across your network

- Search every player who has joined any of your servers, by nickname, SteamID or profile link.
- A full **player timeline**: sessions, chat (including team chat), kicks, bans and unbans.
- **Project-wide bans**: ban once and the ban applies on every server in your project. You can also ban players who are offline.
- Bans issued in game are synced back to the dashboard.
- Invite staff via Steam and give them a role (**Owner, Admin, Moderator, Viewer**). Their in-game admin rights follow automatically.

### Understand: see who plays and who comes back

- Unique and new players, player hours, peak online and **7-day return rate**, each compared with the previous period.
- **Cohort retention**: how many new players come back after a week or a month.
- A heatmap of your busiest hours, with a hint about the best time to run events.
- How players move between your servers, which maps are most popular and a ranking of your servers.

👉 **[Get started with the CS2 admin panel at rconix.gg](https://rconix.gg)**

---

## Quick start

You need a CS2 dedicated server with [Metamod:Source](https://www.sourcemm.net/downloads.php?branch=dev) and [CounterStrikeSharp](https://github.com/roflmuffin/CounterStrikeSharp) **v1.0.369 or newer** installed. The server needs outbound internet access.

### 1. Add your server in Rconix

Sign in at **[rconix.gg](https://rconix.gg)** with Steam and click **Add server**. Copy the **auth token** it shows you.

### 2. Install the plugin

Download `RconixAgent.zip` from the **[latest release](https://github.com/rconx/RconixAgent/releases/latest)** and extract it into your server's `game/csgo/` folder. You should end up with:

```
game/csgo/addons/counterstrikesharp/plugins/RconixAgent/RconixAgent.dll
```

### 3. Paste your token

Start or restart the server once. The plugin creates its config file at:

```
game/csgo/addons/counterstrikesharp/configs/plugins/RconixAgent/RconixAgent.json
```

Open the file and replace `CHANGE_ME_AGENT_AUTH_TOKEN` with your token:

```json
{
  "AuthToken": "paste-your-token-here",
  "ConfigVersion": 1
}
```

### 4. Restart the server

That's it. Your server page in Rconix updates as soon as your server connects.

> **Keep your token private.** It identifies your server to Rconix. If it leaks, regenerate it in the server's settings in Rconix: the old token stops working immediately.

---

## In-game commands

Your Rconix team members get in-game admin rights automatically, based on their role in the project. The commands also work for admins you've already set up in CounterStrikeSharp who have the right flags.

| Command | Chat | Who can use it | What it does |
|---|---|---|---|
| `css_rconix` or `css_admin` | `!rconix` or `!admin` | `@css/kick` or `@css/ban` | Opens the **Rconix admin menu** so you can kick or ban a player in a few clicks. |
| `css_kick <player>` | `!kick <player>` | `@css/kick` | Kicks a player. |
| `css_ban <player> <duration> [reason]` | `!ban <player> <duration> [reason]` | `@css/ban` | Bans a player on **every server in your project**. |

- **`<player>`**: a nickname (or at least 3 characters of one) or a Steam ID (`76561198000000000`, `STEAM_0:1:123` or `[U:1:123]`). `css_ban` also accepts the Steam ID of a player who isn't on the server.
- **`<duration>`**: for example `30m`, `12h`, `7d`, `2w`, `1mo` or `1d6h`, or `permanent`.
- **`[reason]`**: optional. Only your team can see it in Rconix. Put a reason with spaces in quotes, like `"Toxic behavior"`.
- Typing `!command` in chat shows the command to everyone. Typing `/command` keeps it hidden.
- Kicks and bans go through Rconix, so they appear in the player's history and the event log.

---

## Configuration

**You only need `AuthToken`.** Every other setting has a sensible default, and most servers never need to change one.

<details>
<summary><b>Advanced settings</b> (optional)</summary>

<br>

Add any of these to `RconixAgent.json` to change the default. Then restart the server.

| Setting | Default | Description |
|---|---|---|
| `AuthToken` | — | **Required.** Your server's token from Rconix. |
| `RconServerManagementEnabled` | `true` | Lets Rconix read and change `rcon_password`, so you can manage RCON from the dashboard. Set it to `false` to manage RCON yourself. |
| `LanguageSyncEnabled` | `true` | Sets the in-game language of project members to the one they chose on Rconix. A player who already chose another language with `!lang` keeps it. Set it to `false` to ignore the language Rconix sends. |
| `BanDurations` | `["30m", "1h", "1d", "1w", "1mo", "permanent"]` | The ban durations in the admin menu. Admins can still type a custom duration. |
| `BanReasons` | `["Cheating", "Griefing", "Toxic behavior", "Spam"]` | The ban reasons in the admin menu. Each one can be up to 128 bytes. Admins can still type a custom reason. |
| `Roles` | see below | The in-game permissions each Rconix role gets. |
| `ReportIntervalSeconds` | `60` | How often, in seconds, the agent sends server metrics such as CPU, memory and tick time. Must be more than `30`. `0` turns metrics off, which leaves your dashboard charts empty. |
| `BannedPlayersCacheSize` | `1000` | How many recent bans the agent remembers, for up to 5 minutes each, so it can kick a banned player who rejoins straight away without asking Rconix. `0` turns this off. |
| `LogLevel` | `Information` | How much the plugin logs: `Trace`, `Debug`, `Information`, `Warning`, `Error` or `Critical`. Use `Debug` when you report a problem. |
| `ServerUrl` | `wss://agent.rconix.gg/cs2/cssharp` | The address the agent connects to. Don't change it unless Rconix support asks you to. |

#### Roles

Each project member gets these CounterStrikeSharp admin flags, groups and immunity on your servers, depending on their role in Rconix:

| Role | Flags | Immunity |
|---|---|---|
| `OWNER` | `@css/root`, `@css/kick`, `@css/ban` | 100 |
| `ADMIN` | `@css/kick`, `@css/ban` | 75 |
| `MODERATOR` | `@css/kick`, `@css/ban` | 50 |
| `VIEWER` | — | 25 |

To change a role, add it under `Roles`. A role you leave out keeps its defaults. Flags start with `@` and groups start with `#`. Players can't kick or ban someone whose immunity is higher than their own.

#### Example

```json
{
  "AuthToken": "paste-your-token-here",
  "BanReasons": ["Cheating", "Toxic behavior", "Camping spawn"],
  "Roles": {
    "MODERATOR": { "Flags": ["@css/kick", "@css/ban", "@css/chat"], "Groups": [], "Immunity": 50 },
    "VIEWER": { "Flags": ["@css/reservation"], "Groups": ["#css/vip"], "Immunity": 25 }
  },
  "ConfigVersion": 1
}
```

</details>

---

## What data the agent sends

To provide these features, the agent sends Rconix:

- **Players:** Steam IDs, nicknames, IP addresses, connect and disconnect times, team, ping, and kills, deaths and assists.
- **Chat:** all-chat and team-chat messages.
- **Moderation:** kicks and bans issued on the server.
- **Server:** hostname, address, map, score and round, installed plugins, CS2, Metamod:Source and CounterStrikeSharp versions, and CPU, memory, network and tick-time metrics.
- **RCON:** the current `rcon_password`, only while `RconServerManagementEnabled` is on.

Only members of your Rconix project can see this data, depending on their role.

**Privacy and terms.** Using the agent with Rconix is subject to the [Terms of Service](https://rconix.gg/terms). Rconix handles the data above as described in the [Privacy Policy](https://rconix.gg/privacy) and processes your players' data on your behalf under the [Data Processing Agreement](https://rconix.gg/dpa). If a privacy law like the GDPR applies to your community, you may need to tell your players that their data is collected.

---

## Troubleshooting

**The server doesn't connect.**
Check the server console for lines from `RconixAgent`. Make sure the token matches the one Rconix shows and that the server can reach `agent.rconix.gg` on port 443 (outbound).

**The console says "RconixAgent is not started: the config is invalid".**
The message lists each problem. Fix them in `RconixAgent.json`, then restart the server.

**The plugin doesn't appear in `css_plugins list`.**
Check that Metamod:Source and CounterStrikeSharp load (`meta list`) and that the plugin is in `addons/counterstrikesharp/plugins/RconixAgent/`.

Still stuck? Email us at **[support@rconix.gg](mailto:support@rconix.gg)**, or [open an issue](https://github.com/rconx/RconixAgent/issues/new) in this repository. Please include your server console output with `"LogLevel": "Debug"` turned on.

Found a security problem? Please report it privately, as [SECURITY.md](SECURITY.md) describes, not in a public issue.

---

## Building from source

Most servers should use the [latest release](https://github.com/rconx/RconixAgent/releases/latest). Build the plugin yourself if you want to change it or check what it does.

You need the [.NET 10 SDK](https://dotnet.microsoft.com/download). From the root of the repository, run:

```bash
dotnet build RconixAgent/RconixAgent.csproj --configuration Release
```

The plugin is built into `RconixAgent/bin/Release/net10.0/`. Copy the three files from there (`RconixAgent.dll`, `RconixAgent.deps.json` and `RconixAgent.pdb`) into your server's plugin folder, then restart the server:

```
game/csgo/addons/counterstrikesharp/plugins/RconixAgent/
```

To run the tests, which don't need a CS2 server:

```bash
dotnet test
```

Want to contribute a fix, a feature or a translation? See [CONTRIBUTING.md](CONTRIBUTING.md).

---

## License

The Rconix Agent is open source under the [MIT License](LICENSE).

The license covers this plugin's code only. It doesn't cover the Rconix name or logo, or the hosted Rconix service at [rconix.gg](https://rconix.gg). If you publish a modified version, please give it a different name so users don't mistake it for the official agent.

---

<p align="center">
  <a href="https://rconix.gg">rconix.gg</a> · Made for CS2 communities
</p>
