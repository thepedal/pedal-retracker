#!/usr/bin/env python3
"""Writes examples/retracker_med_test.med: an original 30-second OctaMED (MMD1) song that uses what the
converter has to get right.  Synth sounds with waveform and volume lists, a hybrid sound, holds and
decays, an octave instrument, a second page of commands, track volumes and most of the commands.

usage: make_test_med.py [out.med]"""
import math, os, random, struct, sys

# ── The file format ──────────────────────────────────────────────────────────
class Ins:
    def __init__(s, name='', data=b'', vol=64, trans=0, fine=0, hold=0, decay=0, rep=0, replen=0, synth=None, hybrid=None, octaves=0): s.__dict__.update(locals())

def build(ins, blocks, seq, tempo=33, speed=6, flags=0, flags2=0, transp=0, tvol=None, mvol=64, title='', pages=None):
    """blocks: a list of [line][track] = (note, instrument, command, argument); pages: {block: [line][track] = (command, argument)}.
    synth and hybrid: (volume list, waveform list, volume speed, waveform speed, [waveforms])."""
    pages = pages or {}; out = bytearray(52); pos = lambda: len(out)
    def pad():
        while len(out) & 3: out.append(0)
    so = pos()
    for i in range(63):
        x = ins[i] if i < len(ins) else Ins(vol=0)
        out.extend(struct.pack('>HHBBBb', x.rep // 2, x.replen // 2, 0, 0, x.vol, x.trans))
    out.extend(struct.pack('>HH', len(blocks), len(seq))); out.extend(bytes(seq) + bytes(256 - len(seq)))
    tv = list(tvol or []); tv += [64] * (16 - len(tv))
    out.extend(struct.pack('>HbBBB', tempo, transp, flags, flags2, speed)); out.extend(bytes(tv) + bytes([mvol, len(ins)])); pad()
    bo = pos(); out.extend(bytes(4 * len(blocks)))
    for k, b in enumerate(blocks):
        pad(); struct.pack_into('>I', out, bo + 4 * k, pos()); info = pos() + 4
        out.extend(struct.pack('>HHI', len(b[0]), len(b) - 1, 0))
        for line in b:
            for cell in line: out.extend(bytes(cell))
        if k in pages:
            pad(); struct.pack_into('>I', out, info, pos()); q = pos()
            out.extend(bytes(36)); struct.pack_into('>I', out, q + 12, q + 36); out.extend(struct.pack('>HHI', 1, 0, q + 44))
            for line in pages[k]:
                for cell in line: out.extend(bytes(cell))
    pad(); io = pos(); out.extend(bytes(4 * len(ins)))
    for k, x in enumerate(ins):
        s = x.synth or x.hybrid
        if not s and not x.data: continue
        pad(); q = pos(); struct.pack_into('>I', out, io + 4 * k, q)
        if s:
            V, W, vs, ws, shapes = s; n = len(shapes) + bool(x.hybrid)
            out.extend(struct.pack('>IhB3xHHHHBBH', 0, -2 if x.hybrid else -1, x.decay, x.rep // 2, x.replen // 2, len(V), len(W), vs, ws, n))
            out.extend(bytes(V) + bytes(128 - len(V)) + bytes(W) + bytes(128 - len(W)))
            t = pos(); out.extend(bytes(4 * n)); parts = [struct.pack('>H', len(w) // 2) + w for w in shapes]
            if x.hybrid: parts.insert(0, struct.pack('>Ih', len(x.data), 0) + x.data)
            for j, p in enumerate(parts): struct.pack_into('>I', out, t + 4 * j, pos() - q); out.extend(p); pad()
            struct.pack_into('>I', out, q, pos() - q - 6)
        else: out.extend(struct.pack('>Ih', len(x.data), {0: 0, 5: 1, 3: 2, 2: 3, 4: 4, 6: 5, 7: 6}[x.octaves]) + x.data)
    pad(); xo = pos(); out.extend(bytes(80)); e = pos()
    for x in ins: out.extend(struct.pack('>BBBb', x.hold, x.decay, 0, x.fine))
    f = pos()
    for x in ins: out.extend(x.name.encode('latin1')[:39].ljust(42, b'\0'))
    g = pos(); t = title.encode('latin1') + b'\0'; out.extend(t); pad()
    struct.pack_into('>IHHIIIHH', out, xo + 4, e, len(ins), 4, 0, 0, f, len(ins), 42); struct.pack_into('>II', out, xo + 44, g, len(t))
    struct.pack_into('>4sIIHHIIII', out, 0, b'MMD1', len(out), so, 0, 0, bo, 0, io, 0); struct.pack_into('>I', out, 32, xo)
    return bytes(out)

# ── Sounds ───────────────────────────────────────────────────────────────────
rnd = random.Random(94)
pcm = lambda f, n: bytes(max(-127, min(127, round(127 * f(i / n, i)))) & 255 for i in range(n))
def harm(*a): return lambda x, i: sum(v * math.sin(2 * math.pi * (k + 1) * x) for k, v in enumerate(a)) / 1.2
kick = pcm(lambda x, i: math.sin(180 * (1 - math.exp(-9 * x))) * (1 - x) ** 2, 3000)
snare = pcm(lambda x, i: (0.7 * rnd.uniform(-1, 1) + 0.3 * math.sin(i / 7)) * (1 - x) ** 3, 3600)
hat = pcm(lambda x, i: rnd.uniform(-1, 1) * (1 - x) ** 6 * 0.8, 1600)
# an electric piano over three octaves: each recording twice as long as the one before
def bell(n): return pcm(lambda x, i: (0.7 * math.sin(2 * math.pi * i / 32) + 0.3 * math.sin(2 * math.pi * i * 7 / 32) * math.exp(-6 * x)) * (1 - x) ** 1.5, n)
piano = bell(4096) + bell(8192) + bell(16384)
string = pcm(lambda x, i: sum(math.sin(2 * math.pi * k * i / 64) * math.exp(-x * k * 1.2) / k for k in range(1, 9)) * (0.3 + 0.35 * math.exp(-3 * x)), 6400)
breath = pcm(lambda x, i: rnd.uniform(-0.6, 0.6) * (1 - x), 1200)

sweep = [pcm(harm(*[1 / (k + 1) * math.exp(-k * b) for k in range(16)]), 128) for b in (0.05, 0.12, 0.25, 0.45, 0.8, 1.4)]
pulse = [pcm(lambda x, i, w=w: 0.6 if x < w else -0.6, 64) for w in (0.5, 0.38, 0.25, 0.14)]
swell = pcm(lambda x, i: -math.cos(2 * math.pi * x) * 0.98, 128)      # as a volume: silent, loud, silent
sine = pcm(lambda x, i: math.sin(2 * math.pi * x), 32)

INS = [
    Ins('kick', kick, 64), Ins('snare', snare, 52), Ins('hat', hat, 40, fine=-3),
    # a bass whose waveform gets duller; its hold ends in line 6 of the volume list
    Ins('synth bass', vol=58, fine=5, hold=9, decay=6, synth=([64, 0xF2, 1, 0xF1, 40, 0xFF, 0xF2, 6, 0xFF], [0, 1, 0xF1, 2, 2, 3, 0xF1, 3, 4, 5, 0xFF], 2, 2, sweep)),
    # a lead: slow vibrato, pulse width going back and forth
    Ins('synth lead', vol=46, synth=([20, 40, 64, 56, 48, 0xFF], [0xF4, 10, 0xF5, 22, 0, 0xF1, 3, 1, 0xF1, 3, 2, 0xF1, 3, 3, 0xF1, 3, 2, 0xF1, 3, 1, 0xF1, 3, 0xFE, 4], 1, 2, pulse)),
    # a chord from an arpeggio, swelling with a waveform as its envelope
    Ins('synth chord', vol=40, synth=([0xF5, 1, 0xFF], [0, 0xFC, 0, 3, 7, 12, 0xFD, 0xFF], 1, 1, [pulse[1], swell])),
    # noise first, then a waveform
    Ins('hybrid flute', breath, 44, trans=12, hybrid=([30, 50, 64, 0xFF], [0xF1, 4, 1, 0xF7, 1, 0xF4, 12, 0xF5, 40, 0xFF], 1, 1, [sine])),
    Ins('piano, 3 octaves', piano, 50, octaves=3, hold=20, decay=2),
    # a loop at the end, let go after 12 ticks
    Ins('string', string, 54, trans=0, fine=2, hold=12, decay=3, rep=5120, replen=1280),
]
KICK, SNARE, HAT, BASS, LEAD, CHORD, FLUTE, PIANO, STRING = range(1, 10)

# ── The song ─────────────────────────────────────────────────────────────────
NAMES = {n: i for i, n in enumerate(['C-', 'C#', 'D-', 'D#', 'E-', 'F-', 'F#', 'G-', 'G#', 'A-', 'A#', 'B-'])}
def N(s): return 0 if s == '---' else NAMES[s[:2]] + 12 * (int(s[2]) - 1) + 1
def block(): return [[(0, 0, 0, 0) for _ in range(4)] for _ in range(64)]
def page(): return [[(0, 0) for _ in range(4)] for _ in range(64)]
def put(b, line, track, note='---', ins=0, cmd=0, arg=0): b[line][track] = (N(note), ins, cmd, arg)

def drums(b, full=True):
    for l in range(0, 64, 4):
        put(b, l, 0, 'C-2', [KICK, HAT, SNARE, HAT][l // 4 % 4])
    if full:
        for l in range(2, 64, 8): put(b, l, 0, 'A-2', HAT, 0x0C, 0x24)
        put(b, 58, 0, 'C-2', KICK); put(b, 62, 0, 'C-2', SNARE, 0x1F, 0x02)       # a roll

ROOTS = ['A-', 'F-', 'C-', 'G-']
def bass(b, busy):
    for bar, r in enumerate(ROOTS):
        o = 3 if r == 'C-' else 2
        for l in range(0, 16, 4 if busy else 8):
            put(b, bar * 16 + l, 1, f'{r}{o + (l == 12)}', BASS)
        # the hold goes on over a line with the instrument number alone
        put(b, bar * 16 + 1, 1, ins=BASS)
    if not busy: put(b, 60, 1, 'E-3', BASS, 0x03, 6); put(b, 61, 1, cmd=0x03); put(b, 62, 1, cmd=0x03)

A, B, C, D = block(), block(), block(), block(); PB, PD = page(), page()
drums(A, False); bass(A, False)
for bar, n in enumerate(['A-3', 'F-3', 'C-4', 'G-3']): put(A, bar * 16, 2, n, CHORD)
for l, n in zip(range(0, 64, 4), 'A-3 E-4 C-5 E-4 F-3 C-4 A-4 C-4 C-3 G-4 E-4 G-4 G-3 D-4 B-4 D-4'.split()): put(A, l, 3, n, PIANO)

drums(B); bass(B, True)
tune = [(0, 'A-4'), (6, 'B-4'), (8, 'C-5'), (14, 'B-4'), (16, 'A-4'), (24, 'F-4'), (32, 'G-4'), (38, 'A-4'), (40, 'E-4'), (48, 'D-4'), (56, 'G-4')]
for l, n in tune: put(B, l, 2, n, LEAD)
for l in (20, 21, 22, 23): put(B, l, 2, cmd=0x0D, arg=0x02)
for l in (44, 45, 46, 47): put(B, l, 2, cmd=0x04, arg=0x63)
for l in (50, 51): put(B, l, 2, cmd=0x01, arg=0x04)
for l in (52, 53): put(B, l, 2, cmd=0x02, arg=0x04)
for l in (52, 53, 54, 55): PB[l][2] = (0x0D, 0x01)           # both at once: the second page
put(B, 60, 2, cmd=0x0E, arg=13)                               # the waveform list jumps to its widest pulses
for bar, n in enumerate(['A-3', 'F-3', 'C-4', 'G-3']):
    put(B, bar * 16, 3, n, STRING)
    for l in range(1, 6): put(B, bar * 16 + l, 3, cmd=0x00, arg=[0x37, 0x47, 0x47, 0x47][bar])
    put(B, bar * 16 + 8, 3, n, STRING, 0x08, 0x46); put(B, bar * 16 + 9, 3, ins=STRING)

drums(C); bass(C, True)
for l, n in [(0, 'E-3'), (16, 'C-3'), (32, 'E-3'), (48, 'D-3')]:
    put(C, l, 2, n, FLUTE); put(C, l + 8, 2, 'G-3', FLUTE, 0x03, 5)
    for k in range(9, 13): put(C, l + k, 2, cmd=0x03)
for l in range(0, 64, 8): put(C, l, 3, ['A-3', 'C-4', 'F-3', 'A-3', 'C-4', 'E-4', 'G-3', 'B-3'][l // 8], PIANO, [0x0F, 0x1F][l // 8 % 2], [0xF1, 0x30][l // 8 % 2])

drums(D, False)
for bar, n in enumerate(['A-2', 'F-2', 'C-3', 'G-2']): put(D, bar * 16, 1, n, BASS, 0x08, 0x0F); put(D, bar * 16 + 1, 1, ins=BASS); put(D, bar * 16 + 2, 1, ins=BASS)
for bar, n in enumerate(['A-3', 'F-3', 'C-4', 'G-3']): put(D, bar * 16, 2, n, CHORD)
for l, n in [(0, 'E-4'), (12, 'D-4'), (16, 'C-4'), (32, 'G-4'), (44, 'F-4'), (48, 'D-4')]: put(D, l, 3, n, LEAD, 0x07 if l == 32 else 0, 0x48 if l == 32 else 0)
for l in range(56, 64): PD[l][3] = (0x1B, 3); PD[l][2] = (0x12, 5)
put(D, 60, 0, 'C-2', SNARE); put(D, 61, 0, 'C-2', SNARE); put(D, 62, 0, 'C-2', SNARE, 0x15, 0x04); put(D, 63, 0, 'C-2', SNARE, 0x0F, 0xF3)

if __name__ == '__main__':
    out = sys.argv[1] if len(sys.argv) > 1 else os.path.join(os.path.dirname(os.path.abspath(__file__)), '..', 'examples', 'retracker_med_test.med')
    open(out, 'wb').write(build(INS, [A, B, C, D], [0, 1, 2, 3], tempo=38, speed=5, title='ReTracker OctaMED test', tvol=[64, 60, 52, 46], pages={1: PB, 3: PD}))
    print('wrote', out)
