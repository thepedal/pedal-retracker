"""Writes retracker_it_test.it, a small original module that uses what a converter can get wrong.
usage: python3 -I tests/make_test_it.py examples/retracker_it_test.it
Positions: 0 groove from a drum kit (one instrument, three samples), pad with a sustain loop, filter sweep on the bass; 1 the same,
faster, with a filter line; 2 panning: per instrument and sample, X, S8, P, volume column, panbrello, pan envelope; 3 slides, their
shared memory, the volume column, note cut and fade, an instrument number alone; 4 (40 rows) global and channel volume, pattern
loop, delays, break into 5; 5 (96 rows) envelopes held and let go; jumps to 1."""
import math, random, struct, sys
NOTE = {n: i for i, n in enumerate('C C# D D# E F F# G G# A A# B'.split())}
nt = lambda s: {'==': 255, '^^': 254, '~~': 246}.get(s) or int(s[-1]) * 12 + NOTE[s[:-1]]
rnd = random.Random(12); clip = lambda x, m=127: max(-m, min(m, round(x)))
R = 16726
kick = [clip(120 * math.exp(-i / 1500) * math.sin(2 * math.pi * (52 * i / R + 6 * (1 - math.exp(-i / 350))))) for i in range(6000)]
snare = [clip(110 * math.exp(-i / 900) * (0.7 * rnd.uniform(-1, 1) + 0.4 * math.sin(2 * math.pi * 200 * i / R))) for i in range(4000)]
hat = [clip(80 * math.exp(-i / 300) * rnd.uniform(-1, 1)) for i in range(1600)]
bass = [clip(90 * (1 - 2 * i / 64)) for i in range(64)]
lead = [clip(23000 * math.sin(2 * math.pi * i / 64 + 1.4 * math.sin(2 * math.pi * i / 64) * (1.5 - min(1, i / 2500))), 32767) for i in range(4097)]
pad_ = [clip(14000 * (math.sin(2 * math.pi * i / 128) + 0.5 * math.sin(6 * math.pi * i / 128) + 0.25 * math.sin(10 * math.pi * i / 128 + i / 700)), 32767) for i in range(2049)]
organ = [clip(40 * (math.sin(2 * math.pi * i / 64) + math.sin(4 * math.pi * i / 64) + 0.8 * math.sin(2 * math.pi * i / 64 * (3 if i < 512 else 6)))) for i in range(1024)]
CH = 8
new = lambda n=64: [{} for _ in range(n)]
def vol(s):         # as a tracker shows it: 40, a5 b5 c5 d5, e5 f5, p32, g5, h5
    if s is None: return None
    k = s[0]; return int(s) if k.isdigit() else {'a': 65, 'b': 75, 'c': 85, 'd': 95, 'e': 105, 'f': 115, 'p': 128, 'g': 193, 'h': 203}[k] + int(s[1:])
