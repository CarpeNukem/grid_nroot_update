# The Grid Cyberdeck

Dalamud plugin for The Grid venue. It opens a cyberdeck-style app with venue address navigation, syncshell information, drinks menu, Discord link, local network presence, and Penumbra update tools.

## Setup

1. Install and enable Penumbra.
2. Load the plugin as a dev plugin or install it from the custom repository.
3. Open the deck and press **Install** on its home screen (the first time it opens, the deck offers this itself), or use `/grid update`. The plugin downloads the venue mod, installs it in Penumbra, and completes setup automatically.
4. If a permanent Penumbra collection named `Grid` or `TheGrid` exists, the plugin uses it. Otherwise, it creates and manages a temporary collection automatically.

The venue mod lives on the deck's home screen, under the banner: one button that shows the mod's state and does the next step (**Install**, **Update**, **Finish Setup**, **Try Again**, or a fresh check when it is current), with **Repair...** beside it. While an install runs the button fills with its progress. When something fails, the banner says what and why, and **Copy Reason** puts the details on the clipboard, with the deck and venue mod versions, to send to the staff. A failure, or an update waiting while automatic updates are off, also shows as a bar above the other screens with the same button. Settings keeps the automatic-update switch and the venue mod's details.

The release source is locked to `CarpeNukem/grid_nroot_update`. The plugin checks GitHub releases and downloads the configured venue mod asset.

## Commands

- `/thegrid`, `/grid`, or `/cyberdeck` opens The Grid Cyberdeck.
- `/thegrid update`, `/grid update`, or `/cyberdeck update` checks GitHub releases and applies the latest matching venue mod.
- `/thegrid repair`, `/grid repair`, or `/cyberdeck repair` downloads the current venue mod again, reinstalls it, retires the copy it replaces, and redoes the collection and mannequin setup. Use it when the venue looks wrong and you do not want to work out why.
- `/thegrid config`, `/grid config`, or `/cyberdeck config` opens the configuration window.

The venue's three managers (the deck's venue-manager list: Carpe Nukem, Rhas J'ae and Sketch Nine, of Raiden) also have shortcuts that open things from anywhere. To anyone else these are unknown commands, and the help lists only the three above; guests reach the Cipher Vault from the deck and the games from their markers at the venue.

- `/grid vault` opens the encrypted Cipher Vault authentication terminal.
- `/grid pool` opens the pool table.
- `/grid cards` opens the card room, and `/grid blackjack`, `/grid holdem` (or `/grid poker`) and `/grid blackice` (or `/grid ice`) go straight to a game.

Every command answers in chat, and an install reports each step there as well as in the deck: the release found, the download with its size and progress at every quarter, the Penumbra import, the setup, and the result.

The Cipher Vault creates a persistent seeded intrusion run with randomized technical packet frames, manual multi-layer decoding, forensic honeypots, trace penalties, graded clearance, and an S-rank encrypted payload. Closing the terminal preserves the current run; completing or explicitly aborting it permits a newly generated archive.

## Notes

The plugin uses Penumbra's public IPC to install venue mod packages and apply them to nearby venue mannequins. Existing permanent collections named `Grid`, `TheGrid`, or `The Grid` are supported. When none exists, the plugin uses a managed temporary collection and recreates it as needed.

Builds from 26 May to 2 June 2026 also assigned the Grid collection to **Male Non-Player Characters** in Penumbra's assignments, and nothing undid it when that stopped. The deck now removes that assignment once, after login, if it still points at a Grid collection, and says so in chat. The type is left unassigned, since those builds did not record what it pointed at before. An assignment to any other collection, or one made to the Grid collection after the check has run, is left alone.

When a new edition of the venue pack installs, the previous pack's settings are copied onto the new one in every collection, so the venue stays enabled wherever you had it. Older `Grid CityScape` editions are then removed from Penumbra and from disk, but only when their own meta.json carries a plain release number lower than the new pack's. Anything else named like a venue pack is switched off in the Grid collection and kept: the legacy `n_root_the_grid` and `TheGrid` packs, and any build whose version has a suffix (a work in progress such as `1.4.1-halloween.4`). Mods that are not venue packs are never touched. A repair is the one case where a pack with the same version as the new one is removed, and only when it is the copy the plugin itself installed before.

