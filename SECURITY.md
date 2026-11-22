# Security policy

The Rconix Agent runs inside your CS2 server and holds two secrets: the **auth token** that identifies the server to Rconix, and, while `RconServerManagementEnabled` is on, the server's **`rcon_password`**. We take reports about it seriously.

## Reporting a vulnerability

**Please don't open a public issue or pull request for a security problem.** Report it privately instead, in either of these ways:

- **GitHub:** open the [Security tab](https://github.com/rconx/RconixAgentPlugin/security) of this repository and click **Report a vulnerability**.
- **Email:** write to [support@rconix.gg](mailto:support@rconix.gg) with a subject that starts with `Security`.

A useful report includes:

- The agent version. `css_plugins list` shows it, and the agent logs it when it loads.
- The CounterStrikeSharp version and the server's operating system.
- What an attacker can do, and what they need to do it (for example, to be a player on the server).
- Steps to reproduce it, or a proof of concept.
- The relevant part of `RconixAgent.json` and of the server console, **with the auth token and any passwords removed**.

We'll confirm that we received your report, tell you what we found, and let you know when a fix is released. Please give us the chance to release that fix before you publish the details. We're glad to credit you in the release notes, unless you'd rather we didn't.

## Supported versions

Security fixes go into the [latest release](https://github.com/rconx/RconixAgentPlugin/releases/latest) only. If you run an older version, update before you report: the problem may already be fixed.

## What is in scope

This policy covers the code in this repository. Examples of what we want to hear about:

- The auth token or `rcon_password` reaching somewhere it shouldn't: the server console or log files, other players, or any host other than the configured Rconix server.
- A player getting admin permissions, or kicking or banning someone, without the Rconix role or CounterStrikeSharp flags that allow it.
- A player, or anyone other than the Rconix server the agent is connected to, making the agent run console commands, change convars or change the map.
- A player or a malformed message crashing or freezing the game server through the agent.

The agent trusts the Rconix server it connects to (`ServerUrl`). By design, that server can kick players, grant the permissions you configured under `Roles`, change the map, and, while `RconServerManagementEnabled` is on, read and change `rcon_password`. Those are features. A way for it to do more than that, such as running arbitrary console commands, is a vulnerability.

Not covered here:

- **The Rconix website, dashboard and hosted service.** Email [support@rconix.gg](mailto:support@rconix.gg) about those.
- **CounterStrikeSharp, Metamod:Source and CS2 itself.** Report those to their own projects.
- **Someone who can already read your server's files reading the token from `RconixAgent.json`.** Keep that file private, as you would `server.cfg`.

## If your auth token leaks

Regenerate it in the server's settings in Rconix. The old token stops working immediately. Then put the new token into `RconixAgent.json` and restart the server.
