CAM=gc(np.array(sc.camera.matrix_world.translation))
def srgb(r,g,b): c=np.array([r,g,b],float)/255;return np.where(c<=.04045,c/12.92,((c+.055)/1.055)**2.4)
def fres(P,p=2.2):     # light that gathers where a thin film is seen edge-on
    du=np.gradient(P,axis=0);dv=np.gradient(P,axis=1);N=np.cross(du,dv);N/=np.linalg.norm(N,axis=2,keepdims=True)+1e-9;W=CAM-P;W/=np.linalg.norm(W,axis=2,keepdims=True);return (1-np.abs((N*W).sum(2)))**p
def strips(P,I,col,r,glossy=True):
    '''many soft threads in one mesh. P[m,k,3], I[m,k], col[m,k,3]'''
    m,k=P.shape[:2];T_=np.gradient(P,axis=1);W=CAM-P;A=np.cross(T_,W);A/=np.linalg.norm(A,axis=2,keepdims=True)+1e-9;r=np.broadcast_to(np.asarray(r,float),(m,k))[...,None]
    off=np.array([-1,-.35,0,.35,1.]);li=np.array([0,.45,1,.45,0]);V=(P[:,:,None]+A[:,:,None]*r[:,:,None]*off[None,None,:,None]);V=gc(V).reshape(-1,3).astype(np.float32);C=(np.asarray(I)[...,None,None]*li[None,None,:,None]*col[:,:,None,:]).reshape(-1,3)
    b=(np.arange(m)[:,None,None]*k*5+np.arange(k-1)[None,:,None]*5+np.arange(4)[None,None]).ravel();f=np.stack([b,b+5,b+6,b+1],1).astype(np.int32)
    me=bpy.data.meshes.new('fx');me.vertices.add(len(V));me.vertices.foreach_set('co',V.ravel());me.loops.add(f.size);me.loops.foreach_set('vertex_index',f.ravel());me.polygons.add(len(f));me.polygons.foreach_set('loop_start',np.arange(0,f.size,4,dtype=np.int32));me.update()
    at=me.color_attributes.new('L','FLOAT_COLOR','POINT');at.data.foreach_set('color',np.concatenate([C,np.ones((len(C),1))],1).astype(np.float32).ravel());me.materials.append(glowmat());o=link(bpy.data.objects.new('fx',me));o.visible_shadow=False;o.visible_glossy=glossy;FX.append(o);return o

if K=='mq5':
    # five bands, five modes: each one's own colour and its own behaviour, rolling back over the glass; its light falls on its own knobs
    STILL=1.25;o=next(o for o in bpy.data.objects if 'disp' in mats(o));b=bounds(o);A=np.stack([b[:,0]*G[0]+G[1],b[:,1]*G[0]+G[2],b[:,2]*G[0]],1);W_,Hh=A[1][0]-A[0][0],A[1][1]-A[0][1];from PIL import Image;iw,ih=Image.open(ROOT+'mqdisp5.png').size;K2=2.6;n=1000;fs=np.geomspace(20,20000,n);lx=np.log(fs);px=(44*K2+(iw-90*K2)*np.log10(fs/20)/3)/iw;X=A[0][0]+px*W_;z0=A[1][2]+.03
    BC=[srgb(236,240,250)*1.0,srgb(255,150,30),srgb(50,130,255),srgb(60,215,95),srgb(255,58,48)];BF=[70,250,900,3500,11000];BW=[.52,.50,.52,.48,.50];XC=[np.interp(math.log(f),lx,X) for f in BF]
    wt=np.stack([np.exp(-((lx-math.log(f))/(w*1.15))**2) for f,w in zip(BF,BW)]);mixc=((wt**1.5/(wt**1.5).sum(0,keepdims=True)).T@np.array(BC))**1.25
    ls=[lamp((A[0][0]+W_*(i+.5)/5,A[0][1]-1.3,2.3),1,tuple(c/c.max()),1.6) for i,c in enumerate(BC)];LE=[46,64,120,85,80]
    def env(i,t):     # t may be an array: how loud this band is at that moment
        t=np.asarray(t,float)
        if i==0: return .80+.03*np.sin(t*2)
        if i==1: q=(t+.15)%.5625/.5625;return .16+.98*sm(np.clip((q-.06)/.62,0,1))
        w=.5+.5*np.sin(t*(7.5 if i<4 else 11)+i*1.3)
        if i==2: return .62+.05*w
        if i==3: return .22+1.05*w**1.6
        return .74+.0*w
    def surf(t,s):    # height over (frequency, time ago)
        tt=t-s*1.55;h=0
        for i in range(5):
            g=np.exp(-((lx-math.log(BF[i]))/BW[i])**2)[:,None];e=env(i,tt)[None]
            if i==2: raw=g*(1.25+.55*np.sin(tt*7.5+2.6))[None];q=.62+.05*np.sin(tt*7.5)[None];v=q*np.tanh((raw/q)**1.6)**(1/1.6)     # squeezed under a soft lid
            elif i==4: raw=g*(1.0+.55*np.sin(lx*17-1.)[:,None]*1+.55*np.sin(tt*21)[None]);v=np.clip(raw,0,.70)                   # sliced off flat
            else: v=g*e
            h=h+np.maximum(v,0)
        return h
    def step(t):
        clear();nv=150;s=np.linspace(0,1,nv);on=sm(t/.45);h=surf(t,s)*1.75*on;yf=A[0][1]+.34;Y=yf+s*(Hh+.75);bow=(1-s*.18)
        P=np.stack([np.broadcast_to(X[:,None],h.shape),np.broadcast_to(Y[None],h.shape),z0+h*bow[None]],2);F=fres(P,2.0);gx=np.abs(np.gradient(h,axis=1))*nv/1.55
        a=sm(h/.20);fade=np.exp(-s*1.5)*sm((1-s)/.25);I=a*fade[None]*(.07+.95*F+.10*np.clip(gx,0,2));sheet(P,I*1.0,mixc[:,None,:])
        hs=surf(t,np.zeros(1))[:,0]*1.75*on;L_=np.stack([X,np.full(n,yf),z0+hs],1);line(L_,(.95+.55*np.clip(hs,0,1)),mixc[:,None,:]**1.15,.026)
        V=np.linspace(0,1,24)[None];sheet(np.stack([np.broadcast_to(X[:,None],(n,24)),np.full((n,24),yf),z0+hs[:,None]*(1-V)],2),((1-V)**2*.26*sm(hs/.2)[:,None]),mixc[:,None,:])
        for i,(l,e0) in enumerate(ls): e=float(env(i,t));l.energy=e0*LE[i]*on*(e if i!=4 else .55+.45*(math.sin(t*21)>-.2))

