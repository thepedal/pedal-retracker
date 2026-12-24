"""A converted project with its effects against the firmware model and the Tracker's own reverb.
usage: song_cmp.py song.bmxml host_dir sim_dir project_folder   (host run with LASTFIX=1 at 44100 Hz; sim_dir from poly_sim)
sim_dir's ref_echo.f32 is the Tracker's own delay, ref_dry.f32 its tracks panned."""
import sys, subprocess, numpy as np, xml.etree.ElementTree as ET
import struct
song,r,S,PR=sys.argv[1:5]; p=open(PR+'/project.mt','rb').read(); REV=[str(v) for v in struct.unpack_from('<4f',p,0x418)]
from meas import hv, bands, BANDS, SR, D as W, os
from scipy.signal import butter, sosfilt
x=ET.parse(song).getroot(); import re
dec=lambda s:re.sub(r'_x([0-9A-F]{4})_',lambda m:chr(int(m[1],16)),s)
M={m.find('Name').text:m for m in x.find('Machines')}; C=[(c.find('Source').text,c.find('Destination').text,int(c.find('Amp').text),int(c.find('Pan').text)) for c in x.find('MachineConnections')]
names=[m.find('Name').text for m in x.find('Machines')]; assert len(set(names))==len(names)
for s,d,a,p in C: assert s in M and d in M
for n,m in M.items():
    ig=m.find('ParameterGroups')[0]; ins=[c for c in C if c[1]==n and 'x0001' not in c[0]]
    if ig.find('Type').text=='Input': assert int(ig.find('TrackCount').text)==len(ins),(n,len(ins)); 
    for k,j in (('Amp',2),('Pan',3)):
        pp=[q for q in ig.find('Parameters') if q.find('Name').text==k]
        if pp and ins: assert [int(v.find('Value').text) for v in pp[0].find('Values')]==[c[j] for c in ins],n
gens=[n for n,m in M.items() if m.find('Library').text=='Pedal Tracker']; fx=[n for n,m in M.items() if m.find('Type').text=='Effect']
mast={s:a for s,d,a,p in C if d=='Master'}; out={n:np.fromfile(f'{r}/{dec(n)}.f32',np.float32).reshape(-1,2) for n in gens}
dry=sum(out.values()); wet={}
for e in fx:
    b=0
    for s,d,a,p in C:
        if d==e: b=b+out[s]*(a/mast[s])*np.array([min(1,2-p/16384),min(1,p/16384)])      # as with ReBuzz's Equal Power Panning: the louder side stays at full level; only hard left, middle and right are used
    b=np.concatenate([b,np.zeros((SR*5,2))]).astype(np.float32); b.tofile(W+f'{e}.st')
    ps={dec(q.find('Name').text):int(q.find('Values')[0].find('Value').text) for q in M[e].find('ParameterGroups')[1].find('Parameters')}
    G=[int(q.find('Values')[0].find('Value').text) for q in M['Master'].find('ParameterGroups')[1].find('Parameters')]; tick={} if 'Hall' in M[e].find('Library').text else {'@tick':int(60*SR/(G[1]*G[2]))}
    kind='hv' if 'Hall' in M[e].find('Library').text else 'dly'; print(e,ps)
    wet[e]=hv(kind,f'{e}.st',**ps,**tick)[:len(dry)]*(mast[e]/16384)
rds=np.fromfile(S+'/ref_dry.f32',np.float32).reshape(-1,2); rdl=np.fromfile(S+'/ref_echo.f32',np.float32).reshape(-1,2)
n=min(len(dry),len(rds))
subprocess.check_call([os.path.dirname(os.path.abspath(__file__))+'/pv',*REV,S+'/ref_reverb.f32',W+'pv.f32']); prv=np.fromfile(W+'pv.f32',np.float32).reshape(-1,2)
g=np.sqrt((dry[:n]**2).mean()/(rds[:n]**2).mean()); print('gain',g,'peaks: ours',np.abs(dry).max(),np.abs(dry+sum(wet.values())).max(),'ref',np.abs(rds).max(),np.abs(rds[:n]+prv[:n]+rdl[:n]).max())
def show(t,a,b):
    a=a[:n]/g; b=b[:n]; d=[]
    for lo,hi in BANDS:
        s=butter(4,[lo,hi],'band',fs=SR,output='sos'); d.append(10*np.log10(((sosfilt(s,a,axis=0))**2).mean()/((sosfilt(s,b,axis=0))**2).mean()))
    f=SR//2; k=n//f; ea=10*np.log10((a[:k*f]**2).reshape(k,-1).mean(1)+1e-9); eb=10*np.log10((b[:k*f]**2).reshape(k,-1).mean(1)+1e-9); q=eb>eb.max()-30
    sd=[10*np.log10((a[:,k]**2).mean()/max(1e-12,(b[:,k]**2).mean())) for k in(0,1)]
    print('%-7s total %+.2f dB (level vs dry: %+.1f) | left %+.1f right %+.1f | bands'%(t,10*np.log10((a**2).mean()/(b**2).mean()),10*np.log10((b**2).mean()/(rds[:n]**2).mean()),*sd),np.round(d,1),'| half-second levels: median error %.2f, 95%% %.2f'%(np.median(abs(ea-eb)[q]),np.percentile(abs(ea-eb)[q],95)))
show('dry',dry,rds)
if 'Reverb' in wet: show('reverb',wet['Reverb'],prv)
if 'Delay' in wet: show('delay',wet['Delay'],rdl)
show('all',dry[:n]+sum(wet.values())[:n],rds[:n]+prv[:n]+rdl[:n])
