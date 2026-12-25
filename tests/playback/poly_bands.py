"""How loud each band of a converted Polyend song is against poly_sim, track by track.  The Tracker works at 44100 Hz; run the host at 48000 to hear what ReBuzz makes of it there.
usage: poly_bands.py host_dir sim_dir [rate]   (host run with TRACKS=1 LASTFIX=1 SUB=0 EPP=1 at rate, --layout track --effects off; rate 48000 unless given)
In brackets: bands more than 50 dB below the track, as our level against the track."""
import sys, numpy as np
from math import gcd
from scipy.signal import resample_poly
H, S = sys.argv[1:3]; rate = int(sys.argv[3]) if len(sys.argv) > 3 else 48000; q = gcd(rate, 44100)
s = np.loadtxt(S + '/ref_rows.txt', int)[:, 0]; h = np.loadtxt(H + '/rows.txt', int) * 44100 / rate; n = min(len(s), len(h)) - 1
B = [(100, 2000), (2000, 4000), (4000, 8000), (8000, 12000), (12000, 16000), (16000, 20000)]
def power(x):
    k = len(x) // 1024 - 1; w = np.hanning(2048); o = np.zeros(1025)
    for a in range(0, k, 512): i = np.arange(a, min(k, a + 512))[:, None] * 1024 + np.arange(2048); o += (np.abs(np.fft.rfft(x[i] * w, axis=1)) ** 2).sum(0)
    f = np.fft.rfftfreq(2048, 1 / 44100); return np.array([o[(f >= a) & (f < b)].sum() for a, b in B]) + 1e-30, o.sum() + 1e-30
ref = [np.fromfile(S + '/ref_t%d.f32' % (t + 1), np.float32).reshape(-1, 2).astype(float).sum(1) for t in range(8)]; R = []
for i, t in enumerate([t for t in range(8) if np.abs(ref[t]).max() > 0]):
    x = resample_poly(np.fromfile(H + '/Tracker_t%02d.trk' % (i + 1), np.float32).reshape(-1, 2).astype(float).sum(1), 44100 // q, rate // q)
    R.append((t + 1, power(x[:int(h[n])])[0], *power(ref[t][:s[n]])))
dB = lambda a, b: 10 * np.log10(a / b); g = np.median([dB(a[0], b[0]) for _, a, b, _ in R]); print('dB against the Tracker, ' + ', '.join('%d-%d' % b for b in B) + ' Hz')
for t, a, b, all in R: print('track %d ' % t, ' '.join('%+6.2f' % (dB(a[k], b[k]) - g) if b[k] > all * 1e-5 else '(%5.0f)' % (dB(a[k], all) - g) for k in range(len(B))), '   level of the band', ' '.join('%4.0f' % dB(b[k], all) for k in range(len(B))))
print('all     ', ' '.join('%+6.2f' % (dB(sum(r[1][k] for r in R), sum(r[2][k] for r in R)) - g) for k in range(len(B))))
