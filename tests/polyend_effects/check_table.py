"""The table between its points: how far the Hallverb is from the Tracker's reverb there"""
from meas import *
T={}; 
for l in open(os.path.dirname(os.path.abspath(__file__))+'/../../Core/PedalHallverb.fit.txt'):
    a=list(map(float,l.split('|'))); T[tuple(a[:3])]=np.array(a[3:])
ax=[sorted({k[i] for k in T}) for i in range(3)]
def at(*p):
    s=0; S=[]
    for x,a in zip(p,ax):
        i=min(np.searchsorted(a,x,'right')-1,len(a)-2); t=(x-a[i])/(a[i+1]-a[i]); S.append(((a[i],1-t),(a[i+1],t)))
    for a in S[0]:
        for b in S[1]:
            for c in S[2]: s=s+a[1]*b[1]*c[1]*T[a[0],b[0],c[0]]
    return s
for p in [(.6,.4,.6),(.4,.6,.5),(.3,.1,.68),(.75,.3,.8),(.9,.5,.68),(.15,.4,.6),(.6,.85,.5),(.5,.5,.68),(.8,.2,.2),(.97,.6,.68)]:
    f=at(*p); lv=10**(f[4]/20); am=max(1,lv); r=np.round
    y=hv(**dict(Pre_Delay=0,Decay=r(f[0]),Damping=r(f[1]),Damp_Freq=r(f[2]),Wet_High_Cut=r(f[3]),Wet_Level=r(100*lv/am),Dry_Level=0,Diffusion=min(100,r(p[2]/.7*100)),Size=42,Mod_Rate=8,Mod_Depth=100,Low_Cut=0,Early_Mix=0,Width=100,Bass_Mult=10,Wet_Low_Cut=0))*am
    a=bands(y); b=bands(pv(p[0],p[1],0,p[2]),.021); print(p,'RT ratio',np.round(a[0]/np.maximum(b[0],.05),2),'level dB',np.round(a[1]-b[1],1))
