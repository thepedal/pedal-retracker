# Pedal ReTracker

Turns a tracker module into a ReBuzz song (`.bmxml`) that plays on
[Pedal Tracker](https://github.com/thepedal/pedal-tracker), with the module's own
patterns, commands and samples, ready to edit.

**Version 0.11.1 reads ProTracker `.mod`, Scream Tracker 3 `.s3m`, FastTracker 2 `.xm`, Impulse Tracker `.it` and OctaMED `.med` files, and Polyend Tracker projects.**
It is a window for Windows, and a command-line program for Windows, Linux and macOS. The songs need ReBuzz build 1850 or later and
**Pedal Tracker 2.5.0** or later, **2.7.0** or later for `.it` and Polyend projects, and **2.8.0** or later for `.med`.
Polyend projects with reverb or delay also need [Pedal Hallverb](https://github.com/thepedal/pedal-hallverb) 2.7 and
[Pedal Dly PCM41](https://github.com/thepedal/pedal-dly-PCM41) 1.2, or later.

## The window

Start `PedalReTrackerWindow.exe` and drop modules or folders on it, those inside other folders included. Each
one is read at once: the list shows its format and length, and below it is what will be left out or approximated.

| Choice | |
|---|---|
| **LAYOUT** | *One machine* for up to 16 channels, whose tracks pan themselves; *By side*, one for each side or pan position; *By channel*, one for each, for mixing and effects |
| **SOUND** | plain playback, or the Amiga's converter and filter |
| **STEREO WIDTH** | from mono to the module's own |
| **AT THE END** | repeat the whole song, or loop where the module does. ReBuzz never plays what is before its loop start, so the second drops an intro. |
| **F20 AND UP** | in `.mod` files: a tempo, or in very old songs a speed. *Work it out* takes it as a speed only if the song would last over 10 minutes otherwise. |
| **REVERB AND DELAY** | shown instead when a Polyend project is chosen: play them on Pedal Hallverb and Pedal Dly PCM41, or leave them out |
| **SAVE THE SONGS** | next to the module or in a folder; add a number to a name that is taken, or replace the song |

**CONVERT ALL** and **ONLY THIS ONE** write the songs. Then **OPEN IN REBUZZ** starts ReBuzz with the chosen one, or
puts its path on the clipboard if ReBuzz is already running. A right-click on that button picks another `ReBuzz.exe`.

`Ctrl+O` adds files, `Delete` takes one off the list, and the arrow keys move through it. The choices are remembered in
`%APPDATA%\Pedal ReTracker\settings.txt`.

Windows doesn't let files be dropped on a program that runs as administrator. Start it from the Explorer, not from an
administrator's PowerShell, or use **ADD FILES**.

## The command line

Drop `.mod`, `.s3m`, `.xm`, `.it` and `.med` files, or a folder of them, onto `PedalReTracker.exe`. The songs
appear next to the modules. Or from a command line:

```
PedalReTracker song.mod [more.s3m ...] [options]
```

| Option | |
|---|---|
| `--layout track` | one Pedal Tracker for up to 16 channels, whose tracks pan themselves (default) |
| `--layout pan` | one for each side, or for each pan position the song uses; for a Polyend project, one for each setting of the reverb and delay sends |
| `--effects on` / `off` | for Polyend projects: add Pedal Hallverb and Pedal Dly PCM41, set like the Tracker's reverb and delay (default), or leave both out |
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

### Impulse Tracker

- Commands are the module's letters as numbers, 01 = A to 1A = Z. `1B` stands for two notes ReBuzz
  doesn't have: `00` note cut, `01` note fade.
- The volume column's volumes go to the Volume column and its pans to the Pan column. Its slides,
  portamento and vibrato go to the second command column, or to the first where they must come first.
- Envelopes, fade-outs, auto-vibrato, filter settings and sustain loops are inside the machines;
  nothing has to be loaded.
- Notes ring on under the next one where their instrument's new note action says so, duplicate checks
  and `S70` to `S76` included. Pedal Tracker does that itself, so each channel stays one track.
- An instrument's first sample in use has the instrument's wave number. Its other samples, as in a
  drum kit, get other free waves. Notes are written at the pitch the instrument's key map gives them.
- The pan of an instrument or sample holds for its note, and the next note goes back to the channel's.
- `Vxx` and `Wxx` become the machines' Master parameter, a slide in two steps a row. A tempo slide
  (`T0x`, `T1x`) becomes one tempo a row that lasts just as long.
- `Zxx` macros that set the filter are followed, also a module's own and those picked with `SFx`.
- Left out: random volume and pan, surround (`S91` plays in the centre), and macros that do other things.
- `FF` can't be written beside a command, so an offset of `OFF` becomes `OFE`, and a slide of 15 fine steps 14.
- Back-and-forth loops are written out, there and back; stereo samples are mixed to mono.

### OctaMED

- Commands have OctaMED's own numbers. A second page of commands goes to the second command column.
- Synth and hybrid sounds, holds, decays and track volumes are inside the machines; nothing has to be loaded.
- Command `38` is not OctaMED's: it keeps a held note going, where OctaMED looks at the next line.
- An instrument with a sample for each octave gets a wave for each.
- Tempos follow the player routine: tempo 33 is about 125 BPM, 1 to 10 are the old Soundtracker speeds, and the BPM mode and
  8-channel mode have their own. Jumps, repeated lines (`1E`), loops (`16`) and pattern delays are played out.
- Volumes set with `0C80` and up change the instrument's own volume from the next line on.
- Left out: MIDI instruments, a third command beside two others, the mixer's echo, packed
  samples, and songs after the first in a file with several.
- OctaMED's `FF` arguments become `FE`; a finetune of -1 becomes `7F`.
- The Amiga's filter is set once for the whole song and only heard with an Amiga sound. Stereo samples are mixed to mono.

### Polyend Tracker

Give it the project's folder, its `project.mt`, or a `.zip` of the folder. The song plays in Impulse Tracker mode at 32 ticks a step.

- The Tracker sets a voice's pitch directly. Micro-tune (`M`), slides and slow finetune LFOs become slides (`E`, `F`) and
  vibratos (`U`, `H`) that keep the pitch where the Tracker has it. A note far from its key is written as the next key.
- Filters are worked into the waves, for each note or for a few neighbouring ones, so an instrument can take several waves.
  Overdrive and bit depth are in the waves too.
- A note whose filter moves is rendered into a wave of its own, with all that happens while it sounds: filter effects on the steps after it,
  LFOs and envelopes of the filter, volume LFOs, glide, bit depth after a volume envelope, and faster pitch LFOs. The LFOs run with
  the song, as on the Tracker, so the same note can need several waves. ReBuzz has 200 waves; if a song needs more, the notes
  that move most alike share one, and a note says how many.
- Wavetable and granular instruments become short looped waves, taken from the window or grain the instrument is set to. Grains keep their shape and direction.
- Rolls are rendered into waves of their own. Their notes and volumes change too finely for commands.
- Pedal Tracker's interpolation is set to linear, as on the Tracker, which gives low notes their grain. If anti-aliasing is off in the project, it is set to none.
- The Tracker works at 44.1 kHz and plays a drum at its own pitch point by point. ReBuzz at 48 kHz reads between the points, which
  would dull the highs, so waves with many of them are stored with twice the points (a rate of 88200). An instrument that also
  plays at other pitches has a second wave for those notes. In a song with very much audio only the waves that need it most get this.
- Tempo and swing go to the Master, step by step. As on the Tracker, a tempo effect lasts to the end of its pattern, and so does a roll.
- Micro-moves of more than half a step get a wave of their own that begins with the wait.
- A note panned to a side is as loud there as in the middle, and quieter on the other side, as on the Tracker.
- Volumes from older firmware are brought to today's scale, as the Tracker itself does.
- Chance and random effects are decided once, so the song is the same every time it plays.
- **Reverb and delay** are a Pedal Hallverb and a Pedal Dly PCM41. In ReBuzz a send is a connection, so the notes are shared
  out over a Pedal Tracker for each setting of the sends, named after it (`Rev91_Dly10`), in every layout. The levels of those
  connections are the sends. `--effects off` leaves both out; in the default layout that is one Pedal Tracker.
- The delay is the same kind of delay and takes the Tracker's time, feedback, ping-pong and filter. Synced to whole steps it is set in
  steps, unless the song changes its tempo: the Tracker's delay then keeps the time it has at the project's tempo, and so does this one.
- The reverb is another design: its decay, damping, high cut and level are set by a table (`Core/PedalHallverb.fit.txt`) from
  measurements of both, so it is close but not the same. Very high damping comes out a little brighter.
- The mixer's track volumes, reverb and delay volumes and their mutes are used. Muted tracks play; a note says which they are.
- A panned note keeps its side in the reverb and delay, where the Tracker's are fed in mono. The level is made up for.
- Left out: MIDI instruments, the built-in synths, arpeggio, gate length, finetune envelopes, envelopes and LFOs for pan and for wavetable and grain position,
  and the project's equalizer, bass boost, stereo enhancer and limiter. A tune, reverse or send effect on a step without a note waits for the next note.

## Reads

**`.mod`:** `M.K.`, `M!K!`, `M&K!`, `N.T.`, `FLT4`, `FLT8`, `4CHN` to `9CHN`, `10CH` to `32CH`,
`CD61`, `CD81`, `OCTA`, `TDZx`, `FA04` to `FA08`, 8-channel `M.K.` files from Mod's
Grave, and ModPlug's ADPCM-packed samples.

**`.s3m`:** Scream Tracker 3, and files other trackers saved as such; 8 and 16 bit samples.

**`.xm`:** versions 1.02 to 1.04, up to 128 channels, 8 and 16 bit and ADPCM-packed samples.

**`.it`:** Impulse Tracker 1.00 to 2.15 and files other trackers saved as such, up to 64 channels, with or
without instruments, 8 and 16 bit, IT 2.14 and 2.15 compressed and ADPCM-packed samples.

**`.med`:** MED 3 and OctaMED to OctaMED Soundstudio (`MMD0` to `MMD3`, and `MMDC`), up to 64 channels, also named
`.mmd0` to `.mmd3`, `.mmdc` or `med.*`; 8 and 16 bit samples, multi-octave, synth and hybrid sounds.

**Polyend Tracker:** projects of all firmwares, with 8, 12 or 16 tracks, `.mti` with `.wav` or `.pti` instruments, and the Community
Edition's version 6 patterns. Tried on a song from firmware 1.4; newer files only on made-up ones.

Not read: songs from MED 1 and 2 (save them as a module in OctaMED), 15-sample Soundtracker files, `FEST`, packed modules.

## Known differences

- In Amiga `.mod` files, panning commands (`8xx`, `E8x`) are left out; files made on PCs keep them. Glissando (`E3x`) and invert loop (`EFx`) are left out of all `.mod` files.
- BPM is a whole number, so odd speeds (5, 7, 9) can be a fraction of a percent off.
- `F00` stops the song, as in ProTracker. OpenMPT plays on.
- A sample number on its own, without a note, changes the volume but not the
  sample that is sounding, and does not restart one that has ended. In `.it` files it does both. In `.med` files it also lengthens a held note.
- ReBuzz applies a tempo change a moment into its row, so a song whose speed changes every row or two runs up to 2 % fast.

## Build

.NET 10 SDK:

```
dotnet publish App -c Release -o dist
dotnet publish Cli -c Release -o dist
```

The first makes the window, `PedalReTrackerWindow.exe`, and needs Windows. The second makes the command line, `PedalReTracker.exe`.

`Core/PedalTracker.layout.txt` lists Pedal Tracker's parameters. When Pedal Tracker
gains one, run `tools/gen_layout.py` again. `PedalHallverb.layout.txt` and `PedalDlyPCM41.layout.txt` are the same for the effects,
from `PedalHallverb.cs` and `PedalDelay.cs`.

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
export EXT=.it WORK=work_it                                  # .it
RT_MODS=/path/to/mods python3 flow.py
python3 cmp.py
```

Polyend projects are compared with `poly_sim.cpp`, a player written after the Tracker's published firmware, a clone of
<https://github.com/polyend/tracker-ce> needed for its volume tables. `make_test_poly.py` makes a project that uses most of
what can go wrong; its arguments change the delay, the mixer and the tempo.

```
g++ -O2 -I../../../tracker-ce/core/AudioEngine/ConstantValues poly_sim.cpp -o poly_sim
python3 -I ../make_test_poly.py project; mkdir ref out; ./poly_sim project ref
dotnet run --project ../../Cli -c Release -- project --layout track --effects off --out .
TRACKS=1 LASTFIX=1 dotnet run --project host -c Release -- project.bmxml out 44100
python3 poly_cmp.py out ref project -v 20
# the same song at 48 kHz, band by band: run the host again with 48000 and SUB=0 EPP=1, then
python3 poly_bands.py out ref 48000
```

The effects are measured in `tests/polyend_effects`, on the real Pedal Hallverb and Pedal Dly PCM41 sources (cloned next to this
folder) and the Tracker's own reverb code. `fit.py` makes `Core/PedalHallverb.fit.txt`; do that again if the Hallverb's sound changes.

```
cd tests/polyend_effects
dotnet build host -c Release -o bin
g++ -O2 -I$(dirname $(find ../../../tracker-ce -name reverb.h | head -1)) pv.cpp -o pv
python3 fit.py; python3 check_table.py
python3 song_cmp.py song.bmxml host_dir ref /path/to/project       # song with effects, host_dir (without TRACKS) and ref as above
python3 -I damage.py project.zip out                               # 120 damaged projects and one of version 6
```

`.med` files are compared tick by tick with `med_sim.py`, which follows OctaMED's published player routine. It takes its
period tables from the routine's source, `proplayer.a`, found in <https://github.com/KONEY/octamed_playroutines_amiga>:

```
python3 med_ticks.py /path/to/proplayer.a song.med [more.med ...]
```

`examples/retracker_test.mod`, `retracker_s3m_test.s3m`, `retracker_xm_test.xm`, `retracker_it_test.it`, `retracker_it_ring_test.it`, `retracker_med_test.med` and `retracker_poly_test.zip`
are original modules from `tests/make_test_mod.py`, `make_test_s3m.py`, `make_test_xm.py`, `make_test_it.py`, `make_test_ring.py`, `make_test_med.py` and `make_test_poly.py` that use most of what can go wrong; `six_channels.mod` slides past the Amiga's pitch limits.

## Licence

GPL-3.0-or-later, see `LICENSE`.
