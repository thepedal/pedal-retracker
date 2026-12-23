# Pan of every track on every tick, against libxmp. Needs all.c built with libxmp (see its first line); paths as in cmp.py's folder.
# usage: python3 pan.py song.xm ...
import sys,glob,subprocess,re,os,tempfile,collections
for f in sys.argv[1:]:
    d=tempfile.mkdtemp(prefix='pn.')
    if f.endswith('.bmxml'): bm=f; ref=f[:-6]; names=[('Tracker',0,1)]
    else:
        q=subprocess.run(['dotnet','../../Cli/bin/Release/net10.0/PedalReTracker.dll',f,'--out',d],capture_output=True,text=True)
        if q.returncode or not glob.glob(d+'/*.bmxml'): print(os.path.basename(f),q.stdout); continue
        bm=glob.glob(d+'/*.bmxml')[0]; ref=f; names=[(m[0],i,int(c)) for m in re.findall(r'(Tracker(?:_\d)?): channels? ([\d ]+)',q.stdout) for i,c in enumerate(m[1].split())]
    subprocess.run(['dotnet','host/bin/Release/net10.0/host.dll',bm,d+'/o','48000'],check=True,env={**os.environ,'PANDUMP':'1','BUF':'100000000'},capture_output=True)
    O={}
    for l in open(d+'/o/pan.txt'): n,z,r,t,p=l.split(); O[n,int(z),int(r),int(t)]=int(p)
    X=[tuple(map(int,l.split())) for l in subprocess.run(['./panref',ref],capture_output=True,text=True).stdout.splitlines()]; W={c:(n,z) for n,z,c in names}; ok=bad=0; out=[]
    for c,r,t,p,v in X:
        if c not in W or v==0 or (*W[c],r,t) not in O: continue
        o=O[(*W[c],r,t)]; o=min(o,255)
        if abs(o-p)<=1: ok+=1
        else: bad+=1; out.append(f'c{c} r{r}.{t} {o}/{p}')
    print(f'{f[-42:]:42s} same {ok:7d} different {bad:6d}',' '.join(out[:10]),flush=True)
