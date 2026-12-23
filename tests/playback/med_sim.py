# med_sim.py file.med out proplayer.a : the published OctaMED player routine (proplayer 7), step by step, without the hardware.
# One line per tick and track: section-row tick track on instr shape period volume
import sys,struct
b=open(sys.argv[1],'rb').read(); U=lambda f,o:struct.unpack_from('>'+f,b,o)[0]
s8=lambda v:((v&255)^128)-128
v=b[3]-48; so,bo,io,xo=(U('I',x) for x in (8,16,24,32)); n=b[so+787]
flags,flags2,tempo2=b[so+767],b[so+768],b[so+769]; transp=U('b',so+766); mv=b[so+786]
svol=[b[so+8*i+6] for i in range(63)]; stran=[U('b',so+8*i+7) for i in range(63)]; rep=[U('HH'[0],so+8*i) for i in range(63)]; repl=[U('H',so+8*i+2) for i in range(63)]; midi=[b[so+8*i+4] for i in range(63)]
hold=[0]*63;decay=[0]*63;fine=[0]*63;loop=[r>1 for r in repl]
if xo and U('I',xo+4):
    e,ne,sz=U('I',xo+4),U('H',xo+8),U('H',xo+10)
    for i in range(min(ne,63)):
        x=e+i*sz; hold[i],decay[i]=b[x],b[x+1]
        if sz>3: fine[i]=U('b',x+3)
        if sz>=6: loop[i]=bool(b[x+5]&1)
if v<2: seqs=[list(b[so+508:so+508+U('H',so+506)])]; secs=[0]
else:
    pt,st=U('I',so+508),U('I',so+512); seqs=[]
    for k in range(U('H',so+522)): q=U('I',pt+4*k); seqs.append([U('H',q+42+2*j) for j in range(U('H',q+40))])
    secs=[U('H',st+2*k) for k in range(U('H',so+506))]
import re
_src=open(sys.argv[3],encoding='latin1').read()
def tab(f):
    nm='per'+('_%d'%-f if f<0 else str(f)); m=re.search(r'((?:\tdc\.w\t[\d,]+\n){2})(?:\tENDC\n)'+nm+r'((?:\tdc\.w\t[\d,]+\n){6})',_src)
    x=[int(q) for q in re.findall(r'\d+',m.group(1)+m.group(2))]; assert len(x)==96; return x+x[-12:]*8
T={f:tab(f) for f in range(-8,8)}
per=lambda f,i,base:T[f][24+base+i] if 24+base+i>=0 else 0
SINE=[0,25,49,71,90,106,117,125,127,125,117,106,90,71,49,25,0,-25,-49,-71,-90,-106,-117,-125,-127,-125,-117,-106,-90,-71,-49,-25]
class Tr: pass
def blk(k):
    o=U('I',bo+4*k)
    if v: nt,nl=U('H',o),U('H',o+2)+1; inf=U('I',o+4); return o,nt,nl,inf
    return o,b[o],b[o+1]+1,0
def cell(k,l,t):
    o,nt,nl,inf=blk(k)
    if t>=nt: return 0,0,0,0,0
    if v: q=o+8+(l*nt+t)*4; return b[q],b[q+1]&63,b[q+2],b[q+3],b[q]
    q=o+2+(l*nt+t)*3; return b[q]&63,(b[q+1]>>4)|((b[q]&128)>>3)|((b[q]&64)>>1),b[q+1]&15,b[q+2],b[q]
def pages(k):
    o,nt,nl,inf=blk(k)
    if not inf or not U('I',inf+12): return []
    p=U('I',inf+12); return [U('I',p+4+4*j) for j in range(U('H',p))]
nt=max(blk(k)[1] for k in range(U('H',so+504))); nt=max(nt,4)
tv=[b[so+770+t] if v<2 and t<16 else 64 for t in range(nt)]
if v>=2: p=U('I',so+516); tv=[b[p+t] if t<U('H',so+520) else 64 for t in range(nt)]
R=[]
for t in range(nt):
    r=Tr(); r.__dict__.update(prevnote=0,ins=0,vol=0,cnt=-1,ihold=0,idecay=0,st=0,ft=0,soff=0,misc=0,cur=0,fx=0,prev=0,targ=0,vsh=5,vspd=0,vsz=0,syn=0,typ=0,decay=0,fade=0,voff=0,toff=0,tsz=0,tspd=0,tmp=-1,vadj=0,aadj=0,pspd=0,on=0,shape=0,ptab=None,synvol=0,wfcmd=0,left=0,looped=0,arpg=0,arps=0,vx=0,wx=0,volcmd=0,vw=0,ww=0,svs=0,wchg=0,pchg=0,env=None,envr=None,envc=0,svd=0,svw=None,svo=0,ivs=0,iws=0,vchg=0,pn2=0,has=0); r.tvol=(mv*tv[t])>>4; R.append(r)