Packs ticked under **Other venue packs in Penumbra** in Settings are protected: the updater never removes them, switches them off, or mistakes them for the installed pack. This is for an edition under development kept beside the release pack.

The venue is at Light / Raiden / Mist, Ward 29, Plot 2, a large house, since 2026-11-27 (it was Ward 2, Plot 6). The address is built into the deck, and a published `address` page on the relay overrides it, so the venue can move again without a release; the deck keeps the last address the relay gave it. An install that saved the old address moves to the new one when it loads. Where you are is decided by that address: the game's own housing address has to match it, ward and plot included, and the venue mannequin counts as evidence only where no full address can be read. Rooms in the venue's house count as the venue; rooms in other houses and apartments never do.

At The Grid, the venue's interactive spots are marked with an activation zone: a holographic marker floating over the machine. The deck finds them itself, every second, so a zone follows its machine if it is moved:

- **Vending machines.** Activation zones are disabled for now.
- **Arcade cabinets.** The row of six cabinets the venue mod draws in place of a mannequin's Copper Earrings. Each cabinet gets a marker above its marquee, placed from the mannequin's own position, facing and size. Clicking one opens the game it runs. The games are a closed module, `GridArcade.dll`, shipped in the release package; a build without it has no arcade zones.
- **The pool table.** Any Billiard Table furnishing (item 44896) gets a marker over it that opens POOL: 8-ball, 9-ball or free pyramid (its own twelve-foot table, tight pockets, any ball struck at any other, first to eight points) against other players in the venue, watching their games, or practice alone or against the computer. It is found by the furniture itself, so placing, moving or adding a table needs nothing else. The managers' `/grid pool` opens the same table from anywhere.
- **The card tables.** Any Everkeep Dining Table furnishing (item 51258) on the house's top floor gets a CARDS marker over it that opens the card room, where you pick a game: BLACKJACK, alone at a private table, with friends who have its code, or at a public one with up to four others (chips are play money); HOLD'EM, Texas Hold'em, no limit, for two to six with play chips, at blinds and starting chips picked when the table is opened; or BLACK ICE, the Grid's liar's game for two to four. At Hold'em and BLACK ICE bots fill empty seats if the host wants them. Like the pool table, the tables are found by the furniture itself, so they can be moved or added; the same table on a lower floor is just a table. The CARDS markers float over the booths, higher than the pool table's so they clear seated players, and show from as far as the pool table's and the cabinets' do, on the same floor. (In the old house they were beacons, seen from 45 yalms and from another floor so guests downstairs knew the upstairs tables were open; the new house has no upstairs to call them to.) `/grid debug furniture` (Debug builds) lists what the game says the furniture near you is, and every table in the house floor by floor. The managers' `/grid cards` opens the card room from anywhere, and their `/grid blackjack`, `/grid holdem` (or `/grid poker`) and `/grid blackice` (or `/grid ice`) go straight to a game. Every game is dealt by the relay's card hall, so no deck ever holds a card it should not see. Players are their characters.

Click a marker while standing within 3 yalms of the zone and the machine opens; from further away the marker tells you to move closer. Walking away closes the window again, and walking away from the pool table leaves a game in play to the opponent; walking away from a card table closes the card room, or the game picked there, which gives up the seat. The zones can be turned off under **Activation zones** in Settings.

The arcade's high scores are shared across The Grid. A cabinet's table shows the venue's best five with your own scores among them, and when a score of yours would make the venue's board it is posted to the relay: the name you signed at the cabinet and the score, nothing else. The boards arrive with the content the deck already fetches, so showing them costs the relay no extra request, and a score that would not make the board is never sent. Every score you sign is also kept in `arcade_scores.json` in the plugin's config folder. Turn **Shared arcade high scores** off in Settings and nothing is posted and the tables show only your own.

With automatic updates off, a release that is waiting to be installed is still downloaded at login, so pressing **Update** later is an install rather than a wait. The cached file is used only while it is exactly the size GitHub reports for the asset.

