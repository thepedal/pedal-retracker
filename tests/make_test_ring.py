"""Writes retracker_it_ring_test.it, a small original module about notes that ring on under the next ones.
usage: python3 tests/make_test_ring.py examples/retracker_it_ring_test.it
Channels: 1 drums, 2 bass (cut), 3 plucks (ring on), 4 organ (let go), 5 pad (fade), 6 bells for the duplicate checks.
Positions: 0 the new note actions; 1 duplicate checks by note, sample and instrument, each with cut, let go and fade, and two keys that
play one note; 2 S70 to S76, and ringing under delays, cuts, slides, pans, channel volume, portamento and retriggers."""
import sys
from make_test_it import *
pluck = [clip(23000 * sum(math.sin(2 * math.pi * h * i / 64) * math.exp(-i * h / 9000) / h for h in range(1, 7)), 32767) for i in range(24001)]
bell = [clip(15000 * (math.sin(2 * math.pi * i / 32) + 0.6 * math.sin(2 * math.pi * i * 2.76 / 32) * math.exp(-i / 5000) + 0.3 * math.sin(2 * math.pi * i * 5.4 / 32) * math.exp(-i / 2000)) * math.exp(-i / 14000), 32767) for i in range(30001)]
bell2 = [clip(15000 * (math.sin(2 * math.pi * i / 32) + 0.7 * math.sin(2 * math.pi * i * 1.5 / 32)) * math.exp(-i / 12000), 32767) for i in range(26001)]
no = (0, 0, 0, 0)
S = [('kick', kick, 8, 64, 64, R, None, None, None, no), ('snare', snare, 8, 52, 64, R, None, None, 28, no), ('hat', hat, 8, 36, 60, R, None, None, 44, no), ('bass', bass, 8, 52, 64, 16726, (0, 64, 0), None, None, no),
     ('pluck', pluck, 16, 48, 64, 16726, None, None, None, no), ('organ', organ, 8, 34, 64, 16726, (512, 1024, 0), (0, 512, 0), None, no), ('pad', pad_, 16, 40, 64, 33452, (0, 2048, 0), None, None, (12, 8, 20, 0)),
     ('bell', bell, 16, 48, 64, 16726, None, None, None, no), ('bell 2', bell2, 16, 44, 64, 16726, None, None, None, no)]
bells = lambda n: 8 if n < 66 else 9
twins = lambda n: (n - 12, 8) if n >= 72 else (n, 8)            # the top octave plays the one below it
rel = ([(0, 64), (10, 48), (60, 20), (100, 0)], None, (1, 1), 0); off = ([(0, 64), (90, 0)], None, (0, 0), 0)
# as in make_test_it.py, then (new note action, duplicate check, duplicate action)
I = [('drum kit', lambda n: 1 if n < 48 else 2 if n < 60 else 3, 0, 128, None, (0, 60), None, None, None, None, None),
     ('bass, cut', lambda n: 4, 128, 128, None, (0, 60), 90, 40, ([(0, 64), (6, 50), (40, 34)], None, (1, 2), 0), None, None),
     ('pluck, ring on', lambda n: 5, 32, 120, None, (12, 60), None, None, None, None, None, (1, 1, 0)),
     ('organ, let go', lambda n: 6, 24, 120, 20, (0, 60), 96, 30, rel, None, ([(0, 62), (50, 30), (100, 12)], None, None, 128), (2, 0, 0)),
     ('pad, fade', lambda n: 7, 10, 110, 44, (0, 60), None, None, ([(0, 0), (8, 64), (60, 50)], None, (2, 2), 0), ([(0, 32), (20, 44), (60, 20), (80, 32)], (0, 3), None, 0), None, (3, 0, 0))]
for c in (1, 2, 3):
    for a in (0, 1, 2): I.append(('bell, check %d action %d' % (c, a), bells, 40, 110, 16 + 16 * a, (0, 60), None, None, off, None, None, (1, c, a)))
