# After flow.py: plays each converted song on the real Pedal Tracker source (host/) and compares every channel, row by row, with OpenMPT.
import sys,os,glob,subprocess,numpy as np
from concurrent.futures import ThreadPoolExecutor
sys.path.insert(0,'.'); W=os.environ.get('WORK','work')+'/'; HOST=os.environ.get('HOST','host/bin/Release/net10.0/host.dll'); LIM=150*48000
def cells(p):
    b=open(p,'rb').read(); return b
def run(k):
    d=W+k; bm=glob.glob(d+'/*.bmxml')[0]; o=d+'/out'
    q=subprocess.run(['timeout','300','dotnet',HOST,bm,o,'48000'],capture_output=True,text=True)
    if q.returncode: return k+' HOST FAIL '+q.stderr[:300]
    rows=[l.split() for l in open(d+'/rows')][:-1]; ref=[l.split() for l in open(d+'/ref_rows.txt')]
    st=[int(x) for x in open(o+'/rows.txt')]
    pass
    # our row list has repeats (delays); map by time order: rows lists only non repeats, so rebuild via seconds
    import re
    t=[float(r[3]) for r in rows]; 
    allrows=[]; L=[]; 
    n=min(len(rows),len(ref)); out=[]; tot=[0,0]; worst=[]
    # index of each non-repeat row in our sequence
    idx=[]; i=0
    reps=open(d+'/reps').read().split(); idx=[int(x) for x in reps]
    ch=1
    while os.path.exists(d+f'/ref_{ch}.f32'):
        G=glob.glob(o+f'/Ch{ch:02d}_*.f32')
        if not G: ch+=1; continue        # a channel without notes has no machine
        a=np.fromfile(G[0],'<f4').reshape(-1,2).sum(1).astype(float); r=np.fromfile(d+f'/ref_{ch}.f32','<f4').astype(float)
        res=[]
        for j in range(n-1):
            s0,s1=st[idx[j]],st[idx[j+1]]; r0,r1=int(ref[j][3]),int(ref[j+1][3])
            if r1>LIM or r1>len(r): break
            m=min(s1-s0,r1-r0); 
            if m<200: continue
            x=a[s0:s0+m]; ex=np.sqrt((x**2).mean())
            best=(0,0,0); lo=max(0,r0-900); y=r[lo:r0+m+900]
            if len(y)<m: break
            ey=np.sqrt((r[r0:r0+m]**2).mean()); 
            N=1<<int(np.ceil(np.log2(len(y)+m))); c=np.fft.irfft(np.fft.rfft(y,N)*np.conj(np.fft.rfft(x,N)),N)[:len(y)-m+1]; e=np.sqrt(np.maximum(np.convolve(y**2,np.ones(m),'valid') if m<64 else (np.cumsum(np.r_[0,y**2])[m:]-np.cumsum(np.r_[0,y**2])[:-m]),1e-20)*max((x**2).sum(),1e-20)); q2=c/e; g=int(np.argmax(q2)); res.append((j,q2[g],ex,ey,g+lo-r0))
        res=np.array(res) if res else np.zeros((0,5))
        if len(res): 
            loud=(res[:,2]>1e-4)&(res[:,3]>1e-3); 
            if loud.sum(): gain=np.median(res[loud,3]/res[loud,2])
            else: gain=1
            es=res[:,2]*gain; ey=res[:,3]; both=(es>2e-3)&(ey>2e-3); only=(es>6e-3)&(ey<1e-3)|(ey>6e-3)&(es<1e-3)
            db=np.zeros(len(res)); db[both]=20*np.log10(es[both]/ey[both])
            bad=both&((res[:,1]<.95)|(abs(db)>1.5))|only
            def where(j): rr=rows[int(j)]; pn,ro=int(rr[1]),int(rr[2]); return f'{rr[0]}/{ro}'
            ii=np.flatnonzero(bad)
            out.append(f'   ch{ch} rows {both.sum()+only.sum()} bad {bad.sum()} median {np.median(res[both,1]) if both.any() else 0:.4f} lag {np.median(res[both,4]) if both.any() else 0:.0f} gain {gain:.3f}: '+' '.join(f'{where(res[z,0])}({res[z,1]:.2f},{db[z]:+.1f}{"!" if only[z] else ""})' for z in (ii if "ALL" in os.environ else ii[:7])))
            tot[0]+=both.sum()+only.sum(); tot[1]+=bad.sum()
        ch+=1
    return f'{k} {open(d+"/log").readline().strip()} rows {tot[0]} bad {tot[1]} ({100*tot[1]/max(1,tot[0]):.1f}%)\n'+'\n'.join(out)
ks=sys.argv[1:] or sorted(os.listdir(W))
ks=[k for k in ks if os.path.exists(W+k+'/ref_1.f32')]
with ThreadPoolExecutor(2) as ex:
    for s in ex.map(run,ks): print(s,flush=True)
