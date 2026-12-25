// Plays a Polyend Tracker project micro-step by micro-step, 48 to a step, the way the published firmware does
// (https://github.com/polyend/tracker-ce: mtSequencer.cpp play_microStep, play_memory*.cpp, filter_variable.cpp,
// mtAudioSequencer.cpp, mtAudioEngine.cpp modSeqPoints, effect_shortDelay.cpp).  At 44100 Hz, as raw floats:
//   ref_tN.f32      each track, dry, panned, stereo
//   ref_dry.f32     the tracks mixed, stereo
//   ref_reverb.f32  what the tracks send to the reverb, mono;  ref_delay.f32 what they send to the delay
//   ref_echo.f32    what comes out of the delay, stereo
// For projects with .mti and .wav.  Random effects and roll notes are not comparable; ref_random.txt lists the latter,
// ref_rows.txt where each step begins, with its pattern and step.
// It shares no code with the converter.  usage: poly_sim folder out_dir  ; build: g++ -O2 -I<tracker-ce>/core/AudioEngine/ConstantValues
#include "ampLogarythmicValues.h"
#include <cmath>
#include <cstdio>
#include <cstdlib>
#include <cstring>
#include <fstream>
#include <iterator>
#include <string>
#include <vector>
#include <memory>
#include <algorithm>
using namespace std; typedef vector<unsigned char> B;
static B load(const string& p) { ifstream f(p, ios::binary); return B(istreambuf_iterator<char>(f), {}); }
template <class T> static T rd(const B& b, size_t o) { T v; memcpy(&v, &b[o], sizeof v); return v; }
static int rescale(int v, float a, float b, float c, float d) { if (!v) return 0; float db = a + (v - 1.f) * (b - a) / 99.f, r = 1 + (db - c) * 99.f / (d - c); if (r > 0) r += .5f; return (int)min(100.f, max(1.f, r)); }
struct Ins { bool ok = false; B b; vector<short> s; int bits = 16, mode, vol, fine, tune, resample, od, ftype, fon, pan; float cut, res; } ins[48];
struct Step { signed char note; unsigned char in; unsigned char t[2], v[2]; };
static float notes(int n) { return powf(2.f, (n - 60) / 12.f); }
static bool smooth = true;      // the project's anti-aliasing: linear interpolation
static float lfoRate[] = {128,96,64,48,32,24,16,12,8,6,4,3,2,1.5,1,.75,.5,.375,.333333,.25,.1875,.166667,.125,.083333,.0625,.041667,.03125,.020833,.015625};
static float lfoRateAmp[] = {24,16,12,8,6,4,3,2,1.5,1,.75,.5,.375,.333333,.25,.1875,.166667,.125,.083333,.0625,.041667,.03125,.020833,.015625};
static double shape(int sh, double p) { p -= floor(p); return sh == 2 ? 1 - fabs(2 * p - 1) : sh == 1 ? p : sh == 0 ? 1 - p : p < .5; }
struct Voice {
  float res = 0;      // stays what the last instrument with a filter made it
  int at = 0; double volStart = 0, cutT = 0, cutE = 0, cutR = 0;       // at: the pattern's step when the note came, or an LFO effect
  int in = -1, note = 0, last = -1; double pos = 0; bool playing = false; int ctrl[2] = {0, 0}, val[2] = {0, 0}; double env = 0; int phase = 0; double relInc = 0, envT = 0;
  double glide = 0, glideT = 0, glideFrom = 0; double lfoStart = 0; double was = 0, low = 0, band = 0; vector<short>* d = nullptr; int l1, l2, start, end, tune = 0, mode = 0; bool rev = false, back = false; double base;
  double mult = 1, slideInc = 0; int slideLeft = 0; int fade = 0; shared_ptr<Voice> old;       // a note that comes while another sounds waits 1 ms, until that has faded; here it fades under it
  // Envelope generators as LFOs (mtEnvelopeGenerator.cpp, calcSyncSeq): they run with the song, shifted by the step of the note, and swing both ways.
  double lfo(int e, int fx, double step) { Ins& x = ins[in]; int o = 92 + 20 * e, l = 212 + 8 * e, k = get(fx) >= 0 ? get(fx) : x.b[o + 19] && x.b[o + 18] == 1 ? x.b[l + 1] : -1; if (k < 0) return 0; double a = rd<float>(x.b, l + 4); return a * (2 * shape(x.b[l], (step + at) / lfoRate[min(k, 28)]) - 1); }
  // The volume's (effect_envelope.cpp): from the note on, from silence to full.  -1: none.
  int volLfo() { Ins& x = ins[in]; return get(23) >= 0 ? get(23) : x.b[92 + 19] && x.b[92 + 18] == 1 ? x.b[212 + 1] : -1; }
  void slot(int n, int t, int v) { if (t == 0 || t == 15) { ctrl[n] = 0; return; } ctrl[n] = t; val[n] = v; }
  int get(int t) { return ctrl[0] == t ? val[0] : ctrl[1] == t ? val[1] : -1; }
  void slide(int v, double ms) { slideLeft = v ? (int)(ms * 44.117) : 0; if (v) slideInc = mult * (powf(2.f, v / 192.f) - 1) / slideLeft; }
  bool points(Ins& x, int n) {      // false: the note doesn't play
    auto S = [&](int p) { return (int)((float)p * ((float)n / 65535)); }; int s = rd<unsigned short>(x.b, 78), a = rd<unsigned short>(x.b, 80), b = rd<unsigned short>(x.b, 82), e = rd<unsigned short>(x.b, 84); int fp = get(22);
    if (fp >= 0) { s = min(fp, 100) * 65535 / 100;
      if (x.mode) { int size = b - a; if (e > b) { if (s > a) { if (s + 1 + size > e) { b = e - 1; a = b - size; s = a > 0 ? a - 1 : 0; } else { a = s + 1; b = a + size; } } } else if (s > a) { s = a > 0 ? a - 1 : 0; e = b < 65535 ? b + 1 : 65535; } } }
    if (s >= e) return false; if (x.mode && (s > a || s > b || a > b || a > e || b > e)) return false;
    start = S(s); end = S(e) - start; l1 = S(a) - start; l2 = S(b) - start; if (x.mode && l2 >= end) l2 = end - 1; return start < n;
  }
  void on(int i, int nt, const int* t, const int* v, double step, double stepMs, int patStep) {
    fade = playing ? 44 : 0; old = nullptr; if (fade) old = make_shared<Voice>(*this); at = patStep; volStart = step; in = i; Ins& x = ins[i]; bool had = d != nullptr; slot(1, t[1], v[1]); slot(0, t[0], v[0]); mode = x.mode;
    if (x.fon) res = x.res;
    int n = x.s.size(); d = &x.s; phase = 1; envT = 0; cutT = 0; start = 0; l1 = l2 = 0; lfoStart = step; back = false; mult = 1; slideLeft = 0; rev = get(26) == 1;
    int slices = x.b[376], forced = slices ? get(25) >= 0 ? get(25) % slices : -1 : -1, sl = forced >= 0 ? forced : mode == 5 ? max(0, min(slices - 1, nt - 24)) : x.b[377];
    if (mode == 5) nt = 60;
    last = note; note = nt; tune = (get(40) >= 0 ? get(40) - 24 : x.tune) + x.resample; if (note + tune > 119) tune = 119 - note; if (note + tune < 0) tune = -note;
    playing = true; base = 1; auto S = [&](int p) { return (int)((float)p * ((float)n / 65535)); };
    if (mode <= 3) playing = points(x, n);
    if (mode == 4 || mode == 5) { auto at = [&](int k) { return rd<unsigned short>(x.b, 280 + 2 * k); }; int a = slices ? at(sl) : 0, b = !x.b[279] && slices > 1 && sl != slices - 1 ? at(sl + 1) : 65535; start = S(a); end = S(b) - start; }
    if (mode == 6) { int w = rd<unsigned short>(x.b, 64), num = n / w, k = rd<unsigned>(x.b, 88); if (get(22) >= 0) k = min(num - 1, get(22) * num / 100); start = min(w * k, n - n % w - w); l1 = 0; l2 = w; base = 440 * pow(2, 3 / 12.) / (44100. / w); }
    if (mode == 7) { int gl = rd<unsigned short>(x.b, 378), gp = get(22) >= 0 ? get(22) * 65535 / 100 : rd<unsigned short>(x.b, 380), raw = (unsigned)gl * 65535u / n; raw = max(raw, 4); int s = gp - raw / 2, e = gp + raw / 2; if (s < 0) { e -= s; s = 0; } if (e > 65535) { s -= e - 65535; e = 65535; if (s < 0) s = 0; }
      start = S(s); l1 = S(s + 1) - start; l2 = S(e - 1) - start; }
    pos = rev && mode <= 5 ? end - 1 : 0;
    int g = get(19); glide = g < 0 ? rd<unsigned short>(x.b, 274) : g > 50 ? 1000 + (g - 50) * 14000 / 50 : g * 1000 / 50; glideT = 0; glideFrom = had && last >= 0 ? notes(max(0, min(119, last + tune))) : -1;
    for (int j = 1; j >= 0; j--) if (t[j] == 41 || t[j] == 42) { if (j == 1 && t[0] == 19) continue; if (glide > 0 && glideFrom > 0) { mult = glideFrom / notes(note + tune); } glide = 0; mult = mult; slide(t[j] == 41 ? v[j] : -v[j], stepMs); }
  }
  void off(int k) { if (!playing) return; Ins& x = ins[in]; double ms = k == -2 ? 300 : rd<unsigned short>(x.b, 92 + 16); if (k == -3 || !x.b[92 + 19] || volLfo() >= 0) { playing = false; return; } phase = 2; relInc = env / (ms * 44.1); }
  void move(double p) {
    if (mode == 0 || mode == 4 || mode == 5) { pos += rev ? -p : p; if (rev ? pos <= 0 : pos >= end) playing = false; return; }
    int mode = this->mode; if (mode == 7 && ins[in].b[383] == 1) { pos -= p; while (pos <= l1) pos += max(1, l2 - l1); return; } if (mode == 7 && ins[in].b[383] == 2) mode = 3;
    if (mode >= 6) { pos += p; while (pos >= l2) pos -= l2 - l1; return; }
    bool down = rev != back; pos += down ? -p : p; int L = max(1, l2 - l1); auto keep = [&](double q) { while (q < l1) q += L; while (q > l2) q -= L; return q; };
    if (mode == 1) { if (down) { if (pos <= l1) pos = keep(l2 - (l1 - pos)); } else if (pos >= l2) pos = keep(l1 + pos - l2); }
    if (mode == 2) { if (!back) { if (!rev && pos >= l2) { pos = keep(l2 - 1 - (pos - l2)); back = true; } if (rev && pos <= l1) { pos = keep(l1 + 1 + l1 - pos); back = true; } } else if (down) { if (pos <= l1) pos = keep(l2 - (l1 - pos)); } else if (pos >= l2) pos = keep(l1 + pos - l2); }
    if (mode == 3) { if (down && pos <= l1) { pos = keep(l1 + 1 + l1 - pos); back = !back; } else if (!down && pos >= l2) { pos = keep(l2 - 1 - (pos - l2)); back = !back; } }
  }
  float source(double step) {      // the sample at its pitch, with its envelope
    float s = 0; Ins& x = ins[max(in, 0)];
    if (playing) {
      double mod = lfo(5, 33, step);
      int m = get(34), ft = m >= 0 ? -100 + m * 200 / 198 : x.fine; if (m >= 0 && (m * 200) % 198 && m * 200 / 198.0 < 100) ft = (int)(-100 + m * 200 / 198.0); { int f = ft + (int)(mod * 100); ft = f < -100 ? -100 : f >= 100 ? 100 : f; }
      int k = note + tune; double p = notes(k); if (glide > 0 && glideFrom > 0 && glideT < glide) { p = glideFrom + (p - glideFrom) * glideT / glide; glideT += 1 / 44.1; }
      if (slideLeft > 0) { mult += slideInc; slideLeft--; } p *= mult;
      p += abs(ft) * (notes(k + (ft >= 0 ? 1 : -1)) - notes(k)) / 100; p *= base;
      int i = (int)floor(pos); const short* q = d->data() + start; int n = d->size() - start; double fr = pos - i; double a = i >= 0 && i < n ? q[i] : 0, b = i + 1 < n ? q[i + 1] : a; s = smooth ? a + (b - a) * fr : a;
      if (mode == 7 && x.b[382]) { double q = min(1., max(0., (i - l1) / (double)max(1, l2 - l1))); s *= x.b[382] == 1 ? 1 - fabs(2 * q - 1) : sin(M_PI * q); }      // the grain's shape
      move(p);
      double A = rd<unsigned short>(x.b, 98), H = rd<unsigned short>(x.b, 100), D = rd<unsigned short>(x.b, 102), Su = rd<float>(x.b, 104);
      if (phase == 1) { envT += 1 / 44.1; int vl = volLfo(); env = vl >= 0 ? shape(x.b[212], (step - volStart) / lfoRateAmp[min(vl, 23)]) : !x.b[92 + 19] ? 1 : envT < A ? envT / A : envT < A + H ? 1 : envT < A + H + D ? 1 + (Su - 1) * (envT - A - H) / D : Su; } else { env -= relInc; if (env <= 0) { env = 0; playing = false; } }
      s *= env;
    }
    return s;
  }
  float next(double step) {
    float s = source(step); Ins& x = ins[max(in, 0)]; if (fade > 0) { s += old->source(step) * fade / 44; if (--fade == 0) old = nullptr; }
    if (in >= 0) { int bits = get(39) >= 0 ? max(4, min(16, get(39))) : x.bits; if (bits < 16) s = (short)((short)max(-32768.f, min(32767.f, s)) & ~((1 << (16 - bits)) - 1)); }
    if (in >= 0) {
      if (x.od) { double v = s * (x.od * 8 + 128) / 256, a = fabs(v), y = a > 16383 ? 32767 : a > 8191 ? (4 * 32767. - (2 * 32767. - 4 * a) * (2 * 32767. - 4 * a) / 32768) / 4 : 3 * a; s = v < 0 ? -y : y; }
      int ft = x.ftype, fon = x.fon; float cut = x.cut; for (int j = 1; j >= 0; j--) if (ctrl[j] >= 27 && ctrl[j] <= 29) { ft = ctrl[j] - 27; fon = 1; cut = val[j] / 100.f; }
      if (x.fon && x.b[92 + 59] && !x.b[92 + 58] && get(35) < 0) {      // its envelope, on top of the cutoff
        double A = rd<unsigned short>(x.b, 92 + 40 + 6), H = rd<unsigned short>(x.b, 92 + 40 + 8), D = rd<unsigned short>(x.b, 92 + 40 + 10), Su = rd<float>(x.b, 92 + 40 + 12), Re = rd<unsigned short>(x.b, 92 + 40 + 16), P = rd<unsigned short>(x.b, 92 + 40 + 4);
        if (phase == 1) { cutT += 1 / 44.1; double q = cutT - P; cutE = q < 0 ? 0 : q < A ? q / A : q < A + H ? 1 : q < A + H + D ? 1 + (Su - 1) * (q - A - H) / D : Su; cutR = 0; } else { cutR += 1 / 44.1; }
        double e = phase == 1 ? cutE : cutR < Re ? cutE * (1 - cutR / Re) : 0; cut = max(0., min(1., cut + rd<float>(x.b, 92 + 40) * e)); }
      else if (x.fon) cut = max(0., min(1., cut + lfo(2, 35, step)));
      if (fon) { double fr = min(17640., 20 * pow(2, (int)(cut * 477) / 50.)), f = 2 * sin(fr * M_PI / 88200), dm = 1 / max(.7f, min(5.f, res + .7f)); double lo, bd, hi, v = s;
        low += f * band; hi = (v + was) / 2 - low - dm * band; was = v; band += f * hi; lo = low; bd = band; double h1 = hi; low += f * band; hi = v - low - dm * band; band += f * hi; s = (ft == 0 ? low + lo : ft == 1 ? hi + h1 : band + bd) / 2; }
      else was = low = band = 0;
      int vo = get(18); s *= ampLogValues[vo >= 0 ? vo : x.vol]; if (volLfo() >= 0) s *= rd<float>(x.b, 212 + 4);
    }
    return s / 32768;
  }
};
// effect_shortDelay.cpp: a delay with a low-pass on what comes out, which is also what goes round
struct Echo {
  vector<short> l = vector<short>(262144), r = l; unsigned h = 0; int D, fb, a0, b1, il = 0, ir = 0, ol = 0, orr = 0; bool pp;
  Echo(int d, float f, int hz, bool ping) : D(d), fb((int)(255 * f)), pp(ping) { float q = 2 * M_PI * hz / 44100.f, y = cosf(q) / (1 + sinf(q)); a0 = (int)(1023 * ((1 - y) / 2)); b1 = (int)(1023 * -y); }
  static int sat(int v) { v = (v + (v < 0 ? 255 : 0)) >> 8; return max(-32768, min(32767, v)); }
  void go(float x, float* o) { int in = (int)max(-32768.f, min(32767.f, x * 32768)); unsigned d = (h - D) & 262143; int dl = l[d], dr = r[d];
    int fl = (a0 * dl + a0 * il - b1 * ol) / 1024, fr = (a0 * dr + a0 * ir - b1 * orr) / 1024; il = dl; ir = dr; ol = fl; orr = fr; unsigned w = h++ & 262143;
    l[w] = sat(in * 256 + (pp ? fr : fl) * fb); r[w] = pp ? sat(fl * fb) : l[w]; o[1] = fl / 32768.f; o[0] = (pp ? fr : fl) / 32768.f; }      // its left line goes to the right
};
static int rolls[] = {0, 48, 24, 16, 12, 8, 6, 4, 3};
int main(int c, char** a) {
  string P = a[1]; B p = load(P + "/project.mt"); char f[600];
  for (int i = 0; i < 48; i++) { snprintf(f, 600, "%s/instruments/instrument_%02d.mti", P.c_str(), i + 1); B b = load(f); if (b.size() < 388) continue; Ins& x = ins[i]; x.ok = true; x.b = b; snprintf(f, 600, "%s/samples/instr%02d.wav", P.c_str(), i + 1); B w = load(f); size_t o = 12; while (memcmp(&w[o], "data", 4)) o += 8 + rd<unsigned>(w, o + 4); int n = rd<unsigned>(w, o + 4) / 2; x.s.resize(n); memcpy(x.s.data(), &w[o + 8], n * 2);
    x.mode = b[76]; x.vol = b[272]; if (b[8] == 1 && x.mode > 4) x.mode++; if (b[8] <= 4) x.vol = rescale(x.vol, -19.8, 0, -24, 24); if (b[8] <= 3) x.b[384] = 0; if (b[8] <= 2) x.b[92 + 119] = 0; if (b[8] <= 8) x.vol = rescale(x.vol, -24, 24, -12, 12); x.fine = (signed char)b[271]; x.tune = (signed char)b[270]; x.resample = b[8] > 7 ? (signed char)b[387] : 0; x.ftype = b[268]; x.fon = b[269]; x.cut = rd<float>(b, 260); x.res = rd<float>(b, 264); x.od = b[8] > 5 ? b[385] : 0; x.bits = b[8] > 6 ? max(4, min(16, (int)b[386])) : 16; x.pan = rd<short>(b, 276); }
  float tempo = rd<float>(p, 0x1c0), base = tempo; int swing = 50; bool swinging = false, late = false; Voice v[8]; Step sent[8] = {}; struct { bool open = false, roll = false; int timer = 0, slot = 0, val = 0, len = 0, start = -1; bool force = false; int wait = -1; Step moved; bool fired = true; } R[8]; int pass = 0;
  auto mix = [&](int o) { int x = p[o]; if (p[8] <= 6) x = rescale(x, -19.8, 0, -36, 6); if (p[8] <= 11) x = rescale(x, -36, 6, -18, 3); return mixAmpLogValues[min(x, 100)]; };
  bool mixer = p[8] >= 5 && p.size() >= 0x4de; float gt[8], gr = 1, gd = 1, dry = 1; for (int t = 0; t < 8; t++) gt[t] = mixer ? mix(0x4d0 + t) : 1; if (mixer) { gr = p[0x4da] ? 0 : mix(0x4d8); gd = p[0x4db] ? 0 : mix(0x4d9); dry = p[0x4dc] ? 0 : mix(0x4dd); }
  smooth = p[8] < 10 || p.size() <= 0x4f9 || p[0x4f9];
  FILE* out[8]; for (int t = 0; t < 8; t++) { snprintf(f, 600, "%s/ref_t%d.f32", a[2], t + 1); out[t] = fopen(f, "wb"); }
  FILE* bus[4]; const char* bn[] = {"reverb", "delay", "dry", "echo"}; for (int k = 0; k < 4; k++) { snprintf(f, 600, "%s/ref_%s.f32", a[2], bn[k]); bus[k] = fopen(f, "wb"); }
  const float sync[] = {8, 6, 4, 3, 2, 1.5, 1, .75, .5, .375, .333333, .25, .1875, .166667, .125, .083333, .0625, .041667, .03125}; int dp = p[0x11e]; float ms = rd<unsigned short>(p, 0x11c); if (dp & 64) ms = 1000 / (tempo / 15) * sync[min(18, dp & 63)]; ms = min(ms, 3500.f);
  int hz = p[8] >= 14 && p.size() >= 0x600 ? rd<unsigned short>(p, 0x5fe) : 20000; if (hz < 100 || hz > 20000) hz = 20000; Echo echo((int)(ms * 44.1f), min(.99f, p[0x11a] / 100.f), hz, dp & 128);
  auto send = [&](Voice& z, int k) { if (z.in < 0) return 0.f; int e = z.get(k ? 30 : 32), n = e >= 0 ? e : ins[z.in].b[k ? 278 : 384]; return sendsAmpLogValues[min(n, 100)]; };
  snprintf(f, 600, "%s/ref_rows.txt", a[2]); FILE* rw = fopen(f, "w"); snprintf(f, 600, "%s/ref_random.txt", a[2]); FILE* ra = fopen(f, "w"); double now = 0; long done = 0; int gstep = 0; bool stop = false;
  for (int o = 0; o < 255 && p[16 + o] && !stop; o++, pass++) {
    // cancelFxes and switchRamPatternsNow: a pattern's tempo and rolls end with it
    if (o) { tempo = base; for (auto& q : R) q.roll = false; if (p[16 + o] != p[15 + o]) pass = 0; }
    snprintf(f, 600, "%s/patterns/pattern_%02d.mtp", P.c_str(), p[16 + o]); B b = load(f); if (b.empty()) { b.assign(28 + 8 * 769 + 4, 0); b[8] = 5; for (int t = 0; t < 8; t++) { b[28 + t * 769] = 63; for (int q = 0; q < 128; q++) b[29 + t * 769 + 6 * q] = 255; } } int len = b[28] + 1; bool brk = false;
    auto at = [&](int t, int r) { Step s; memcpy(&s, &b[29 + t * 769 + 6 * r], 6); s.t[0] = b[29 + t * 769 + 6 * r + 2]; s.v[0] = b[29 + t * 769 + 6 * r + 3]; s.t[1] = b[29 + t * 769 + 6 * r + 4]; s.v[1] = b[29 + t * 769 + 6 * r + 5]; for (int j = 0; j < 2; j++) if (s.t[j] == 18 && s.in < 48 && b[8] <= 3) { if (b[8] <= 1) s.v[j] = rescale(s.v[j], -19.8, 0, -24, 24); s.v[j] = rescale(s.v[j], -24, 24, -12, 12); } if (b[8] < 3 && s.note >= 0 && s.in < 48 && ins[s.in].ok && ins[s.in].mode == 5) s.note = max(0, min(120, s.note + 24 - ((p[8] <= 9 ? 24 : p[0x117]) + 12))); return s; };
    for (int r = 0; r < len && !stop && !brk; r++, gstep++, late = !late) { fprintf(rw, "%ld %d %d\n", (long)now, p[16 + o], r + 1);
      for (int u = 1; u <= 48; u++) {
        for (int t = 0; t < 8; t++) { auto& q = R[t]; Step s = at(t, r); q.force = false; if (q.open) q.timer++; if (q.wait > 0) q.wait--;
          auto stepMs = [&]() { return 15000. / tempo; };
          auto velo = [&](int in) { int mx = q.start < 0 ? ins[in].vol : q.start; float pr = min(1.f, (float)q.timer / (q.len * 48)); int k = q.val / 9; return k == 2 ? (int)(mx * pr) : (int)(mx * (1 - pr)); };
          auto length = [&]() { int n = 1; for (int z = r + 1; z < len && at(t, z).note == -1; z++) n++; return n; };
          auto play = [&](Step& z) { if (z.in >= 48 || !ins[z.in].ok) { v[t].off(-4); return; } int tt[2] = {z.t[0], z.t[1]}, vv[2] = {z.v[0], z.v[1]}; v[t].on(z.in, z.note, tt, vv, gstep + (u - 1) / 48., stepMs(), r); };
          bool start = false, cancel = false;
          if (u == 1) { bool one = false, asked = false;
            for (int j = 1; j >= 0; j--) if (s.t[j] == 4) { one = true; if (!asked) { asked = true; int x = s.v[j]; if (x <= 100) q.fired = x == 100; else if (x == 101) ; else if (x == 102) { cancel = q.fired; continue; } else { int z = x - 103; bool sk = z >= 36; if (sk) z -= 36; int n = 1 + z / 6, m = 1 + z % 6; q.fired = sk ? pass % (n + m) >= n : pass % (n + m) < n; } cancel = !q.fired; } }
            for (int j = 1; j >= 0 && !cancel; j--) { int fx = s.t[j], x = s.v[j]; if (fx == 15) { if (x <= 4) stop = true; else tempo = min(400, max(8, x * 2)); one = true; } if (fx == 17) { swinging = true; swing = min(75, max(25, x)); one = true; } if (fx == 13) { brk = true; one = true; } if (fx == 1) { one = true; q.roll = false; v[t].slot(j, 0, 0); } if (fx == 2) { one = true; q.wait = (x + 1) * 47 / 100 + 1; q.moved = s; }
              if (s.note == -1 && !one && fx) { if (fx == 3) { v[t].slot(j, 0, 0); q.timer = 1; if (rolls[x % 9]) { q.force = true; q.roll = true; q.slot = j; q.val = x; q.start = -1; q.len = length(); int vo = v[t].get(18); q.start = vo >= 0 ? vo : ins[sent[t].in].vol; } } else { v[t].slot(j, fx, x); if (fx == 33 || fx == 35) v[t].at = r; if (fx == 41 || fx == 42) { v[t].glide = 0; v[t].slide(fx == 41 ? x : -x, stepMs()); } } } }
            start = s.note != -1 && !cancel && q.wait <= 0; }
          if (q.wait == 0) { q.wait = -1; s = q.moved; start = s.note != -1; }
          if (start) {
            if (s.note >= 0) { q.roll = false; for (int j = 1; j >= 0; j--) if (s.t[j] == 3 && rolls[s.v[j] % 9]) { q.roll = true; q.slot = j; q.val = s.v[j]; q.len = length(); q.start = s.t[!j] == 18 ? s.v[!j] : -1; }
              q.open = true; q.timer = 0; if (q.roll) { int k = q.val / 9; if (k == 5) { s.note = max(0, min(127, s.note + rand() % 25 - 12)); fprintf(ra, "%d %d\n", t, gstep); } s.t[q.slot] = 0; if (k == 1 || k == 2) { s.t[q.slot] = 18; s.v[q.slot] = velo(s.in); } } play(s); sent[t] = s; }
            else if (s.note < -1) { v[t].off(s.note); q.open = q.roll = false; } }
          if (q.open && q.roll && !(start && s.note >= 0)) { int m = rolls[q.val % 9]; if (q.timer % m == 1 && (q.timer != 1 || q.force)) { Step z = sent[t]; int k = q.val / 9; if (k == 4) z.note = min(127, z.note + 1); if (k == 3) z.note = max(0, z.note - 1); if (k == 5) z.note = max(0, min(127, z.note + rand() % 25 - 12)); if (k == 1 || k == 2) { z.t[q.slot] = 18; z.v[q.slot] = velo(z.in); } play(z); sent[t] = z; } }
        }
        double nx = now + 15. / tempo * 44100 / 48 * (swinging ? late ? 150 - swing : swing + 50 : 100) / 100; long n = (long)nx - done; for (long i = 0; i < n; i++) { double st = gstep + (u - 1 + (double)i / n) / 48; float w[2] = {0, 0}, m[2] = {0, 0}, e[2]; for (int t = 0; t < 8; t++) { float y = v[t].next(st) * gt[t]; for (int k = 0; k < 2; k++) w[k] += y * send(v[t], k) * (k ? gd : gr); y *= dry; int pn = v[t].in < 0 ? 50 : v[t].get(31) >= 0 ? v[t].get(31) : ins[v[t].in].pan; float z[2] = {y * (pn > 50 ? (100 - pn) / 50.f : 1), y * (pn < 50 ? pn / 50.f : 1)}; fwrite(z, 4, 2, out[t]); m[0] += z[0]; m[1] += z[1]; }
          for (int k = 0; k < 2; k++) fwrite(&w[k], 4, 1, bus[k]); fwrite(m, 4, 2, bus[2]); echo.go(w[1], e); fwrite(e, 4, 2, bus[3]); } done += n; now = nx;
      } } }
  fprintf(rw, "%ld 0 0\n", (long)now); return 0;
}
