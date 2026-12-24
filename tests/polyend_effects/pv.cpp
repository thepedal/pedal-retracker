// The Tracker's own reverb (reverb.h of tracker-ce) as a program: pv size damp predelay diffusion in.f32(mono) out.f32(stereo), 44100 Hz
#include <cmath>
#include <cstdio>
#include <cstdlib>
#include <cstring>
#include <algorithm>
#include <vector>
#include <cinttypes>
#include <cstddef>
#define __asm(...) result = x > 32767 ? 32767 : x < -32768 ? -32768 : x
#include "reverb.h"
#undef __asm
static uint16_t b1[16384], b2[16384];
int main(int c, char** a) { // size damp predelay diffusion in.f32(mono) out.f32(stereo)
  static Reverb r; r.Init(b1, b2); r.SetInputGain(.1f); r.SetAmount(.8f); r.Reset(); r.SetTime(atof(a[1])); r.SetLP(1.f - atof(a[2])); r.SetPredelayLength(atof(a[3])); r.SetDiffusion(atof(a[4]));
  FILE* f = fopen(a[5], "rb"); FILE* o = fopen(a[6], "wb"); float x[128]; size_t n;
  while ((n = fread(x, 4, 128, f)) > 0) { int16_t l[128] = {}, q[128]; for (size_t i = 0; i < n; i++) l[i] = (int16_t)std::max(-32768.f, std::min(32767.f, x[i] * 32768)); memcpy(q, l, 256); r.Process(l, q, 128); for (size_t i = 0; i < n; i++) { float y[2] = {l[i] / 32768.f, q[i] / 32768.f}; fwrite(y, 4, 2, o); } }
}
