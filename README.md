# Henry's Toybox for Invokyr

- **[Lobby controls](#lobby)** — Choose your default lobby type, host locally or open and close an online lobby to new players mid-run.
- **[Shop retries](#clock-no-game-over)** — Rewind to the last shop after a team wipe, for free or at a cost you set.
- **[Event checkpoints](#event-checkpoints)** — Resume from the last board square after an interruption. The game draws the event again.
- **[Difficulty](#player-health-stamina-prices-and-scoring)** — Adjust damage, stamina costs, [revival health](#revival-health), shop prices and score payouts.
- **[Monsters](#monster-stats)** — Tune each monster’s stats, change [spawn and respawn delays](#monster-timing-and-returning-events) or [disable monster spawns](#monster-spawns-and-dice).
- **[Events](#events)** — Skip intros, change how often each event appears and limit how many past events return.
- **[House rules and curses](#house-rules-and-curses)** — Set the Endless rule budget and the odds of each rule or curse.
- **[Dice and idols](#items)** — Change what spawns and how often. Adjust [blessed and cursed faces](#monster-spawns-and-dice) on dice at the table.

> [!WARNING]
> **Playing with unmodded guests**
>
> *Stamina costs are local.* Unmodded guests keep normal sprint and jump costs.
>
> *Event intros are local.* Unmodded guests still see the board text. If the host enables `SkipEventIntro`, some hazards can start while guests are reading.
>
> **Known issues**
>
> *Mid-run joining has known issues.* Treat it as experimental.

Henry's Toybox is a single BepInEx plugin for Invokyr on Steam (Windows x64). **The default configuration leaves gameplay unchanged.** Public stays selected by default in the host menu, alongside Private and Local.

**First install.** Close the game. Extract the **Win64** ZIP from the [latest release](https://github.com/loukaiii/invokyr-henrys-toybox/releases/latest) beside `Invokyr.exe`. If you already have BepInEx 6 IL2CPP, use the **Plugin** ZIP.

**Settings.** Edit **`BepInEx/config/invokyr-henrys-toybox.ini`** and restart the game. The host controls most settings. Each player controls their own event intros and stamina costs.

Start with the [complete default INI](Defaults/invokyr-henrys-toybox.ini) or copy the blocks below. Omitted settings use their defaults. Use a decimal point for fractions. Lines starting with `#` or `;` are comments.

[Lobby](#lobby) · [Difficulty](#difficulty) · [Events](#events) · [Items](#items) · [FAQ](#faq) · [More Invokyr Mods](#more-invokyr-mods)

## Lobby

```ini
[Lobby]
LobbyToggle = false
Local = true
DefaultLobbyType = Public
```

Set **`LobbyToggle = true`** to let players join after the board opens. Leave it off to keep the game's normal join rules.

Use **Close lobby** in the host's pause menu to stop new joins without disconnecting anyone. Choose **Open lobby** to allow new players again.

Mid-run joining requires a game build that supports it. If the feature is unavailable, Difficulty and Events still work.

**`Local = true`** adds a third choice to the host menu. Choose **Local** to host on this computer only. KCP listens on `127.0.0.1` and creates no Steam or Epic lobby. If the port is busy, hosting stops with an error. Set `Local = false` to offer only Public and Private.

**`DefaultLobbyType = Public`** selects the initial choice each time you open the host menu. Use `Public`, `Private` or `Local` in any letter case. You can still change the selection before hosting. If you request `Local` while `Local = false`, the menu opens on **Public**.

## Difficulty

```ini
[Difficulty]
AlwaysOldClock = false
RewindCost = 0

# Health loss is host-wide. Each player controls their own stamina cost.
HealthLossMultiplier = 1
StaminaLossMultiplier = 1
FallDamageMultiplier = 1
ShopPriceMultiplier = 1
ScoreMultiplier = 1
HouseRuleBudgetMultiplier = 1

HouseRuleWeight.AshesToAshes = 1
HouseRuleWeight.BlizzardResume = 1
HouseRuleWeight.BrokenMirror = 1
HouseRuleWeight.CrossoverResume = 1
HouseRuleWeight.CursedDeath = 1
HouseRuleWeight.Darkness = 1
HouseRuleWeight.DimLights = 1
HouseRuleWeight.HomesickIdols = 1
HouseRuleWeight.Kidnapping = 1
HouseRuleWeight.LinkedDestinies = 1
HouseRuleWeight.MysteryBoard = 1
HouseRuleWeight.NearDeath = 1
HouseRuleWeight.NoBlessing = 1
HouseRuleWeight.PoisonResume = 1
HouseRuleWeight.ReducedHeal = 1
HouseRuleWeight.SecretEvent = 1
HouseRuleWeight.SharedLife = 1
HouseRuleWeight.TwinMonsters = 1
HouseRuleWeight.Vanishing = 1

CurseWeight.Darkness = 1
CurseWeight.NearDeath = 1
CurseWeight.SharedLife = 1

DisableMonsterSpawns = false
HealDiceMultiplier = 1
DiceDropThreshold = 10
RemoveNegativeFaces = false
BlessedFaceAdjustment = 0
CursedFaceAdjustment = 0

ReviveHealth.ReviveDice = 0
ReviveHealth.HealDice = 0
ReviveHealth.AutoReviveDice = 0
ReviveHealth.Mirror = 0
ReviveHealth.EndOfRound = 0
ReviveHealth.PhoenixDown = 0

Monster.Alpinist = Speed:1, Health:1, Damage:1, SightRange:1, HearingRange:1
Monster.BeeSwarm = Speed:1, Health:1, Damage:1, SightRange:1, HearingRange:1
Monster.ClosetMonster = Speed:1, Health:1, Damage:1, SightRange:1, HearingRange:1
Monster.Crocodile = Speed:1, Health:1, Damage:1, SightRange:1, HearingRange:1
Monster.CursedPlayer = Speed:1, Health:1, Damage:1, SightRange:1, HearingRange:1
Monster.Diver = Speed:1, Health:1, Damage:1, SightRange:1, HearingRange:1
Monster.DoorMonster = Speed:1, Health:1, Damage:1, SightRange:1, HearingRange:1
Monster.GhostHead = Speed:1, Health:1, Damage:1, SightRange:1, HearingRange:1
Monster.Horseman = Speed:1, Health:1, Damage:1, SightRange:1, HearingRange:1
Monster.Hunter = Speed:1, Health:1, Damage:1, SightRange:1, HearingRange:1
Monster.Joker = Speed:1, Health:1, Damage:1, SightRange:1, HearingRange:1
Monster.Kraken = Speed:1, Health:1, Damage:1, SightRange:1, HearingRange:1
Monster.Mimic = Speed:1, Health:1, Damage:1, SightRange:1, HearingRange:1
Monster.MoneyGuy = Speed:1, Health:1, Damage:1, SightRange:1, HearingRange:1
Monster.Parrot = Speed:1, Health:1, Damage:1, SightRange:1, HearingRange:1
Monster.Penguin = Speed:1, Health:1, Damage:1, SightRange:1, HearingRange:1
Monster.Pharaoh = Speed:1, Health:1, Damage:1, SightRange:1, HearingRange:1
Monster.SandWorm = Speed:1, Health:1, Damage:1, SightRange:1, HearingRange:1
Monster.Skeleton = Speed:1, Health:1, Damage:1, SightRange:1, HearingRange:1
Monster.SkullKid = Speed:1, Health:1, Damage:1, SightRange:1, HearingRange:1
Monster.Snowman = Speed:1, Health:1, Damage:1, SightRange:1, HearingRange:1
Monster.Spider = Speed:1, Health:1, Damage:1, SightRange:1, HearingRange:1
Monster.TVGhost = Speed:1, Health:1, Damage:1, SightRange:1, HearingRange:1
Monster.Teddy = Speed:1, Health:1, Damage:1, SightRange:1, HearingRange:1
Monster.WanderingDice = Speed:1, Health:1, Damage:1, SightRange:1, HearingRange:1
Monster.WeepingAngel = Speed:1, Health:1, Damage:1, SightRange:1, HearingRange:1
Monster.Yeti = Speed:1, Health:1, Damage:1, SightRange:1, HearingRange:1
```

### Clock (No game over)

| Setting | What it does |
| --- | --- |
| `AlwaysOldClock` | When enabled, game over in Classic and Endless sends the team back to the last shop checkpoint. Set to `false` for normal shop and game-over rules. |
| `RewindCost` | Charge the team once per rewind. Use `0` for free retries, a whole number such as `500` for a flat charge, or a percentage such as `25%` for a share of the remaining checkpoint balance. |

A rewind rolls back progress and purchases since the shop checkpoint. Before the first shop, the team retries board one for free. Custom games keep their own game-over rules. [Event checkpoints](#event-checkpoints) apply only when loading from the main menu.

Percentages can range from `0%` to `100%`. The game rounds each charge down to whole points. With `RewindCost = 25%`, two rewinds take a balance of 2,000 to 1,500 and then 1,125. The team can still retry with zero points.

### Player health, stamina, prices and scoring

Use `1` for normal, `0.5` for half or `2` for double. Multipliers must be nonnegative. Damage, prices and rule points round to whole numbers, with halves rounded up. Stamina keeps fractional costs.

| Setting | What it controls |
| --- | --- |
| `HealthLossMultiplier` | Scales incoming player damage from monsters, events, items, other players and falls. At `0.5`, a 20 HP hit costs 10 HP. At `0`, ordinary hits cost no health. With Shared Life, the multiplier applies only to the initial hit. Healing, revives, maximum HP adjustments and forced deaths such as giving up or falling into the void remain unchanged. |
| `StaminaLossMultiplier` | Scales sprint and jump costs on this computer. Use `0` for free sprinting and jumping. Recovery, recovery delays and maximum stamina stay unchanged. |
| `FallDamageMultiplier` | Multiplies landing damage after crouch reduction. It stacks with `HealthLossMultiplier` before rounding. With both at `0.5`, a 20 HP landing costs 5 HP. Set to `0` for safe landings. |
| `ShopPriceMultiplier` | Shop shelf prices after inflation and sales, including repeat purchases. Set to `0` for free items. The game picks sale items before applying the multiplier. Skin prices and rewind fees stay unchanged. |
| `ScoreMultiplier` | The team's round payout after penalties, multiplied together with the board bonus. Use `0` to `100`. A 1.25× board with a setting of `2` pays 2.5×. Existing savings and individual statistics stay unchanged. |

The game only previews positive score bonuses. Below 1× it may display a deduction as `+-50%` during the count. The final score and bank use the same multiplier for everyone.

### House rules and curses

The host controls both draws, including for unmodded guests. Use `1` for normal weight, `0.5` for half weight, `2` for double weight or `0` to exclude an entry. Weights are relative to the other eligible choices. If all eligible weights are zero, the game skips that draw.

| Setting | What it controls |
| --- | --- |
| `HouseRuleBudgetMultiplier` | Difficulty points available for random Endless house rules. Set to `0` for no random rules. |
| `HouseRuleWeight.<name>` | How often a rule appears in new Endless offers. The game still checks biome, rank, player count, rule limit and budget. It favors fresh rules across offers and the highest affordable cost for the last slot. Saved offers and manually placed rules stay unchanged. |
| `CurseWeight.<name>` | Which effect the game picks when a die triggers a random curse. Shared Life requires multiplayer. These weights leave house rules and fixed effects unchanged. |

For example, set `HouseRuleWeight.Darkness = 0` and `CurseWeight.Darkness = 2` to exclude Darkness from new rule offers while giving it twice the usual weight on curse rolls.

### Monster spawns and dice

| Setting | What it does |
| --- | --- |
| `DisableMonsterSpawns` | Set to `true` to block monster spawns, including waves, respawns and monsters summoned by Invoke. Events, objectives and traps stay active. |
| `HealDiceMultiplier` | Scales Heal dice on living players before Reduced Heal and Shared Life. A normal 50 HP heal gives 25 HP at `0.5` and 100 HP at `2`, up to the player's maximum. Use `0` to stop healing living players. A body can still be revived with the HP set by `ReviveHealth.HealDice`. |
| `DiceDropThreshold` | Minimum incoming damage that can force a roll of the selected die. Use a whole number. At `25`, a 24-point hit leaves the die in hand and a 25-point hit qualifies. Use `0` for any positive hit. |
| `RemoveNegativeFaces` | Set to `true` so the odd face on a standard action die gives the same effect as the other five. A thrown Freeze die always freezes, even if the odd symbol lands face up. |
| `BlessedFaceAdjustment` | Add or remove blessed faces on dice offered at the table. |
| `CursedFaceAdjustment` | Add or remove cursed faces on dice offered at the table. |

The host checks `DiceDropThreshold` after applying the health loss and fall multipliers and before the monster damage house rule. The usual exceptions still apply. For example, a hit that triggers a carried Revive die or a mirror save won't also force a roll.

`RemoveNegativeFaces` applies to player inventory throws, including throws by unmodded guests. The physical roll stays the same. Board dice, mixed dice and mimic throws keep their usual effects.

Table adjustments accept whole numbers from `-6` to `+6`. Use `+1` to target one extra face of that type, or set both to `-6` to request plain dice. The host picks the closest available dice across repeated offers. For unique dice, each number can shift by up to one pip when sorted. **No Blessing applies last**, so the house rule neutralizes any blessed faces the mod adds.

### Revival health

Use `0` to keep the game's usual HP for that situation. A positive whole number sets the player's HP on revival, up to their maximum.

| Setting | When it applies | Usual HP |
| --- | --- | ---: |
| `ReviveHealth.ReviveDice` | A teammate rolls Revive | 10 |
| `ReviveHealth.HealDice` | A player rolls Heal on a body, including a carried body | 50 |
| `ReviveHealth.AutoReviveDice` | A carried Revive die prevents death | 10 |
| `ReviveHealth.Mirror` | A player returns at a mirror | 10 |
| `ReviveHealth.EndOfRound` | A player comes back during scoring | 10 |
| `ReviveHealth.PhoenixDown` | Phoenix Down revives a dead player | 50 |

### Monster stats

Each `Monster.` line changes one monster type. Multipliers apply after rank scaling and house rules. Use `1` for normal, `0.75` for 25% less or `2` for double. Omitted stats use `1`. If you repeat a monster, the last line replaces its entire profile.

To slow penguins by 25% and double their health, replace their line with `Monster.Penguin = Speed:0.75, Health:2`.

| Stat | What it scales |
| --- | --- |
| `Speed` | Movement speed and acceleration. Special attacks can use their own speed. |
| `Health` | Maximum HP, with a minimum of 1 HP. |
| `Damage` | Damage from ordinary hits. Scripted kills can still be lethal. |
| `SightRange` | Detection distance, limited to 1–100 metres. |
| `HearingRange` | Noise detection distance. |

Use `Monster.CursedPlayer` for player mimics, including Twitch mimics, and `Monster.Mimic` for the plant.

## Events

```ini
[Events]
SaveBeforeEventDraw = false
SkipEventIntro = false
MonsterSpawnDelayMultiplier = 1
RespawnDelayMultiplier = 1
ResumeIntervalMultiplier = 1
ResumeProbabilityMultiplier = 1
MaxResumedEventsPerExpedition = -1

Weight.alpinist = 1
Weight.ballerina = 1
Weight.bees = 1
Weight.boing = 1
Weight.bonneteau = 1
Weight.boulder_room = 1
Weight.chessboard = 1
Weight.croco = 1
Weight.cursedplayer = 1
Weight.diver = 1
Weight.doormonster = 1
Weight.drop = 1
Weight.GmDropDice = 1
Weight.gr_flamethrower = 1
Weight.gr_frozen = 1
Weight.gr_penguin = 1
Weight.gr_thunderstorm = 1
Weight.gr_weeping = 1
Weight.horse = 1
Weight.hunter = 1
Weight.inception = 1
Weight.jump = 1
Weight.kraken = 1
Weight.lavaroom = 1
Weight.mimic = 1
Weight.minesweeper = 1
Weight.moneyguy = 1
Weight.pattern = 1
Weight.penguin = 1
Weight.pharaoh = 1
Weight.sandworm = 1
Weight.skeleton = 1
Weight.snowman = 1
Weight.spider = 1
Weight.spleef = 1
Weight.trap = 1
Weight.trivia = 1
Weight.tvghost = 1
Weight.twister = 1
Weight.void = 1
Weight.weeping = 1
Weight.weepingroom = 1
Weight.yeti = 1
```

### Event intros

Set **`SkipEventIntro = true`** to skip the opening board text and pauses on your computer. Each player chooses independently. The game still waits for everyone to finish their intro. For the shortest wait, enable it on every player’s computer.

The event itself, its objectives and its gameplay timers still run. If the host skips the intro, some hazards can start while other players are reading.

### Event checkpoints

Set **`SaveBeforeEventDraw = true`** on the host. Each time the pawn lands, Henry's Toybox replaces the previous checkpoint for that slot just before the event draw. The pause menu's last-save time updates after a successful write. Quitting preserves the last checkpoint. A guest disconnect alone leaves the run in progress.

1. After an interruption, quit to the main menu and load the same slot.
2. Let everyone rejoin and choose their original characters.
3. **Open the board in the game room**, even if the hint points to the center door. The pawn returns to the saved square with the roll spent. The game draws again, so the encounter can change.

| What happens | Where play continues |
| --- | --- |
| The host loads a matching checkpoint from the menu | The last saved square, even on board one |
| The team wipes with `AlwaysOldClock = true` | The shop with the configured rewind cost, or a fresh first board for free before the first shop |
| The team wipes with `AlwaysOldClock = false` | The game's ordinary wipe and Old Clock rules |
| The host loads without Henry's Toybox, with recovery off or without a matching checkpoint | The normal shop save, or the start of board one for a collection-only slot |

Custom sessions skip recovery.

**What comes back.** The checkpoint includes the board, square, turn, section boundaries, house rules, score multiplier, event history and chance of a returning event. It also keeps banked and pending points, upgrades, shop progress and saveable items. Look for items on the shared shelves or in overflow drops. Health follows the character, with 1 HP for a fallen character. The last roller is matched by character when available.

**Figurines.** New checkpoints also remember monster encounters on the current board. You still need to finish the board to unlock those figurines. A wipe discards the pending discoveries.

**What resets.** Rooms, enemies, bodies, individual inventories, unfinished objectives, timers, temporary effects and exact random choices are outside the checkpoint. House rules can pick new targets and the short/instant event sequence starts fresh.

**Save files.** Henry's Toybox keeps event data in a separate file on the host, for example `save 1.sav.event` beside `save 1.sav` in `%USERPROFILE%\AppData\LocalLow\Ludogram\Invokyr\saves`. Back up or move both together. Cloud sync may skip the extra file. The ordinary save list still describes the base game's slot. Recovery adds no network messages.

A shop save or wipe retires the event checkpoint. After a game update, Henry's Toybox still tries to recover a checkpoint if the slot, run and saved state pass validation. Collection updates alone can leave it valid.

**If items fail to load**, check `BepInEx/LogOutput.log`. If a saved tool is unavailable, the host falls back to the ordinary save. If an error interrupts item placement, some items may already be in the room. In either case, event saves pause to protect the last checkpoint. Return to the menu and retry before reaching the next shop or wiping.

### Monster timing and returning events

Use `1` for normal, `0.5` for half or `2` for double. The last setting is a whole number.

| Setting | What it controls |
| --- | --- |
| `MonsterSpawnDelayMultiplier` | How long a monster waits to appear when the game requests a delayed spawn. `0` removes the wait. Immediate spawns and distance-based acceleration keep their usual rules. |
| `RespawnDelayMultiplier` | The remaining wait when a killed monster enters the respawn queue. `0` disables death respawns. |
| `ResumeIntervalMultiplier` | The wait before the first attempt to bring back a previous event and between later attempts. `0` disables these attempts. |
| `ResumeProbabilityMultiplier` | The initial chance and each increase in that chance, capped at 100%. `0` skips random returns. Guaranteed crossovers can still happen. |
| `MaxResumedEventsPerExpedition` | Limit on successful returns, including crossovers. `-1` keeps the game's limit, `0` prevents returns and a positive value can lower the limit. The current event and individual monsters do not count. |

For example, set `MaxResumedEventsPerExpedition = 1` to allow at most one previous event to return. A returning event can bring a monster back even with death respawns off. Player revivals are independent.

### Event weights

Each `Weight.` setting multiplies that event's relative weight among eligible events. Use `1` for the normal weight, `2` for double or `0` to skip it when another eligible event has a positive weight.

For example, `Weight.penguin = 2` makes Penguin twice as likely as an otherwise equally weighted event. `Weight.gr_penguin` controls the game room variant separately.

| Key | Event |
| --- | --- |
| `Weight.bees` | Bee Swarm |
| `Weight.croco` | Crocodile |
| `Weight.cursedplayer` | Player mimic |
| `Weight.horse` | Mr. Horseman |
| `Weight.mimic` | Mimic plant |
| `Weight.skeleton` | Skeleton Explorer |
| `Weight.trap` | Trap Corridor |
| `Weight.trivia` | Deadly Question |
| `Weight.weeping` | Weeping Angels |
| `Weight.weepingroom` | Weeping Room |
| `Weight.gr_weeping` | Weeping Angels in the game room |

If every eligible weight is `0`, the game uses its normal draw. Board restrictions, forced events and event resumes keep their usual rules.

## Items

```ini
[Items]
DiceSpawnMultiplier = 1
IdolSpawnMultiplier = 1

ItemWeight.AntiGravity = 1
ItemWeight.Boom = 1
ItemWeight.BoomHard = 1
ItemWeight.BoomOrCocoon = 1
ItemWeight.BoomOrHeal = 1
ItemWeight.Chaos1 = 1
ItemWeight.Chaos2 = 1
ItemWeight.Cocoon = 1
ItemWeight.CocoonHard = 1
ItemWeight.CocoonOrFire = 1
ItemWeight.Echo = 1
ItemWeight.Fire = 1
ItemWeight.FireHard = 1
ItemWeight.Firework = 1
ItemWeight.Freeze = 1
ItemWeight.Heal = 1
ItemWeight.HealHard = 1
ItemWeight.IceCube = 1
ItemWeight.Idol = 1
ItemWeight.Lantern = 1
ItemWeight.Lightning = 1
ItemWeight.LightningHard = 1
ItemWeight.Rally = 1
ItemWeight.Revive = 1
ItemWeight.ReviveHard = 1
ItemWeight.Teleport = 1
ItemWeight.TeleportRevive = 1
ItemWeight.Thread = 1

IdolWeight.Attraction = 1
IdolWeight.Blind = 1
IdolWeight.Camera = 1
IdolWeight.DiceThrower = 1
IdolWeight.Fading = 1
IdolWeight.Flamethrower = 1
IdolWeight.InvertedView = 1
IdolWeight.Lightning = 1
IdolWeight.Miniature = 1
IdolWeight.Musical = 1
IdolWeight.Prankster = 1
IdolWeight.Puppet = 1
IdolWeight.ReverseInputs = 1
IdolWeight.Score = 1
IdolWeight.Slippery = 1
IdolWeight.Submerged = 1
IdolWeight.TopDown = 1
IdolWeight.Vanishing = 1
IdolWeight.WanderingDice = 1
```

These settings control the dice and idols the host places when an expedition area loads. Guests receive the usual game items. Shops, table rewards, starting equipment and items created later by die effects keep their own rules.

| Setting | What it controls |
| --- | --- |
| `DiceSpawnMultiplier` | How many dice the game tries to place, including Ice Cubes. |
| `IdolSpawnMultiplier` | How many idols the game tries to place. |
| `ItemWeight.*` | How likely each die is to be picked from its pool. Hard and mixed dice have separate entries. |
| `IdolWeight.*` | How likely each idol is to be picked, alongside the game's biome preferences and repeat penalties. |

Use `1` for normal, `0` to disable, `0.5` for half or `2` for double. Keep values nonnegative. The host still respects the game's eligibility rules, spawn limits and available locations.

- **Shared pools.** `ItemWeight.Freeze = 2` doubles Freeze's relative weight wherever it already competes with other dice. The mod approximates fine ratios and limits the difference between positive multipliers in the same pool to 32×.
- **Dedicated spawns.** When a pool contains only one item, its weight multiplies the number of attempts instead. If Heal has one dedicated slot, `ItemWeight.Heal = 2` requests two. With `DiceSpawnMultiplier = 0.5` as well, it requests one. A fractional attempt uses the expedition seed, so a target of 1.5 gives a 50% chance of a second attempt.
- **Bonus locations.** The game keeps its usual one bonus slot per eligible room. Individual weights apply to the choice. A zero quantity multiplier also excludes that category from bonus draws.

A pool with every item disabled gives no drops. Be careful removing traversal dice or reducing idol counts. Some events rely on those dice and table reward costs stay the same.

## FAQ

### How do I install both Invokyr mods?

Henry's Toybox includes both the settings and event checkpoints in one DLL. To use it alongside [Gamemaster's Toybox](https://github.com/loukaiii/invokyr-gamemasters-toybox), install BepInEx once. Extract the **Win64** ZIP for one mod beside `Invokyr.exe`, then use the **Plugin** ZIP for the other. If you already have BepInEx 6 IL2CPP, use both **Plugin** ZIPs. Keep each mod's DLL in `BepInEx/plugins/`.

### How do I change the difficulty in Invokyr?

On the host, try `FallDamageMultiplier = 0.5` under [Difficulty](#difficulty) to halve fall damage, or `HealDiceMultiplier = 1.5` to boost healing for living players by 50%. Save the INI, restart the game and try a landing or a Heal die.

### What if an edit has no effect?

Restart the game after each edit, then check `BepInEx/LogOutput.log` for a warning. An invalid setting falls back to its default, and the warning gives its name or line number. If the game can't read the file, every setting stays at its default.

### How can I tell whether an event checkpoint loaded?

Look in `BepInEx/LogOutput.log` for `Saved turn` when the host saves, `Event checkpoint ready` after loading the slot and `Restored cell` when the board opens. If recovery stalls, close the game, set `SaveBeforeEventDraw = false` and load the same slot to use the normal save.

### Can I play without monsters?

Set `DisableMonsterSpawns = true` under `[Difficulty]`. Events, puzzles and traps stay active. To make a particular event less common instead, change its [event weight](#events).

### Do my friends need to install the mod?

Guests can join with the standard Steam game. Only players who want adjusted stamina costs need to install the mod locally. The host sets the other options for the party. See [Lobby](#lobby) before enabling mid-run joining.

## More Invokyr Mods

[Gamemaster's Toybox](https://github.com/loukaiii/invokyr-gamemasters-toybox) lets Twitch viewers appear as mimics, choose dice and vote in live polls. You can also share custom VRM avatars, play in third person and explore with a free camera.

---

For mod authors, [Toybox Utilities](https://github.com/loukaiii/invokyr-toybox-utilities) provides the INI reader and language helper used by Henry's Toybox. [Twitch Tools](https://github.com/loukaiii/invokyr-twitch-tools) provides the chat client used by Gamemaster's Toybox. Neither library requires a separate install.

Both ZIPs include the plugin, an editable INI and the complete mod source in `source/`. See [BUILD.md](BUILD.md) for build and test instructions. The mod code is licensed under [0BSD](LICENSE). The Win64 package includes separate license notices for BepInEx and its dependencies.