if K=='kural':
    # the screen's own waves, traced from the plug-in, lift off the glass exactly as drawn, then unfurl into silk that runs out over the panel
    STILL=2.0;d_=np.load(ROOT+'kv.npz');vx=d_['x'].astype(float);v2=d_['v2'];ld_=d_['lead'];of=np.where((vx>618)&(vx<860),107.,124.5);YP=505.;n=1500;w=np.linspace(0,1,n);X0,X1=3.29,20.2;XT=X0+w**1.25*(X1-X0);XS=3.29+w*6.36
    def full(v):
        ok=np.isfinite(v);kz=np.hanning(5);kz/=kz.sum();q=np.interp(vx,vx[ok],v[ok]);j=np.where(ok)[0];g=np.where(np.diff(j)>12)[0]
        for i in g:
            a_,b_=j[i],j[i+1];u_=np.arange(a_,b_+1);s_=(u_-a_)/(b_-a_);q[a_:b_+1]=v[a_]+(v[b_]-v[a_])*s_*s_*(3-2*s_)
        return np.convolve(np.pad(q,2,'edge'),kz,'valid')
    gap=lambda X:np.maximum.reduce([sm((X*100-a_)/7)*sm((b_-X*100)/7) for a_,b_ in((325,605),(622,848),(880,972))])
    SRC=[full(ld_),full(v2-of),full(v2)];VC=[srgb(250,244,228)**1.15,srgb(150,218,238)**1.9,srgb(122,154,236)**1.9]
    yS=[np.interp(XS*100,vx,s) for s in SRC];kz_=np.hanning(181);kz_/=kz_.sum();yT=np.interp(XT*100,vx,SRC[0]);on=sm((XT-3.6)/4.2);ld,le=lamp((8,-3.4,2.6),70,(.45,.88,1),4)
    RB=((0,0,0,(1,1,1),1.5,1.),(1,.62,.55,(.10,.66,1),1,.5),(1,-.55,.95,(.12,1,.86),.85,.5),(2,1.15,1.45,(.30,.42,1),.75,.5),(2,-1.0,1.85,(.62,.50,1),.6,.5))
    def step(t):
        clear();X=XT;tt=t-.5
        for k,(s_,dy,dz,c,g_,sh) in enumerate(RB):
            draw=sm((t*3.6-w*1.0-.06*s_)/.10);q=max(0.,t-.30-.05*s_);up=1-math.exp(-q*7)*math.cos(q*7);y=yS[s_];far=.35+.65*w
            th=up*np.radians(10+34*far);qq=(YP-y)*S;A0=np.stack([XS,-YP*S+qq*np.cos(th),.07+up*(.05+.16*far)+qq*np.sin(th)],1)
            Y=-yT*S*(1-on)+(-3.9-.10*(X-7)+.26*np.sin(X*.95-tt*2.1))*on+dy*.8*on*(1+.12*np.sin(X*.8-tt*1.7+k));Z=.10+(.40*on+dz*.62*on)+.13*on*np.sin(X*1.6-tt*2.6+k*1.2);B0=np.stack([X,Y,Z],1)
            m=sm((t-.62-.42*(1-w)-.05*k)/.80);P0=A0+(B0-A0)*m[:,None];P0[:,2]+=.55*np.sin(np.pi*m)*w          # each wave keeps its wiggles while it stretches, and lets go of them last
            col=np.array(VC[s_])[None]*(1-m[:,None])+np.array(c,float)[None]*m[:,None];vis=draw*(gap(XS)*(1-sm((m-.22)/.5))+sm((m-.22)/.5));gg=g_*m+sh*(1-m)
            nv=26;V=np.linspace(0,1,nv)[None];tw=.55*np.sin(X*.85-tt*1.4+k*.9)*on;wd=(.05+.62*on*(1 if k else 1.15))*sm(m/.9)+.10*(1-m)*up
            P=np.stack([np.broadcast_to(P0[:,:1],(n,nv)),P0[:,1:2]+V*(wd*np.sin(tw))[:,None],P0[:,2:3]+V*(wd*np.cos(tw))[:,None]],2);fold=.55+.45*np.sin(X*2.3-tt*2+k);root=1-(1-sm((X-3.4)/1.6))*m*(k>0)
            I=(vis*gg*root)[:,None]*((1-V)**2.2*1.3+.16*(1+fold[:,None])*np.sin(np.pi*V)+.35*np.exp(-((V-1)/.05)**2))*.95*(.35+.65*m[:,None]);sheet(P,I,col[:,None,:],glossy=False)
            line(P0,vis*root*(gg*(4.6*m+1.5*(1-m))),col[:,None,:],.018,glossy=False)
            hz=vis*root*(1-m)*sh
            if hz.max()>.01:
                for r_,w_ in((.05,.22),(.13,.06)): strips(P0[None],(hz*w_)[None],col[None],r_,glossy=False)
        ld.energy=le*sm(t/.8)