While you play, the deck looks for new versions a little after login and every half hour after: of itself, in the plugin feed, and of the venue mod, in the GitHub releases. Each new version is announced once, with a line in chat and a notification. A newer deck also shows as a button on the home screen, which opens Dalamud's plugin installer, where it is updated; the deck never updates itself.

### What the deck draws in the house

These stand in the venue's own house only, on this deck's screen, and nothing about them is sent anywhere:

- **The lift doors.** The ground floor's way up and the club's way down open for whoever walks up to them and shut behind them. The two arrival doors match them and stay shut. The doors stop nobody.
- **The entrance scanner.** Two units on the wall beside the entrance run a fan of laser light over whoever comes in, feet to head and back, for as long as they stand there.
- **Snow.** Falls on the rooftop club while the venue has it switched on. **STAGE EFFECTS** on the home screen set to Low keeps it light, and Off leaves it out.

### The managers' guest log

A venue manager's deck keeps a visitor log while its manager is at The Grid: who came, from which world, when they arrived and when they were last seen. It is a file, `guest_log.json`, in the plugin's config folder on that manager's own machine. Names in it are plain text, nothing in it is sent anywhere, and nights older than 90 days are deleted with everyone seen on no later one (30 or 180 days can be chosen in Settings; someone who keeps coming keeps the date they were first seen). Nobody else's deck records anything: on a guest's deck no visitor is ever logged, and the anonymous session history that earlier versions kept there is cleared within a week of the update.

- **Who is counted.** A guest is any other player at the venue who is not a venue manager and not on the staff roster (the characters in `staff_profiles.json` and in the relay's profiles). Staff are tracked separately and are never in a guest figure. The manager whose deck it is, is in neither.
- **Visits.** A guest out of sight for three minutes is no longer counted as here. Back within fifteen minutes of being last seen, it is the same visit and the time away is part of it, so a turn round the yard does not make two visits; otherwise the visit ended when they were last seen. Someone who leaves the venue and is back inside those fifteen minutes is one visit too, as a deck in the house cannot tell the two apart. Loading screens do not count as out of sight, and neither does the part of the venue the manager is not in: from the yard nobody inside can be seen, so whoever was last seen there stays counted, for up to thirty minutes, until the manager is back to look. When the manager leaves, visits wait where they stand, and if the manager is back the same night and the guest is still there, it is one visit.
- **Nights.** A night carries on through a relog, a crash or an errand of up to thirty minutes, and otherwise ends at its last sample. Peak and average are both of guests with a visit open. An empty house looked into for less than ten minutes is not kept as a night.
- **The Network screen** shows it on a manager's deck: LIVE (who is here, since when, and whether they are new), NIGHTS (every night, with its traffic, arrivals, guests, worlds and data centers), GUESTS (search by name or world, and each guest's visits), and TRENDS (busiest weekdays and hours, unique, new and returning guests, top worlds and regulars). **Export CSV** writes `nights.csv` and `visits.csv` into the config folder and opens it; those files are then the manager's to look after, as no time limit reaches them.
- **Deleting.** **Forget this guest** deletes someone and every visit of theirs, and **Clear All** deletes the whole log. **Keep guest log** in Settings turns recording off.

Sessions recorded before the guest log are taken into it as nights with counts and no names. Those counts included the manager and the staff, and the deck marks them.

The log's model has no game types in it and is tested without the game: `dotnet test tests/GuestLogTests`. `/grid debug guests` (Debug builds) prints the tracker's state.

## Dalamud Repository

Build the release package:

```text
dotnet build GridNrootUpdate.csproj -c Release
```

When the private arcade repository is checked out beside this one as `../grid_arcade`, the build compiles it too and puts `GridArcade.dll` in the package. Without it, the package is built without the arcade.

Upload `bin/Release/dist/GridNrootUpdate-2.2.0.zip` to a GitHub release named `plugin-v2.2.0`, then bump the Grid entry in the n_root feed to match. That feed is what users add in Dalamud:

```text
https://raw.githubusercontent.com/CarpeNukem/n_root/main/repo.json
```
