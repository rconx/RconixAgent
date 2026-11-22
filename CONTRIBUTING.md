# Contributing to the Rconix Agent

Thanks for helping. Bug fixes, translations and improvements are all welcome.

- **Found a bug or have an idea?** [Open an issue](https://github.com/rconx/RconixAgentPlugin/issues/new).
- **Found a security problem?** Don't open an issue. Follow [SECURITY.md](SECURITY.md) instead.
- **Planning a larger change?** Open an issue first, so we can agree on the approach before you write the code. This matters most for anything that changes the messages the agent exchanges with Rconix (`RconixAgent/Protocol`): the Rconix server isn't in this repository, so such a change can't be merged until the server supports it.

## Build and test

You need the [.NET 10 SDK](https://dotnet.microsoft.com/download). You don't need a CS2 server to build the plugin or run the tests.

```bash
dotnet build
dotnet test
```

To try your build on a real server, see [Building from source](README.md#building-from-source).

## Before you open a pull request

CI runs these checks, and a pull request can't be merged until they pass. Run them locally first:

```bash
dotnet format whitespace RconixAgent/RconixAgent.csproj --verify-no-changes
dotnet format style RconixAgent/RconixAgent.csproj --verify-no-changes
dotnet build RconixAgent/RconixAgent.csproj --configuration Release -warnaserror
dotnet test
```

- The two `dotnet format` commands only report problems. Remove `--verify-no-changes` to fix them.
- The build runs the Roslyn, Sonar and Meziantou analyzers, and **any warning fails it**. The code style they enforce is in [.editorconfig](.editorconfig).

## How the code is organised

| Folder | What it holds |
|---|---|
| `RconixAgent/Game` | `IGameServer`, the agent's view of the game, and its CounterStrikeSharp implementation. |
| `RconixAgent/Services` | The WebSocket connection to Rconix, the periodic reports, roles and moderation. |
| `RconixAgent/Handlers` | What the agent does with each message Rconix sends. |
| `RconixAgent/Commands`, `RconixAgent/Menus` | The in-game commands and the admin menu. |
| `RconixAgent/Protocol` | The message format and the payload of each message. |
| `RconixAgent/Localization`, `RconixAgent/lang` | The texts shown to players and their translations. |
| `RconixAgent/Config` | The settings of `RconixAgent.json` and their validation. |
| `RconixAgent.Tests` | The tests, in the same folders as the code they cover. |

Two rules hold the design together. Please keep to them:

1. **The agent reaches the game through `IGameServer`.** Only `CounterStrikeSharpGameServer` talks to the running game, which is what lets everything else be tested without a game server. If your change needs something new from the game, add it to the interface.
2. **The game is only touched on the main game thread, and the main game thread does as little as possible.** Game state (players, convars, admin data) is read and changed there. Network I/O, parsing and serialization run on background threads. Use `IGameServer.RunOnGameThread` to get from one to the other.

## Tests

The tests use xUnit and NSubstitute. The connection tests talk to a real WebSocket server on a local port (`RconixAgent.Tests/Support/AgentServer.cs`).

- Add or update tests with every change in behaviour.
- `CounterStrikeSharpGameServer` can only run inside a game server, so it has no tests. If you change it, say in the pull request how you tried it on a real server.

## Translations

The texts players see are in `RconixAgent/lang/<language>.json`, one file per language, and are built into the plugin.

- **To fix a translation,** edit the file of that language.
- **To add a language,** copy `en.json` to `<language code>.json` (for example `it.json`) and translate the values. The file is picked up automatically. A language file also serves its regional variants, so `pt.json` is used for `pt-BR`.

In both cases:

- Keep every key, and keep the placeholders (`{0}`, `{1}`) and the color tags (`{green}`, `{lightred}`) of the English text.
- Durations have one text per plural form: `.one`, `.few`, `.many` and `.other`. Provide the forms your language uses. If its plural rules differ from English, they may need adding to `PluralCategory` in `RconixAgent/Localization/LocalizationExtensions.cs`.
- Run `dotnet test`. It checks that every language has every message, with the same placeholders as English and the plural forms it needs.

## Pull requests

- Branch from `master`, and keep each pull request to one change.
- Say what the change does, why, and how you tested it.
- **Write the title for server owners.** Release notes are built from the titles of merged pull requests, so "Kick banned players who rejoin within 5 minutes" is better than "Add cache".

By contributing, you agree that your contribution is licensed under the [MIT License](LICENSE).
