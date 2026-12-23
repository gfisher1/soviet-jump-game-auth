# SJG Auth Bypass

Revives **Soviet Jump Game** (Steam AppID `1072710`) after its live services shut
down. The game's login chain (`Steam → PlayFab → api.fantasticpassion.games`) is
dead, so the client hangs forever on the authentication screen. This mod
short-circuits that gate so the game reaches the main menu, plays **Practice**,
and hosts a **local bot match**.

This is the **auth half** of the old `soviet-jump-game-patch`. It does not talk to
any server — for online play, install **SJG Server Connect** on top of it.

## What it does

- Brings Steam up (the menu needs it) and skips the failing PlayFab login.
- Injects a synthetic offline PlayFab session + title data.
- Stubs the local player's PlayFab customization fetch so spawning doesn't abort.
- Makes the local bot match behave (server player, bot count, palette crash, etc.).
- Unlocks the developer console.

## Fixes

- **Character lock** — offline there is no PlayFab economy, so the game had no
  skins to offer and you were stuck on one character. This rebuilds a local
  character catalog from the game's own assets and lets you switch (default
  hotkey **F7**).
- **Closing wall at ~80% of the map** — the wall was given a head start
  (`Wall.UnitsGrownOffset`) computed from the whole world width, so on the small
  maps the revived client plays it spawned already covering most of the map and
  killed anyone who touched it. The head start is now removed (configurable).

## Controls

| Input | Action |
| --- | --- |
| `PRACTICE` | Play the tutorial offline |
| `MATCHMAKING` | Host a local bot match |
| **F8** | Host a local bot match from anywhere |
| **F7** | Cycle your character |

## Configuration

`BepInEx/config/games.gfi.sjg.auth.cfg`:

| Key | Default | Meaning |
| --- | --- | --- |
| `General.ForceDeveloper` | `true` | Unlock the dev console |
| `LocalMatch.HostLocalMatches` | `true` | Allow local bot matches |
| `LocalMatch.MatchMap` | `Soviet Jump Game Map A` | Map to host |
| `LocalMatch.BotCount` | `20` | Bots in a local match |
| `LocalMatch.HostPort` | `42010` | UDP port |
| `LocalMatch.HostHotkey` | `F8` | Host hotkey |
| `Fixes.UnlockCharacters` | `true` | Fix the character lock |
| `Fixes.CycleCharacterHotkey` | `F7` | Character-cycle hotkey |
| `Fixes.FixWallHeadStart` | `true` | Fix the wall head start |
| `Fixes.WallHeadStartOverride` | `0` | Head start in units (0 = none) |

## Requires

- **BepInEx 5** (x64)
- **SJG API** (`gfisher-SJG_API`)

## License

MIT. Reverse-engineered for interoperability and preservation, using a legally
purchased copy. No game assets included.
