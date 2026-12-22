"""Writes retracker_s3m_test.s3m, a small original module that uses what a converter can get wrong.
usage: python3 -I tests/make_test_s3m.py examples/retracker_s3m_test.s3m [fast]
Positions: 0 groove; 1 swing by A commands, tempo change; 2 (after a +++ marker) panning: S8x, Xxx, a channel that wanders;
3 the shared memory (00 after other commands, across a pan move) and vibrato; 4 global volume fade, pattern loop, delay, break into 5; 5 jumps to 1."""
import math, random, struct, sys
NOTE = {n: i for i, n in enumerate('C C# D D# E F F# G G# A A# B'.split())}
nt = lambda s: 254 if s == '^' else int(s[-1]) << 4 | NOTE[s[:-1]]
rnd = random.Random(9); clip = lambda x: max(-127, min(127, round(x)))
S = [('kick', [clip(120 * math.exp(-i / 1500) * math.sin(2 * math.pi * (55 * i / 16000 + 6 * (1 - math.exp(-i / 350))))) for i in range(6000)], 64, None, 16000),
     ('snare', [clip(110 * math.exp(-i / 900) * (0.7 * rnd.uniform(-1, 1) + 0.4 * math.sin(2 * math.pi * 190 * i / 16000))) for i in range(4000)], 56, None, 16000),
     ('hat', [clip(80 * math.exp(-i / 300) * rnd.uniform(-1, 1)) for i in range(1600)], 40, None, 16000),
     ('bass', [clip(60 * (1 - 2 * i / 64) + 35 * math.sin(4 * math.pi * i / 64)) for i in range(64)], 52, (0, 64), 16744),
     ('lead 16-bit', [round(23000 * math.sin(2 * math.pi * i / 64 + 1.6 * math.sin(2 * math.pi * i / 64) * (1.5 - min(1, i / 2500)))) for i in range(4096)], 46, (3072, 4096), 16744)]
