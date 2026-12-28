def band(path,x0,x1,y0,y1,dark,n):
    '''the waveform the app draws, read from its own screenshot'''
    from PIL import Image
    a=np.asarray(Image.open(path).convert('L'),float)[y0:y1,x0:x1];m=(a<dark) if dark>0 else (a>-dark);h=m.sum(0).astype(float);xs=np.linspace(0,len(h)-1,n);w=max(1,len(h)//n);h=np.array([h[max(0,int(x)-w//2):int(x)+w//2+1].max() for x in xs]);return h/h.max()
def tcard(C,U_,V_,path,uv,I):
    '''a piece of the app's own screen, as light'''
    m=bpy.data.materials.new('card');m.use_nodes=True;nt=m.node_tree;nt.nodes.clear();q=nt.nodes.new;L=nt.links.new;o=q('ShaderNodeOutputMaterial');e=q('ShaderNodeEmission');t=q('ShaderNodeBsdfTransparent');t.inputs[0].default_value=(.10,.07,.08,1);ad=q('ShaderNodeAddShader');im=q('ShaderNodeTexImage');im.image=bpy.data.images.load(path,check_existing=True);im.interpolation='Cubic';tc=q('ShaderNodeTexCoord');L(tc.outputs['UV'],im.inputs[0]);L(im.outputs[0],e.inputs[0]);e.inputs[1].default_value=I;L(t.outputs[0],ad.inputs[0]);L(e.outputs[0],ad.inputs[1]);L(ad.outputs[0],o.inputs[0])
    C,U_,V_=map(np.array,(C,U_,V_));me=bpy.data.meshes.new('fx');me.from_pydata([tuple(gc(p)) for p in(C-U_-V_,C+U_-V_,C+U_+V_,C-U_+V_)],[],[(0,1,2,3)]);me.uv_layers.new();x0,y0,x1,y1=uv
    for i,p in enumerate(((x0,1-y1),(x1,1-y1),(x1,1-y0),(x0,1-y0))): me.uv_layers[0].data[i].uv=p
    me.materials.append(m);ob=link(bpy.data.objects.new('fx',me));ob.visible_shadow=False;FX.append(ob);return ob

if K=='sample':
    # the recording comes apart into its 16 slices; each flies to its pad, lands, and the pad lights
    STILL=1.62;WX0,WX1,WY=60,737,232;N_=40;env=band(T+'pads.jpg',WX0,WX1,185,282,175,16*N_)**.9;ORD=[0,5,10,3,8,13,2,7,12,1,15,6,11,4,14,9];ld,le=lamp((4,-8.5,2.6),46,(1,.88,.72),4);WH=np.array([1.,.86,.66]);PZ=.30
    sw=(WX1-WX0)*S/16;base=[np.array([WX0*S+sw*(i+.5),-WY*S,.10]) for i in range(16)]
    def step(t):
        clear();tot=0
        for i,(o,cx,cy,hw) in enumerate(PADS):
            t0=.12+ORD.index(i)*.088;w=sm((t-t0)/.62);land=t0+.60;hh=hit(t,land,5.5);dip=.10*hit(t,land,9)*(1 if t>=land else 0);o.location.z=-dip*u;lit=(.46+1.5*hh)*float(t>=land);tot+=hh
            up=sm((t+.1)/.35)*(1-w);A0=base[i];B0=np.array([cx,cy,PZ+.06-dip]);C=A0*(1-w)+B0*w;C[2]+=2.5*math.sin(math.pi*w)*(1+.25*math.sin(i*2.1))+.22*up;C[0]+=.7*math.sin(math.pi*w)*math.cos(i*1.7);hx=(sw*.46)*(1-w)+hw*.70*w;hy=(.46)*(1-w)+hw*.52*w
            e=env[i*N_:(i+1)*N_];X=np.linspace(-1,1,N_);V=np.linspace(-1,1,17);tl=math.pi*.42*math.sin(math.pi*w);yaw=.5*math.sin(math.pi*w)*math.sin(i*1.3);ax=np.array([math.cos(yaw),math.sin(yaw),0]);ay=np.array([-math.sin(yaw)*math.cos(tl),math.cos(yaw)*math.cos(tl),math.sin(tl)])
            P=C+(X[:,None,None]*hx)*ax+(V[None,:,None]*(np.maximum(e,.05)[:,None]*hy)[...,None])*ay;I=np.broadcast_to(1.35+.9*np.abs(V)[None]**4,(N_,17))*(.55+1.0*math.sin(math.pi*min(w,1))+.8*hh+(.02 if t>=land else 0));sheet(P,I,WH)
            fr=np.stack([np.array([-1,1,1,-1,-1.]),np.array([-1,-1,1,1,-1.])],1);s_=np.linspace(0,4,81);q=np.stack([np.interp(s_,range(5),fr[:,j]) for j in(0,1)],1);line(C+q[:,:1]*hx*1.12*ax+q[:,1:]*hy*1.12*ay,np.full(81,(.5+.5*math.sin(math.pi*w))*sm((t-t0+.2)/.2)*float(t<land)*.7),WH,.006)
            if 0<w<1:      # the way it came
                ww=np.linspace(max(0,w-.30),w,40);Q_=A0[None]*(1-ww[:,None])+B0[None]*ww[:,None];Q_[:,2]+=2.5*np.sin(np.pi*ww)*(1+.25*math.sin(i*2.1));Q_[:,0]+=.7*np.sin(np.pi*ww)*math.cos(i*1.7);r_=np.linspace(0,1,40);V2=np.linspace(-1,1,7)[None];sheet(Q_[:,None]+V2[...,None]*hx*.9*ax,(r_[:,None]**2*.30)*(1-V2**2),WH,glossy=False)
            if lit>0:
                g=np.linspace(-1,1,25);AA,BB=np.meshgrid(g,g,indexing='ij');d=(np.abs(AA)**6+np.abs(BB)**6)**(1/6);sheet(np.stack([cx+AA*hw*.97,cy+BB*hw*.97,np.full(AA.shape,PZ+.012-dip)],2),(np.clip(1-d,0,1)**.5*.10+.55*np.exp(-((d-.93)/.075)**2))*lit*(d<1.0),WH,glossy=False)
                g=np.linspace(-1.9,1.9,31);AA,BB=np.meshgrid(g,g,indexing='ij');d=(np.abs(AA)**5+np.abs(BB)**5)**.2;sheet(np.stack([cx+AA*hw,cy+BB*hw,np.full(AA.shape,.030)],2),np.exp(-np.clip(d-1,0,9)*4.5)*sm((1.9-d)/.4)*.26*lit*(d>.92),WH,glossy=False)
        ld.energy=le*(.25+min(1.2,tot*.5))

if K=='gallery':
    # every recording is one groove: the list rises off the phone, bends round and becomes a record made of light; the one playing glows
    STILL=1.95;rg=np.random.default_rng(9);NG=16;n=900;th=np.linspace(0,2*np.pi,n);C0=np.array([4.3,-6.5,2.75]);e1=np.array([.955,.295,0.]);e2=np.array([-.20,.74,.64]);e2/=np.linalg.norm(e2);nn=np.cross(e1,e2);R=np.linspace(3.25,.98,NG);PL=6;ld,le=lamp((4,-7,3.2),70,(.96,.97,1),4);WS=np.array([.86,.92,1.]);WP=np.array([1.,.93,.82])
    ENV=[];
    for k in range(NG): b_=2*np.pi/rg.choice([8,12,16]);q_=np.abs(nz(th*26+k*7,k,3)-.42)*1.5+.25;ENV.append(np.clip(q_*(.35+.65*np.exp(-((th%b_)/b_)*2.6))*(.55+.45*np.sin(th*rg.integers(1,4)+k)**2)*np.clip(np.minimum(th,2*np.pi-th)/.08,0,1),.03,1))
    rowy=lambda k:-(520+140.5*k)*S if k<8 else -(520+140.5*(k%8))*S
    def step(t):
        clear();spin=t*.55+.35*math.sin(t*.7)
        for k in range(NG):
            m=sm((t-.10-.055*k)/.95);vis=sm((t+.05-.03*k)/.25)*(1 if k<8 else m);p=k==PL;e=ENV[k];a_=th+spin*(1 if p else 1-.018*k)-1.2;A0=np.stack([.75+th/(2*np.pi)*6.4,np.full(n,rowy(k)),np.full(n,.10+.5*math.sin(math.pi*m)*(1-m))],1);rad=R[k];amp=(.30 if p else .145)
            B0=C0+rad*np.cos(a_)[:,None]*e1+rad*np.sin(a_)[:,None]*e2;P0=A0*(1-m)+B0*m;P0[:,2]+=1.1*math.sin(math.pi*m);out=(np.array([0,1,0.])[None]*(1-m)+m*(np.cos(a_)[:,None]*e1+np.sin(a_)[:,None]*e2));V=np.linspace(-1,1,9);P=P0[:,None]+(V[None,:]*(e*amp*(1+.4*(1-m)))[:,None])[...,None]*out[:,None]
            pr=(t*.30+.10)%1.;w=th/(2*np.pi);play=(sm((pr-w)/.004) if p else 0);g_=(.30+(1.5*play if p else 0)+(.25 if p else 0));I=np.broadcast_to(1-.35*np.abs(V)[None],(n,9))*np.broadcast_to(np.asarray(g_)*vis,(n,))[:,None];c=WP if p else WS;sheet(P,I,c)
            line(P0,np.broadcast_to(np.asarray((.55+2.2*play) if p else .30)*vis,(n,)),c,.012 if p else .007)
            if p:
                j=int(pr*(n-1));for_=P0[j];g=np.linspace(-1,1,21);AA,BB=np.meshgrid(g,g,indexing='ij');d=np.hypot(AA,BB);sheet(for_+(AA[...,None]*e1+BB[...,None]*e2)*.42,(np.exp(-(d/.14)**2)*9+np.exp(-d*5)*.8)*(d<1)*vis,WP,glossy=False)
                s_=np.linspace(0,1,40);o_=out[j];line(for_+s_[:,None]*(3.62-rad)*o_*m,(1-s_)*1.6*m,WP,.010)       # the needle of light
        a_=th;ring=lambda r,I_,w_:line(C0+r*np.cos(a_)[:,None]*e1+r*np.sin(a_)[:,None]*e2,np.full(n,I_*sm((t-1.0)/.5)),WS,w_);ring(.34,.9,.010);ring(.80,.35,.007);ring(3.62,.40,.007);ld.energy=le*sm((t-.3)/.9)

if K=='arai':
    # the track stands up off the page; every comment is a pin of light at the exact moment it is about, and an earlier version shows through behind
    STILL=1.85;NB=230;W0,W1,WY=5.24,14.46,-5.77;e=band(T+'comments.jpg',524,1446,538,618,-105,NB);x=np.linspace(W0,W1,NB);rg=np.random.default_rng(2);e2_=np.clip(np.convolve(e,np.ones(5)/5,'same')*(.62+.55*nz(np.arange(NB)*.07,3)),.05,1.1);RO=srgb(236,92,132)**1.05;WH=np.array([1.,.94,.92]);ld,le=lamp((9.5,-6.2,1.8),75,(1,.42,.60),4);PH=.62
    PINS=[(.0275,1.0,2.35,(523,848,762,922),.62),(.62,1.42,2.05,(664,775,764,812),.42)]
    def bars(h,y,zb,I,c,w=.0125):
        P=np.zeros((NB*1,2,3));V=np.array([0,1.]);n=NB;pts=np.zeros((n,8,3));pts[:,:,0]=x[:,None];pts[:,:,1]=y;pts[:,:,2]=zb+np.linspace(0,1,8)[None]*h[:,None];strips(pts,np.asarray(I)[:,None]*np.linspace(.55,1.25,8)[None],np.broadcast_to(c,(n,8,3)),w)
    def step(t):
        clear();w=(x-W0)/(W1-W0);on=sm((t*1.5-w*.75)/.35);bn=1+.10*np.sin(t*9-w*26);h=e*1.55*on*(1+.10*np.sin(t*9.-w*40));pl=.08+t*.27;play=.75+1.9*np.exp(-((w-pl)/.018)**2)+.55*(w<pl);bars(h,WY,.03,on*play*1.15,WH);bars(e*.30*on,WY-.02,.02,on*.35,WH)
        g=sm((t-.55)/.7)
        for q_,(dy,dz,a) in enumerate(((.85,.18,.60),(1.70,.36,.28))): bars(e2_*1.55*g*(1+.1*q_)*np.roll(on,0),WY+dy*g,.03+dz*g,np.full(NB,a*g),RO)
        sx=np.linspace(0,1,2);X_=W0+(W1-W0)*pl;s_=np.linspace(0,1,30);line(np.stack([np.full(30,X_),np.full(30,WY),.03+s_*1.95],1),(1-s_)**.6*2.6*sm(t/.4),WH,.011)
        for f,t0,hz,(cx0,cy0,cx1,cy1),wd in PINS:
            k=sm((t-t0)/.35);X_=W0+(W1-W0)*f;bz=1-math.exp(-max(0,t-t0)*6)*math.cos(max(0,t-t0)*9) if t>t0 else 0;H=hz*bz
            if k<=0: continue
            line(np.stack([np.full(30,X_),np.full(30,WY),.03+s_*H],1),2.6*k*(.35+.65*s_),RO,.014);gg=np.linspace(-1,1,21);AA,BB=np.meshgrid(gg,gg,indexing='ij');d=np.hypot(AA,BB)
            sheet(np.stack([X_+AA*.5,WY+BB*.5,np.full(AA.shape,.035)],2),(np.exp(-(d/.12)**2)*6+np.exp(-d*4)*.55)*(d<1)*k,RO,glossy=False)
            asp=(cy1-cy0)/(cx1-cx0);U_=np.array([1.,.0,0])*wd*1.75;V_=np.array([0,.10,.99])*wd*1.75*asp;C=np.array([X_+wd*1.75+.10,WY,H+.02]);tcard(C,U_,V_,T+'comments.jpg',(cx0/1600,cy0/1075,cx1/1600,cy1/1075),1.55*k)
            b_=np.array([[-1.06,-1.18],[1.04,-1.18],[1.04,1.18],[-1.06,1.18],[-1.06,-1.18]]);s2=np.linspace(0,4,121);q=np.stack([np.interp(s2,range(5),b_[:,j]) for j in(0,1)],1);line(C+q[:,:1]*U_+q[:,1:]*V_,np.full(121,1.0*k),RO,.009)
            vv=np.linspace(-1.12,1.12,9);UU,VV=np.meshgrid(np.linspace(-1.03,1.0,9),vv,indexing='ij');sheet(C-np.array([0,-.02,0])+UU[...,None]*U_+VV[...,None]*V_,np.full(UU.shape,.10*k),RO,glossy=False)
        ld.energy=le*(.3+.7*on.mean())
