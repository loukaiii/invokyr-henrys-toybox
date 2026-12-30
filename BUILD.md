# Building Henry's Toybox

Use PowerShell 7.2 or newer on Windows x64, Unity Editor 6000.3.14f1 or a compatible editor with the bundled Roslyn compiler, and your own Steam installation of Invokyr. Launch Invokyr once with BepInEx 6 IL2CPP to generate `BepInEx\interop\vhs.dll`, then close the game. The build references the local loader, .NET runtime and generated IL2CPP bindings. Game files and generated bindings stay on your machine.

The `ToyboxUtilities/` folder contains the [shared utility source](https://github.com/loukaiii/invokyr-toybox-utilities/tree/main/Source). Henry's Toybox uses the shared INI reader and the language helper for the Local lobby option. It has no keyboard or mouse shortcuts and registers no pause reminders. Everything builds into the same DLL.

The build embeds [the default INI](Defaults/invokyr-henrys-toybox.ini) in the DLL and copies it into each ZIP under `BepInEx/config/`. Edit that installed copy and restart the game to change settings.

Run this command from the repository root or the ZIP's `source` folder.

```powershell
$game = 'C:\Program Files (x86)\Steam\steamapps\common\Invokyr'
.\build.ps1 -GameFolder $game -Test
```

The script compiles `Mod/` into `Builds\invokyr-henrys-toybox.dll` and writes the versioned **Plugin** ZIP to `Builds`. With `-Test` it runs all managed checks in one process before packaging. The checks leave the game closed and the installation untouched.

| Option | Purpose |
| --- | --- |
| `-UnityData` | Point to a different Unity installation's `Editor\Data` folder. |
| `-Output` | Choose the output folder. |
| `-BuildOnly` | Skip packaging. |
| `-Test` | Run settings, guide, multiplier, weight, dice and item tests, plus event checkpoint storage, integrity and invalidation tests. |
| `-LoaderBase` | Also build the Win64 package using a verified copy of BepInEx 6.0.0-be.794 and its license and source notices. |
| `-BuildProbe` | Compile two separate IL2CPP test plugins into `Builds\Tests`. |

To build both packages, download the **Win64** ZIP from [Henry's Toybox releases](https://github.com/loukaiii/invokyr-henrys-toybox/releases) and pass its path to the script. Use the filename of the ZIP you downloaded.

```powershell
.\build.ps1 -GameFolder $game -Test -LoaderBase "$HOME\Downloads\invokyr-henrys-toybox-45.5.10-Win64.zip"
```

The script copies only the verified loader files from the supplied ZIP. Both packages contain one gameplay plugin, the editable INI, the guide, the license and complete mod source including tests.

**Versioning.** Use the last tested Invokyr version without its leading zero, then append the mod's patch number. For Invokyr `0.45.5`, publish `45.5.1` first and increment the patch on each republish (`45.5.2`, `45.5.3`, …). Update `Mod/HenrysToybox.cs` and the independent probe version in `Tests/CheckpointProbe.cs`. The script refuses to overwrite a different package with the same version.

## Source layout

| Where to look in `Mod/` | Responsibility |
| --- | --- |
| `HenrysToybox.cs`, `Settings.cs` | Plugin startup, Old Clock and INI parsing |
| `Lobby.cs` | Mid-run joining |
| `LocalMenu.cs`, `LocalHost.cs` | Optional Local hosting choice and loopback KCP transport |
| `Difficulty.cs`, `Monsters.cs`, `Dice.cs` | Player stats, economy, revivals, monster behavior and dice effects |
| `Events.cs`, `Items.cs`, `Draws.cs` | Event timing, item spawns and selection logic for events, items and table dice |
| `BoardWeights.cs` | Host selection of random house rules and curses |
| `EventCheckpoints.cs`, `CheckpointData.cs`, `CheckpointStore.cs` | Recovery hooks, board and team state, and file storage |

`Tests/` holds all checks. Files ending in `Tests.cs` run under `-Test`. Files ending in `Probe.cs` build under `-BuildProbe`. The checkpoint probe runs separately so it can also verify saved games with Henry's Toybox removed.

## Event recovery

1. The host captures the landed pawn and team state immediately before the event draw. Pending round points stay separate from the bank.
2. The checkpoint records the game version for reference. It checks the file format, hashes of the slot metadata and run entries, and the payload checksum on load. A flushed temporary file replaces the previous `.event` file. The base game's archive keeps its normal format.
3. Selecting a slot from the main menu while disconnected starts recovery. The host loads normally, then restores the run in the game room.
4. Opening the board restores the pawn and spent turn, skips the starter die and requests a fresh event. Wipes retire the extra checkpoint. With `AlwaysOldClock` enabled, the team retries the first board for free before the first shop or pays the configured cost to rewind to the shop.

## Optional offline checks

**Never install either probe in a playable game.** They run synthetic checks, write test data and exit the process. Use a disposable offline batch player with a separate product profile and only one probe at a time. Neither package includes compiled probes.

```powershell
.\build.ps1 -GameFolder $game -BuildOnly -BuildProbe
```

### Settings and gameplay

Use the `CamQA01` profile. Install only `invokyr-henrys-toybox.dll` and `invokyr-henrys-toybox.Probe.dll` in the test player's plugin folder. Put one mode name in `clock-qa-mode.txt` beside the executable. Start each run with the default INI and apply the changes below. Check `camera-check.txt` for a fresh final `PASS` and exit code 0. The save corruption cases deliberately emit retry errors.

| Mode | Changes to the test INI |
| --- | --- |
| `default` | The shipped INI enables only the Local menu hooks. Repeat with `Local = false` to check that no hooks are installed. |
| `intro` | Set `SkipEventIntro = true`. The probe checks local readiness, host setup callbacks, and unrelated text and waits using simulated guest and host roles. |
| `menu` | Run with each `DefaultLobbyType` value and repeat with `Local = false`. Checks initial selection, visible rows, switching and reopening without hosting. |
| `local` | Use the shipped INI. The probe checks the Public default, all three choices, reopening the menu and a KCP handshake on `127.0.0.1:27777`. It stops before loading gameplay and does not create an online lobby. |
| `fresh` | Start with an empty `invokyr-henrys-toybox.ini`. Check that the generated defaults behave like `default`. |
| `lobby` | Set `LobbyToggle = true`. |
| `clock` | Set `AlwaysOldClock = true`. |
| `difficulty` | Set `RemoveNegativeFaces = true`. |
| `weights` | Under `[Difficulty]`, set `HouseRuleBudgetMultiplier = 2`, `HouseRuleWeight.BrokenMirror = 3` and `CurseWeight.Darkness = 2`. Set `HouseRuleWeight.NoBlessing`, `HouseRuleWeight.BlizzardResume`, `CurseWeight.SharedLife` and `CurseWeight.NearDeath` to `0`. |
| `events` | Set `Weight.hunter = 0`, `Weight.snowman = 0` and `Weight.penguin = 3`. |
| `items` | Set `DiceSpawnMultiplier = 2`, `IdolSpawnMultiplier = 0.5`, `ItemWeight.Heal = 2`, `ItemWeight.Freeze = 0`, `IdolWeight.Camera = 3`, `IdolWeight.Lightning = 0` and `IdolWeight.TopDown = 2`. |
| `items-off` | Set both item spawn multipliers to `0`. |
| `dice` | Set `AlwaysOldClock = true` and `RemoveNegativeFaces = true`. |
| `losses` | Set `HealthLossMultiplier = 0.5`, `StaminaLossMultiplier = 2`, `FallDamageMultiplier = 0.5` and `DiceDropThreshold = 25`. Checks host damage, fall stacking, shared damage, die drops and local sprint, jump and recovery costs. |
| `losses-off` | Set `HealthLossMultiplier = 0`, `StaminaLossMultiplier = 0` and `DiceDropThreshold = 15`. |
| `heal-only` | Set only `HealDiceMultiplier = 2`. |
| `drop-only` | Set only `DiceDropThreshold = 25`. |
| `dice-tuning` | Set `HealDiceMultiplier = 0.5`, `DiceDropThreshold = 25`, `FallDamageMultiplier = 0.5` and `ReviveHealth.HealDice = 31`. |
| `dice-zero` | Set `HealDiceMultiplier = 0`, `DiceDropThreshold = 0`, `FallDamageMultiplier = 0` and `ReviveHealth.HealDice = 31`. |
| `table` | Set `AlwaysOldClock = true`, `BlessedFaceAdjustment = +3` and `CursedFaceAdjustment = -3`. |
| `revive` | Set `AlwaysOldClock = true`, `ReviveHealth.ReviveDice = 23`, `ReviveHealth.HealDice = 31`, `ReviveHealth.AutoReviveDice = 37`, `ReviveHealth.Mirror = 41`, `ReviveHealth.EndOfRound = 53` and `ReviveHealth.PhoenixDown = 67`. |
| `timers` | Set `AlwaysOldClock = true`, `ResumeIntervalMultiplier = 0.5` and `RespawnDelayMultiplier = 2`. |
| `off` | Set `AlwaysOldClock = true`, `ResumeIntervalMultiplier = 0` and `RespawnDelayMultiplier = 0`. |
| `pacing` | Set `MonsterSpawnDelayMultiplier = 2`, `MaxResumedEventsPerExpedition = 1` and `ResumeProbabilityMultiplier = 0.5`. |
| `pacing-off` | Set the three settings from `pacing` to `0`. |
| `no-rolls` | Set only `ResumeProbabilityMultiplier = 0`. |
| `balance` | Set `FallDamageMultiplier = 0.5`, `ShopPriceMultiplier = 0.5`, `HouseRuleBudgetMultiplier = 2` and `ScoreMultiplier = 2`. |
| `balance-low` | Use `balance` with `ScoreMultiplier = 0.5`. |
| `balance-off` | Set the four settings from `balance` to `0`. |
| `spawns` | Set `AlwaysOldClock = true`, `RewindCost = 500` and `DisableMonsterSpawns = true`. Use the weights from `events`. |
| `stats` | Set `AlwaysOldClock = true`, `LobbyToggle = true` and `RewindCost = 25%`. Use the weights from `events` and the waits from `timers`. Keep spawning enabled. Use `Monster.Penguin = Speed:0.5, Health:2, Damage:0.25, SightRange:0.33, HearingRange:0.75`. |

### Event checkpoints

Use `invokyr-henrys-toybox.EventProbe.dll` with a new seven-character profile name starting with `ES`. Create `offline-event-save.qa` beside the executable with three lines in order.

1. The profile name matching the last folder of the player's persistent data path.
2. One mode from the table.
3. A fresh GUID as 32 hexadecimal characters. Generate one with `[guid]::NewGuid().ToString('N')` and reuse it for the paired `combined` and `native` passes.

Start each mode from the default INI. Check `event-save-report.txt` for a final `PASS` with the matching mode and GUID, and check for exit code 0.

| Mode | Setup alongside the event probe | Check |
| --- | --- | --- |
| `disabled` | Henry's Toybox with defaults | No event hooks and an ordinary Classic wipe |
| `standalone` | Henry's Toybox with `SaveBeforeEventDraw = true` | Menu recovery with an older version marker, exclusion of in-session loads, slot renames, board mismatch rejection, pawn, health and pending figurine restoration, a single recovery draw and protection after a simulated item failure |
| `combined` | Henry's Toybox with `SaveBeforeEventDraw = true`, `AlwaysOldClock = true` and `RewindCost = 25%` | Free first-board retry and Classic and Endless shop rewinds charged once |
| `native` | Remove Henry's Toybox from the test player. Reuse the profile and GUID from `combined`. | Compare archive bytes and load both shops with the base game |

The fixture uses inactive objects, a simulated server flag, a supplied inventory and a synthetic board. It runs the game's pawn move receiver locally and checks that the path contains just the saved square. It skips the animation, opening interaction and actual event selection. Scene startup, live item placement and guest visuals need a gameplay check.

## Multiplayer checks

Use private lobbies and spare slots only. Remove both probes before starting the game.

For event recovery, set `SaveBeforeEventDraw = true`. Record the square and bank after two rolls, quit mid-event and load the same slot. Regroup in the game room and open the board. Verify the pawn position, one fresh event and the next legal turn. Repeat after visiting the shop, then with an unmodded guest. Enable `AlwaysOldClock`, wipe and verify the team returns to the shop. Finally, quit with a new event checkpoint and confirm the same slot loads at the shop without Henry's Toybox.

The die checks supply targets in place of physics, inspect the outgoing healing message and stop at the inventory's request to throw the selected die. For a live check, host with `dice-tuning` and have an unmodded guest join. With no healing modifiers, a 50 HP Heal die should restore 25 HP to an injured player and revive a nearby body at 31 HP. Have the guest hold a die and take eligible hits of 24 and 25 damage. Only the second hit should force a roll.

The pacing checks inspect the native spawn delay before a monster appears. The balance checks exercise a synthetic house-rule draw and the landing damage command. They supply stocked slots and skip scene setup, then pass price and score data through the game's initial and incremental Mirror messages. They check that a discounted consumable keeps its crossed-out price through two refills and compare the guest's projected payout with the host's bank settlement. These checks run in one process.

For a live check, run `pacing` and `balance` together on the host. Join with an unmodded guest. Compare landing HP, sale and original prices, repeat consumable purchases, board bonuses, round payouts and balances. Rejoin at the shop and verify them again. Compare the selected Endless rules on both screens. Check that at most one previous event returns during each expedition.

The offline item probe inspects the host pool, checks an unchanged client pool and passes synthetic item state through the game's Mirror writers and readers. It stops before actual network delivery. For a live check, use the `items` settings on the host. Compare dice, idol values and locations with an unmodded guest on the same game build. Check pickups, then repeat with a player joining after the expedition starts.

Use a disposable run without the probe. First confirm that a default host follows the game's normal join and game-over rules. Then enable both `LobbyToggle` and `AlwaysOldClock`, set the six HP values from `revive`, save the INI, restart the game and host a new lobby. Open the board, close the lobby and confirm a new guest cannot enter. Reopen it and have an unmodded guest on the same game build join. Confirm both players see the same room and board. Check a wipe after the first shop and a guest joining across the rewind. Compare guest HP after each revival with the six distinct test values. Verify puzzle exits with spawns disabled. Enable spawns with a single modified monster profile, save and restart. Compare it with the same monster at default settings, then watch a death respawn and a previous event resume.
