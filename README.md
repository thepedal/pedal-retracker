# Pedal ReTracker

Turns a tracker module into a ReBuzz song (`.bmxml`) that plays on
[Pedal Tracker](https://github.com/thepedal/pedal-tracker), with the module's own
patterns, commands and samples, ready to edit.

**Version 0.4.0 reads ProTracker `.mod`, Scream Tracker 3 `.s3m` and FastTracker 2 `.xm` files.** It is a Windows, Linux or macOS
command-line program; the songs need ReBuzz build 1850 or later and
**Pedal Tracker 2.5.0** or later.

## Use

Drop `.mod`, `.s3m` and `.xm` files, or a folder of them, onto `PedalReTracker.exe`. The songs
appear next to the modules. Or from a command line:

```
PedalReTracker song.mod [more.s3m ...] [options]
```

| Option | |
|---|---|
| `--layout track` | one Pedal Tracker for up to 16 channels, whose tracks pan themselves (default) |
| `--layout pan` | one for each side, or for each pan position the song uses |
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

### Scream Tracker 3

- Commands are the module's letters as numbers, 01 = A to 1A = Z.
- Pan commands (`S8x`, `Xxx`) stay in the patterns, and pans in the volume column go to the Pan column.
- With `--layout pan` a panning channel moves to the machine at that position, at
  its next note, and more than six positions are rounded to five. With `--layout channel` each channel stays where it starts.
- Global volume (`Vxx`) becomes the machines' Master parameter.
- `00` means the last argument of any command. Where Pedal Tracker would remember another one,
  the argument is written out.
- Fast volume slides (files from Scream Tracker 3.00) put a fine slide in the second command column.
- Notes start softly (Retrigger = Soft), 64 samples late when another is sounding. Set Retrigger
  to Instant for hard starts.
- AdLib instruments, stereo samples, surround, glissando (`S1x`) and Amiga limits are not kept.

### FastTracker 2

- Commands are numbered as in Pedal Tracker's FastTracker 2 mode: 00 to 0F, then G = 10 to X = 21.
  The volume column keeps its bytes, except that a plain volume is `00` to `40`.
- Envelopes, fade-outs and auto-vibrato are inside the machines; nothing has to be loaded.
- An instrument's first sample in use has the instrument's wave number. Its other samples, as in a drum
  kit, get waves after the last instrument, and the notes use those numbers.
- Pan commands, slides, pan envelopes and each instrument's own pan all play as written.
- With `--layout pan`, or `--separation` under 100, a channel moves to the machine at its pan position at its
  next note instead. More than six positions are joined into six. A pan envelope doesn't move the
  sound; its average position is used. Levels are right with ReBuzz's Equal Power Panning on (the default).
- Global volume (`Gxx`, `Hxy`) becomes the machines' Master parameter, a slide in two steps a row.
- FastTracker 2's own loop habit is kept: after an `E6x` loop the next pattern starts at the loop's row.
- During a pattern delay (`EEx`) slides do one step less on each repeated row.
- The level leaves room for every channel at its loudest, so a song can come out quiet. Turn up the Master.
- Back-and-forth loops are written out, there and back; stereo samples are mixed to mono.

## Reads

**`.mod`:** `M.K.`, `M!K!`, `M&K!`, `N.T.`, `FLT4`, `FLT8`, `4CHN` to `9CHN`, `10CH` to `32CH`,
`CD61`, `CD81`, `OCTA`, `TDZx`, `FA04` to `FA08`, 8-channel `M.K.` files from Mod's
Grave, and ModPlug's ADPCM-packed samples.

**`.s3m`:** Scream Tracker 3, and files other trackers saved as such; 8 and 16 bit samples.

**`.xm`:** versions 1.02 to 1.04, up to 128 channels, 8 and 16 bit and ADPCM-packed samples.

Not read: 15-sample Soundtracker files, `FEST`, packed modules.

## Known differences

- In Amiga `.mod` files, panning commands (`8xx`, `E8x`) are left out; files made on PCs keep them. Glissando (`E3x`) and invert loop (`EFx`) are left out of all `.mod` files.
- BPM is a whole number, so odd speeds (5, 7, 9) can be a fraction of a percent off.
- `F00` stops the song, as in ProTracker. OpenMPT plays on.
- A sample number on its own, without a note, changes the volume but not the
  sample that is sounding, and does not restart one that has ended.
- ReBuzz applies a tempo change a moment into its row, so a song whose speed changes every row or two runs up to 2 % fast.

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
RT_MODS=/path/to/mods python3 flow.py                       # .mod
python3 cmp.py
export EXT=.s3m KEEP=1 WORK=work_s3m                         # .s3m
RT_MODS=/path/to/mods python3 flow.py
python3 cmp.py
export EXT=.xm WORK=work_xm                                  # .xm
RT_MODS=/path/to/mods python3 flow.py
python3 cmp.py
```

`examples/retracker_test.mod`, `retracker_s3m_test.s3m` and `retracker_xm_test.xm` are original modules from
`tests/make_test_mod.py`, `make_test_s3m.py` and `make_test_xm.py` that use most of what can go wrong; `six_channels.mod` slides past the Amiga's pitch limits.

## Licence

GPL-3.0-or-later, see `LICENSE`.