new = lambda: [{} for _ in range(64)]
def put(p, r, c, note=None, ins=0, vol=None, fx=None): p[r][c] = (nt(note) if note else 255, ins, 255 if vol is None else vol, (ord(fx[0]) - 64, int(fx[1:], 16)) if fx else (0, 0))
def groove(p, roots, upto=64):
    for r in range(0, upto, 2):
        b = r % 16
        if b in (0, 6, 10): put(p, r, 0, 'C4', 1)
        elif b in (4, 12): put(p, r, 0, 'C4', 2)
        else: put(p, r, 8, 'F4', 3, 24 if b & 2 else 40)
        if b in (0, 4, 6, 12, 14): put(p, r, 1, roots[r // 16 % len(roots)], 4)
    return p
tune = ['A4', 'C5', 'E5', 'D5', 'G4', 'B4', 'D5', 'C5']
def melody(p, off=0, upto=64, c=9):
    for k, r in enumerate(range(0, upto, 8)): put(p, r, c, tune[(k + off) % 8], 5); put(p, min(r + 6, 63), c, fx='D04')
    return p
P0 = melody(groove(new(), ['A2', 'F2', 'C2', 'G2']))
P1 = melody(groove(new(), ['A2', 'F2', 'C2', 'G2']), 2)
for r in range(64): put(P1, r, 2, fx='A05' if r & 1 else 'A07')
put(P1, 32, 3, fx='T8C')
P2 = groove(new(), ['D2', 'E2']); put(P2, 0, 2, fx='A06'); put(P2, 0, 3, fx='T7D')
for k, r in enumerate(range(0, 64, 4)): put(P2, r, 9, tune[k % 8], 5, fx='S8%X' % (0, 3, 7, 12, 15, 12, 8, 3)[k % 8])
for k, r in enumerate(range(2, 64, 8)): put(P2, r, 3, tune[(k + 3) % 8], 5, 20, fx='X%02X' % (0, 0x20, 0x40, 0x60, 0x80, 0x60, 0x40, 0x20)[k])
put(P2, 13, 9, fx='S80'); put(P2, 62, 9, fx='S8C'); put(P2, 62, 3, fx='X40')
P3 = groove(new(), ['A2', 'G2'])
for r, a in {0: ('A4', 5, None, 'J37'), 1: (None, 0, None, 'J00'), 2: (None, 0, None, 'S83'), 3: (None, 0, None, 'D04'), 4: (None, 0, None, 'D00'), 8: ('E4', 5, None, 'E05'), 9: (None, 0, None, 'E00'), 10: (None, 0, None, 'F00'),
             12: ('A4', 5, None, 'S8C'), 13: (None, 0, None, 'S8C'), 14: (None, 0, None, 'E02'), 15: (None, 0, None, 'F00'), 16: ('C5', 5, None, 'H57'), 17: (None, 0, None, 'H00'), 18: (None, 0, None, 'K02'), 20: ('E5', 5, None, 'G06'),
             21: (None, 0, None, 'G00'), 22: (None, 0, None, 'L01'), 24: ('G4', 5, None, 'O04'), 25: (None, 0, 30, None), 26: ('G4', 5, None, 'O00'), 28: ('D5', 5, None, 'SD2'), 30: (None, 0, None, 'SC3'), 32: ('C5', 5, None, 'Q13'), 33: (None, 0, None, 'Q00'),
             36: ('A4', 5, None, 'R46'), 37: (None, 0, None, 'R00'), 40: ('A4', 5, None, 'EF2'), 41: (None, 0, None, 'FE3'), 42: (None, 0, None, 'DF4'), 43: (None, 0, None, 'D3F'), 44: (None, 0, None, 'U84'), 45: (None, 0, None, 'U00'), 48: ('^', 0, None, None)}.items(): put(P3, r, 9, *a)
P4 = melody(groove(new(), ['F2', 'G2'], 40), 4, 40)
for k in range(8): put(P4, k * 2, 2, fx='V%02X' % (64 - 6 * k))
put(P4, 16, 2, fx='V40'); put(P4, 24, 2, fx='SB0'); put(P4, 31, 2, fx='SB2'); put(P4, 36, 2, fx='SE2'); put(P4, 39, 2, fx='C32')
P5 = melody(groove(new(), ['A2'])); put(P5, 63, 2, fx='B02')
pats = [P0, P1, P2, P3, P4, P5]; orders = [0, 254, 1, 2, 3, 4, 5, 255]
fast = len(sys.argv) > 2
n = len(orders); head = 96 + n + 2 * len(S) + 2 * len(pats) + 32; pad = lambda b: b + b'\0' * (-len(b) % 16)
base = (head + 15) // 16; blob = b''; ins_at = []; pat_at = []
at = base + 5 * len(S)
for p in pats:
    b = b''
    for row in p:
        for c, (no, i, v, (k, a)) in sorted(row.items()):
            w = c | (32 if no != 255 or i else 0) | (64 if v != 255 else 0) | (128 if k else 0); b += bytes([w]) + (bytes([no, i]) if w & 32 else b'') + (bytes([v]) if w & 64 else b'') + (bytes([k, a]) if w & 128 else b'')
        b += b'\0'
    pat_at.append(at + len(blob) // 16); blob += pad(struct.pack('<H', len(b) + 2) + b)
heads = b''
for name, d, vol, loop, rate in S:
    wide = '16' in name; seg = at + len(blob) // 16; blob += pad(struct.pack('<%d%s' % (len(d), 'h' if wide else 'b'), *d))
    heads += struct.pack('<B12sBHIIIBBBBI12x28s4s', 1, name[:12].encode(), seg >> 16, seg & 0xFFFF, len(d), *(loop or (0, 0)), vol, 0, 0, (1 if loop else 0) | (4 if wide else 0), rate, name.encode(), b'SCRS')
ch = bytes([0, 1, 2, 3] + [255] * 4 + [8, 9] + [255] * 22)
f = struct.pack('<28sBBHHHHHHH4s', b'retracker test', 26, 16, 0, n, len(S), len(pats), 64 if fast else 0, 0x1320, 1, b'SCRM') + bytes([64, 6, 125, 0xB0, 16, 252]) + b'\0' * 10 + ch + bytes(orders)
f += struct.pack('<%dH' % len(S), *[base + 5 * i for i in range(len(S))]) + struct.pack('<%dH' % len(pats), *pat_at)
f += bytes([0x23, 0x27, 0x23, 0x2C] + [0] * 4 + [0x2C, 0x28] + [0] * 22)
assert len(f) == head and len(heads) == 80 * len(S)
open(sys.argv[1], 'wb').write(pad(f) + heads + blob)
