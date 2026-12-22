# Pedal ReTracker

Turns a tracker module into a ReBuzz song (`.bmxml`) that plays on
[Pedal Tracker](https://github.com/thepedal/pedal-tracker), with the module's own
patterns, commands and samples, ready to edit.

**Version 0.1.2 reads ProTracker `.mod` files.** It is a Windows, Linux or macOS
command-line program; the songs need ReBuzz build 1850 or later and Pedal
Tracker 2.4 or later. (Songs from 4-channel Amiga modules also play on 2.0 to 2.3.)

## Use

Drop `.mod` files, or a folder of them, onto `PedalReTracker.exe`. The songs
appear next to the modules. Or from a command line:

```
PedalReTracker song.mod [more.mod ...] [options]
```

| Option | |
|---|---|
| `--layout pan` | one Pedal Tracker for each side (default) |
| `--layout channel` | one for each channel, for mixing and effects |
| `--sound clean` / `amiga500` / `amiga1200` | plain playback (default), or the Amiga's converter and filter. The model is set either way, so Emulation can be switched on later. |
| `--separation 0-100` | stereo width; 100 is hard left and right, as on the Amiga (default) |
| `--timing auto` / `cia` / `vblank` | how to read `F20` and up: a tempo, or in very old songs a speed. `auto` takes it as a speed only if the song would last over 10 minutes otherwise. |
| `--loop song` / `module` | repeat the whole song (default), or loop where the module does. ReBuzz never plays what is before its loop start, so `module` drops an intro. |
| `--out folder` | where to write |
| `--overwrite` | replace an existing song; without it a new number is added to the name |

Anything left out or approximated is listed after each file.

## What you get

- 1 row is 1 module row. Notes, commands, pattern numbers and wave numbers are the module's.
- Position jumps, pattern breaks, pattern loops and pattern delays are played out
  into the sequence. A letter after a pattern number (`03a`) marks a version of
  that pattern: a part of it, or one that starts at another speed.
- Tempo and speed changes become BPM (and, at the extremes, TPB) in the Master's
  patterns. Speed commands stay with the machines, and are repeated in the second
  command column of the machine that does not hold the channel.
- `4CHN`, `6CHN`, `10CH` and the like were made on PCs and play in FastTracker 1 mode,
  which has no Amiga pitch limits; `M.K.` and the other Amiga formats play in ProTracker mode.

## Reads

`M.K.`, `M!K!`, `M&K!`, `N.T.`, `FLT4`, `FLT8`, `4CHN` to `9CHN`, `10CH` to `32CH`,
`CD61`, `CD81`, `OCTA`, `TDZx`, `FA04` to `FA08`, 8-channel `M.K.` files from Mod's
Grave, and ModPlug's ADPCM-packed samples.

Not read: 15-sample Soundtracker files, `FEST`, packed modules.

## Known differences

- Panning commands (`8xx`, `E8x`), glissando (`E3x`) and invert loop (`EFx`) are left out.
- BPM is a whole number, so odd speeds (5, 7, 9) can be a fraction of a percent off.
- `F00` stops the song, as in ProTracker. OpenMPT plays on.
- A sample number on its own, without a note, changes the volume but not the
  sample that is sounding, and does not restart one that has ended.
- Pedal Tracker up to 2.4.0 spaces the ticks of a row by the old tempo when the tempo
  changes on that row, so a slide there ends early or late. The row itself is on time.

## Build

.NET 10 SDK:

```
dotnet publish Cli -c Release -o dist
```

`Core/PedalTracker.layout.txt` lists Pedal Tracker's parameters. When Pedal Tracker
gains one, run `tools/gen_layout.py` again.

## Tests

`tests/playback` plays converted songs on the real Pedal Tracker source, following
ReBuzz's tick loop, and compares every channel with OpenMPT row by row. It needs
`pedal-tracker` and `ReBuzz` cloned next to this folder, libopenmpt, numpy and a
folder of modules:

```
cd tests/playback
g++ -O2 ref.cpp -o ref -lopenmpt
dotnet build host -c Release
RT_MODS=/path/to/mods python3 flow.py
python3 cmp.py
```

`examples/retracker_test.mod` is an original module from `tests/make_test_mod.py`
that uses most of what can go wrong; `six_channels.mod` slides past the Amiga's pitch limits.

## Licence

GPL-3.0-or-later, see `LICENSE`.
