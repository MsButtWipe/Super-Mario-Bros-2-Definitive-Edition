# Super Mario Bros. 2 Definitive Edition

Runs the real Super Mario Bros. 2 game code inside Godot. The game is assembled
from the [Xkeeper0/smb2](https://github.com/Xkeeper0/smb2) disassembly (the
source builds a byte-for-byte ROM), and the NES itself is implemented by the
MIT-licensed [Nescafe](https://github.com/GunshipPenguin/nescafe) C# core, which
is embedded in this project under `scripts/nes/`.

Godot owns the window, integer scaling, frame pacing and input; the NES core
produces the original 256x240 framebuffer, which is uploaded as an
`ImageTexture` and drawn by `Main.cs`. Audio is synthesized by the embedded
2A03 APU (pulse, triangle, noise, DMC) and streamed through Godot's
`AudioStreamGenerator`.

On top of the NES output there is a title menu, a pause menu and settings, all
usable with keyboard, controller and mouse. The settings use the same names,
order and values as Super Mario Bros. Definitive Edition, plus a few for this
game. Every game keeps its own values.

> A line-by-line native GDScript reimplementation of SMB2 (128 KB of 6502 plus
> the PPU/APU) is a multi-month project. This project gives you the complete,
> actual game running in Godot today, and a Godot-side rendering/input layer
> that can be extended into a remaster.

![Gameplay](screenshots/level_wide.png)

## Requirements

* Godot 4.6+ **.NET/mono** build (the standard build cannot run C#).
* .NET SDK 8 or newer (the project targets `net8.0`).
* A SMB2 ROM, built from the disassembly (see below).

## Building the ROM from the disassembly

The disassembly goes next to this project in `../smb2-xkeeper` and ships with
`asm6f`. It is not part of this repository, so get it first. From this directory:

```powershell
git clone https://github.com/Xkeeper0/smb2 ../smb2-xkeeper
git -C ../smb2-xkeeper checkout b73415e1953d7fdffd4957d5fb43fa7a13844c1c
./build_rom.ps1
```

or manually:

```powershell
cd ../smb2-xkeeper
./build.bat
```

The ROM is written to `../smb2-xkeeper/bin/smb2.nes`, which this project finds
automatically when run from the editor. Without a ROM, the game asks for one and
remembers it (`user://smb2.nes`).

No ROM is included in this repository.

## Running

Open `project.godot` with the .NET Godot editor and press Play, or:

```powershell
dotnet build Smb2Godot.csproj
"C:/Path/To/Godot_mono.exe" --path .
```

### Controls

| Action | Keyboard | Controller | Mouse |
| --- | --- | --- | --- |
| Move | Arrow keys | Left stick or D-pad | Point; the character walks there |
| Doors, vines / duck | Up / Down | Up / Down | Point above / below the character |
| Jump, confirm | `Z` | A | Left button |
| Run, pick up, throw | `X` | X | Right button |
| Pause, menu | `Esc` | Menu / Start | Middle button |

Menus: point and click, right button goes back, the wheel moves, and either side
of the header changes tab. LB and RB change tab on a controller. All keys and
buttons can be changed, two for each action; `Esc` empties one. Holding Back for two
seconds in the first menu quits the game.

Shortcuts: `F2` screenshot, `F4` FPS, `F5` reset bindings (on a bindings tab),
`F11` or `Alt+Enter` fullscreen.

Jump onto enemies and items, then press run to pick them up, and press it again
to throw. Hold down to charge a higher jump.

With the mouse, a click in a level takes the controls and the keyboard or a
controller takes them back. The wheel turned up is Up, the middle button Down,
and the button in the corner (or a side button) pauses. Buttons, distance and
cursor can be changed under Settings, Mouse.

### Playing alone

Play, Solo. There are three save files. Each has:

* **Story** - saved at every character select, so it continues with the same
  level, lives, continues and characters.
* **Yoshi Egg Hunt** - find the two eggs that are in Subspace in the place of the
  mushrooms, as fast as possible. Finishing a level of it opens the next.
* **Marathon** - the whole game or a single level against the clock, with and
  without warps, best times, medals and a ghost of the best single-level run. The
  gold times in `Levels.cs` are estimates.
* **Race** - through any level against up to seven others, the computer included.
  The host picks the level, everybody votes between four, or everybody picks and one
  is drawn. `styles/routes.json` has the way through every level for the computer
  players, made by `../tools/level_routes`.
* **35 Player Battle** - everybody plays the same levels with little time left.
  Defeated enemies give time and go to somebody else. The computer plays for
  everybody who is missing.

Difficulty settings do not count in Marathon and the Yoshi Egg Hunt, and neither do the
features from Super Mario Advance and the added moves, except that the hunt uses the
chosen layout and Robirdo. Levels appear there once they have been reached in Story,
except in the Yoshi Egg Hunt.

Extras, Story tells the story of the original title screen and comes back.

### Custom Levels

Play, Custom Levels has a level editor for the mouse, a controller or fingers. A level
has up to ten areas, with this game's tiles, enemies and bosses, and can be tried at any
moment. Levels are files that end in `.smb2level`, and only have numbers in them: nothing
from the ROM. They can be played alone, together on one device, and online, where the host
sends the level to the others. `CustomLevel.cs` is the file, `CustomLoader.cs` puts it in
the game, `LevelEditor.cs` is the editor and `LevelStudio.cs` makes its pictures from the
player's ROM.

### Profiles

The last entry of the first menu. Each profile has its own saves, settings, mods, custom
levels and account. The first one uses the data folder itself, so older saves are in it.

### Accounts

Extras, Account signs a profile in to a Butt Wipe Account, the account for every
Definitive Edition game (`../BUTT_WIPE_ACCOUNTS.md`). Progress is synced after
saving. If the device and the account both have something new, the player chooses.
Progress replaced by the account's is kept in `backup_slot_N` until the next time.

**Extras > Account > Other Devices** brings the ROM and the mods to another device
of the same player: through their own Google Drive, or directly over the same
Wi-Fi/LAN. They never go through the account server. **What to Save** chooses what the
account keeps.

### Languages

English and 11 others, first in the Video tab and on the screen that asks for the
ROM. `styles/languages.tsv` has one text on each line and one column for each
language; an empty one means that it is the same as in English. The game's code
uses the English text, and `scripts/Language.cs` finds the translation when it is
drawn. `scripts/NesLetters.cs` has the letters the game's font lacks. To find
texts without a translation, use `python ../tools/missing_texts.py`, or `--report-texts`
while playing.

### Settings

* **Video** - mode, size, rendering, scaling, VSync, framerate limit, visible FPS.
  On Android, Hide phone bars takes the place of mode.
* **Audio** - volumes, menu sounds and music, audio when not focused, the version
  music and sound effects are from, voices.
* **Visuals** - "Definitive Edition" below the logo in the style of the logo, game style (Classic, All-Stars or Advance), a
  blue Toad, Toadette in the place of the Princess, text shadows, colours, scanlines, sprite flicker, flashes, shaking,
  level timer, extra HUD, visible timers, shown buttons.
* **Resource Packs** - see Mods.
* **Gameplay** - fast forward, fast loading, slowdown, short cards, skip bonus
  chance, joining in a level, skipping cutscenes, split-screen, pause unfocused, and most
  features from Super Mario Advance below.
* **Moveset** - the added moves below, drop off vines, auto run and physics style
  (Classic, All-Stars or Advance).
* **Difficulty** - damage, infinite lives, starting lives, infinite continues, where
  the game goes on after a game over, level design, more hearts.
* **Keyboard**, **Controller**, **Mouse** - bindings, deadzone, cursor, mouse play.
* **Data** - delete progress, reverify ROM, back up saves, reset settings, open data
  folder.

Wide sizes show the real level on both sides. Enemies and items come in just
outside the wide picture instead of at the edge of the NES screen, so they are
active a little earlier than on the NES. Vertical areas and rooms of one screen
are continued to the sides. For a game exactly as on the NES use the NES size,
turn sprite flicker and slowdown on, and fast loading and short cards off.

### Styles

The look, the music, the sound effects and the physics can each be Classic (NES),
All-Stars (SNES) or Advance (GBA). Voices are those of Advance and go with any of
them. They work in every way to play, except that Marathon and the Yoshi Egg Hunt always have
the Classic physics.

* Everything they need is part of the game, in `styles/allstars.bin` and
  `styles/advance.bin`: the graphics, music, sounds and voices that are used, and the
  levels of Advance. Only the Super Mario Bros. 2 ROM is asked for.
* The look is drawn over the same NES game, so nothing plays differently. Advance
  has some rooms built differently: with the Classic layout those are drawn with the
  same art, but where the NES blocks are.
* All-Stars plays the same as the NES game except for how a thrown mushroom block
  slides. In Advance, Mario and Luigi run and turn differently, the Princess floats
  a little shorter, and throws while running are faster.
* The ending is still the NES one in every style.

### Added moves

All are off until they are turned on, under Moveset:

* **Spin Jump** - its own button. A bit lower than a jump. As in Super Mario World it is
  safe on spikes, turns enemies into smoke, and hardly bounces off them unless a jump
  button is held.
* **Air Twirl** - Jump once more in the air, or the Spin Jump button, slows the fall for a
  moment. With Jump Buffer, Jump right above the ground still counts for the next jump.
* **Ground Pound** - Down in the air, or its own button on touch screens, where Down
  then only crouches (Touch, Pound button).
* **Wall Jump** - slide down a wall and jump off it.
* **Dive** - its own button. A leap ahead that defeats enemies.
* **Jump Buffer** - a jump pressed just before landing counts.
* **Coyote Time** - so does one just after an edge.

`Moveset.cs` has the moves. `moves/` has their pictures: a sheet for each Game Style, with
two rows for each character (big and small). `MoveArt.cs` cuts them out. `skins/` has the
blue Toad and Toadette the same way, with every pose of the game, and `Skins.cs` shows them.

### Modifiers

Chosen before a level or a story. One of them is the **Portal Gun** from mari0: aim with
the mouse, the right stick or a finger, and shoot a blue and an orange portal. Players,
enemies and items go through. `PortalGun.cs` has the rules, and `portal/` the pictures.

### From Super Mario Advance

All are off until they are turned on, under Gameplay, Moveset or Difficulty:

* **Score** - points, and more for enemies beaten shortly after one another, up to
  an extra life.
* **Ace Coins** - five in each level, looking like those of Super Mario Advance. All five are an extra life.
* **Layout** - the levels as in Super Mario Advance.
* **Robirdo** - the boss of 3-3, in place of Mouser. Looks different with each
  visual style.
* **Bigger Bets** - Up, Down or the mouse wheel choose how many coins to bet in
  Bonus Chance. The lives won are multiplied.
* **Drop Off Vines** - jump lets go of a vine, chain or ladder.
* **Bouncing Shells** - shells turn around at walls instead of breaking.
* **More Hearts** - a third mushroom in each level, for five hearts, and a heart
  for beating two enemies in a row.

### Playing together on one device

Play, Local, for 2 to 8 players. Everybody presses jump on their own controls to join.
The pause menu adds and removes players, and with **Join in a level** turned on, jump on
unused controls adds a player in the middle of a level.

* **Take Turns** - each player has their own game; after losing a life it is the
  next player's turn. Players can share the same controls: press jump twice.
* **Co-op** - everybody plays the level together and shares the lives. A lost
  player comes back after three seconds for one life.
* **VS** - a race to the end of each level. Jumping on somebody's head stuns
  them, and coming back costs nothing.

Two players can share the keyboard. The second one uses `W` `A` `S` `D`, `G` to
jump and `F` to run and pick up. If those keys are in use, it is the arrow keys,
`.` and `,`. The mouse belongs to the player with the keyboard. The camera
follows whoever is ahead, and players left behind are brought back.

**Split-Screen**, below the modes and under Settings, Gameplay, gives everybody
their own view, so that nobody is brought back:

* **None** - one picture for everyone (the default).
* **Dynamic** - one picture while the players are close; it splits when they move apart.
* **Static** - always split: halves for two players, quarters for three or four, and
  smaller parts for more.

Arrows at the edge, drawn for each Game Style, point to players outside of the
picture. They also show players on other devices, by name.
`scripts/SplitScreen.cs` works out the views, `WideRendererViews.cs` draws them,
and `OffCamera.cs` has the arrows.

### Online

Play, Online. Rooms are for 2 to 8 devices, and up to 35 in the battle.

* **Code** - one player hosts and gets a code of six letters and numbers. The others type
  it. `OnlineRoom.cs` connects them: a free Supabase project passes on the few messages with
  which two games find each other, and then they talk to each other directly with WebRTC, or
  over a relay (ExpressTURN) where a network doesn't allow that. The Butt Wipe Accounts
  server has nothing to do with it.
* **Wi-Fi/LAN** - for devices on one network. The host shows up in a list on the others.
  `scripts/WifiGames.cs` asks every address of the network on UDP port 25567, and hosts
  answer. If that is blocked, a longer code for the network works too (`HostCode.cs`).

The host chooses the save, a custom level, a race or the battle, and the room stays when a
game ends.

WebRTC needs a library, `addons/webrtc_native`. On Windows and Linux the game is a single
file, so `OnlineLibrary.cs` takes it out of the game and puts it in the data folder the
first time somebody opens a room.

Everybody plays their own game and sees the others in the same area, with names and
chat (`T`, also in menus); players do not touch each other. A lost connection is tried
again five times.

### Mods

Put `.ips` or `.bps` patches for the USA ROM in the resource packs folder
(Settings, Resource Packs, Open Folder) and turn them on in the list. Number 1
is the strongest. They are applied in memory; the ROM is never changed.

**Create New Pack** makes a folder there with the game's own pictures and colors
to draw over, and a `HOW TO.txt`. Such packs change the Classic Game Style.

## Building the game

`build_exes.ps1` builds the Windows, Linux and Android versions into
`build/` (Godot .NET editor and .NET export templates required):

```powershell
./build_exes.ps1                 # all three
./build_exes.ps1 Windows, Linux  # only these
```

| System | File | Good to know |
|---|---|---|
| Windows | `Smb2Godot.exe` | |
| Linux | `linux/SMB2-Linux.x86_64` | Allow it to run as a program first |
| macOS | `macos/SMB2-macOS.zip` | Comes from the workflow "build and try" with macOS turned on. One exported on Windows does not open: macOS can't read the signature Godot writes, so `tests/ci/sign_mac.sh` signs it with Apple's tool. There is no Apple account behind it. The first time: open it, then System Settings, Privacy & Security, Open Anyway |
| Android | `android/SMB2-Android.apk` | Needs the Android SDK and JDK 17. Signed with `signing/android.keystore`, which is not in the repository. Keep it: a version signed with another key can't update this one |
| iOS | `ios/SMB2-iOS.ipa` | Only a Mac can build it: run the workflow "build and try" with iOS turned on, and take it from the results. It has no signature, so it is installed with a tool such as Sideloadly or AltStore and the player's own Apple ID |

On a computer, the game uses `smb2.nes` next to it, or asks the player to choose
one. On Android it asks. On an iPhone or iPad, the ROM goes into the game's
folder in the Files app. The parts of All-Stars and Advance are in the game.

`build/` and the ROMs in `rom/` are never committed.

### Installers and portable versions

`python ../tools/make_release.py` packs the finished builds into `build/release/`
and publishes nothing. It stops when it finds a ROM in a build. It needs Inno
Setup 7 for Windows, and the Mac app and `.dmg` from the workflow.

| File | What it does |
|---|---|
| `Windows-Setup.exe` | Installs for the current person, with a Start menu entry and an uninstaller |
| `Linux.run` | `sh FILE` installs it and adds it to the applications menu. `--help` lists the options |
| `macOS.dmg` | The app beside a link to Applications |
| `...-Portable` | Runs from any folder. While `portable.txt` is beside the game, everything it saves goes in the `config` folder there (`scripts/DataFolder.cs`) |
| The other files | The plain builds, which the in-game updater downloads |

Uninstalling keeps the saves.

## Phones and tablets

The Touch section takes the place of Mouse in the settings, with the options
from `SETTINGS_STANDARD.md`. `scripts/Touch.cs` draws the buttons and follows the
fingers, and `scripts/MenuTouch.cs` puts the entries of a menu on one side as big
buttons. Both work as in Super Mario Bros. Definitive Edition: the settings are used
with the D-pad and A unless Settings menu is set to Tapping too, and every other menu is
tapped. `scripts/ScreenEdges.cs` keeps the buttons at the edges of the screen when the
picture is narrower.

Long lists can be dragged, and every menu but the first has a back button. The
picture fills the screen, and the settings about windows are left out.

## Browsers

Godot can't export C# games for browsers yet. `tools/web/prepare.sh` builds a
Godot that can, once, from its source and an
[unfinished change](https://github.com/godotengine/godot/pull/118976) to it. It
needs about 12 GB in `web-tools/`, beside this folder. After that, `tools/web/build.sh`
builds the game into `build/web/`, which takes about 10 minutes. The code
becomes WebAssembly before it gets there, because the NES is too slow
otherwise. `build.sh quick` optimizes less at the end.

Browsers don't open the game from a file, so `Play in Browser.cmd` in that
folder hands it to them from this computer. Any web server works too, without
special headers. The player's ROM, saves and settings stay in the browser.
`tools/web/publish.sh push` puts it on its public page, the branch `gh-pages`.
`scripts/WebPage.cs` has what is different there: files come and go through the
browser's own windows, there are no threads, no Wi-Fi play and no updater.

`tools/web/server.mjs` serves it for tests, with arguments for the game
(`http://127.0.0.1:8797/?args=--report-speed`), and `do.mjs` presses keys and takes
pictures in a Chrome without a window. Both say how at their start.

## Trying it on other systems

The workflow "build and try" builds the game on GitHub's machines and starts it
on Linux, in an Android emulator and on a Mac. It never gets a ROM:
`tests/make_test_rom.py` makes a small program that the game accepts instead.
The results have pictures and logs.

## Updates

**Extras > Updates** looks for a newer version on the game's GitHub page,
downloads it and restarts with it. The game also looks once when it starts, and
puts a `!` behind Extras when there is one. Saves and settings stay.

The page is one value, `Repository` in `scripts/Updater.cs`. To make a release:

1. Raise `Version` in `scripts/Updater.cs`, `config/version` in `project.godot`
   and the versions in `export_presets.cfg` (Android also needs a higher
   `version/code`), and run `./build_exes.ps1`.
2. Make a release on GitHub with the tag `v` and that version, such as `v1.1.0`.
3. Run `python ../tools/make_release.py` and add everything in `build/release/`.
   The game finds its file by the end of the name: `Windows.exe`, `Linux.x86_64`, `macOS.zip`, `Android.apk` and `iOS.ipa`. Never add a ROM.
   Windows and Linux install the update themselves. Android downloads it and asks whether
   to install it, macOS shows it in Finder, and iOS opens the page.

* The repository has to be public. The game can't see a private one, and says
  that there are no public versions.
* A download is only used when it matches the SHA-256 checksum GitHub lists.
* Test it with `python ../tests/update_server.py 18765 FOLDER`, a pretend GitHub
  that offers the files in a folder, and `--update-server http://127.0.0.1:18765/new`.
  Installing only works in an exported build.

## Developer flags

Arguments after `--` script a run for testing. Times are in frames and may be a
range (`700-800:Right` holds the key):

```powershell
"godot_mono.exe" --path . -- --turbo --play 100 --key 200:Z --shots 420 --frames 425
```

* `--rom PATH`, `--no-rom` - use another ROM, or none.
* `--turbo` - run as fast as possible.
* `--frames N` - quit after N frames.
* `--key F:NAME`, `--pad F:BUTTON`, `--stick F:AXIS,VALUE`, `--mouse F:X,Y,BUTTON` - input.
* `--shots F,F`, `--shot-dir DIR` - save screenshots.
* `--state F:ADDR,ADDR`, `--poke F:ADDR=VALUE` - print or change game memory (hex).
* `--play F` - start a new story, or `--play F:KIND,LEVEL` another run of `RunKind`
  in a level from 0. `--set SECTION/KEY=VALUE` - change a setting, which stays changed.
  `--type F:TEXT` - type.
* `--together F:MODE:PLAYERS` - start `Turns`, `Coop` or `Versus`.
* `--hold F-F:PLAYER=BUTTONS` - buttons for player 3 to 8, in hex as on an NES controller.
* `--report-art`, `--report-sounds` - say what a style has no art for, and what is played.
* `--pad F:BUTTON@DEVICE` - a button on another controller.
* `--loopback` - online play only on this computer.
* `--room-server URL`, `--room-code CODE` - use a pretend server for rooms, and a certain code.
* `--host-room F`, `--join-room F:CODE` - open or enter a room without the menus.
* `--level F:FILE` - play a custom level.
* `--rivals N`, `--watch-computers` - how many computer players, and what they do.
* `--account-server URL` - use a test server for accounts.
* `--update-server URL` - use a pretend GitHub for updates.
* `--update-system NAME` - which system the updater thinks this is, such as `Android`.
* `--touch` - show the buttons for phones.
* `--notch LEFT,RIGHT` - room for a camera, as on a phone.
* `--finger F[-F2]:X,Y[,X2,Y2]` - touch the screen, maybe dragging.
* `--map F:NAME` - save a picture of the whole area.
* `--watch` - print where enemies appear and go, and where the players are.
* `--resize F:WxH` - resize the window.
* `--wav PATH` - record the sound.

The NES core has its own tests in `../tests/CoreTests`:

```powershell
dotnet run -c Release -- ../../godot/rom/smb2.nes
```

## Project layout

```
godot/
├── project.godot
├── Smb2Godot.csproj       # Godot.NET.Sdk project
├── nuget.config           # local Godot SDK package source + nuget.org
├── scenes/main.tscn       # Main node + Menu overlay
├── scripts/
│   ├── Main.cs            # runs the game: frames, input, sound
│   ├── MenuOverlay.cs     # title menu, pause menu and settings
│   ├── GameSettings.cs    # settings and bindings
│   ├── WideRenderer.cs    # draws the level beside the NES screen
│   ├── WideLevel.cs       # makes the game use the wide picture for enemies
│   ├── TallLevel.cs       # the same for vertical areas
│   ├── HostCode.cs        # the codes for players on the same network
│   ├── OnlineRoom.cs      # rooms with a short code, OnlineLibrary.cs what they need
│   ├── Online.cs          # online play, and drawing other players and ghosts
│   ├── LevelRun.cs        # story, marathon and egg hunt runs, and their clock
│   ├── Race.cs            # races, RaceTrack.cs and LevelRoutes.cs the way
│   ├── Battle.cs          # the 35 player battle, BattleMaps.cs its small pictures
│   ├── CustomLevel.cs     # levels made by players, with CustomLoader, CustomParts,
│   │                      # LevelEditor and LevelStudio
│   ├── Profiles.cs        # player profiles
│   ├── Moveset.cs         # the added moves, MoveArt.cs their pictures
│   ├── PortalGun.cs       # the modifier from mari0
│   ├── Backstage.cs       # work in the background that has to end before the game closes
│   ├── Progress.cs        # save files
│   ├── Accounts.cs        # Butt Wipe Accounts
│   ├── Touch.cs           # buttons on the screen, for phones
│   ├── ScreenEdges.cs    # keeps them at the edges of the screen beside a narrow picture
│   ├── WifiGames.cs      # finds games on the same Wi-Fi
│   ├── MenuTouch.cs       # menus with big buttons, for phones
│   ├── Updater.cs         # looks for new versions and installs them
│   ├── Comfort.cs         # gameplay and difficulty settings
│   ├── Extras.cs          # the features from Super Mario Advance, one file each:
│   │                      # Score, AceCoins, Robirdo, Bets, Moves, MoreHearts, YoshiHunt
│   ├── AdvanceRom.cs      # reads the levels of Super Mario Advance
│   ├── AdvanceLayout.cs   # puts them in the game
│   ├── PixelArt.cs        # pictures the port adds, for each visual style
│   ├── Styles.cs          # the All-Stars and Advance versions
│   ├── StylePack.cs       # reads the files in styles/
│   ├── StyleRenderer.cs   # draws levels in another style, StyleScreens.cs the rest
│   ├── StyleSound.cs      # plays their music and sounds: SnesSound, SnesMixer,
│   │                      # SnesPlayer and GbaSound
│   ├── Physics.cs         # how the other versions run, float and throw
│   ├── Party.cs           # several players in one game, and taking turns
│   ├── Smb2Code.cs        # where the game's routines are (tools/make_code_table.py)
│   ├── RomPatcher.cs      # IPS and BPS mods
│   ├── RomPrompt.cs       # asks for a ROM
│   ├── DevTools.cs        # scripted test runs
│   ├── NesFont.cs         # font from the SMB2 CHR
│   └── nes/               # Nescafe NES core (MIT), MMC3 + 2A03 APU
├── build_rom.ps1          # assemble the ROM from ../smb2-xkeeper
├── build_exes.ps1         # export both Windows builds
├── export_presets.cfg     # the Windows build
├── styles/                # graphics, sounds and levels of All-Stars and Advance
└── rom/                   # optional place for a local ROM (gitignored)
```

## Not done yet

* Leaderboards.
* Save states.

## Licensing and legal notes

* Nescafe is MIT licensed - see `scripts/nes/LICENSE.nescafe.txt`.
* The blue Toad and Toadette are by GlacialSiren484, free to use with credit. Their added
  moves and the pictures for the stage of Advance are made from the same sprites and those of
  the game.
* The portal gun's pictures and rules come from mari0 by Maurice Guégan (Stabyourself), MIT
  licensed - see `portal/LICENSE.txt`.
* The library for online rooms and what it is made of have their licenses in
  `addons/webrtc_native/`. `tools/make_release.py` puts all of them in the `LICENSE.txt` that
  comes with the game.
* The SMB2 disassembly has no license and is a disassembly of a Nintendo game;
  Super Mario Bros. 2 is copyright Nintendo. Use your own legally obtained ROM.
* `styles/` has graphics, music, sounds and levels from Super Mario All-Stars and
  Super Mario Advance, which are copyright Nintendo as well.
* This project is a fan project and is not affiliated with Nintendo.
