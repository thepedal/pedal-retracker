"""120 damaged copies of a project, and one made up as a version 6 project with 16 tracks and .pti instruments (v6.zip).
usage: damage.py project.zip out_folder ; the .zip must hold the project folder's contents in any one folder. Convert them all: no crash allowed."""
import zipfile,io,random,subprocess,os,struct,sys
Z=zipfile.ZipFile(sys.argv[1]); F={n:Z.read(n) for n in Z.namelist() if not n.endswith('/')}
D=sys.argv[2]; os.makedirs(D,exist_ok=True); 
def w(n,f):
    with zipfile.ZipFile(D+'/'+n,'w',zipfile.ZIP_STORED) as z:
        for k,v in f.items(): z.writestr(k,v)
# version 6, 16 tracks, .pti with audio inside
g={}
for k,v in F.items():
    if k.endswith('.mtp'):
        o=bytearray(v[:28]); o[8:12]=b'\6'*4
        vol=lambda q:q
        for t in range(16):
            tr=v[28+769*t:28+769*(t+1)] if t<8 else bytes([v[28]])+bytes([255,0,0,0,0,0])*128
            o+=tr[:1]
            for s in range(128):
                x=bytearray(tr[1+6*s:7+6*s])
                own=bytearray(b'\xff\xff')     # version 6 has columns for volume and micro-move
                for j in(4,2):
                    if x[j]==18 and x[1]<48 and x[j+1] and v[8]<=3:
                        r=1+((-24+(x[j+1]-1)*48/99)+12)*99/24; x[j+1]=int(min(100,max(1,r+.5 if r>0 else r)))
                    if x[j] in(18,2) and x[1]<48 and x[0]<128: own[x[j]==2]=x[j+1]; x[j]=x[j+1]=0
                o+=x+own
        g[k]=bytes(o)+b'\0'*4
    elif k.endswith('.mti'):
        n=k[-6:-4]; wv=F[k.replace('instruments/','samples/').replace('instrument_%s.mti'%n,'instr%s.wav'%n)]; i=wv.index(b'data'); g[k[:-3]+'pti']=v+wv[i+8:]
    elif not k.endswith('.wav'): g[k]=v
w('v6.zip',g)
R=random.Random(5)
for i in range(120):
    f=dict(F); 
    for _ in range(R.choice([1,3,8])):
        k=R.choice([x for x in f if not x.endswith('.wav') or R.random()<.1]); b=bytearray(f[k]); m=R.random()
        if m<.12: b=b[:R.randrange(len(b)+1)]
        elif m<.17: del f[k]; continue
        else:
            for _ in range(R.choice([1,5,40])):
                if b: b[R.randrange(len(b))]=R.randrange(256)
        f[k]=bytes(b)
    w('f%03d.zip'%i,f)
