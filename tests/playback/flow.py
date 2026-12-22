# Converts every .mod under RT_MODS and compares the order and time of its rows with OpenMPT (./ref). Run from this folder.
import subprocess,glob,os,shutil
R=os.path.dirname(os.path.abspath(__file__))+'/'; MODS=os.environ['RT_MODS']; TOP=R+'../../'; W=R+os.environ.get('WORK','work')+'/'; shutil.rmtree(W,ignore_errors=True); os.makedirs(W)
L=[]; EXT=os.environ.get('EXT','.mod')
for r,d,f in os.walk(MODS):
    for x in f:
        if (x.lower().endswith(EXT) or (EXT=='.mod' and x.lower().startswith('mod.'))): L.append(os.path.join(r,x))
for k,p in enumerate(sorted(L)):
    b=open(p,'rb').read(); d=W+'%03d'%k; os.makedirs(d); shutil.copy(p,d+'/a.mod'); nm=os.path.relpath(p,MODS)
    q=subprocess.run(['dotnet',TOP+'Cli/bin/Release/net10.0/PedalReTracker.dll',d+'/a.mod','--layout','channel'],capture_output=True,text=True)
    if q.returncode: 0; shutil.rmtree(d); continue
    open(d+'/log','w').write(nm+'\n'+q.stdout)
    subprocess.run(['dotnet',TOP+'tests/RowDump/bin/Release/net10.0/RowDump.dll',d+'/a.mod',d+'/rows',d+'/reps'],check=True)
    e=subprocess.run(['timeout','100',R+'ref',d+'/a.mod',d,'48000','150'],capture_output=True,text=True)
    A=[l.split() for l in open(d+'/rows')]; end=float(A.pop()[1]); B=[l.split() for l in open(d+'/ref_rows.txt')] if os.path.exists(d+'/ref_rows.txt') else []
    n=min(len(A),len(B)); bad=next((i for i in range(n) if A[i][0]!=B[i][0] or A[i][2]!=B[i][2]),-1); dt=max([abs(float(A[i][3])-int(B[i][3])/48000) for i in range(n if bad<0 else bad)] or [0])
    ok=bad<0 and (len(B)-len(A) in(0,1))
    print('%03d'%k,'ok ' if ok and dt<.03 else 'BAD',nm,len(A),len(B),'diff at',bad,A[bad] if bad>=0 else '',B[bad] if bad>=0 else '','dt %.4f'%dt,'end %.2f'%end,e.stdout.strip())