def off(r): r.on=0; r.syn=0; r.typ=0; r.soff=0
def play(r,note,nohist=False):
    i=r.ins; a=U('I',io+4*i) if i<n else 0
    if not a: return
    d1=s8(note+transp+stran[i])-1; ty=U('h',a+4); r.syn=0
    r.fade=0; r.decay=r.idecay; r.voff=r.toff=0; syn=0
    if ty<0:
        r.pn2=d1; r.syn=a
        if ty==-1:
            r.typ=1; r.ptab=(r.ft,-24); r.prev=per(r.ft,d1,-24); r.on=1; r.shape=0; r.left=1e9; r.looped=1; hs(r); return
        r.typ=-1; syn=1; a=a+U('I',a+278); ty=U('h',a+4)
    else: r.typ=0
    while d1<0: d1+=12
    while d1>62: d1-=12
    ln=U('I',a); fr=ln//(2 if ty&16 else 1); k=ty&15; r.shape=0
    if k in(0,8): r.ptab=(r.ft,0); p=per(r.ft,d1,0)
    elif k==7: r.ptab=(r.ft,-24); p=per(r.ft,d1,-24)
    else:
        o=min(d1//12,5); g=[0,6,12,18,24,30][k-1]+o
        sh=[4,3,2,1,1,0,2,2,1,1,0,0,1,1,0,0,0,0,3,3,2,2,1,0,5,4,3,2,1,0,6,5,4,3,2,1][g]; os=[12,12,12,12,24,24,0,12,12,24,24,36,0,12,12,24,36,36,0,12,12,24,24,24]+[12]*12
        r.ptab=(r.ft,0); p=per(r.ft,d1%12+os[g],0); r.shape=sh; fr=(fr//[31,7,3,15,63,127][k-1])<<sh
    r.prev=p; r.on=1; r.looped=loop[i]; r.left=fr-(r.soff if r.soff<fr else 0)
    if syn: hs(r)
def hs(r):
    a=r.syn; r.arpg=r.arps=0; r.vx=r.wx=0; r.volcmd=0
    if not r.misc&1: r.wfcmd=0
    r.vw=r.ww=0; r.svs=r.wchg=r.pchg=0; r.env=None; r.svd=0; r.svw=None; r.svo=0; r.ivs=b[a+18]; r.iws=b[a+19]; r.vchg=0
def wf(a,k): return a+U('I',a+278+4*k)+2
def synth(r):
    a=r.syn; d5=r.prev; V=lambda i:b[a+22+(i&127)]; W=lambda i:b[a+150+(i&127)]
    r.vx=s8(r.vx-1)
    if r.vx<=0:
        r.vx=s8(r.ivs)
        if r.vchg: r.synvol=min(64,max(0,r.synvol+r.vchg))
        if r.env is not None:
            r.synvol=((s8(b[r.env])+128)&255)>>2; r.env+=1; r.envc+=1
            if r.envc>127: r.envc=0; r.env=r.envr
        go=1
        if r.vw: r.vw-=1; go=r.vw<=0
        if go:
            p=r.volcmd; g=0
            while 1:
                g+=1
                if g>500: break
                c=V(p); p+=1
                if c<128: r.synvol=c; break
                c&=15
                if c==14: p=V(p); continue
                if c==0: r.ivs=V(p); p+=1; continue
                if c==1: r.vw=V(p); p+=1; break
                if c==3: r.vchg=V(p); p+=1; continue
                if c==2: r.vchg=-V(p); p+=1; continue
                if c==10: r.wfcmd=V(p); r.ww=0; p+=1; continue
                if c in(4,5): r.env=wf(a,V(p)); r.envr=r.env if c==5 else None; r.envc=0; p+=1; continue
                if c==6: r.env=None; continue
                if c in(11,15): p-=1; break
                break
            r.volcmd=p
    r.tmp=(r.synvol*r.vol)>>6
    r.wx=s8(r.wx-1)
    if r.wx<=0:
        r.wx=s8(r.iws); p=r.wfcmd
        if r.wchg: r.pchg+=r.wchg
        go=1
        if r.ww: r.ww-=1; go=r.ww==0
        if go:
            g=0
            while 1:
                g+=1
                if g>500: break
                c=W(p); p+=1
                if c<128:
                    if c<U('H',a+20): r.shape=c; r.left=1e9; r.looped=1
                    break
                c&=15
                if c==14: p=W(p); continue
                if c==0: r.iws=W(p); p+=1; continue
                if c==1: r.ww=W(p); p+=1; break
                if c==4: r.svd=W(p); p+=1; continue
                if c==5: r.svs=W(p)+1; p+=1; continue
                if c==2: r.wchg=W(p); p+=1; continue
                if c==3: r.wchg=-W(p); p+=1; continue
                if c==6: r.pchg=0; d5=r.prev; continue
                if c==7: r.svw=wf(a,W(p)); p+=1; continue
                if c==10: r.volcmd=W(p); r.vw=0; p+=1; continue
                if c==12:
                    r.arps=r.arpg=p
                    while W(p)<128: p+=1
                    p+=1; continue            # the end mark itself is a command that does nothing
                if c==13: continue
                if c in(11,15): p-=1; break
                break
            r.wfcmd=p
    if r.arpg:
        d5=per(r.ptab[0],r.pn2+W(r.arpg),r.ptab[1]); r.arpg+=1
        if W(r.arpg)>=128: r.arpg=r.arps
    if r.svd:
        i=(r.svo>>4)&31; x=SINE[i] if r.svw is None else s8(b[r.svw+i]); d5+=(x*r.svd)>>8; r.svo=(r.svo+r.svs)&0xffff
    return d5+r.pchg
out=open(sys.argv[2],'w'); sec=0; seq=secs[0]; pos=0; block=seqs[seq][0]; line=0; rptl=rptc=0; bd=0; seen={}; rowno=0; maxrows=int(sys.argv[4]) if len(sys.argv)>4 else 100000
def fxs(r,c,a,d3):
    st=flags&32
    if c in(1,2) and (d3 or not st): r.prev=max(113,r.prev-a) if c==1 else r.prev+a
    elif c==0x11 and d3==0: r.prev-=a
    elif c==0x12 and d3==0: r.prev+=a
    elif c==0 and a and r.ptab:
        k=(a>>4,a&15,0)[d3%3]; bn=r.prevnote-1+transp+r.st; r.aadj=per(r.ptab[0],bn,r.ptab[1])-per(r.ptab[0],bn+k,r.ptab[1])
    elif c in(4,0x14,6):
        if c==6:
            if d3==0 and st: return
            vs(r,a)
        else:
            r.vsh=5 if c==4 else 6
            if d3==0 and a:
                if a&15: r.vsz=a&15
                if a&0xf0: r.vspd=((a&0xf0)>>3)&0x3e
        r.vadj=(SINE[(r.voff>>2)&31]*r.vsz)>>r.vsh; r.voff=(r.voff+r.vspd)&255
    elif c==7:
        if d3==0 and a:
            if a&15: r.tsz=a&15
            if a&0xf0: r.tspd=((a&0xf0)>>2)&0x3e
        r.tmp=min(64,max(0,r.vol+((SINE[(r.toff>>3)&31]*r.tsz)>>7))); r.toff=(r.toff+r.tspd)&255
    elif c in(0xa,0xd):
        if d3 or not st: vs(r,a)
    elif c in(3,5):
        if d3==0 and st: return
        if c==5: vs(r,a)
        if not r.targ: return
        d=r.prev
        if r.targ<d: d-=r.pspd; hit=d<=r.targ
        else: d+=r.pspd; hit=d>=r.targ
        if hit: d=r.targ; r.targ=0
        r.prev=d
    elif c==0x13 and d3<3: r.vadj=-a
    elif c==0x18 and d3==a: r.vol=0
    elif c==0x1a and d3==0: r.vol=min(64,r.vol+a)
    elif c==0x1b and d3==0: r.vol=max(0,r.vol-a)
    elif c==0x1f:
        x,y=a>>4,a&15
        if x:
            if d3<x: return
            if d3==x: again(r,d3); return
        if y and d3%y==0: again(r,d3)
    elif c==0xf:
        if a in(0xf1,0xf2) and d3==3 or a==0xf3 and d3 and not d3&1 or a==0xf4 and d3==tempo2//3 or a==0xf5 and d3==tempo2//3*2: again(r,d3)
def vs(r,a): r.vol=min(64,r.vol+(a>>4)) if a&0xf0 else max(0,r.vol-(a&15))
def again(r,d3):
    if not r.cur: return
    r.cnt=r.cnt+d3 if r.cnt>=0 else (r.ihold or -1); play(r,r.cur)
stop=False
while not stop and rowno<maxrows:
    # ---- a new line
    key=(sec,pos,line,rptl,rptc)
    if key in seen: break
    seen[key]=1; nb=0; ncl=0; nbl=0; fresh=[0]*nt
    for t,r in enumerate(R):
        no,i,c,a,raw=cell(block,line,t); no=no&127 if raw<128 or not v else 0
        r.cur=no
        if no: r.prevnote=no
        if i: i-=1; r.ins=i; r.has=1; r.vol=svol[i]; r.st=stran[i]; r.ihold,r.idecay,r.ft=hold[i],decay[i],fine[i]; r.soff=0; r.misc=0
    P=[None]+pages(block); o,bt,bl,inf=blk(block)
    def cmd(pg,t):
        if pg==0: return cell(block,line,t)[2:4]
        if not P[pg] or t>=bt: return 0,0
        q=P[pg]+(line*bt+t)*2; return b[q],b[q+1]
    np_=[0]*nt
    for pg in range(len(P)):
        for t,r in enumerate(R):
            c,a=cmd(pg,t); c&=31
            if not c: continue
            if c==0xf:
                if a==0: nb=1
                elif a<=0xf0: pass
                elif a in(0xf2,0xf4,0xf5): r.cnt=r.ihold or -1; np_[t]=1
                elif a==0xfe: stop=True
                elif a==0xfd:
                    np_[t]=1
                    if r.ptab and r.cur: r.prev=per(r.ptab[0],r.cur-1+transp+r.st,r.ptab[1])
                elif a==0xff: off(r)
            elif c==0x1f: r.cnt=r.ihold or -1; np_[t]=1
            elif c==0xe: r.misc|=1; r.wfcmd=a
            elif c==0xc:
                if a&128:
                    if a&127<=64: r.vol=svol[r.ins]=a&127
                else:
                    x=a if flags&16 else (a>>4)*10+(a&15)
                    if x<=64: r.vol=x
            elif c==9: tempo2=(a&31) or 32
            elif c==0x1e:
                if not bd: bd=a+1
            elif c==0x15:
                if -8<=s8(a)<=7: r.ft=s8(a)
            elif c==0x16:
                if a==0: rptl=line
                else:
                    if rptc==0: rptc=a; nbl=rptl+1
                    else:
                        rptc-=1
                        if rptc: nbl=rptl+1
            elif c==8: r.idecay,r.ihold=a>>4,a&15
            elif c==0x19: r.soff=a<<8
            elif c==0xb:
                if a<=len(seqs[seq]): pos=a; nb=-1
            elif c==0x1d: nb=1; ncl=1; nbl=a+1
            elif c==3:
                np_[t]=1
                if r.cur and r.ptab:
                    d=r.cur-1+transp+r.st
                    if d>=0: r.targ=per(r.ptab[0],d,r.ptab[1])
                    if d>=0 and a: r.pspd=a
                elif not r.cur and a: r.pspd=a
        if stop: break
    if stop: break
    for t,r in enumerate(R):
        if not np_[t] and r.cur and r.has: r.cnt=r.ihold or -1; play(r,r.cur)
    # ---- where to go next
    fb,fl=block,line; speed=tempo2
    if nbl: d1=nbl-1
    else: d1=line+1
    if d1>=bl or nb:
        if not ncl: d1=0
        d=pos if nb<0 else pos+1
        if d>=len(seqs[seq]): sec=(sec+1)%len(secs) if v>=2 else 0; seq=secs[sec]; d=0
        pos=d; block=seqs[seq][d]
    nblk,nline=block,min(d1,blk(block)[2]-1)
    for t,r in enumerate(R):
        if r.cnt>=0:
            q=cell(nblk,nline,t) if nline<blk(nblk)[2] else (0,)*5
            no=q[0]&127 if v else q[0]; i=q[1]
            if (no==0 and (i or (q[4]&128 and v))) or (no and q[2]==3): r.cnt+=tempo2
    # ---- its ticks
    reps=max(1,bd); 
    for rp in range(reps):
        for tick in range(speed):
            d3=tick
            for t,r in enumerate(R):
                if r.cnt>=0:
                    r.cnt-=1
                    if r.cnt<0:
                        if r.typ: r.volcmd=r.decay; r.vw=0
                        else:
                            r.fade=r.decay
                            if not r.fade: r.on=0
                if r.fade:
                    r.vol-=r.fade
                    if r.vol<0: r.vol=0; r.fade=0
            for pg in range(len(P)):
                for t,r in enumerate(R):
                    if t<bt:
                        if pg==0: q=(o+8+(fl*bt+t)*4+2) if v else 0
                        c,a=(cell(fb,fl,t)[2:4] if pg==0 else ((b[P[pg]+(fl*bt+t)*2],b[P[pg]+(fl*bt+t)*2+1]) if P[pg] else (0,0)))
                        fxs(r,c&31 if v else c,a,d3)
            for t,r in enumerate(R):
                d5=synth(r) if r.syn else r.prev
                d5+=r.vadj-r.aadj; r.vadj=r.aadj=0
                x=r.tmp if r.tmp>=0 else r.vol; r.tmp=-1; vol=(x*r.tvol)>>8
                if r.has: out.write(f'{rowno} {tick} {t} {int(r.on and (r.looped or r.left>0))} {r.ins+1} {r.shape if r.typ else 0} {d5} {vol} {int(r.looped)}\n')
                r.left-=3546895/max(1,d5)*2.5/125 if not r.looped else 0
        rowno+=1
    bd=0; line=d1
    line=min(line,blk(block)[2]-1)