if K=='ih1':
    # the field of the committed chain, out of the screen: each COMMIT sends a packet over and one more part of the field grows
    STILL=2.0;rg=np.random.default_rng(5);NO=np.array([[5.7,-7.5,.55],[6.7,-6.0,1.15],[7.8,-4.7,1.45],[9.2,-3.9,1.5],[10.8,-3.6,1.45]]);FC=np.array([(.10,.16,1.),(.16,.42,1.),(.42,.16,1.),(.80,.30,.95),(1.,.42,.55)]);T0=[-.6,.25,.62,1.0,1.38]
    ps=np.linspace(0,4,200);from math import comb
    def spl(s):   # Catmull-Rom through the nodes
        s=np.clip(np.asarray(s,float),0,3.9999);i=np.floor(s).astype(int);f=(s-i)[...,None];E_=np.vstack([2*NO[0]-NO[1],NO,2*NO[-1]-NO[-2]]);a,b_,c,d=E_[i],E_[i+1],E_[i+2],E_[i+3];return .5*((2*b_)+(-a+c)*f+(2*a-5*b_+4*c-d)*f**2+(-a+3*b_-3*c+d)*f**3)
    PH=rg.random((8,3))*6.28;KW=rg.normal(size=(8,3));KW/=np.linalg.norm(KW,axis=1,keepdims=True);KA=np.cross(KW,rg.normal(size=(8,3)));KF=np.array([.7,.9,1.2,1.6,2.1,2.8,3.6,4.6])
    def curl(P,t): # divergence-free swirl
        v=0
        for i in range(8): v=v+KA[i]*np.cos((P@KW[i])*KF[i]+PH[i,0]+t*(.5+.12*i))[...,None]/KF[i]**.55
        return v
    # strands along the chain
    M=900;s0=rg.random(M)*3.95-.1;ln=.55+rg.random(M)*1.1;az=rg.random(M)*6.28;ra=np.abs(rg.normal(size=M))*.95+.10;br=.35+rg.exponential(.65,M);KN=64;U_=np.linspace(0,1,KN)
    # loops that leave a node, bend round and come back
    J=5*150;jn=np.repeat(np.arange(5),150);AX=np.array([[-.5,.3,.8],[.9,-.2,.7],[-.4,.8,.7],[.5,-.7,.8],[.8,.4,.6]]);AX/=np.linalg.norm(AX,axis=1,keepdims=True);ax=AX[jn]+rg.normal(size=(J,3))*.10;ax/=np.linalg.norm(ax,axis=1,keepdims=True);sd=np.cross(ax,rg.normal(size=(J,3)));sd/=np.linalg.norm(sd,axis=1,keepdims=True);LL=.35+2.05*rg.random(J)**1.3;jb=.25+rg.exponential(.45,J)
    colat=lambda s:np.stack([np.interp(s,np.arange(5),FC[:,i]) for i in range(3)],-1)
    ls=[lamp(tuple(NO[i]+np.array([0,0,.4])),1,tuple(FC[i]/FC[i].max()),1.2) for i in range(5)]
    def step(t):
        clear();G_=np.array([sm((t-a)/.55)*(1+.35*hit(t,a+.18,4)) for a in T0]);puls=((t*2.3)%5.2)-.5
        s=s0[:,None]+ln[:,None]*U_[None];s=4.02-.12*np.logaddexp(0,(4.02-np.maximum(s,-.2))/.12)*1.0 if 0 else np.clip(s,-.2,3.98);C=spl(s);wob=np.stack([np.cos(az),np.sin(az),.75*np.sin(az*2+1)],1)[:,None]*(ra[:,None]*(.55+.45*np.sin(s*2.2+az[:,None])))[...,None];P=C+wob;P=P+.30*curl(P,t)+.10*curl(P*2.7+3,t*1.4);g=np.interp(s,np.arange(5),np.clip(G_,0,2));front=np.interp(t,[a+.25 for a in T0],np.arange(5)+.35);vis=sm((front+.35-s)/.5)
        end=np.sin(np.pi*U_)[None]**.8;pl=1+3.2*np.exp(-((s-puls)/.22)**2);P[...,2]=.03+.16*np.logaddexp(0,(P[...,2]-.03)/.16);near=np.exp(-(ra/.9)**2)[:,None]*.55+.30;strips(P,br[:,None]*end*g*vis*pl*near*.34,colat(np.clip(s,0,4)),.011+.006*(br[:,None]>1.4))
        th=np.linspace(.10,np.pi-.10,KN)[None];gg=G_[jn][:,None];r=LL[:,None]*np.sin(th)**2*np.clip(gg,0,1.4);Q_=NO[jn][:,None]+(r*np.cos(th))[...,None]*ax[:,None]*1.15+(r*np.sin(th))[...,None]*sd[:,None];Q_=Q_+.075*curl(Q_,t)*np.sin(th)[...,None];Q_[...,2]=.03+.16*np.logaddexp(0,(Q_[...,2]-.03)/.16);strips(Q_,jb[:,None]*np.clip(gg,0,1.5)*(.25+.75*np.sin(th))*sm(r/.35)*(1+1.8*np.exp(-((jn[:,None]-puls)/.3)**2))*.20,colat(np.broadcast_to(jn[:,None]+.25*(np.sin(th)-.5),r.shape).clip(0,4)),.009)
        z_=slice(0,150);strips(P[z_],np.full((150,1),.030)*end*g[z_]*vis[z_]*pl[z_],colat(np.clip(s[z_],0,4)),.26,glossy=False)      # a veil round the strands
        # the packet: from COMMIT to its place in the chain
        for i in range(1,5):
            w=(t-(T0[i]-.42))/.50
            if 0<w<1.25:
                p0=np.array([1.24,-8.55,.06]);p3=NO[i];u_=np.linspace(max(0,w-.42),min(1,w),70)[None];m_=22;of=np.random.default_rng(i).normal(size=(m_,3))*.10;u3=u_[...,None];c1=p0+np.array([1.6,.3,1.5]);c2=p3+np.array([-2.2,-1.0,.5]);B_=(1-u3)**3*p0+3*(1-u3)**2*u3*c1+3*(1-u3)*u3**2*c2+u3**3*p3;B_=B_+of[:,None]*np.sin(np.pi*u3)**.7*1.6+.10*curl(B_*1.3,t*2)*np.sin(np.pi*u3);strips(B_,np.broadcast_to(np.linspace(0,1,70)[None]**2*np.linspace(1,.25,70)[None]**.5*1.9*(1 if w<1 else (1.25-w)*4),(m_,70)),np.broadcast_to(FC[i],(m_,70,3)),.013)
        a_=sum(hit(t,x-.42,5) for x in T0[1:]);bx=np.linspace(.32,2.12,40);V=np.linspace(-.20,.20,10)[None];sheet(np.stack([np.broadcast_to(bx[:,None],(40,10)),-8.55+np.broadcast_to(V,(40,10)),np.full((40,10),.025)],2),np.full((40,10),.05+.9*a_),(.42,.30,1.),glossy=False)
        for i,(l,e0) in enumerate(ls): l.energy=e0*26*float(np.clip(G_[i],0,1.6))
