"""Writes retracker_xm_test.xm, a small original module that uses what a converter can get wrong.
usage: python3 -I tests/make_test_xm.py examples/retracker_xm_test.xm
Positions: 0 groove from a drum kit (one instrument, three samples), pad with an envelope; 1 swing by F commands, tempo change;
2 panning: per sample, 8xx, volume column, slides, a channel that wanders; 3 remembered arguments, across pan moves too, and the
volume column; 4 (40 rows) global volume slides, pattern loop, delay, break into 5; 5 (96 rows) jumps to 1."""
import math, random, struct, sys
NOTE = {n: i for i, n in enumerate('C C# D D# E F F# G G# A A# B'.split())}
nt = lambda s: 97 if s == '^' else int(s[-1]) * 12 + NOTE[s[:-1]] + 1
rnd = random.Random(11); clip = lambda x, m=127: max(-m, min(m, round(x)))
R = 16726       # an octave above 8363: relative note 12
kick = [clip(120 * math.exp(-i / 1500) * math.sin(2 * math.pi * (55 * i / R + 6 * (1 - math.exp(-i / 350))))) for i in range(6000)]
snare = [clip(110 * math.exp(-i / 900) * (0.7 * rnd.uniform(-1, 1) + 0.4 * math.sin(2 * math.pi * 190 * i / R))) for i in range(4000)]
hat = [clip(80 * math.exp(-i / 300) * rnd.uniform(-1, 1)) for i in range(1600)]
bass = [clip(60 * (1 - 2 * i / 64) + 35 * math.sin(4 * math.pi * i / 64)) for i in range(64)]
lead = [clip(23000 * math.sin(2 * math.pi * i / 64 + 1.6 * math.sin(2 * math.pi * i / 64) * (1.5 - min(1, i / 2500))), 32767) for i in range(4096)]
pad_ = [clip(14000 * (math.sin(2 * math.pi * i / 128) + 0.5 * math.sin(6 * math.pi * i / 128) + 0.25 * math.sin(10 * math.pi * i / 128 + i / 700)), 32767) for i in range(2049)]
# name, samples (name, data, volume, finetune, type, pan, relative note, loop start, length), key -> sample, envelope, sustain, loop, fade, auto-vibrato, pan envelope
I = [('drum kit', [('kick', kick, 64, 0, 0, 128, 12, 0, 0), ('snare', snare, 56, 0, 0, 112, 12, 0, 0), ('hat', hat, 40, 0, 0, 176, 12, 0, 0)], lambda n: 0 if n < 48 else 1 if n < 60 else 2, [], None, None, 0, (0, 0, 0, 0), None),
     ('bass', [('bass', bass, 52, 16, 1, 128, 12, 0, 64)], lambda n: 0, [(0, 64), (6, 50), (40, 30)], 1, None, 2000, (0, 0, 0, 0), None),
     ('lead, back and forth', [('lead', lead, 46, -20, 18, 96, 12, 3072, 1024)], lambda n: 0, [(0, 20), (4, 64), (12, 40), (60, 24)], 2, None, 1200, (0, 20, 6, 30), None),
     ('pad', [('pad', pad_, 40, 0, 17, 224, 24, 0, 2048)], lambda n: 0, [(0, 0), (20, 60), (50, 40), (80, 60), (120, 0)], None, (1, 3), 300, (0, 40, 8, 16), None),
     ('plain lead, pan envelope', [('lead', lead, 40, 0, 17, 128, 12, 3072, 1024)], lambda n: 0, [], None, None, 0, (0, 0, 0, 0), [(0, 20), (30, 20)])]
