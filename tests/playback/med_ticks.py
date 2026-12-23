# med_ticks.py proplayer.a song.med ... : OctaMED's player routine against the machine, tick by tick (default layout)
import sys,subprocess,os,shutil,collections
H=os.path.dirname(os.path.abspath(__file__)); W=os.environ.get('WORK','work_med'); PL=os.path.abspath(sys.argv[1])
def one(src,k,ref=None):
    d=os.path.join(W,k); shutil.rmtree(d,ignore_errors=True); os.makedirs(d); shutil.copy(src,d+'/a.med')
    q=subprocess.run(['dotnet',H+'/../../Cli/bin/Release/net10.0/PedalReTracker.dll',d+'/a.med'],capture_output=True,text=True)
    if q.returncode: print(k,'CONVERT',q.stdout.strip()[:120],q.stderr[:200]); return
    s=subprocess.run([sys.executable,'-I',H+'/med_sim.py',d+'/a.med',d+'/sim',PL],capture_output=True,text=True)
    if s.returncode: print(k,'SIM',s.stderr[-300:]); return
    e=dict(os.environ,TICKDUMP='1',LEN=os.environ.get('LEN','100000')); h=subprocess.run(['dotnet',H+'/host/bin/Release/net10.0/host.dll',d+'/a.bmxml',d+'/out','48000'],env=e,capture_output=True,text=True)
    if h.returncode: print(k,'HOST',h.stderr[:300]); return
    chans={}
    for l in q.stdout.splitlines():
        l=l.strip()
        if ': channel' in l: nm,r=l.split(': channel',1); chans[nm]=[int(x)-1 for x in r.split(',')[0].lstrip('s').split()]
    import re; syn={int(x) for x in re.findall(r'<Wave>(\d+)</Wave><Med>1</Med><Hold>\d+</Hold><Decay>\d+</Decay><VolList>',''.join(__import__('base64').b64decode(y)[5:].decode('latin1') for y in re.findall(r'<Library>Pedal Tracker</Library>\s*<Data>([^<]*)</Data>',open(d+'/a.bmxml',encoding='utf-8-sig').read())))}
    M={}
    for l in open(d+'/out/ticks.txt'):
        r,t,z,on,w,sh,p,v,nm=l.split(); M[int(r),int(t),chans[nm][int(z)]]=(int(on),int(w),int(sh),float(p),float(v))
    bad=collections.Counter(); first={}; n=0; rows=0
    for l in open(d+'/sim'):
        r,t,z,on,w,sh,p,v,lo=map(int,l.split()); rows=max(rows,r+1); key=(r,t,z); m=M.get(key)
        if m is None:
            if any(z in c for c in chans.values()) : bad['missing']+=1; first.setdefault('missing',key)
            continue
        n+=1; mon=m[0] and m[4]>0
        def B(x,*y):
            bad[x]+=1; first.setdefault(x,(key,)+y)
        if (on and v>0)!=bool(mon) and not lo: continue
        if (on and v>0)!=bool(mon):
            if not(abs(v)<=1 and m[4]<=1.01): B('sounding',(on,w,sh,p,v),m)
            continue
        if not on or v==0: continue
        if p<64: continue
        if abs(p-m[3])>1.01+p*1e-3: B('period',(on,w,sh,p,v),m)
        if abs(v-m[4])>1.01: B('volume',(on,w,sh,p,v),m)
        if sh!=m[2] and w in syn and m[1]==w and (sh<64) and not (sh and not m[2] and w!=0 and False): B('shape',(on,w,sh,p,v),m)
    print(k,'ticks',n,'rows',rows,dict(bad) or 'all equal')
    for x,y in first.items(): print('    ',x,y)
for a in sys.argv[2:]: one(a,os.path.splitext(os.path.basename(a))[0])
