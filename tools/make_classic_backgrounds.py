"""Makes godot/styles/classic.bin: the sceneries of All-Stars, redrawn in the
colours of the NES game with simpler shapes, for the Classic style.

Every tile gets few colours, chosen by hand for each of the palettes of the
sceneries (RULES), and loses its single pixels. Some of the colours follow the
colour behind the level, which the game changes: see S, L and D.

    python tools/make_classic_backgrounds.py
"""
import collections,os,re,struct,sys,zlib
import numpy as np
ROOT = os.path.join(os.path.dirname(os.path.abspath(__file__)), "..", "godot")
G = os.path.join(ROOT, "styles", "")
class P: pass
def load(name='allstars'):
    d=zlib.decompress(open(G+name+'.bin','rb').read()[8:]);pos=0
    p=P();p.style=struct.unpack_from('<i',d,0)[0];n=struct.unpack_from('<i',d,4)[0];s=8
    q=s+n;size,cnt=struct.unpack_from('<ii',d,q);q+=8;rom=bytearray(size)
    for _ in range(cnt):
        a,l=struct.unpack_from('<ii',d,q);q+=8;rom[a:a+l]=d[q:q+l];q+=l
    o=[s]
    def u8():
        o[0]+=1;return d[o[0]-1]
    def rd(f):
        v=struct.unpack_from('<'+f,d,o[0]);o[0]+=struct.calcsize('<'+f);return v
    CC=512 if p.style==2 else 256
    c=rd('i')[0];pl=rd(f'{c}I');kinds=[u8() for _ in range(c)];m=rd('i')[0];own=[]
    for _ in range(m):
        l=u8();own.append(d[o[0]:o[0]+l]);o[0]+=l
    T=np.zeros((c,8,8),np.uint8)
    for i in range(c):
        k=kinds[i];l={1:16,3:64}.get(k,32)
        b=own[pl[i]&0x7fffffff] if pl[i]>=0x80000000 else rom[pl[i]:pl[i]+l]
        if k==3: T[i]=np.frombuffer(bytes(b),np.uint8).reshape(8,8);continue
        for y in range(8):
            for x in range(8):
                if k==2: T[i,y,x]=(b[y*4+(x>>1)]>>((x&1)*4))&15
                else:
                    t=7-x;v=((b[y*2]>>t)&1)|(((b[y*2+1]>>t)&1)<<1)
                    if k==0: v|=(((b[16+y*2]>>t)&1)<<2)|(((b[17+y*2]>>t)&1)<<3)
                    T[i,y,x]=v
    p.T=T;p.areas={}
    rgb=lambda a:np.array([[(v&31)*255//31,((v>>5)&31)*255//31,((v>>10)&31)*255//31] for v in a],np.uint8)
    for _ in range(rd('H')[0]):
        lv,nu=u8(),u8();a=P();a.hor=u8();a.pages=u8();a.dark=u8()
        a.colors=rgb(rd(f'{CC}H'));a.sky=rgb(rd('240H'));rd(f'{CC}H');a.shade=u8()
        if a.shade:o[0]+=480
        a.cyc={}
        for _ in range(rd('H')[0]):
            k=rd('H')[0];a.cyc[k]=rd('64H')
        n=rd('H')[0];ids=rd(f'{n}H');a.blocks={i:rd('4I') for i in ids}
        a.usual=rd('256H');a.orig=np.frombuffer(d[o[0]:o[0]+a.pages*240],np.uint8);o[0]+=a.pages*240;a.map=rd(f'{a.pages*240}H')
        a.layers=[]
        for _ in range(2):
            L=P();L.w,L.h,L.ratio,L.start=rd('HHff');L.cells=np.array(rd(f'{L.w*L.h}I'),np.uint32).reshape(L.h,L.w);a.layers.append(L)
        a.moving=[rd('64H') for _ in range(rd('H')[0])]
        p.areas[lv*16+nu]=a
    return p
def draw(p,a,L,im=None):
    H,W=L.h*8,L.w*8
    out=np.zeros((H,W,3),np.uint8);mask=np.zeros((H,W),bool);idx=np.zeros((H,W),np.int32)-1
    for r in range(L.h):
        for c in range(L.w):
            v=int(L.cells[r,c]);t=v&0xffff
            if t==0xffff: continue
            if t&0x8000:
                t=a.moving[t&0x7fff][0]
                if t==0xffff: continue
            k=p.T[t]
            if v>>24&1:k=k[:,::-1]
            if v>>25&1:k=k[::-1]
            col=((v>>16)&0x7f)*4;m=k>0
            out[r*8:r*8+8,c*8:c*8+8][m]=a.colors[(col+k.astype(int))[m]];mask[r*8:r*8+8,c*8:c*8+8]=m
            idx[r*8:r*8+8,c*8:c*8+8][m]=(col+k.astype(int))[m]
    return out,mask,idx
p=load();pal={}
def used(a,L):
    lim=L.w
    if a.hor and L.w>32: lim=min(L.w,int((a.pages*256-256)*L.ratio+256)//8)
    if a.pages==1 and L.w==52: lim=32
    return lim
for k,a in sorted(p.areas.items()):
    for li,L in enumerate(a.layers):
        if a.dark and li==1: continue
        lim=used(a,L);st=0
        for r in range(min(L.h,30) if L.h==32 else L.h):
            for c in range(st,lim):
                v=int(L.cells[r,c]);t=v&0xffff
                if t==0xffff: continue
                mv=t>=0x8000
                if mv: t=a.moving[t&0x7fff][0]
                if t==0xffff: continue
                col=((v>>16)&0x7f)*4;key=(a.colors[col+1:col+16].tobytes())
                e=pal.setdefault(key,dict(tiles=collections.Counter(),areas=collections.Counter(),col=col,mv=0,layer=set()))
                e['tiles'][t]+=1;e['areas'][k]+=1;e['mv']+=mv;e['layer'].add(li)
N,S,L,D,K,P,Q=0xFF,0x42,0x40,0x41,0x0F,0x43,0x44  # P and Q: a light and a darker blue on black, L and D on others
keys=list(pal)
def m(**k): return {int(a[1:]):v for a,v in k.items()}
def r(text):
    # "2-3:0B 4:L" to a map
    o={}
    for w in text.split():
        a,v=w.split(':');v=dict(N=N,S=S,L=L,D=D,K=K)[v] if v in 'NSLDK' else int(v,16)
        a=a.split('-')
        for i in range(int(a[0]),int(a[-1])+1): o[i]=v
    return o
cloud=r('1:S 2-6:L 7-15:N')
RULES={}
for i in (0,4,17,22,24,26,43,45): RULES[i]=cloud
RULES[1]=RULES[20]=r('1:0B 2:0B 3-4:07 5:17 6-7:1B 8-9:0B 10-15:1B')
RULES[2]=r('1-3:K 4-7:07 8:K 9-12:07 13-15:0A')
RULES[3]=r('1-3:07 4-7:17 8:0A 9-15:1A')
RULES[5]=RULES[13]=r('1-15:N')
RULES[6]=r('1-7:K 8-9:S 10-12:0B 13-15:1B')
RULES[7]=RULES[8]=r('1:S 2-3:K 4-6:06 7-8:K 9-11:07 12:S 13-15:D')
RULES[32]=r('1:S 2-3:K 4-6:02 7-8:K 9-11:07 12:S 13-15:D')
RULES[10]=RULES[18]=r('1-4:07 5-7:17 8-15:17')
RULES[11]=r('1-4:08 5-7:18 8-10:0A 11-15:02')
RULES[12]=r('1-2:07 3-4:08 5-7:18 8-9:K 10-15:2D')
RULES[19]=r('1-3:K 4-7:08 8-9:K 10-15:2D')
RULES[15]=r('1-2:K 3-4:07 5-7:17 8:07 9-10:17 11:17 12:07 13-14:08 15:18')
RULES[16]=r('1-2:0A 3:07 4-7:17 8:07 9-11:1A 12:07 13-15:17')
RULES[21]=r('1-3:0A 4-7:1A 8:K 9-11:07 12-15:0B')
RULES[23]=r('1-4:0A 5:1A 6-7:29 8-9:29')
RULES[25]=r('1:30 2:0A 3-6:1A 7:17 8-10:07 11:17 12-13:L 14-15:30')
RULES[27]=r('1:L 2-8:0B 9-10:1B 11-15:L')
RULES[28]=r('1:L 2-8:01 9-10:11 11-15:L')
RULES[29]=r('1:L 2-8:07 9-10:17 11-15:L')
RULES[36]=r('1-4:0C 5-7:1C 8:K 9:01 10:02 11-15:02')
RULES[40]=r('1-4:K 5-15:S')
RULES[42]=r('1-4:03 5-6:04 7:14 8-15:03')
RULES[46]=r('1:L 2-3:18 4:28 5-13:38 14-15:L')
RULES[47]=r('1:L 2-5:28 6-7:38 8-9:29 10-11:17 12-15:L')
RULES[48]=r('1-2:K 3-5:07 6-7:17 8:K 9-13:06 14-15:2D')
RULES[49]=r('1-2:K 3:01 4:0C 5-7:1C 8:K 9:2D 10-11:00 12-14:06 15:16')
def lum(c): return c[0]*.3+c[1]*.59+c[2]*.11
for i in (30,31,33):
    c=np.frombuffer(keys[i],np.uint8).reshape(15,3);RULES[i]={j+1:(P if lum(c[j])>228 else Q if lum(c[j])>208 else S) for j in range(15)}
for i in (9,34,35,37,38,41,14,39,44):
    c=np.frombuffer(keys[i],np.uint8).reshape(15,3);RULES[i]={j+1:(0x28 if lum(c[j])>140 else 0x18) if int(c[j].max())-int(c[j].min())>40 else 0x10 for j in range(15)}
RULE={k:RULES[i] for i,k in enumerate(keys)}
def clean(t):
    for _ in range(2):
        o=t.copy()
        for y in range(8):
            for x in range(8):
                nb=[t[b,a] for a,b in ((x-1,y),(x+1,y),(x,y-1),(x,y+1)) if 0<=a<8 and 0<=b<8]
                if t[y,x] not in nb: 
                    v=max(set(nb),key=nb.count)
                    if nb.count(v)>=2:o[y,x]=v
        t=o
    return t
cache={}
def convert(tile,key):
    if (tile,key) not in cache:
        rl=RULE.get(key);T=p.T[tile]
        if rl is None: cache[tile,key]=np.full((8,8),N,np.uint8)
        else:
            u=np.array([N]+[rl.get(j,N) for j in range(1,16)],np.uint8)[T];small=(u!=N).sum()<14
            cache[tile,key]=u if small else clean(u)
    return cache[tile,key]

# What is written: the tiles, then for each area which cells of the All-Stars
# scenery (tile and palette) become which of them.
tiles,places,out=[],{},[]
for k,a in sorted(p.areas.items()):
    table={}
    for li,Y in enumerate(a.layers):
        if a.dark and li==1: continue  # light from a door
        for r_ in range(Y.h):
            for c in range(used(a,Y)):
                v=int(Y.cells[r_,c]);t=v&0xffff
                if t==0xffff: continue
                cell=v&0x7fffff
                if cell in table: continue
                if t&0x8000: t=a.moving[t&0x7fff][0]
                if t==0xffff: continue
                col=((v>>16)&0x7f)*4;q=convert(t,a.colors[col+1:col+16].tobytes())
                if (q==N).all(): continue
                b=q.tobytes()
                if b not in places: places[b]=len(tiles);tiles.append(b)
                table[cell]=places[b]
    out.append(struct.pack('<HH',k,len(table)))
    out.extend(struct.pack('<IH',c,t) for c,t in table.items())
data=struct.pack('<H',len(tiles))+b''.join(tiles)+struct.pack('<H',len(p.areas))+b''.join(out)
open(G+'classic.bin','wb').write(zlib.compress(data,9))
print(len(tiles),'tiles,',os.path.getsize(G+'classic.bin'),'bytes')
