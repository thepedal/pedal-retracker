"""Finds the Pedal Hallverb settings for a grid of the Tracker's reverb settings; writes table.txt = Core/PedalHallverb.fit.txt.
140 settings, about 7 s each.  fit.py one: only size .5 damping .5 diffusion .68"""
import sys; from meas import *
SZ=[0,.25,.5,.7,.85,.95,.99]; DM=[0,.25,.5,.75,.95]; DF=[0,.35,.68,1]
B=dict(Dry_Level=0,Early_Mix=0,Low_Cut=0,Width=100,Mod_Rate=17,Mod_Depth=100,Size=42,Pre_Delay=0,Bass_Mult=10,Crossover=60)
F=np.array([np.sqrt(a*b) for a,b in BANDS]); KM=42/100*1.72; TL=32385/29761
def ktail(diff):
    g=.7*(.5+.5*diff/100); return KM*np.log(1/.7)/np.log(1/g)
def shelf(dec,damp,fr):
    m=1-damp*.008; G=np.clip(dec**(2/m-1)/dec,.03,8); hz=1000*12**(fr/100); A=np.sqrt(G); w=2*np.pi*min(hz,SR*.45)/SR; cs=np.cos(w); sa=2*np.sqrt(A)*np.sin(w)*.5*np.sqrt(2); a0=(A+1)-(A-1)*cs+sa
    b=np.array([A*((A+1)+(A-1)*cs+sa),-2*A*((A-1)+(A+1)*cs),A*((A+1)+(A-1)*cs-sa)])/a0; a=np.array([1,2*((A-1)-(A+1)*cs)/a0,((A+1)-(A-1)*cs-sa)/a0]); z=np.exp(-2j*np.pi*F/SR); return abs((b[0]+b[1]*z+b[2]*z*z)/(a[0]+a[1]*z+a[2]*z*z))
def rt(decay,damp,fr,diff):
    g=decay/100*.95; l=2*np.log(g); h=np.log(shelf(g,damp,fr)); return np.hypot(3*TL*.42/(-4*np.log10(g))*l/(l+h),ktail(diff))
def lp2(v):
    hz=min(1000*20**(v/100),SR*.45); w=2*np.pi*hz/SR; cs=np.cos(w); al=np.sin(w)*.70710678; a0=1+al; z=np.exp(-2j*np.pi*F/SR); return np.zeros(len(F)) if v>=100 else 20*np.log10(abs(((1-cs)/2+(1-cs)*z+(1-cs)/2*z*z)/a0/(1-2*cs/a0*z+(1-al)/a0*z*z)))
rows=[]; only=len(sys.argv)>1
for s in SZ:
  for d in DM:
    for q in DF:
      if only and (s,d,q)!=(.5,.5,.68): continue
      R,E=bands(pv(s,d,0,q),.021); diff=min(100,round(q/.7*100)); W=np.clip(10**((E-E.max())/20),.05,1); W[0]*=.5
      R=np.clip(R,.2,18); corr=1.0; best=None
      for it in range(3):
        T=R*corr; bs=None
        mid=np.average(T[1:4],weights=[1,2,1])
        for dec in range(5,101):
          if abs(rt(dec,0,72,diff)[2]/max(mid,.1)-1)>.25 and dec not in(5,100): continue
          for dm in range(0,101,5):
            for fr in range(0,101,10):
              c=(W*np.log(rt(dec,dm,fr,diff)/T)**2).sum()
              if bs is None or c<bs[0]: bs=(c,dec,dm,fr)
        c,dec,dm,fr=bs
        r,e=bands(hv(**{**B,'Decay':dec,'Damping':dm,'Damp_Freq':fr,'Diffusion':diff,'Wet_Level':100,'Wet_High_Cut':100}))
        k=np.exp(np.average(np.log(R[1:5]/r[1:5]),weights=W[1:5])); err=abs(np.log(k))
        if best is None or err<best[0]: best=(err,dec,dm,fr,r,e)
        if err<.03: break
        corr*=k
      err,dec,dm,fr,r,e=best; bh=None
      for hc in range(0,101):
        x=E-e-lp2(hc); g=np.average(x[1:],weights=W[1:]); c=(W[1:]*(x[1:]-g)**2).sum()
        if bh is None or c<bh[0]: bh=(c,hc,g)
      c,hc,g=bh; dev=E-e-lp2(hc)-g; rows.append((s,d,q,dec,dm,fr,hc,g)); print('%.2f %.2f %.2f -> dec %3d damp %3d at %3d highcut %3d gain %+5.1f dB | RT mid %.2f vs %.2f  hi %.2f vs %.2f | tilt dev'%(s,d,q,dec,dm,fr,hc,g,R[2],r[2],R[4],r[4]),np.round(dev,1),flush=True)
if not only: open('table.txt','w').write('\n'.join('%g|%g|%g|%d|%d|%d|%d|%.1f'%r for r in rows)+'\n')
