"""Writes retracker_poly_test, a small original Polyend Tracker project that uses what a converter can get wrong.
usage: python3 -I tests/make_test_poly.py out.zip [name=value ...]     (out.zip, or a folder's path)
  tempo=128  delay=333 (ms) or delay=s3 (synced, by its place in the Tracker's list)  pingpong=1  feedback=55  tone=3500 (the delay's filter, Hz)
  mixer=1 (other volumes than the usual)  sends=1  smooth=1 (the project's anti-aliasing)  only=N (one pattern)
Patterns: 1 groove: filter, wavetable bass, looped pad with an envelope, rolls, all sends; 2 loops backward and there and back, position,
reverse; 3 slices, beat slices, tune, micro-moves, slides, glide; 4 faster for as long as it lasts, swing, panning, filter effects, chance, a break;
1 again, at the project's tempo; 5 stops the song in its middle."""
import io, math, os, random, struct, sys, zipfile
A = dict(tempo='128', delay='s3', pingpong='1', feedback='55', tone='3500', mixer='1', sends='1', smooth='1', only='0'); A.update(x.split('=') for x in sys.argv[2:])
rnd = random.Random(7); R = 44100; sin, pi = math.sin, math.pi
def shorts(f, n, g=30000): return [max(-32767, min(32767, round(g * f(i)))) for i in range(n)]
kick = shorts(lambda i: math.exp(-i / 5000) * sin(2 * pi * (50 * i / R + 7 * (1 - math.exp(-i / 900)))), 16000)
hat = shorts(lambda i: math.exp(-i / 900) * rnd.uniform(-1, 1), 5000, 20000)
saw = lambda k: [round(24000 * sum(sin(2 * pi * i * h / 256) / h for h in range(1, 2 + 4 * k)) / 1.9) for i in range(256)]
wave = [x for k in range(8) for x in saw(k)]
pad = shorts(lambda i: .5 * sin(2 * pi * i / 168) + .3 * sin(2 * pi * i / 84.5) * sin(2 * pi * i / 9000) + .2 * sin(2 * pi * i / 56.2), 40000)
pluck = shorts(lambda i: math.exp(-i / 9000) * sum(sin(2 * pi * i * h / 168.6) / h * math.exp(-i * h / 12000) for h in range(1, 9)) / 1.6, 40000)
def drums():        # a bar of eight parts that can be told apart
    y = []
    for k in range(8): f = 180 * 1.5 ** k; y += shorts(lambda i: math.exp(-i / 1400) * (.6 * sin(2 * pi * f * i / R) + .3 * rnd.uniform(-1, 1) * (k % 2)), 4000)
    return y
