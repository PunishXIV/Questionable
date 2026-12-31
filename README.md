<section id="top">
    <p style="text-align:center;" align="center">
        <img align="center" src="https://github.com/qstxiv/icons/raw/main/Questionable.png" width="250" />
    </p>
    <h1 style="text-align:center;" align="center">Questionable</h1>
    <p style="text-align:center;" align="center">
        Does your quests for you, from the main story to daily quests.
    </p>
</section>

<!-- Badges -->
<p align="center"> 
<!-- Build & commit activity -->
  <a href="https://github.com/PunishXIV/Questionable/commits/new-main" alt="Commits">
    <img src="https://img.shields.io/github/last-commit/PunishXIV/Questionable/new-main?color=00D162&style=for-the-badge" /></a>
   <a href="https://github.com/PunishXIV/Questionable/commits/new-main" alt="Commit Activity">
    <img src="https://img.shields.io/github/commit-activity/m/PunishXIV/Questionable?color=00D162&style=for-the-badge" /></a>
  <br> 
<!-- Other -->
  <a href="https://github.com/PunishXIV/Questionable/issues" alt="Open Issues">
    <img src="https://img.shields.io/github/issues-raw/PunishXIV/Questionable?color=EA9C0A&style=for-the-badge" /></a>
  <a href="https://github.com/PunishXIV/Questionable/graphs/contributors" alt="Contributors">
    <img src="https://img.shields.io/github/contributors/PunishXIV/Questionable?color=009009&style=for-the-badge" /></a>
<br>
<!-- Version -->
  <a href="https://github.com/PunishXIV/Questionable/tags" alt="Release">
    <img src="https://img.shields.io/github/v/tag/PunishXIV/Questionable?label=Release&logo=git&logoColor=ffffff&style=for-the-badge" /></a>
  <a href="https://github.com/sponsors/alydevs" alt="Sponsor">
    <img src="https://img.shields.io/github/sponsors/alydevs?label=Sponsor&logo=githubsponsors&style=for-the-badge" /></a>
<br>
  <!-- Discord -->
  <a href="https://discord.gg/Zzrcc8kmvy" alt="Discord">
    <img src="https://discordapp.com/api/guilds/1001823907193552978/embed.png?style=banner2" /></a>
</p>

Questionable is a third-party plugin for [XIVLauncher](https://goatcorp.github.io/). It travels to each quest objective, talks, fights, uses items and turns quests in, then moves on to the next one.

It does the main story, class, job and role quests, side quests you pick, allied society dailies and custom deliveries. It can also run dungeons and quest battles if you turn them on. Not every quest is supported; the journal (`/qst journal`) shows which ones are.

## Installation

1. Type `/xlsettings` in the game chat and open the **Experimental** tab.
2. Under **Custom Plugin Repositories**, add `https://love.puni.sh/ment.json`, click **+**, then save.
3. Type `/xlplugins`, search for **Questionable** and install it.
4. In the setup window, pick your combat plugin, click **Install all required plugins**, then **Finish setup**.
5. Type `/qst start` to begin and `/qst stop` to stop.

## Companion plugins

**Required:** [MappingTheRealm](https://github.com/PunishXIV/MappingTheRealm) for travel, [TextAdvance](https://github.com/NightmareXIV/TextAdvance) for dialogue, and [Boss Mod](https://github.com/awgil/ffxiv_bossmod) (recommended) or [Wrath Combo](https://github.com/PunishXIV/WrathCombo) for combat, unless you fight yourself.

> [!WARNING]
> Forks of Boss Mod are not supported. Questionable switches BossMod Reborn off while it runs, unless you fight yourself.

<details>
<summary><b>Optional plugins</b></summary>

| Plugin | Used for |
|---|---|
| [AutoDuty](https://github.com/erdelf/AutoDuty) | Dungeons and trials |
| [Artisan](https://github.com/PunishXIV/Artisan) | Crafting quests |
| [Gather & Chill](https://github.com/LeontopodiumNivale14/Gather-Chill) | Gathering quests |
| [WahTools](https://git.wahapp.com/wah/WahTools) | Fishing quests, through its Feesh module |
| [Knightshopper](https://github.com/Knightmore/Knightshopper) | Buying quest items. Allow Questionable in its IPC settings. |
| [Satisfy](https://github.com/awgil/ffxiv_satisfy) | Custom deliveries |
| [AutoRetainer](https://github.com/PunishXIV/AutoRetainer) | Questing on several characters in a row, and sending out retainers |
| [MogVault](https://github.com/Knightmore/MogVault) | Finding craft materials on your retainers, together with AutoRetainer |
| [Lifestream](https://github.com/NightmareXIV/Lifestream) | Going home after a run, and switching characters |
| [Mogmail](https://github.com/Nexaii/Mogmail) | Claiming Mog Station and reward mail |
| [Stylist](https://github.com/NightmareXIV/Stylist) | Equipping gear upgrades |
| [NotificationMaster](https://github.com/NightmareXIV/NotificationMaster) | Notifications outside the game |
| [Reliquary](https://github.com/Kagekazu/Reliquary) | Getting what relic quests need |
| [QuestMap](https://github.com/GemPlugins/QuestMap) | Looking up a quest and its rewards |

</details>

## Commands

| Command | What it does |
|---|---|
| `/qst` | Opens the quest window |
| `/qst start` | Starts doing quests |
| `/qst stop` | Stops doing quests |
| `/qst config` | Opens the settings |
| `/qst journal` | Shows which quests are supported and what you've done |
| `/qst priority` | Opens Priority Quests |
| `/qst help` | Lists all commands in chat |

## Help

Ask questions in [#questionable-general](https://discord.com/channels/1001823907193552978/1408201462722596945) on the [Puni.sh Discord](https://discord.gg/Zzrcc8kmvy).

Something went wrong? Make a new thread in [#questionable-issues](https://discord.com/channels/1001823907193552978/1432814065226612787), say which quest it was and what happened, and add one of these:

- **The report code**, if Questionable gave you one in chat. The zip is already uploaded then.
- **The troubleshooting zip.** Questionable saves one when a quest errors. For anything else, click **Stuck?** (the life ring) in the quest window to make one.

If the error says "MappingTheRealm couldn't reach ...", post it in [#mtr-reports](https://discord.com/channels/1001823907193552978/1586050719071469568) instead and attach the zip.

The zip holds Questionable's log and settings, with your character names removed.

Want to help out? Read [CONTRIBUTING.md](CONTRIBUTING.md).

## Credits

Questionable was created by Liza Carvelli and is maintained by the team at [Puni.sh](https://puni.sh/):
[alydev](https://github.com/alydevs), [Kiarra](https://github.com/Kiarra14), [Kage](https://github.com/Kagekazu), [Jaksuhn](https://github.com/Jaksuhn), [erdelf](https://github.com/erdelf) and [Limiana](https://github.com/NightmareXIV).
