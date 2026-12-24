import numpy as np, subprocess, os
from scipy.signal import butter, sosfilt
SR=44100; D=os.environ.get('WORK',os.path.join(os.path.dirname(os.path.abspath(__file__)),'work'))+'/'; os.makedirs(D,exist_ok=True)   # one WORK folder for each run at the same time: the files in it are reused
BANDS=[(125,250),(250,500),(500,1000),(1000,2000),(2000,4000),(4000,8000),(8000,14000)]
# short noise burst, 20 ms: enough energy for 16-bit internals, dense spectrum
rng=np.random.default_rng(1); N=SR*8
burst=np.zeros(N,np.float32); burst[:882]=(rng.standard_normal(882)*.18).astype(np.float32); burst.tofile(D+'burst.f32'); BE=float((burst**2).sum())
P=subprocess.Popen(['dotnet',os.path.dirname(os.path.abspath(__file__))+'/bin/hv.dll'],stdin=subprocess.PIPE,stdout=subprocess.PIPE,text=True)
def hv(kind='hv',inp='burst.f32',rate=SR,out='o.f32',**p):
    P.stdin.write('|'.join([kind,D+out,D+inp,str(rate)]+['%s=%d'%(k.replace('_',' '),v) for k,v in p.items()])+'\n'); P.stdin.flush(); assert P.stdout.readline().strip()=='ok'
    return np.fromfile(D+out,np.float32).reshape(-1,2)
def pv(size,damp,pre,diff,inp='burst.f32',out='p.f32'):
    subprocess.check_call([os.path.dirname(os.path.abspath(__file__))+'/pv',str(size),str(damp),str(pre),str(diff),D+inp,D+out]); return np.fromfile(D+out,np.float32).reshape(-1,2)
def bands(y,skip=0.0,floor=-45):
    """RT60 (from -5 to -25 dB of the decay curve) and energy (dB re input energy in band) for each band"""
    r=[];e=[]
    for lo,hi in BANDS:
        s=butter(4,[lo,hi],'band',fs=SR,output='sos'); z=sosfilt(s,y,axis=0); p=(z**2).sum(1)[int(skip*SR):]; b=(sosfilt(s,burst)**2).sum()
        p=p[:SR*7]; noise=p[-SR//2:].mean(); c=np.cumsum((p-noise)[::-1])[::-1]; c=np.maximum(c,1e-20); d=10*np.log10(c/c[0]); i=np.argmax(d<-5); j=np.argmax(d<-25); 
        r.append(3*(j-i)/SR if j>i else 0); e.append(10*np.log10(max(c[0],1e-20)/b/2))
    return np.array(r),np.array(e)