CH = 8
new = lambda n=64: [{} for _ in range(n)]
FX = {'G': 16, 'H': 17, 'K': 20, 'L': 21, 'P': 25, 'R': 27, 'T': 29, 'X': 33}
def put(p, r, c, note=None, ins=0, vol=0, fx=None): p[r][c] = (nt(note) if note else 0, ins, vol, FX.get(fx[0], None) if fx and fx[0] in FX else int(fx[0], 16) if fx else 0, int(fx[1:], 16) if fx else 0)
def groove(p, roots, upto=64):
    for r in range(0, upto, 2):
        b = r % 16
        if b in (0, 6, 10): put(p, r, 0, 'C3', 1)
        elif b in (4, 12): put(p, r, 0, 'C4', 1)
        else: put(p, r, 6, 'C5', 1, 0x18 if b & 2 else 0x28)
        if b in (0, 4, 6, 12, 14): put(p, r, 1, roots[r // 16 % len(roots)], 2)
        if b in (2, 10): put(p, r, 1, '^')
    return p
tune = ['A3', 'C4', 'E4', 'D4', 'G3', 'B3', 'D4', 'C4']
def melody(p, off=0, upto=64, c=4):
    for k, r in enumerate(range(0, upto, 8)): put(p, r, c, tune[(k + off) % 8], 3); put(p, min(r + 6, len(p) - 1), c, '^')
    return p
def chords(p, a, upto=64):
    for k, r in enumerate(range(0, upto, 32)): put(p, r, 5, a[k % len(a)], 4); put(p, r + 26, 5, '^')
    return p
P0 = chords(melody(groove(new(), ['A1', 'F1', 'C2', 'G1'])), ['A2', 'E2'])
P1 = chords(melody(groove(new(), ['A1', 'F1', 'C2', 'G1']), 2), ['A2', 'C3'])
for r in range(64): put(P1, r, 2, fx='F05' if r & 1 else 'F07')
put(P1, 32, 3, fx='F8C')
P2 = groove(new(), ['D2', 'E2']); put(P2, 0, 2, fx='F06'); put(P2, 0, 3, fx='F7D')
for k, r in enumerate(range(0, 64, 4)): put(P2, r, 4, tune[k % 8], 5, 0 if k & 1 else 0xC0 + (0, 3, 7, 12, 15, 12, 8, 3)[k % 8], '8%02X' % (k * 17) if k & 1 else None)
for k, r in enumerate(range(2, 64, 8)): put(P2, r, 3, tune[(k + 3) % 8], 3, 0x40)
put(P2, 20, 3, fx='P04'); put(P2, 22, 3, vol=0xE3); put(P2, 24, 3, vol=0xD2); put(P2, 63, 4, vol=0xC8)
P3 = groove(new(), ['A1', 'G1'])
for r, a in {0: ('A3', 5, 0, '437'), 1: (None, 0, 0, '400'), 2: (None, 0, 0, '603'), 3: (None, 0, 0, 'A00'), 4: ('E3', 5, 0xC2, '105'), 5: (None, 0, 0, '100'), 6: (None, 0, 0, '207'), 7: (None, 0, 0, '200'),
             8: ('A3', 5, 0, '400'), 9: ('C4', 0, 0, '306'), 10: (None, 0, 0, '300'), 11: (None, 0, 0, '502'), 12: ('G3', 5, 0xCC, None), 13: ('B3', 0, 0, '300'), 14: (None, 0, 0xF0, None), 15: (None, 0, 0, '600'),
             16: ('C4', 3, 0, '037'), 17: (None, 0, 0, '037'), 18: (None, 0, 0, '724'), 19: (None, 0, 0, '700'), 20: ('E4', 3, 0, '902'), 21: ('E4', 3, 0, '900'), 22: (None, 0, 0, 'E14'), 23: (None, 0, 0, 'E10'), 24: (None, 0, 0, 'E24'),
             25: (None, 0, 0, 'X13'), 26: (None, 0, 0, 'X10'), 27: (None, 0, 0, 'X23'), 28: ('D4', 5, 0, 'ED2'), 29: (None, 0, 0, 'EC3'), 30: ('D4', 5, 0xF1, 'ED3'), 32: ('C4', 5, 0x63, None), 33: (None, 0, 0x74, None), 34: (None, 0, 0x85, None), 35: (None, 0, 0x95, None),
             36: ('A3', 5, 0xB4, None), 37: (None, 0, 0xB0, None), 38: (None, 0, 0xA6, None), 39: (None, 0, 0xB6, None), 40: ('A3', 5, 0, 'R12'), 41: (None, 0, 0, 'R00'), 42: ('E3', 5, 0, 'E92'), 44: ('A3', 5, 0, 'T21'), 45: (None, 0, 0, 'T00'),
             46: ('C4', 5, 0, 'EA4'), 47: (None, 0, 0, 'EB2'), 48: (None, 0, 0, 'EB0'), 49: (None, 0, 0, 'K03'), 50: ('A3', 3, 0, 'L20'), 52: (None, 0, 0, 'K00'), 54: ('G3', 3, 0, 'E44'), 55: (None, 0, 0, '486'), 56: ('A3', 3, 0xCF, '486'), 57: (None, 0, 0, 'E40'), 58: ('^', 0, 0, None)}.items(): put(P3, r, 4, *a)
P4 = chords(melody(groove(new(40), ['F1', 'G1'], 40), 4, 40), ['F2'], 32)
put(P4, 2, 2, fx='G38')
for r in range(4, 12): put(P4, r, 2, fx='H01' if r == 4 else 'H00')
put(P4, 14, 2, fx='G40'); put(P4, 24, 2, fx='E60'); put(P4, 31, 2, fx='E62'); put(P4, 36, 2, fx='EE2'); put(P4, 39, 2, fx='D32')
P5 = chords(melody(groove(new(96), ['A1'], 96), 0, 96), ['A2', 'E3', 'A2'], 96); put(P5, 70, 0, 'C4'); put(P5, 95, 2, fx='B01')
pats = [P0, P1, P2, P3, P4, P5]; orders = list(range(6))
f = b'Extended Module: ' + b'retracker test'.ljust(20, b'\0') + b'\x1a' + b'make_test_xm.py'.ljust(20) + struct.pack('<HI8H', 0x104, 276, len(orders), 0, CH, len(pats), len(I), 1, 6, 125) + bytes(orders).ljust(256, b'\0')
for p in pats:
    b = b''
    for row in p:
        for c in range(CH):
            v = row.get(c, (0,) * 5); m = sum(1 << k for k in range(5) if v[k]); b += bytes([128 | m]) + bytes(x for x in v if x)
    f += struct.pack('<IBHH', 9, 0, len(p), len(b)) + b
for name, ss, key, env, sus, loop, fade, vib, pan in I:
    pts = lambda e: struct.pack('<24H', *[x for q in e for x in q], *[0] * (24 - 2 * len(e)))
    f += struct.pack('<I22sBHI', 263, name.encode(), 0, len(ss), 40) + bytes(key(n) for n in range(96)) + pts(env) + pts(pan or [])
    f += bytes([len(env), len(pan or []), sus or 0, *(loop or (0, 0)), 0, 0, 0, (1 if env else 0) | (2 if sus is not None else 0) | (4 if loop else 0), 1 if pan else 0, *vib]) + struct.pack('<H', fade) + b'\0' * 22
    blob = b''
    for sn, d, vol, fine, typ, sp, rel, ls, ll in ss:
        w = 2 if typ & 16 else 1; o = 0; q = []
        for x in d: q.append((x - o + (1 << 8 * w - 1)) % (1 << 8 * w) - (1 << 8 * w - 1)); o = x
        blob += struct.pack('<%d%s' % (len(d), 'h' if w == 2 else 'b'), *q); f += struct.pack('<IIIBbBBbB22s', len(d) * w, ls * w, ll * w, vol, fine, typ, sp, rel, 0, sn.encode())
    f += blob
open(sys.argv[1], 'wb').write(f)