loop = drums()
ONE, FWD, BACK, PING, SLICE, BEAT, WT, GRAN = range(8)
def instrument(name, data, mode=ONE, start=0, l1=0, l2=65535, end=65535, window=0, size=256, env=None, cut=1, res=0, filt=None, tune=0, fine=0, vol=50, pan=50, rev=0, dly=0, glide=0, slices=(), od=0, thru=0):
    b = bytearray(392); b[0:4] = b'TI\1\0'; b[4:8] = b'\1\5\0\0'; b[8:12] = b'\x09' * 4; b[20] = 1; b[21:21 + len(name)] = name.encode(); struct.pack_into('<I', b, 60, len(data)); struct.pack_into('<HI', b, 64, size, len(data) // size)
    b[76] = mode; struct.pack_into('<4H', b, 78, start, l1, l2, end); struct.pack_into('<I', b, 88, window)
    for k in range(6): struct.pack_into('<f5Hf', b, 92 + 20 * k, 1, 0, 0, 0, 0, 0, 1); struct.pack_into('<H', b, 92 + 20 * k + 16, 1000)
    if env: a, d, s, r = env; struct.pack_into('<f2H2Hf', b, 92, 1, 0, a, 0, d, s); struct.pack_into('<H', b, 108, r); b[111] = 1
    struct.pack_into('<2f', b, 260, cut, res); b[268] = filt or 0; b[269] = filt is not None; struct.pack_into('<2bB', b, 270, tune, fine, vol); struct.pack_into('<Hh', b, 274, glide, pan); b[278] = dly * int(A['sends']); b[279] = thru
    for k, s in enumerate(slices): struct.pack_into('<H', b, 280 + 2 * k, s)
    b[376] = len(slices); struct.pack_into('<2H', b, 378, 441, 32768); b[384] = rev * int(A['sends']); b[385] = od; b[386] = 16; return bytes(b), data
parts = [k * 65535 // 8 + 1 for k in range(8)]
I = [instrument('kick', kick), instrument('hat', hat, dly=75, pan=30), instrument('bass', wave, WT, window=5, cut=.62, res=1.2, filt=0, env=(3, 400, .5, 80), tune=-12, vol=46),
     instrument('pad', pad, FWD, l1=9000, l2=52000, env=(150, 300, .8, 400), rev=80, vol=42, pan=65), instrument('pluck', pluck, rev=60, dly=60, vol=52), instrument('back', pad, BACK, start=1000, l1=20000, l2=41000, vol=46),
     instrument('ping', pad, PING, start=500, l1=15000, l2=30000, vol=46), instrument('cut', loop, SLICE, slices=parts, vol=54), instrument('beat', loop, BEAT, slices=parts, vol=54, dly=40), instrument('dirt', pluck, od=40, vol=44, fine=30, rev=60)]
KICK, HAT, BASS, PAD, PLUCK, BKW, PNG, CUT, BEATS, DIRT = range(10); OFF, NCUT, FADE = 252, 253, 254
MICRO, ROLL, CHANCE, BREAK, TEMPO, SWING, VOL, GLIDE, POS, SLC, REV, LOW, HIGH, BAND, DLY, PAN, RVB, TUNE, UP, DOWN = 2, 3, 4, 13, 15, 17, 18, 19, 22, 25, 26, 27, 28, 29, 30, 31, 32, 40, 41, 42
P = {}
def pat(n, rows=32): P[n] = [[(255, 0, 0, 0, 0, 0)] * 128 for _ in range(8)], rows; return P[n][0]
def put(p, t, r, note, ins=0, f0=(0, 0), f1=(0, 0)): p[t - 1][r] = (note & 255, ins, *f0, *f1)
p = pat(1)
for r in range(0, 32, 4): put(p, 1, r, 60, KICK)
put(p, 1, 30, 60, KICK, (VOL, 40))
for r in range(2, 32, 4): put(p, 2, r, 60 + r // 8, HAT, (0, 0), (VOL, 40 + r % 8))
for r, n in ((0, 48), (3, 48), (6, 60), (8, 46), (11, 46), (14, 58), (16, 44), (19, 44), (22, 56), (24, 51), (28, 53)): put(p, 3, r, n, BASS)
put(p, 3, 30, OFF)
for t, n in ((4, 60), (5, 63), (6, 67)): put(p, t, 0, n, PAD); put(p, t, 14, OFF); put(p, t, 16, n - 4, PAD); put(p, t, 29, FADE)
for k, r in enumerate((4, 7, 12, 20, 23, 28)): put(p, 7, r, 72 + (0, 3, 7, 2, 5, 10)[k], PLUCK)
put(p, 8, 8, 60, HAT, (ROLL, 4)); put(p, 8, 10, NCUT); put(p, 8, 24, 60, HAT, (ROLL, 9 + 5)); put(p, 8, 26, NCUT); put(p, 8, 30, 72, PLUCK, (ROLL, 3), (RVB, 60))
p = pat(2)
put(p, 1, 0, 60, BKW); put(p, 1, 12, 55, BKW); put(p, 1, 20, NCUT); put(p, 1, 22, 60, BKW, (REV, 1))
put(p, 2, 4, 64, PNG); put(p, 2, 15, NCUT); put(p, 2, 16, 67, PNG, (REV, 1)); put(p, 2, 28, NCUT)
for k, r in enumerate((0, 6, 12, 18)): put(p, 3, r, 48, BASS, (POS, (0, 40, 70, 100)[k]))
put(p, 3, 24, NCUT)
for k, r in enumerate((2, 10, 18)): put(p, 4, r, 60, PAD, (POS, (5, 45, 90)[k]))
put(p, 4, 26, NCUT); put(p, 4, 28, 60, PAD, (REV, 1)); put(p, 4, 31, NCUT)
put(p, 5, 0, 60, KICK, (REV, 1)); put(p, 5, 8, 60, PLUCK, (POS, 10)); put(p, 5, 16, 65, PLUCK, (REV, 1), (POS, 50)); put(p, 5, 24, 67, PLUCK, (POS, 60))
for k, r in enumerate((3, 11, 19)): put(p, 6, r, 62, PNG, (POS, (12, 35, 96)[k]))
put(p, 6, 26, NCUT)
p = pat(3)
for r in range(0, 16, 2): put(p, 1, r, 60, CUT, (SLC, r // 2))
put(p, 1, 16, 67, CUT, (SLC, 9)); put(p, 1, 18, 60, CUT); put(p, 1, 20, 48, CUT, (SLC, 3)); put(p, 1, 23, NCUT)
for k, r in enumerate(range(0, 32, 2)): put(p, 2, r, 24 + (k * 3) % 8, BEATS)
put(p, 2, 30, 70, BEATS)
for k, r in enumerate((1, 5, 9, 13)): put(p, 3, r, 60, PLUCK, (TUNE, (24, 36, 12, 31)[k]))
for k, r in enumerate(range(0, 32, 4)): put(p, 4, r, 60, HAT, (MICRO, (0, 10, 20, 33, 50, 75, 90, 100)[k]), (DLY, 0))
put(p, 5, 0, 55, PNG); put(p, 5, 4, -1, 0, (UP, 64)); put(p, 5, 8, -1, 0, (DOWN, 128)); put(p, 5, 12, -1, 0, (UP, 20)); put(p, 5, 16, 60, PNG, (UP, 192)); put(p, 5, 22, NCUT); put(p, 5, 24, 62, PNG, (DOWN, 48)); put(p, 5, 31, NCUT)
put(p, 6, 0, 60, BKW); put(p, 6, 8, 67, BKW, (GLIDE, 20)); put(p, 6, 16, 55, BKW, (GLIDE, 40)); put(p, 6, 28, NCUT)
put(p, 7, 2, 64, DIRT); put(p, 7, 18, 52, DIRT)
put(p, 8, 7, 76, PLUCK, (MICRO, 60)); put(p, 8, 15, 74, PLUCK, (MICRO, 85)); put(p, 8, 25, 60, PAD, (MICRO, 70)); put(p, 8, 31, NCUT)
p = pat(4)
put(p, 1, 0, 60, KICK, (0, 0), (TEMPO, 75))
for r in range(4, 32, 4): put(p, 1, r, 60, KICK)
put(p, 2, 0, 60, HAT, (0, 0), (SWING, 62))
for r in range(1, 32): put(p, 2, r, 60, HAT, (VOL, 30 + 10 * (r % 2)))
for k, r in enumerate((0, 6, 12, 18)): put(p, 3, r, 48 + 5 * (k % 2), BASS, (PAN, (0, 25, 80, 100)[k]))
put(p, 3, 20, -1, 0, (PAN, 30)); put(p, 3, 21, -1, 0, (PAN, 70)); put(p, 3, 23, NCUT)
for k, r in enumerate((0, 6, 12, 18)): put(p, 4, r, 60, PLUCK, ((LOW, 45), (HIGH, 70), (BAND, 60), (LOW, 80))[k], (PAN, 50))
put(p, 5, 2, 72, PLUCK, (CHANCE, 100)); put(p, 5, 5, 74, PLUCK, (CHANCE, 0)); put(p, 5, 8, 76, PLUCK, (CHANCE, 102)); put(p, 5, 11, 77, PLUCK, (CHANCE, 101)); put(p, 5, 14, 79, PLUCK, (CHANCE, 103)); put(p, 5, 17, 81, PLUCK, (CHANCE, 139))
put(p, 6, 3, 60, HAT, (ROLL, 2)); put(p, 6, 9, NCUT); put(p, 6, 20, 55, HAT, (ROLL, 3))      # still rolling when the pattern ends
put(p, 8, 23, 60, KICK, (BREAK, 1))
p = pat(5)
for r in range(0, 16, 4): put(p, 1, r, 60, KICK)
for t, n in ((4, 60), (5, 63), (6, 67)): put(p, t, 0, n - 5, PAD, (RVB, 95) if t == 5 else (0, 0)); put(p, t, 12, OFF)
put(p, 7, 4, 79, PLUCK, (DLY, 90)); put(p, 7, 8, 72, PLUCK, (DLY, 30), (RVB, 0)); put(p, 8, 19, -1, 0, (TEMPO, 4))
order = [int(A['only'])] if A['only'] != '0' else [1, 2, 3, 4, 1, 5]
m = bytearray(2064); m[0:2] = b'MT'; m[8:12] = bytes([18] * 4); m[16:16 + len(order)] = bytes(order); m[0x11A] = int(A['feedback']); d = A['delay']; struct.pack_into('<H', m, 0x11C, 333 if d[0] == 's' else int(d)); m[0x11E] = (64 | int(d[1:]) if d[0] == 's' else 0) | 128 * int(A['pingpong'])
struct.pack_into('<f', m, 0x1C0, float(A['tempo'])); struct.pack_into('<4f', m, 0x418, .5, .35, .1, .68)
m[0x4D0:0x4DE] = bytes([86, 80, 86, 92, 86, 86, 78, 86, 82, 90, 0, 0, 0, 84] if A['mixer'] == '1' else [86] * 10 + [0, 0, 0, 86]); m[0x4F9] = int(A['smooth']); m[0x4FC] = 1; struct.pack_into('<H', m, 0x5FE, int(A['tone']))
F = {'project.mt': bytes(m)}
for n, (tr, rows) in P.items(): F['patterns/pattern_%02d.mtp' % n] = b'KS\1\0' + bytes(4) + b'\5' * 4 + bytes(16) + b''.join(bytes([rows - 1]) + b''.join(bytes(s) for s in t) for t in tr) + bytes(4)
for n, (b, w) in enumerate(I):
    F['instruments/instrument_%02d.mti' % (n + 1)] = b; x = struct.pack('<%dh' % len(w), *w); F['samples/instr%02d.wav' % (n + 1)] = b'RIFF' + struct.pack('<I', 36 + len(x)) + b'WAVEfmt ' + struct.pack('<IHHIIHH', 16, 1, 1, R, 2 * R, 2, 16) + b'data' + struct.pack('<I', len(x)) + x
o = sys.argv[1]
if o.endswith('.zip'):
    with zipfile.ZipFile(o, 'w', zipfile.ZIP_DEFLATED) as z:
        for k, v in F.items(): z.writestr(zipfile.ZipInfo(os.path.basename(o)[:-4] + '/' + k, (2026, 12, 24, 0, 0, 0)), v, zipfile.ZIP_DEFLATED)
else:
    for k, v in F.items(): os.makedirs(os.path.dirname(o + '/' + k), exist_ok=True); open(o + '/' + k, 'wb').write(v)
