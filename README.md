# Doodle Empires — Timelapse Mod

A lightweight **MelonLoader** mod for *Doodle Empires* that lets you watch your world's history unfold turn-by-turn—with play/pause, speed controls, and a timeline scrubber.

> **DMCA-Safe:** No game assets or decompiled game source code are included in this repository. The mod compiles against your own legitimate Steam installation of *Doodle Empires*.

---

## Features
- **In-world Timelapse button** in the bottom-right corner (matches the game's sticky-note UI).
- **Compact delta recording**: stores turn-by-turn changes in a GZip-compressed binary format.
- **Interactive playback viewer**: Play/Pause, step forward/backward, playback speed control, and timeline scrubber.
- **Safe sidecar saves**: saves timelapse data to a `.detl` file next to your save without modifying vanilla `.de` save files.
- **Input blocking**: disables map painting, camera panning, and the Escape pause menu while the Timelapse viewer is open.

---

## How to Install (For Players)

1. **Install MelonLoader**
   - Download the latest installer from [melonwiki.xyz](https://melonwiki.xyz/).
   - Run the installer, select your `Doodle Empires.exe` (usually at `C:\Program Files (x86)\Steam\steamapps\common\Doodle Empires\Doodle Empires.exe`), and install.
   - Launch *Doodle Empires* once so MelonLoader finishes generating its folders, then close it.

2. **Install the Mod**
   - Download `TimelapseMod.dll` from the **Releases** page (or build it yourself below).
   - Copy `TimelapseMod.dll` into:
     ```
     <Doodle Empires folder>\Mods\TimelapseMod.dll
     ```

3. **Play!**
   - Launch *Doodle Empires* and start or load a world.
   - Click the **Timelapse** button in the bottom-right corner to open the viewer.

---

## How It Works
- When you start a new world or advance turns, the mod records only the tiles that changed since the previous turn.
- Press the **Timelapse** button anytime during a game to replay from Turn 0 up to the current turn.
- Press **Esc** (or click the close button) to exit the viewer and return to your game.
- When you save, timelapse history is stored in a `<save>.detl` sidecar file next to your normal save file so your vanilla saves stay untouched.

---

## Troubleshooting
- **No button appears?**
  - Make sure `TimelapseMod.dll` is inside `Mods\` (not `Plugins\` or `UserLibs\`).
  - Open `MelonLoader\Latest.log` and confirm you see:
    `[Doodle Empires Timelapse] Doodle Empires Timelapse mod loaded!`
  - Make sure you are loaded into an active map (the button hides on the main menu and pre-game setup screen).

---

## Building from Source (For Developers)

### Requirements
- [.NET SDK](https://dotnet.microsoft.com/download) (builds `net472`)
- A local Steam installation of *Doodle Empires* with MelonLoader installed

### Build
```powershell
dotnet build -c Release
```

The compiled DLL will be at:
```
bin\Release\net472\TimelapseMod.dll
```

If *Doodle Empires* is installed in a custom directory:
```powershell
dotnet build -c Release -p:GameDir="D:\Path\To\Doodle Empires"
```

---

## License
MIT — see [LICENSE](LICENSE).
