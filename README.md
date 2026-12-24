# BEAT ARENHAX

<p align="center">
  <img src=".github/readme/title.png" alt="BEAT ARENHAX logo">
</p>

A mod to inject custom DTX charts in the VR rhythm game "BEAT ARENA", and a
variety of other quality of life changes.

This mod is made with only the drum instrument in mind. Attempting to play a
custom song with any of the other instruments will load a default chart instead.

[![Watch BEAT ARENHAX on YouTube](https://markdown-videos-api.jorgenkh.no/youtube/xeZMw7vO-RA?width=480&height=270)](https://www.youtube.com/watch?v=xeZMw7vO-RA)


## Features

- Load custom songs, using the DTX chart format. Project BGAs on in-game live
  show monitors.
- Use custom avatars, using VRM, GLB, or FBX format.
- Pedal support, bind keyboard, controllers, or MIDI inputs to play pedals in
  custom songs.
- Display "FAST/SLOW".
- Switch between BEAT ARENA's original 3D notes gameplay and DTXMania's flat
  screen gameplay, bring your own DTXMania skin.
- A 3rd person camera for the PC window, that can be controlled with mouse and
  keyboard, and that can show different viewpoints during gameplay. See demo
  here: https://www.youtube.com/watch?v=ZZl305BFR2M.
- Customize the song wheel size and position, useful now that the game has more
  than 40 songs
- Filter the song wheel by folder, or search for a song by title or artist
- Preview song audio without leaving the song wheel
- A mod menu to quickly edit some of this mod's features without restarting the
  game
- Skip the "Reboot or start offline" popup on startup (servers are closed anyway)
- Skip the KONAMI logo and title logo screens (makes it a little bit faster to
  start the game)
- Force unlock avatar parts
- Force unlock campaign rewards
- Hide all buttons that are only useful online ("Members search", "Following")
- Override player name
- Edit audio offset, BGM and drums volume, and WASAPI buffer latency
- Performance improvements for loading the lobby, with 1200+ custom songs some problems became apparent
  - Defer PNG decoding to a background thread
  - Lazy load song wheel objects

## Screenshots

The custom song wheel, when enabled, by default, it only displays songs in
front of view. This is way more comfortable to use than having to look in all
directions.

You can configure how many columns you want, the distance between you and the
wheel, and the scale.

![](.github/readme/compare-arcwheel.jpg)


When playing custom songs, the difficulty select panel is modded to display 4
difficulties instead of 2, and use DTXMania naming and color scheme. Support
for numbers with decimals.

![](.github/readme/compare-4_difficulties.jpg)


Display FAST/SLOW during gameplay. Can be enabled for GOODs and worse, or made
to also include PERFECTs. Your choice.

![](.github/readme/compare-fastslow.jpg)


Import your DTXMania skin and play on a flat screen. This feel like playing on
a real arcade cabinet, but in VR!

![](.github/readme/compare-virtual_screen.jpg)


Have an audience? On your PC, display the game in 3rd person! You can also
freely adjust it with your mouse and keyboard.

![](.github/readme/compare-3rd_person.jpg)


Want to give your audience a cinematic experience? Have the camera
automatically move around during gameplay, making it more fun to watch. See
demo here: https://www.youtube.com/watch?v=ZZl305BFR2M.

![](.github/readme/cinematic_camera.jpg)


Want your audience to follow what's going on? Display song title, current
combo, and ongoing hit judges on your PC screen.

![](.github/readme/overlay.jpg)


Bored from the default avatar option? Bring your own custom models, for you
and the NPC band members.

![](.github/readme/custom_avatar_picker.jpg)



## How to install

Download the [latest release][latest] and extract to the game
directory.

Running the game successfully with the plugin loaded will show several logs
starting with `[<severity>: BeatArenhax]`. The plugin will create
`beat_arenhax.ini` on first run. Review and modify this file to your
preferences.


### Linux / Steam Frame / Proton

In Steam, open the game's **Properties > Launch Options** and set:

```sh
WINEDLLOVERRIDES="winhttp=n,b" %command%
```


### Building manually

If you want to edit the code and/or build the plugin manually, follow these
steps:

1. Make sure the .NET 10+ SDK is available (see `dotnet sdk check`)
2. Download and extract the Windows x64 IL2CPP build of [BepInEx 6](https://docs.bepinex.dev/articles/user_guide/installation/index.html) into the game directory.
3. Launch the game once and wait for BepInEx to generate `BepInEx/interop`. Close the game after BepInEx reports that chainloader startup is complete.
4. Run `dotnet build BeatArenhax/BeatArenhax.csproj -c Release -p:GameDir="<game directory>"`. Optionally, add `-p:BeatArenhaxVersion=X.X.X` where X.X.X = the name you want for this build.
5. Copy `BeatArenhax/bin/Release/net6.0/*` into `<game directory>/BepInEx/plugins/BeatArenhax`


## Custom songs

By default, the mod reads from `.\DTXFiles`. Change `CustomSongs.Path` in
beat_arenhax.ini if you want to use another path.

Song loading mirrors DTXMania's behavior. Folders are
recursively read, and if the top folder starts with
"DTXFiles.\<something\>", then "\<something\>" will be displayed as the folder
name.

The mod will also honor box.def files, and load folder images.

When the song wheel is open, a folder menu will be displayed in the bottom
right. This allows filtering the wheel by folder. This can be disabled via
`CustomSongs.DisplayFolderPicker`. It also includes a search bar.


Since DTX charts come with their own drum sounds in addition to the BGM, when
playing a custom song, the mod swaps the entire audio stack to introduce its
own mixer, so that drum sounds and BGM can be overlayed.

The mod includes audio decoders for a wide range of file formats. Please open
an issue if you find a DTX chart that does not play correctly.


If the custom chart includes a video, the game will display it on the live show
monitors. This can be disabled via `CustomSongs.LoadVideos`.

The mod can only display 4 difficulties per song, if there are more than that,
the 4 easiest will be displayed. To display the 4 hardest instead, change
`CustomSongs.DifficultiesCut` from "easiest" to "hardest".


### Pedals

To get the complete experience, the mod adds pedal support. Controller,
keyboard, and MIDI inputs are supported.

Bindings are configured in beat_arenhax.ini, pedals can be toggled ON and OFF
directly via the in-game mod menu.


## Spectator window

The mod adds a lot of control to the window running on your PC while the game
is running in your VR headset.

The window size can be configured.

By default, an overlay will be added, with the current song, difficulty,
folder, max combo, and amount of PERFECT/GOOD/BAD/MISS.
You can disable it via `Spectator.Overlay`.

The window title will include the current song, useful for streaming.

The PC window will be in 3rd person view, and can be controlled via a mouse and
keyboard.
Configured via `Spectator.ThirdPerson` and
`Spectator.ThirdPersonKeyboardMouseControl`.

During gameplay, the spectator camera can switch between different views and
move around. See a demo here: https://www.youtube.com/watch?v=ZZl305BFR2M.
Enabled via `Spectator.CinematicGameplay`. You can restrict which views are
used via `Spectator.CinematicCameraTypes`.


## Virtual screen

By specifying a path to a DTXMania skin in `VirtualScreen.Path`, you can
replace the BEAT ARENA 3D gameplay by a flat screen that uses your DTXMania
skin.

The virtual screen can be enabled via `VirtualScreen.Enable`, or via the
in-game mod menu. It is OFF by default.

You can freely change its size, position, and opacity.

To also enable the flat screen on the spectator (PC) window, enable
`Spectator.ShowVirtualScreen`.


## Custom avatars

The mod adds support for swapping your avatar and the other crew members with
your own custom models.

The mod supports VRM, GLB, and FBX files. Since only the VRM format defines a
"humanoid standard", for the other 2, bone names are guessed using predefined
values. The mod has been tested with a wide range of models, including assets
extracted from other games, and Nico Nico 3D models. But of course, it cannot
work with every model if the model was not made in a common fashion.

Your mileage may vary, open an issue if you want support for a specific model.


By default, the mod reads from `.\CustomAvatars`. Change `CustomAvatars.Path` in
beat_arenhax.ini if you want to use another path.

Browse your custom avatars in-game by clicking your character portrait, in the
song difficulty select panel. You can also change the NPC avatars from there.

## Other features

All of these can be changed in beat_arenhax.ini. Unless noted otherwise, they
are ON by default.

Song selection:

- Show levels and grades on the song wheel jackets (`SongSelect.ShowStats`)
- Reopen the song wheel where you left it
  (`SongSelect.SongWheelRememberPosition`)
- Show the levels of custom songs with decimals, like DTXMania
  (`CustomSongs.DecimalNotation`)
- Open the song panel in front of you instead of to your left
  (`Game.ShowSongPanelInFrontByDefault`)
- Grab the song panel without waiting (`Game.GrabWithoutWait`)

Gameplay:

- Change the opacity of the panel behind the score and combo, to see the
  background videos better (`Game.GameplayPanelOpacity`, unchanged by default)
- Move the drum stool (`Game.StoolHeight`, `Game.StoolOffsetX`,
  `Game.StoolOffsetZ`)
- Set a minimum gap between notes on the same pad (`CustomSongs.MinNoteGapMs`,
  OFF by default)
- Make the first difficulty of custom songs easier
  (`CustomSongs.BeginnerMinNoteGapMs` and `CustomSongs.BeginnerOnlyEightNotes`,
  OFF by default). Removed notes are still heard
- Skip the gestures before and after a song (`Game.SkipPreGameGesture` and
  `Game.SkipPostGameGesture`, OFF by default)

Results and menus:

- Show the difficulty and level on the result screen
  (`Game.ShowDifficultyOnResultScreen`)
- Move the retry/quit menu to the side, so that it doesn't cover your score
  (`Game.MoveResultMenuToTheSide`)
- Add a quit button to the main menu (`Game.QuitButton`)

Scores on custom songs are saved locally in `custom_songs_scores.json`, one per
difficulty.


### Launch options for testing and screenshots

These flags of `beatarena.exe` open a scene without touching anything in VR.
They only affect that launch: nothing is written to the ini, the player's
options or the scores.

| Flag | Effect |
| --- | --- |
| `--setting Section.Key=Value` | Replaces one value of `beat_arenhax.ini`. Can be repeated |
| `--scene lobby\|performance` | Goes to the lobby, or plays a song automatically |
| `--state song_panel\|song_wheel\|main_menu\|avatar_picker` | What to open in the lobby |
| `--song <id, original title, or part of a custom folder>` | Song to select or play |
| `--difficulty <0 to 3>` | Difficulty, in the order of the song panel. The panel of an original song still highlights the one it opened with |
| `--hit-offset <-160 to 160>` | Hits every note this many ms late (negative = early). 100 = GOOD |
| `--player-pose x,y,z,yaw,pitch` | Replaces the headset and controllers. Position of the eyes in metres from the avatar's feet. The game starts without SteamVR |
| `--hide-player` | With `--player-pose`, hides the game's own player avatar |
| `--camera x,y,z,yaw,pitch,fov` | Desktop camera, in metres and degrees from the player's eyes. With `song_wheel`, songs outside the player's sight are drawn too |
| `--screenshot <file.png>` | Saves the desktop window |
| `--screenshot-at <seconds,...>` | When: song time, or time since the lobby state opened. Default 5 |
| `--quit-after-screenshot` | Closes the game after the last screenshot |
| `--volume <0 to 1>` | Scales all game audio |
| `--do-not-focus-window` | Opens the window behind the others |

Example:

```bat
beatarena.exe --scene lobby --state song_wheel --player-pose 0,1.35,0,0,0 --hide-player --setting CustomAvatars.Enable=0 --screenshot wheel.png --quit-after-screenshot
```


## AI-use disclosure

TLDR, I vibecoded the initial prototype in 1 hour, then spent 2 days cleaning it
with my two human hands.

This got me a version of the game that was able to run custom charts, and a
codebase that I could understand.

The initial version of the mod was made by blindly throwing an AI at it until it
worked. All of the prompts and AI answers for building the V1 are public and can
be read in [AI_SESSION.md](docs/AI_SESSION.md). Model used is Claude Opus 5.5.
This is also the version you see in the YouTube video.

I then spent a while redesigning the architecture and style by hand, now that I
could trust the "core logic" to work. I am not new to modding with BepInEx, but
this is my first time writing a plugin from scratch, and there was a lot that I
didn't really want to bother with. I have little to no experience in reverse
engineering / inspecting, so AI was a big help on that part. The initial
vibecoded slop helped me get a working base and then iterate on it until the
codebase was in a state I like.

The V1 was built using VS Code's Agents Window in Assisted permissions mode, the
first 2 rounds took 1 hour and 34 min. Then I spent 2 hours doing back and
forths with the AI adding more things I wanted and fixing stuff. After that, I
started working manually on the code, mostly to clean it / make it more into my
style. Basically "unsloppifying" it. Most patches were in a single 800-lines
messy file, my first step was redesigning the plugin into separate modules.

This is what you can see in the v1.0.0 and v1.1.0 tags.

From there, I started adding many more features, way more complex than the
initial "add custom songs in the game" plan. A virtual screen that imitates
DrumMania's, loading videos, custom avatars, a 3rd person camera and cinematic
effects for the PC window, pedals support...

These completely outgrew my initial understanding of the codebase and are
effectively "vibecoded". This is v2.0.0+.


## License

MIT.


[latest]: https://github.com/Tina-otoge/BEAT_ARENHAX/releases/latest
