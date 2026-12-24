"""Compares a converted Polyend song with poly_sim, track by track and row by row.
usage: poly_cmp.py host_dir sim_dir project_folder   (host run with TRACKS=1 LASTFIX=1 at 44100 Hz, --layout track --effects off)"""
import sys, numpy as np
H, S, P = sys.argv[1:4]; VERB = '-v' in sys.argv
hr = np.loadtxt(H + '/rows.txt', int); sr = np.loadtxt(S + '/ref_rows.txt', int); names = [tuple(x) for x in sr[:-1, 1:]]; sr = sr[:, 0]; assert len(sr) == len(hr), (len(sr), len(hr))
rnd = set(tuple(map(int, l.split())) for l in open(S + '/ref_random.txt'))
ref = [np.fromfile(S + '/ref_t%d.f32' % (t + 1), np.float32).reshape(-1, 2) for t in range(8)]
busy = [t for t in range(8) if np.abs(ref[t]).max() > 0]
got = {t: np.fromfile(H + '/Tracker_t%02d.trk' % (i + 1), np.float32).reshape(-1, 2) for i, t in enumerate(busy)}
gain = None; res = []
def rms(x): return np.sqrt(np.mean(x * x) + 1e-20)
ratios = []
for ps in range(2):
    for t in busy:
        rand = False
        for i in range(len(names)):
            if (t, i) in rnd: rand = True
            elif rand: 
                b = open(P + '/patterns/pattern_%02d.mtp' % names[i][0], 'rb').read()[29 + t * 769 + 6 * (names[i][1] - 1)]
                if b != 255: rand = False
            if rand: continue
            n = min(hr[i + 1] - hr[i], sr[i + 1] - sr[i]); a = got[t][hr[i]:hr[i] + n]; b = ref[t][sr[i]:sr[i] + n]
            if len(a) < n or len(b) < n: continue
            side = [20 * np.log10((rms(a[:, k]) / (gain or 1) + 1e-5) / (rms(b[:, k]) + 1e-5)) for k in (0, 1)]; k = int(rms(b[:, 1]) > rms(b[:, 0])); a, b = a[:, k], b[:, k]; ra, rb = rms(a), rms(b)
            if ps == 0:
                if rb > 1e-3 and ra > 0: ratios.append(ra / rb)
                continue
            if rb < 2e-3 and ra / gain < 2e-3: continue
            w = np.hanning(n); A, B = np.abs(np.fft.rfft(a * w, 16384)), np.abs(np.fft.rfft(b * w, 16384))
            # pitch: the shift on a logarithmic axis that fits best
            f = np.geomspace(8, 6000, 6000); La, Lb = np.interp(f, np.arange(len(A)), A), np.interp(f, np.arange(len(B)), B); La = La - La.mean(); Lb = Lb - Lb.mean()
            per = 1200 * np.log2(f[1] / f[0]); m = 60; cc = [np.dot(La[m + k:len(La) - m + k], Lb[m:-m]) for k in range(-m, m + 1)]; k = int(np.argmax(cc)); sh = (k - m) * per
            cos = np.dot(A, B) / (np.linalg.norm(A) * np.linalg.norm(B) + 1e-20); res.append((t + 1, i, *names[i], max(side, key=abs), sh, cos, rb))
    if ps == 0: gain = np.median(ratios)
R = np.array(res); print('gain', gain, 'rows', len(R))
for t in sorted(set(R[:, 0])):
    x = R[R[:, 0] == t]; print('track %d: %5d rows  level error dB median %.2f, 95%% %.2f   pitch cents 95%% %.1f   spectrum median %.4f, worst 5%% %.4f' % (t, len(x), np.median(np.abs(x[:, 4])), np.percentile(np.abs(x[:, 4]), 95), np.percentile(np.abs(x[:, 5]), 95), np.median(x[:, 6]), np.percentile(x[:, 6], 5)))
if VERB:
    bad = R[(np.abs(R[:, 4]) > 1.5) | (R[:, 6] < 0.95)]; print(len(bad), 'rows to look at')
    for b in bad[np.argsort(-bad[:, 7])][:int(sys.argv[5]) if len(sys.argv) > 5 else 45]: print('track %d row %d pattern %d step %d  level %+.1f dB  pitch %+.0f  spectrum %.3f  loud %.3f' % tuple(b))