I += [('bell, two keys one note', twins, 40, 110, 40, (0, 60), None, None, off, None, None, (1, 1, 0)), ('bell, no check', bells, 60, 110, None, (10, 66), None, None, off, None, None, (1, 0, 0))]
P0 = groove(new(), ['D3', 'A#2', 'F3', 'C3'])
for r in range(0, 64, 2): put(P0, r, 2, ['D5', 'F5', 'A5', 'D6', 'C6', 'A5', 'F5', 'E5', 'A#4', 'D5', 'F5', 'A#5', 'A5', 'F5', 'D5', 'C5'][r // 2 % 16], 3, '34' if r % 4 else None)
for k, r in enumerate(range(0, 64, 8)): put(P0, r, 3, ['D4', 'A4', 'F4', 'A#4', 'A4', 'C5', 'G4', 'E4'][k], 4)
for k, r in enumerate(range(0, 64, 16)): put(P0, r, 4, ['A4', 'D5', 'C5', 'G4'][k], 5)
P1 = groove(new(), ['D3', 'C3'])
for q in range(9):
    for k, n in enumerate(['D5', 'A5', 'D5', 'D5', 'F5', 'A5']): put(P1, 6 * q + k, 5, n, 6 + q)
for k, n in enumerate(['D5', 'D6', 'D5', 'D6', 'D6', 'F5', 'F6', 'F5', 'F5', 'D6']): put(P1, 54 + k, 5, n, 15)
for r in range(0, 64, 4): put(P1, r, 2, ['D4', 'A4', 'F4', 'D5'][r // 4 % 4], 3)
P2 = groove(new(), ['D3', 'F3'])
for r, a in {0: ('D5', 16, None, None), 2: ('F5', 16, None, None), 4: ('A5', 16, None, None), 6: (None, 0, None, 'S70'), 8: ('D5', 16, None, None), 10: ('G5', 16, None, None), 12: ('A#5', 16, None, None), 13: (None, 0, None, 'S71'),
             18: ('C5', 16, None, None), 20: ('E5', 16, None, None), 22: ('G5', 16, None, None), 23: (None, 0, None, 'S72'), 26: ('D5', 16, None, 'S73'), 28: ('F5', 16, None, 'S75'), 30: ('A5', 16, None, 'S76'), 32: ('D6', 16, None, 'S74'), 34: ('F5', 0, '30', None),
             35: ('^^',), 36: ('A5', 16, None, 'SD3'), 38: ('F5', 16, None, 'SD2'), 40: ('~~',), 41: ('D5', 16, None, 'E08'), 42: (None, 0, None, 'E00'), 43: ('A5', 0, None, 'G10'), 44: (None, 0, None, 'G00'), 45: ('D5', 16, None, 'Q63'), 46: ('G5', 16, None, 'O10'),
             48: ('D5', 16, 'p10', None), 49: ('F5', 16, 'p50', None), 50: ('A5', 16, None, 'M20'), 52: ('D6', 16, None, 'M40'), 54: ('C5', 16, None, 'D08'), 55: ('D5', 0, 'c6', None), 56: ('==',), 58: ('F5', 16, None, 'H87'), 59: ('A5', 16, None, 'H00'), 61: (None, 16, None, None), 62: ('D5', 16, '64', 'S74')}.items(): put(P2, r, 5, *a)
for k, r in enumerate(range(0, 64, 8)): put(P2, r, 3, ['D4', 'F4', 'A4', 'G4', 'C5', 'A4', 'F4', 'D4'][k], 4, None, 'Z%02X' % (40 + 10 * k)); put(P2, r + 5, 3, '==')
for r in range(0, 64, 16): put(P2, r, 4, 'D5' if r % 32 else 'F5', 5); put(P2, r + 4, 4, fx='P08'); put(P2, r + 10, 4, None, 5)
write(sys.argv[1], b'retracker ring test', S, I, [P0, P1, P2], [0, 1, 2, 255])
