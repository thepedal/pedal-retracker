"""Writes retracker_test.mod, a small original module that uses what a converter can get wrong.
usage: python3 -I tests/make_test_mod.py examples/retracker_test.mod
Positions: 0 plain groove; 1 swing (speed changes on every beat) and a tempo change; 2 a pattern loop and a pattern delay;
3 slides, vibrato, arpeggio, retrigger, cut and delay; 4 a break into the middle of 5; 5 jumps back to position 1."""
import math, random, struct, sys
P = [856,808,762,720,678,640,604,570,538,508,480,453,428,404,381,360,339,320,302,285,269,254,240,226,214,202,190,180,170,160,151,143,135,127,120,113]
N = {n: i for i, n in enumerate('C C# D D# E F F# G G# A A# B'.split())}
per = lambda s: P[N[s[:-1]] + 12 * (int(s[-1]) - 1)]
rnd = random.Random(4)
clip = lambda x: max(-127, min(127, round(x)))
def kick(): return [clip(120 * math.exp(-i / 900) * math.sin(2 * math.pi * (55 * i / 8287 + 6 * (1 - math.exp(-i / 180))))) for i in range(3000)]
def snare(): return [clip(110 * math.exp(-i / 500) * (0.7 * rnd.uniform(-1, 1) + 0.4 * math.sin(2 * math.pi * 190 * i / 8287))) for i in range(2200)]
def hat(): return [clip(80 * math.exp(-i / 160) * rnd.uniform(-1, 1)) for i in range(800)]
def saw(): return [clip(100 * (1 - 2 * i / 32) * 0.6 + 35 * math.sin(2 * math.pi * i / 16)) for i in range(32)]
def lead(): return [clip(90 * math.sin(2 * math.pi * i / 32 + 1.6 * math.sin(2 * math.pi * i / 32) * (1.5 - min(1, (i // 32) / 40)))) for i in range(2048)]
S = [('kick', kick(), 64, 0, 0, 2), ('snare', snare(), 56, 0, 0, 2), ('hat', hat(), 40, 0, 0, 2), ('bass (finetune +2)', saw(), 52, 2, 0, 32), ('lead', lead(), 46, 0, 1536, 512), ('empty', [], 0, 0, 0, 2)]
new = lambda: [[(0, 0, 0, 0) for _ in range(4)] for _ in range(64)]
def put(p, r, c, note=None, ins=0, cmd=0, arg=0): p[r][c] = (per(note) if note else 0, ins, cmd, arg)
def groove(p, roots, upto=64):
    for r in range(0, upto, 2):
        b = r % 16
        if b in (0, 6, 10): put(p, r, 0, 'C2', 1)
        elif b in (4, 12): put(p, r, 0, 'C2', 2)
        else: put(p, r, 0, 'F2', 3, 0xC, 0x18 if b & 2 else 0x28)
        if b in (0, 4, 6, 12, 14): put(p, r, 1, roots[r // 16 % len(roots)], 4)
    return p
tune = ['A2', 'C3', 'E3', 'D3', 'G2', 'B2', 'D3', 'C3']
def melody(p, off=0, upto=64):
    for k, r in enumerate(range(0, upto, 8)): put(p, r, 2, tune[(k + off) % 8], 5); put(p, min(r + 6, 63), 2, None, 0, 0xA, 0x04)
    return p
p0 = melody(groove(new(), ['A1', 'F1', 'C1', 'G1'])); put(p0, 0, 3, None, 0, 0xF, 6)
p1 = melody(groove(new(), ['A1', 'F1', 'C1', 'G1']), 2)
for r in range(0, 64, 2): put(p1, r, 3, None, 0, 0xF, 7); put(p1, r + 1, 3, None, 0, 0xF, 5)
put(p1, 32, 2, 'E3', 5, 0xF, 140)
p2 = groove(new(), ['D1', 'E1'])
put(p2, 0, 3, None, 0, 0xF, 6); put(p2, 0, 2, 'A2', 5, 0xF, 125); put(p2, 16, 3, 'A2', 5, 0xE, 0x60); put(p2, 31, 3, None, 0, 0xE, 0x62)
put(p2, 40, 2, 'E3', 5, 0x4, 0x46); put(p2, 41, 2, None, 0, 0x4, 0); put(p2, 48, 3, None, 0, 0xE, 0xE3); put(p2, 48, 2, 'D3', 5, 0x4, 0x46)
p3 = groove(new(), ['A1', 'G1'], 48)
for r, x in {0: ('A2', 5, 0, 0x37), 1: (None, 0, 0, 0x37), 2: (None, 0, 0, 0x4C), 4: ('C3', 5, 1, 4), 5: (None, 0, 1, 4), 8: ('E3', 5, 2, 6), 9: (None, 0, 2, 6), 12: ('A2', 5, 0, 0), 14: ('E3', 0, 3, 8),
             15: (None, 0, 3, 0), 16: (None, 0, 5, 2), 20: ('C3', 5, 4, 0x57), 21: (None, 0, 6, 1), 24: ('C3', 5, 7, 0x48), 25: (None, 0, 7, 0), 28: ('A2', 5, 9, 2), 30: (None, 0, 0xE, 0xA4), 31: (None, 0, 0xE, 0xB8),
             32: ('G2', 5, 0xE, 0x14), 33: (None, 0, 0xE, 0x28), 36: ('G2', 5, 0xE, 0x5A), 40: ('D3', 5, 0xE, 0xD3), 44: ('D3', 5, 0xE, 0xC2), 46: (None, 6, 0, 0)}.items(): put(p3, r, 2, *x)
for r in range(48, 56): put(p3, r, 0, 'C2', 2, 0xE, 0x93)
p4 = melody(groove(new(), ['F1', 'G1'], 32), 4, 32); put(p4, 31, 3, None, 0, 0xD, 0x32)
p5 = melody(groove(new(), ['A1'])); put(p5, 63, 3, None, 0, 0xB, 1)
pats = [p0, p1, p2, p3, p4, p5]
b = b'retracker test'.ljust(20, b'\0')
for i in range(31):
    n, d, v, f, ls, ll = S[i] if i < len(S) else ('', [], 0, 0, 0, 2)
    b += n.encode().ljust(22, b'\0') + struct.pack('>HBBHH', len(d) // 2, f & 15, v, ls // 2, ll // 2)
b += bytes([len(pats), 127]) + bytes(range(len(pats))).ljust(128, b'\0') + b'M.K.'
for p in pats:
    for row in p:
        for pr, i, c, a in row: b += bytes([(i & 0xF0) | pr >> 8, pr & 255, (i & 15) << 4 | c, a])
b += b''.join(struct.pack('%db' % len(d), *d) for _, d, *_ in S)
open(sys.argv[1], 'wb').write(b)