def put(p, r, c, note=None, ins=0, v=None, fx=None): p[r][c] = (nt(note) if note else None, ins, vol(v), (ord(fx[0]) - 64, int(fx[1:], 16)) if fx else None)
def groove(p, roots, upto=64):
    for r in range(0, upto, 2):
        b = r % 16
        if b in (0, 6, 10): put(p, r, 0, 'C3', 1)
        elif b in (4, 12): put(p, r, 0, 'C4', 1)
        else: put(p, r, 6, 'C5', 1, '24' if b & 2 else '36')
        if b in (0, 4, 6, 12, 14): put(p, r, 1, roots[r // 16 % len(roots)], 2)
        if b in (2, 10): put(p, r, 1, '==')
    return p
tune = ['D5', 'F5', 'A5', 'G5', 'C5', 'E5', 'G5', 'F5']
def melody(p, off=0, upto=64, c=4):
    for k, r in enumerate(range(0, upto, 8)): put(p, r, c, tune[(k + off) % 8], 3); put(p, min(r + 6, len(p) - 1), c, '==')
    return p
def chords(p, a, upto=64):
    for k, r in enumerate(range(0, upto, 32)): put(p, r, 5, a[k % len(a)], 4); put(p, r + 26, 5, '==')
    return p
def envelope(e, extra=0):
    if e is None: return bytes(82)
    pts, loop, sus, more = e
    return bytes([1 | (2 if loop else 0) | (4 if sus else 0) | more, len(pts), *(loop or (0, 0)), *(sus or (0, 0))]) + b''.join(struct.pack('<bH', y - extra, x) for x, y in pts).ljust(75, b'\0') + b'\0'
def write(path, title, S, I, pats, orders, speed=6):
    ins = []
    for name, key, fade, gv, pan, (pps, ppc), cut, res, ev, ep, ef, *ring in I:
        ins.append(b'IMPI' + bytes(12) + struct.pack('<BBBBHbBBBBBHBB', 0, *(ring[0] if ring else (0, 0, 0)), fade, pps, ppc, gv, 128 | 32 if pan is None else pan, 0, 0, 0x214, 0, 0) + name.encode()[:25].ljust(26, b'\0')
                   + bytes([128 | cut if cut is not None else 0, 128 | res if res is not None else 0, 0, 0, 0, 0]) + b''.join(bytes([*(k if isinstance(k := key(n), tuple) else (n, k))]) for n in range(120)) + envelope(ev) + envelope(ep, 32) + envelope(ef, 32) + bytes(4))
        assert len(ins[-1]) == 554, len(ins[-1])
    packed = []
    for p in pats:
        b = b''
        for row in p:
            for c, (n, i, v, fx) in sorted(row.items()):
                m = (1 if n is not None else 0) | (2 if i else 0) | (4 if v is not None else 0) | (8 if fx else 0)
                if m: b += bytes([128 | c + 1, m]) + (bytes([n]) if m & 1 else b'') + (bytes([i]) if m & 2 else b'') + (bytes([v]) if m & 4 else b'') + (bytes(fx) if m & 8 else b'')
            b += b'\0'
        packed.append(struct.pack('<HHI', len(b), len(p), 0) + b)
    pans = bytes([32] * CH + [160] * (64 - CH)); vols = bytes([64] * 64)
    head = b'IMPM' + title.ljust(26, b'\0') + struct.pack('<HHHHHHHHH', 0x1004, len(orders), len(I), len(S), len(pats), 0x214, 0x214, 1 | 4 | 8, 0) + bytes([128, 72, speed, 125, 128, 0]) + bytes(10) + pans + vols + bytes(orders)
    assert len(head) == 192 + len(orders)
    at = len(head) + 4 * (len(I) + len(S) + len(pats)); table = []; body = b''
    def add(b): table.append(at + len(body)); return body + b
    for b in ins: body = add(b)
    heads = len(body); data_at = at + heads + 80 * len(S) + sum(map(len, packed)); pcm = b''; sh = []
    for name, d, bits, v, gv, rate, loop, sus, pan, vib in S:
        f = 1 | (2 if bits == 16 else 0) | (16 if loop else 0) | (32 if sus else 0) | (64 if loop and loop[2] else 0) | (128 if sus and sus[2] else 0)
        lo, su = loop or (0, 0, 0), sus or (0, 0, 0)
        sh.append(b'IMPS' + bytes(12) + bytes([0, gv, f, v]) + name.encode()[:25].ljust(26, b'\0') + bytes([1, 0 if pan is None else 128 | pan]) + struct.pack('<7I', len(d), lo[0], lo[1], rate, su[0], su[1], data_at + len(pcm)) + bytes(vib))
        assert len(sh[-1]) == 80
        pcm += struct.pack('<%d%s' % (len(d), 'h' if bits == 16 else 'b'), *d)
    for b in sh + packed: body = add(b)
    open(path, 'wb').write(head + struct.pack('<%dI' % len(table), *table) + body + pcm)
if __name__ == '__main__':
    # name, data, bits, volume, global volume, C5 rate, loop (start, end, back and forth), sustain loop, pan, auto-vibrato (speed, depth, rate, type)
    S = [('kick', kick, 8, 64, 64, R, None, None, None, (0, 0, 0, 0)), ('snare', snare, 8, 56, 64, R, None, None, 28, (0, 0, 0, 0)), ('hat', hat, 8, 40, 60, R, None, None, 44, (0, 0, 0, 0)),
         ('bass', bass, 8, 56, 64, 16726, (0, 64, 0), None, None, (0, 0, 0, 0)), ('lead, back and forth', lead, 16, 46, 60, 16500, (3072, 4096, 1), None, None, (20, 5, 40, 0)),
         ('pad', pad_, 16, 40, 64, 33452, (0, 2048, 0), None, None, (12, 8, 20, 0)), ('organ, sustain loop', organ, 8, 44, 64, 16726, (512, 1024, 0), (0, 512, 0), None, (0, 0, 0, 0))]
    # name, key -> sample, fade, global volume, pan, (pan per note, centre), cutoff, resonance, volume / pan / pitch envelope as (points, loop, sustain, more flags)
    I = [('drum kit', lambda n: 1 if n < 48 else 2 if n < 60 else 3, 0, 128, None, (0, 60), None, None, None, None, None),
         ('bass, filter envelope', lambda n: 4, 128, 128, None, (0, 60), 100, 70, ([(0, 64), (6, 50), (40, 34), (60, 0)], None, (1, 2), 0), None, ([(0, 60), (10, 24), (40, 14)], None, None, 128)),
         ('lead', lambda n: 5, 40, 128, 24, (0, 60), None, None, ([(0, 20), (4, 64), (12, 40), (60, 24)], None, (2, 2), 0), None, ([(0, 28), (5, 32), (6, 32)], None, None, 0)),
         ('pad', lambda n: 6, 12, 110, 48, (0, 60), None, None, ([(0, 0), (20, 60), (50, 40), (80, 60), (120, 0)], None, (1, 3), 0), None, None),
         ('organ', lambda n: 7, 60, 128, None, (0, 60), None, None, None, None, None),
         ('organ, pan envelope, pan per note', lambda n: 7, 60, 120, 32, (16, 60), None, None, None, ([(0, 32), (12, 52), (36, 12), (48, 32)], (0, 3), None, 0), None),
         ('bass wave, plain', lambda n: 4, 60, 100, None, (0, 60), None, None, None, None, None)]
    P0 = chords(melody(groove(new(), ['D3', 'A#2', 'F3', 'C3'])), ['D4', 'A4'])
    P1 = chords(melody(groove(new(), ['D3', 'A#2', 'F3', 'C3']), 2), ['D4', 'F4'])
    put(P1, 0, 7, fx='T84')
    for k in range(32): put(P1, 2 * k + 1, 1, fx='Z%02X' % (30 + 3 * k))
    put(P1, 33, 1, fx='Z8A')
    P2 = groove(new(), ['G2', 'A2']); put(P2, 0, 7, fx='T7D')
    for k, r in enumerate(range(0, 64, 4)): put(P2, r, 4, tune[k % 8], 5, None if k & 1 else 'p%d' % (0, 12, 28, 48, 64, 48, 32, 10)[k // 2], ('X%02X' % (k * 17) if k % 4 == 1 else 'S8%X' % k) if k & 1 else None)
    for k, r in enumerate(range(2, 64, 8)): put(P2, r, 3, tune[(k + 3) % 8], 6, '40'); put(P2, r + 5, 3, '==')
    for r in range(8, 16): put(P2, r, 5, *(('D5', 5, '30') if r == 8 else ()), fx='P03' if r == 8 else 'P00' if r < 12 else 'P40')
    for r in range(24, 40): put(P2, r, 5, *(('A4', 5, '30') if r == 24 else ()), fx='Y48' if r == 24 else 'Y00')
    put(P2, 40, 5, '~~'); put(P2, 44, 5, 'D5', 5, 'p32'); put(P2, 46, 5, fx='PF4'); put(P2, 48, 5, fx='P4F'); put(P2, 52, 5, '^^')
    P3 = groove(new(), ['D3', 'C3'])
    for r, a in {0: ('D5', 5, None, 'J37'), 1: (None, 0, None, 'J00'), 2: (None, 0, None, 'D03'), 3: (None, 0, None, 'D00'), 4: ('A4', 5, '30', 'F05'), 5: (None, 0, None, 'F00'), 6: (None, 0, None, 'E07'), 7: (None, 0, 'e0', None),
                 8: ('D5', 5, None, 'J00'), 9: ('F5', 0, None, 'G06'), 10: (None, 0, None, 'G00'), 11: (None, 0, None, 'L02'), 12: ('C5', 5, '50', None), 13: ('E5', 0, 'g4', None), 14: (None, 0, 'g0', None), 15: (None, 0, 'f2', 'E02'),
                 16: ('F5', 3, None, 'H46'), 17: (None, 0, None, 'H00'), 18: (None, 0, 'h9', None), 19: (None, 0, None, 'K02'), 20: ('A5', 3, None, 'O02'), 21: ('A5', 3, None, 'O00'), 22: (None, 0, None, 'FF4'), 23: (None, 0, None, 'EE6'), 24: (None, 0, None, 'E00'),
                 25: (None, 0, None, 'U4A'), 26: (None, 0, None, 'U00'), 28: ('G5', 5, None, 'SD2'), 29: (None, 0, None, 'SC3'), 30: (None, 5, None, None), 31: (None, 7, None, None), 32: ('F5', 5, 'a4', None), 33: (None, 0, 'b6', None), 34: (None, 0, 'c0', None), 35: (None, 0, 'd2', None),
                 36: ('D5', 5, None, 'R48'), 37: (None, 0, None, 'R00'), 38: (None, 0, 'p10', 'S42'), 39: (None, 0, None, 'R00'), 40: ('D5', 5, None, 'I21'), 41: (None, 0, None, 'I00'), 42: ('A4', 5, None, 'Q92'), 43: (None, 0, None, 'Q00'), 44: ('~~',), 46: (None, 5, None, None),
                 47: ('F5', 7, None, 'G10'), 48: (None, 0, None, 'G00'), 49: (None, 0, None, 'DF3'), 50: (None, 0, None, 'D4F'), 51: ('^^',), 52: ('C5', 7, None, None), 53: ('D5', 0, None, 'S11'), 54: ('G5', 0, None, 'G08'), 55: (None, 0, None, 'G00'), 56: (None, 0, None, 'S10'),
                 57: ('D5', 3, 'p60', None), 60: ('==',), 62: ('A5', 3, '64', 'SD3')}.items(): put(P3, r, 4, *a)
    P4 = chords(melody(groove(new(40), ['A#2', 'C3'], 40), 4, 40), ['A#3'], 32)
    put(P4, 2, 2, fx='V60')
    for r in range(4, 12): put(P4, r, 2, fx='W02' if r == 4 else 'W00')
    put(P4, 14, 2, fx='V80'); put(P4, 24, 2, fx='SB0'); put(P4, 31, 2, fx='SB2'); put(P4, 36, 2, fx='SE2'); put(P4, 38, 2, fx='S63'); put(P4, 39, 2, fx='C04')
    put(P4, 16, 5, fx='M30'); put(P4, 18, 5, fx='N04'); put(P4, 19, 5, fx='N00'); put(P4, 20, 5, fx='NF2'); put(P4, 22, 5, fx='M40')
    P5 = chords(melody(groove(new(96), ['D3'], 96), 0, 96), ['D4', 'A4', 'D4'], 96); put(P5, 70, 0, 'C4', 1); put(P5, 95, 2, fx='B01')
    for r, a in {4: ('A4', 6, '40', None), 10: (None, 0, None, 'S79'), 16: (None, 0, None, 'S7A'), 22: ('==',), 30: ('D5', 3, '50', 'S77'), 36: (None, 0, None, 'S78'), 42: ('==',), 50: ('D3', 2, None, 'G08'), 54: ('D4', 2, None, 'G08'), 62: ('==',), 70: ('D4', 7, None, 'T0A'), 71: (None, 0, None, 'T00'), 74: (None, 0, None, 'T18'), 80: ('^^',)}.items(): put(P5, r, 3, *a)
    pats = [P0, P1, P2, P3, P4, P5]; orders = list(range(6)) + [255]
    write(sys.argv[1], b'retracker test', S, I, pats, orders)
