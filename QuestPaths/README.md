# Quest Paths

## Quests without a file

`checked-quests.json` lists the quests that work without a path file: Questionable reads every stage from the game's data.
`NotInterruptible` holds the ones that can't be paused for another quest, and
`NextQuests` the quest to carry on with afterwards. To write a path for a listed quest, add the file
and take the quest off the list.

`Targets` names who or what a stage uses, in order, when the game lists too much or leaves someone out:
quest, stage, ids. It also works next to a path file.

## Folder Structure

Generally, the folder name is derived from SE's classification of quests.

### A Realm Reborn

- `MSQ-1`: All Starting Cities quests up to `Sylph-management`
    - Limsa: `ManSea[...]`
    - Gridania: `ManFst[...]`, also includes some latter quests (e.g. Ifrit)
    - Ul'dah: `ManWil[...]`
    - Generally, each starting class quest should be in its own city folder, with all shared quests in the `Shared`
      folder
- `MSQ-2`: All quests from `We Come in Peace` until the end of ARR (incl. patches)
    - original quests: `GaiUs@[...]`, with `@` being the letter used as part of the folder name
    - reworked quests: `Xx[...]`, updated in 5.3 probably → see original quest

### Heavensward

### Stormblood

- `MSQ`: `StmBd@@` with `@@` being the letter/number used as part of the folder name
  - `StmBdA1`: `A1 - xxx`
  - `StmBdB`: `B - 4.1` (and so on for later patches)

### Shadowbringers

- `MSQ`: `LucKm@` with `@` being the letter used as part of the folder name

### Endwalker

- `MSQ`: `AktKm@` with `@` being the letter used as part of the folder name

### Dawntrail

- `MSQ`: `KinGm@` with `@` being the letter used as part of the folder name

## Event end dates

`event-ends.json` holds the end date behind "ends in ..." for seasonal events. It is part of the path download, so a new
date reaches players without a plugin release.

- The number is the game's event number. While the event runs, `/qst festivals` shows it before the brackets.
- The date is in UTC and must end with `Z`. Events end at `14:59:00Z`, just before the daily reset.
