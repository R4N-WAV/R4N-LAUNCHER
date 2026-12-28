import numpy as np
from mathutils import Vector,Matrix,Euler
sc=bpy.context.scene;FPS=24;bpy.context.view_layer.update();u=1/G[0];ROOT='/tmp/claude-0/s/081460740519/scratchpad/hw/'
ease=lambda t:1-(1-min(1,max(0,t)))**3
sm=lambda x:(lambda v:v*v*(3-2*v))(np.clip(x,0,1))
hit=lambda t,t0,k:math.exp(-(t-t0)*k) if t>=t0 else 0.
FX=[]
def clear():
    for o in FX:
        d=o.data;bpy.data.objects.remove(o)
        if isinstance(d,bpy.types.Mesh) and d.users==0: bpy.data.meshes.remove(d)
    FX.clear()
def gc(P): P=np.asarray(P,np.float64);return np.stack([(P[...,0]-G[1])/G[0],(P[...,1]-G[2])/G[0],P[...,2]/G[0]],-1)
_gm=None
def glowmat():       # light with no surface: adds to what is behind it
    global _gm
    if _gm: return _gm
    m=bpy.data.materials.new('fxlight');m.use_nodes=True;nt=m.node_tree;nt.nodes.clear();o=nt.nodes.new('ShaderNodeOutputMaterial');t=nt.nodes.new('ShaderNodeBsdfTransparent');e=nt.nodes.new('ShaderNodeEmission');a=nt.nodes.new('ShaderNodeAttribute');a.attribute_name='L';ad=nt.nodes.new('ShaderNodeAddShader');nt.links.new(a.outputs['Color'],e.inputs[0]);nt.links.new(t.outputs[0],ad.inputs[0]);nt.links.new(e.outputs[0],ad.inputs[1]);nt.links.new(ad.outputs[0],o.inputs[0]);_gm=m;return m
def sheet(P,I,col,raw=False,glossy=True):
    '''P[nu,nv,3] points, I[nu,nv] light, col rgb or [nu,nv,3]'''
    P=np.asarray(P);nu,nv=P.shape[:2];V=(P if raw else gc(P)).reshape(-1,3).astype(np.float32);C=(np.asarray(I)[...,None]*np.broadcast_to(np.asarray(col,float),(nu,nv,3))).reshape(-1,3)
    i=np.arange((nu-1)*nv).reshape(nu-1,nv)[:,:-1].ravel();f=np.stack([i,i+nv,i+nv+1,i+1],1).astype(np.int32)
    me=bpy.data.meshes.new('fx');me.vertices.add(len(V));me.vertices.foreach_set('co',V.ravel());me.loops.add(f.size);me.loops.foreach_set('vertex_index',f.ravel());me.polygons.add(len(f));me.polygons.foreach_set('loop_start',np.arange(0,f.size,4,dtype=np.int32));me.update();me.polygons.foreach_set('use_smooth',[True]*len(f))
    at=me.color_attributes.new('L','FLOAT_COLOR','POINT');at.data.foreach_set('color',np.concatenate([C,np.ones((len(C),1))],1).astype(np.float32).ravel());me.materials.append(glowmat());o=link(bpy.data.objects.new('fx',me));o.visible_shadow=False;o.visible_glossy=glossy;FX.append(o);return o
def line(P,I,col,r=.012,raw=False,glossy=True):   # a thin glowing thread, soft at its edge
    P=np.asarray(P,float);T=np.gradient(P,axis=0);T/=np.linalg.norm(T,axis=1,keepdims=True)+1e-9;up=np.array([.05,.03,1.]);A=np.cross(T,up);A/=np.linalg.norm(A,axis=1,keepdims=True)+1e-9;Bn=np.cross(T,A);th=np.linspace(0,2*np.pi,9);Q_=P[:,None]+r*(np.cos(th)[None,:,None]*A[:,None]+np.sin(th)[None,:,None]*Bn[:,None]);return sheet(Q_,np.repeat(np.asarray(I,float)[:,None],9,1),col,raw,glossy)
def nz(x,seed=0,oct=4):       # smooth 1-D noise
    x=np.asarray(x,float);v=0;a=1
    for o in range(oct):
        i=np.floor(x).astype(int);f=x-i;f=f*f*(3-2*f);h=lambda k:np.modf(np.sin((k+seed*57+o*131)*12.9898)*43758.5453)[0]%1.;v=v+a*(h(i)*(1-f)+h(i+1)*f);x=x*2.03;a*=.5
    return v/1.9
def lamp(loc,e,c,size=.3):
    l=bpy.data.lights.new('fxl','AREA');l.size=size*u;l.color=c;l.energy=0;o=link(bpy.data.objects.new('fxl',l));o.location=gp(loc);o.visible_camera=False;o.visible_glossy=False;return l,e*u*u
def bounds(o):
    c=[o.matrix_world@Vector(b) for b in o.bound_box];return np.array([[min(v[i] for v in c) for i in range(3)],[max(v[i] for v in c) for i in range(3)]])
def mats(o): return [m.name.split('.')[0] for m in (getattr(o.data,'materials',None) or []) if m]
# display lettering no longer doubles itself in the glass under it
for o in bpy.data.objects:
    if o.type in('CURVE','FONT') and not o.name.startswith(('vflux','tube')):
        for m in o.data.materials:
            b=m and m.use_nodes and next((n for n in m.node_tree.nodes if n.type=='BSDF_PRINCIPLED'),None)
            if b and b.inputs['Emission Strength'].default_value>.4 and max(b.inputs['Emission Color'].default_value[:3])>.05: o.visible_glossy=False;break
STILL=1.2;CP=((.7,.35,-.45),(0,-.022,.014))
if K=='thudi':
    STILL=1.86;HS=[(.30,(648,1107),1.),(.80,(835,915),.8),(1.05,(462,723),.7),(1.55,(648,1107),1.),(1.62,(275,1107),.9),(2.05,(835,915),.85),(2.30,(462,723),.75)];pads=[]
    for o in bpy.data.objects:
        if o.name.startswith('box') and 'rb' in mats(o) and 1.3<o.dimensions.x<1.7: b=bounds(o);pads.append((o,(b[0]+b[1])/2,o.location.z))
    ns_=[];m=mat('pad',(.115,.115,.112),.8,bump=(220,.12));nt=m.node_tree;N=nt.nodes.new;Lk=nt.links.new
    def ringnode(nt):   # light that spreads from the strike, through every pad it reaches
        N=nt.nodes.new;Lk=nt.links.new;geo=N('ShaderNodeNewGeometry');S_=None;out=[]
        def M(op,a,b=0):
            n=N('ShaderNodeMath');n.operation=op
            for i,v in enumerate((a,b)):
                if isinstance(v,(int,float)): n.inputs[i].default_value=v
                else: Lk(v,n.inputs[i])
            return n.outputs[0]
        for k in range(4):
            c=N('ShaderNodeCombineXYZ');d=N('ShaderNodeVectorMath');d.operation='DISTANCE';Lk(geo.outputs['Position'],d.inputs[0]);Lk(c.outputs[0],d.inputs[1]);D=d.outputs['Value'];R=N('ShaderNodeValue');A=N('ShaderNodeValue');F=N('ShaderNodeValue')
            q=M('DIVIDE',M('SUBTRACT',D,R.outputs[0]),.34);w=M('EXPONENT',M('MULTIPLY',M('MULTIPLY',q,q),-1));tr=M('MULTIPLY',M('LESS_THAN',D,R.outputs[0]),M('EXPONENT',M('MULTIPLY',M('SUBTRACT',R.outputs[0],D),-1.5)));ring=M('MULTIPLY',M('ADD',w,M('MULTIPLY',tr,.35)),A.outputs[0]);core=M('MULTIPLY',M('EXPONENT',M('MULTIPLY',M('MULTIPLY',D,D),-1.5)),F.outputs[0]);v=M('ADD',ring,core);S_=v if S_ is None else M('ADD',S_,v);out.append((c,R,A,F))
        return S_,out
    def lit(m,es):
        nt=m.node_tree;s_,q=ringnode(nt);b=nt.nodes['Principled BSDF'];x=nt.nodes.new('ShaderNodeMath');x.operation='MULTIPLY';x.inputs[1].default_value=es;nt.links.new(s_,x.inputs[0]);nt.links.new(x.outputs[0],b.inputs['Emission Strength']);rp=nt.nodes.new('ShaderNodeValToRGB');rp.color_ramp.elements[0].color=(1,.05,.008,1);rp.color_ramp.elements[1].color=(1,.42,.16,1);rp.color_ramp.elements[1].position=.9;nt.links.new(s_,rp.inputs[0]);nt.links.new(rp.outputs[0],b.inputs['Emission Color']);ns_.append(q)
    lit(m,1.7)
    for o,c,z0 in pads: o.data.materials.clear();o.data.materials.append(m)
    ug=mat('gap',(.01,.01,.01),.6);lit(ug,3.6);x0=min(c[0] for o,c,z in pads)-.86;x1=max(c[0] for o,c,z in pads)+.86;y0=min(c[1] for o,c,z in pads)-.86;y1=max(c[1] for o,c,z in pads)+.86;bm=bmesh.new();bm.faces.new([bm.verts.new(p) for p in((x0,y0,-.045),(x1,y0,-.045),(x1,y1,-.045),(x0,y1,-.045))]);obj(bm,'gap',ug)
    def step(t):
        live=[h for h in HS if t>=h[0]][-4:]
        for q in ns_:
            for k,(c,R,A,F) in enumerate(q):
                if k<len(live): h,(cx,cy),a=live[k];d=t-h;c.inputs[0].default_value=cx*S;c.inputs[1].default_value=-cy*S;c.inputs[2].default_value=.1;R.outputs[0].default_value=d*6.4;A.outputs[0].default_value=1.5*a*math.exp(-d*2.0);F.outputs[0].default_value=2.4*a*math.exp(-d*5.5)
                else: A.outputs[0].default_value=0;F.outputs[0].default_value=0
        for o,c,z0 in pads:
            z=0
            for h,(cx,cy),a in HS:
                d=math.hypot(c[0]-cx*S,c[1]+cy*S);q=t-h-d/6.4
                if q>0: z+=a*((-.11*math.exp(-q*11)) if d<.3 else .085*math.exp(-d*.16)*math.exp(-q*6)*math.sin(q*17))
            o.location.z=z0+z
if K=='x':
    STILL=.72;H=[.55,1.75]
    for l_ in [o for o in bpy.data.objects if o.type=='LIGHT']: l_.data.energy*=0.55;am=bpy.data.materials['amber'].node_tree;no=next(n for n in am.nodes if n.type=='TEX_NOISE');mp=next(n for n in am.nodes if n.type=='MAPPING');bs=am.nodes['Principled BSDF'];no.noise_dimensions='4D';D0=no.inputs['Distortion'].default_value
    N=am.nodes.new;geo=N('ShaderNodeNewGeometry');sx=N('ShaderNodeSeparateXYZ');am.links.new(geo.outputs['Position'],sx.inputs[0]);tb=bounds(bpy.data.objects['vflux_core']);LX0,LX1=tb[0][0],tb[1][0]
    def M(op,a,b=0,c=None):
        n=N('ShaderNodeMath');n.operation=op
        for i,v in enumerate((a,b,c)):
            if v is None: continue
            if isinstance(v,(int,float)): n.inputs[i].default_value=v
            else: am.links.new(v,n.inputs[i])
        return n.outputs[0]
    amp=N('ShaderNodeValue');base=N('ShaderNodeValue');ph=M('MULTIPLY',M('SUBTRACT',sx.outputs[0],float(LX0)),float(math.pi*5/(LX1-LX0)));sn=M('SINE',ph);band=M('POWER',M('MULTIPLY',sn,sn),4.0);am.links.new(M('ADD',base.outputs[0],M('MULTIPLY',amp.outputs[0],band)),bs.inputs['Emission Strength'])
    l=bpy.data.lights.new('ca','SPOT');l.spot_size=math.radians(105);l.spot_blend=.9;l.color=(1,.50,.14);l.shadow_soft_size=.02*u;l.use_nodes=True;nt=l.node_tree;em=next(n for n in nt.nodes if n.type=='EMISSION');q=nt.nodes.new;K_=nt.links.new;tc=q('ShaderNodeTexCoord');mq=q('ShaderNodeMapping');mq.inputs['Scale'].default_value=(5,5,5);w=q('ShaderNodeTexNoise');w.noise_dimensions='4D';w.inputs['Scale'].default_value=1.3;ad=q('ShaderNodeVectorMath');ad.operation='MULTIPLY_ADD';ad.inputs[1].default_value=(1.1,)*3;vo=q('ShaderNodeTexVoronoi');vo.voronoi_dimensions='4D';vo.feature='SMOOTH_F1';vo.inputs['Smoothness'].default_value=.5;vo.inputs['Scale'].default_value=1.5;pw=q('ShaderNodeMath');pw.operation='POWER';pw.inputs[1].default_value=6;mu=q('ShaderNodeMath');mu.operation='MULTIPLY';mu.inputs[1].default_value=9
    K_(tc.outputs['Normal'],mq.inputs[0]);K_(mq.outputs[0],w.inputs['Vector']);K_(w.outputs['Color'],ad.inputs[0]);K_(mq.outputs[0],ad.inputs[2]);K_(ad.outputs[0],vo.inputs['Vector']);K_(vo.outputs['Distance'],pw.inputs[0]);K_(pw.outputs[0],mu.inputs[0]);K_(mu.outputs[0],em.inputs['Strength'])
    ca=link(bpy.data.objects.new('ca',l));ca.location=gp((8,-4.6,3.4));ca.rotation_euler=(Vector(gp((8.2,-6.4,.6)))-Vector(gp((8,-4.6,3.4)))).to_track_quat('-Z','Y').to_euler();ca.visible_camera=False
    kn=[(o,o.location.copy()) for o in bpy.data.objects if o.name.startswith(('cap','ptr','skirt'))]
    # the standing wave throws bars of light out of the tube, over the panel
    def step(t):
        e=sum(hit(t,h,1.9) for h in H);wob=sum(hit(t,h,1.9)*math.cos((t-h)*11) for h in H);no.inputs['W'].default_value=t*.30+.75*sum(ease((t-h)/1.0) for h in H if t>h);no.inputs['Distortion'].default_value=D0*(1+1.1*e);mp.inputs['Location'].default_value=(-t*.3,0,0);base.outputs[0].default_value=.40-.25*min(1,e);amp.outputs[0].default_value=1.3+7.0*e*(.62+.38*wob/max(e,1e-6))
        l.energy=430*u*u*(.30+2.1*e);w.inputs['W'].default_value=t*.8;vo.inputs['W'].default_value=t*.9
        for i,(o,p) in enumerate(kn): o.location=p+Vector((.012*e*math.sin(t*57+i),.012*e*math.cos(t*49+i*2),0))
        clear();c=(tb[0]+tb[1])/2;R=(tb[1][1]-tb[0][1])/2
        for k in range(5):
            X=LX0+(LX1-LX0)*(k+.5)/5;W=(LX1-LX0)/5*.42;U=np.linspace(-1,1,26)[:,None];V=np.linspace(0,1,50)[None];
            for a in np.linspace(-.95,-.25,5):
                rr=R*1.05+V*2.6;P=np.stack([np.broadcast_to(X+U*W*(1+V*.9),(26,50)),np.broadcast_to(c[1]+rr*math.cos(math.pi+a*-1),(26,50)),np.broadcast_to(c[2]+rr*math.sin(a)*.55,(26,50))],2);I=(1-U**2)**2*(1-V)**2.0*.26*e*(.7+.3*nz(U*6+t*2,k));P[...,2]=np.maximum(P[...,2],.66);sheet(P,I,(1,.40,.09),raw=True,glossy=False)
if K=='ninaivu':
    STILL=2.05
    for l_ in [o for o in bpy.data.objects if o.type=='LIGHT']: l_.data.energy*=0.62
    ct=bpy.data.objects['cart'];TC=.62;EC=[TC+i*.40 for i in range(5)];ct.location.x=0;bpy.context.view_layer.update()
    parts=[o for o in bpy.data.objects if o.parent==ct and o.name.split('.')[0] in('shell','label','k','cap','rib','housing')]
    TINT=[(1,.34,.05),(1,.55,.10),(.75,.85,.25),(.25,.90,.55),(.10,.70,.75)];gm=[]
    lab=next(m for o in parts if o.name.startswith('label') for m in o.data.materials);im=next(n.image for n in lab.node_tree.nodes if n.type=='TEX_IMAGE')
    for c in TINT:      # a repeat: only the light on its edges, and its label
        m=bpy.data.materials.new('ghost');m.use_nodes=True;nt=m.node_tree;nt.nodes.clear();q=nt.nodes.new;L_=nt.links.new;o_=q('ShaderNodeOutputMaterial');t_=q('ShaderNodeBsdfTransparent');e_=q('ShaderNodeEmission');lw=q('ShaderNodeLayerWeight');lw.inputs[0].default_value=.30;bv=q('ShaderNodeBevel');bv.samples=4;bv.inputs['Radius'].default_value=3.2;ge=q('ShaderNodeNewGeometry');dt=q('ShaderNodeVectorMath');dt.operation='DOT_PRODUCT';L_(bv.outputs[0],dt.inputs[0]);L_(ge.outputs['Normal'],dt.inputs[1]);ed=q('ShaderNodeMapRange');ed.inputs[1].default_value=.995;ed.inputs[2].default_value=.80;L_(dt.outputs['Value'],ed.inputs[0]);tc=q('ShaderNodeTexCoord');mp=q('ShaderNodeMapping');mp.inputs['Scale'].default_value=(1/1200,1/544,1);mp.inputs['Location'].default_value=(.5,.5,0);L_(tc.outputs['Object'],mp.inputs[0]);ti=q('ShaderNodeTexImage');ti.image=im;L_(mp.outputs[0],ti.inputs[0]);a1=q('ShaderNodeMath');a1.operation='MULTIPLY_ADD';L_(ti.outputs['Alpha'],a1.inputs[0]);a1.inputs[1].default_value=.22;a1.inputs[2].default_value=.035;a2=q('ShaderNodeMath');a2.operation='ADD';L_(a1.outputs[0],a2.inputs[0]);L_(ed.outputs[0],a2.inputs[1]);g_=q('ShaderNodeMath');g_.operation='MULTIPLY';L_(a2.outputs[0],g_.inputs[0]);L_(g_.outputs[0],e_.inputs[1]);e_.inputs[0].default_value=(*c,1);as_=q('ShaderNodeAddShader');L_(t_.outputs[0],as_.inputs[0]);L_(e_.outputs[0],as_.inputs[1]);L_(as_.outputs[0],o_.inputs[0]);gm.append((m,g_))
        nt.links.remove(o_.inputs[0].links[0]);pb=q('ShaderNodeBsdfPrincipled');mxr=q('ShaderNodeMix');mxr.data_type='RGBA';mxr.inputs[6].default_value=(*[v*.75 for v in c],1);L_(ti.outputs['Color'],mxr.inputs[7]);L_(ti.outputs['Alpha'],mxr.inputs[0]);L_(mxr.outputs[2],pb.inputs['Base Color']);pb.inputs['Roughness'].default_value=.22;L_(mxr.outputs[2],pb.inputs['Emission Color']);pb.inputs['Emission Strength'].default_value=.30;al=q('ShaderNodeMath');al.operation='MULTIPLY_ADD';L_(ed.outputs[0],al.inputs[0]);al.inputs[1].default_value=.60;al.inputs[2].default_value=.42;al2=q('ShaderNodeMath');al2.operation='MULTIPLY_ADD';L_(ti.outputs['Alpha'],al2.inputs[0]);al2.inputs[1].default_value=.30;L_(al.outputs[0],al2.inputs[2]);al3=q('ShaderNodeMath');al3.operation='MULTIPLY';al3.use_clamp=True;L_(al2.outputs[0],al3.inputs[0]);g_=al3;mz=q('ShaderNodeMixShader');L_(al3.outputs[0],mz.inputs[0]);L_(t_.outputs[0],mz.inputs[1]);L_(pb.outputs[0],mz.inputs[2]);L_(mz.outputs[0],o_.inputs[0]);gm[-1]=(m,g_)
    gh=[]
    for i,(m,g_) in enumerate(gm):
        r=link(bpy.data.objects.new('gh',None));os_=[]
        for p in parts:
            o=p.copy();o.data=p.data.copy();o.data.materials.clear();o.data.materials.append(m);link(o);o.parent=r;o.matrix_parent_inverse.identity();o.visible_shadow=False;os_.append(o)
        gh.append((r,g_,os_))
    # every knob and key turns or dips on its own centre
    grp={}
    for o in bpy.data.objects:
        n=o.name.split('.')[0]
        if n in('k','grip','cap','kp','kq') and o.parent is None: b=bounds(o);
        else: continue
        if n=='k' : grp[(round((b[0][0]+b[1][0])/2),round((b[0][1]+b[1][1])/2))]=[]
    for o in bpy.data.objects:
        if o.name.split('.')[0] in('k','grip','cap','kp','kq') and o.parent is None:
            b=bounds(o);c=(b[0]+b[1])/2;k=min(grp,key=lambda q:(q[0]-c[0])**2+(q[1]-c[1])**2);grp[k].append((o,o.matrix_world.copy()))
    keys=[]
    for o in bpy.data.objects:
        if o.name.split('.')[0]=='key' and mats(o):
            b=bounds(o);m=o.data.materials[0].copy();m.name='kx';o.data.materials[0]=m;bs_=m.node_tree.nodes['Principled BSDF'];bs_.inputs['Emission Color'].default_value=(1,.62,.20,1);keys.append((o,(b[0]+b[1])/2,bs_,o.location.z))
    C0=np.array([350.,20.]);gl,ge_=lamp((9.5,-2.6,1.8),260,(1,.55,.18),2.4)
    def step(t):
        s_=min(1,t/TC);k=1-(1-s_)**3+.018*math.sin(min(1,max(0,(t-TC+.10)/.35))*math.pi);ct.location.x=360*(1-k)
        for i,(r,g_,os_) in enumerate(gh):
            q=t-EC[i]-.10;on=q>0
            for o in os_: o.hide_render=not on
            if on:
                f=1-math.exp(-q*2.4);an=math.radians((19,40,62,86,110)[i])*f;r.matrix_world=Matrix.Translation((-(i+1)*9*f,-112,26+4*i*f))@Matrix.Rotation(an,4,'X')@Matrix.Diagonal((1-.03*i*f,1-.05*i*f,1,1))@Matrix.Translation((0,112,-22));g_.inputs[1].default_value=(1.25,.95,.66,.40,.18)[i]*min(1,q/.10)*math.exp(-max(0,q-1.0)*.3)
        for c,L in grp.items():
            d=math.hypot(c[0]-C0[0],c[1]-C0[1]);a=0;z=0
            for i,h in enumerate(EC):
                q=t-h-d/2600
                if q>0: a+=(.42*.72**i)*(1 if i%2 else -1)*math.exp(-q*7)*math.sin(q*(16+3*i));z+=2.2*.72**i*math.exp(-q*14)
            M_=Matrix.Translation((c[0],c[1],z))@Matrix.Rotation(a,4,'Z')@Matrix.Translation((-c[0],-c[1],0))
            for o,m0 in L: o.matrix_world=M_@m0
        for o,c,b_,kz_ in keys:
            d=math.hypot(c[0]-C0[0],c[1]-C0[1]);e=sum(.78**i*math.exp(-(t-h-d/1700)*5) for i,h in enumerate(EC) if t-h-d/1700>0);b_.inputs['Emission Strength'].default_value=.55*e;o.location.z=kz_-1.6*min(1,e)
        gl.energy=ge_*(.05+sum(hit(t,h,5)*.75**i for i,h in enumerate(EC)))
if K=='anbu':
    STILL=.62
    for l_ in [o for o in bpy.data.objects if o.type=='LIGHT']: l_.data.energy*=0.3
    nd=bpy.data.objects['needle'];nb=bounds(nd);piv=(nb[0][0],nb[0][1]);NM=nd.matrix_world.copy();dm=[m for o in bpy.data.objects if o.name.startswith('dial') for m in o.data.materials];db=[n for m in dm for n in m.node_tree.nodes if n.type=='BSDF_PRINCIPLED'];D0=[n.inputs['Emission Strength'].default_value for n in db];X0,X1,Y0,Y1=-108*.02+5.2,108*.02+5.2,268*.02-12.4,376*.02-12.4;l1,e1=lamp((5.2,-7.0,1.7),26,(1,.62,.26),2.2);HA=[.35,1.45,2.35]
    def step(t):
        e=.30+.70*min(1,sum(hit(t,h,1.5)*ease((t-h)/.10) for h in HA if t>=h));a=.62*(e-.65)
        nd.matrix_world=Matrix.Translation((*piv,0))@Matrix.Rotation(a,4,'Z')@Matrix.Translation((-piv[0],-piv[1],0))@NM
        for n,v in zip(db,D0): n.inputs['Emission Strength'].default_value=max(v,.05)*(.45+.75*e)
        l1.energy=e1*e;clear();nu,ns_=300,70;U=np.linspace(0,1,nu)[:,None];Sg=np.linspace(0,1,ns_)[None]
        nx=.5+(.18+ -a*1.0)*.55;sh=1-.93*np.exp(-((U-(nx+Sg*.10*(nx-.5)))/(.010+.012*Sg))**2)
        for k in range(12): sh=sh*(1-.55*np.exp(-((U-(.10+.8*k/11))/(.0035+.006*Sg))**2))
        for v in np.linspace(0,1,16):
            x=X0+(X1-X0)*U;y=Y0+(Y1-Y0)*v;P=np.stack([5.2+(x-5.2)*(1+Sg*1.05),np.broadcast_to(y-Sg*(4.6+1.4*(1-v)),(nu,ns_)),np.broadcast_to(.16+Sg*(.55+3.0*v)-.35*Sg**2*(1-v),(nu,ns_))],2);I=(1-Sg)**1.9*sm(U/.05)*sm((1-U)/.05)*sh*(.65+.5*nz(U*22+v*3,2)*(.4+.6*Sg))*.30*e;sheet(P,I,(1,.56,.20),glossy=False)
if K=='neethi':
    STILL=1.5;rr=np.random.default_rng(4);n=700;x=np.linspace(150,1223,n);tgt=203+(x-150)*(322-203)/1073;ld,le=lamp((7,-2.6,2.2),60,(1,.25,.5),4)
    def step(t):
        clear();NR=26
        for k in range(NR):
            s=k/(NR-1);ph=t*1.1-k*.115;rough=(nz(x*.016,3+int(0),5)+.0);r=(nz(x*.013+ph*.9,11,5)*1.0+.55*nz(x*.05-ph*1.4,5,4)-.62);env=sm((x-150)/90)*sm((1223-x)/110);h=np.maximum(0,r)*env*s**1.25*2.3;y=tgt-s*190*(1-.12*s)+0*x;P=np.stack([x*S,-y*S-0,.03+h],1);f=(1-s)**.8;I=(.45+2.2*f)*(.55+1.2*np.clip(h,0,1.3))*(.4+.6*env);line(P,I*(1.9 if k==0 else 1),(1,.10+.30*f*(k==0),.34+.2*(k==0)),.018 if k==0 else .0085)
            if k: V=np.linspace(0,1,8)[None];sheet(np.stack([np.broadcast_to((x*S)[:,None],(n,8)),np.broadcast_to((-y*S)[:,None],(n,8)),.03+h[:,None]*(1-V)],2),(1-V)**2*(.10*np.clip(h*2,0,1)[:,None]),(1,.07,.28),glossy=False)
        ld.energy=le
if K=='isai':
    STILL=1.5
    for l_ in [o for o in bpy.data.objects if o.type=='LIGHT']: l_.data.energy*=0.5
    kb=[]
    for i in range(29):
        o=bpy.data.objects.get(f'knob{i}');l=bpy.data.objects.get(f'knob{i}_line')
        if o and l:
            b=bounds(o);c=(b[0]+b[1])/2;lb=bounds(l);lc=(lb[0]+lb[1])/2;kb.append((c,(b[1][0]-b[0][0])/2,b[1][2],math.atan2(lc[1]-c[1],lc[0]-c[0]),l,l.matrix_world.copy(),i))
    pick=[1,3,5,7,8,11,12,16,18,20,21,23,25,27,28,9,14,24,26,2]
    def step(t):
        clear()
        for c,R,z,a0,l,m0,i in kb:
            if i not in pick: continue
            j=pick.index(i);t0=.10+.075*j;q=t-t0;T=ease(q/1.5)*(5.2+1.6*math.sin(i*2.1));d=1 if i%3 else -1;end=a0-d*(5.2+1.6*math.sin(i*2.1))+d*T;l.matrix_world=Matrix.Translation(c)@Matrix.Rotation(end-a0,4,'Z')@Matrix.Translation(-Vector(c))@m0
            if q<=0: continue
            n=220;w=np.linspace(0,1,n);th=end-d*(1-w)*max(T,.05)*1.15;f=math.exp(-max(0,q-1.1)*1.1);col=(1,.13,.03) if i%2 else (1,.50,.13)
            for g_,rad in((1,.98),(.45,.80),(.25,.62)):
                zz=z+2+(1-w)*R*.55*(.5+.5*g_);line(np.stack([c[0]+R*rad*(1.25+.45*(1-w))*np.cos(th),c[1]+R*rad*(1.25+.45*(1-w))*np.sin(th),zz],1),w**1.1*11*g_*f,col,R*.030,raw=True)
if K=='cry':
    STILL=1.3;Pn=lambda x,y,z:np.array(ns['P'](float(x),float(y),float(z)));O_=Pn(0,0,0);EX,EY,EZ=Pn(1,0,0)-O_,Pn(0,1,0)-O_,Pn(0,0,1)-O_;C=(266,95)
    def step(t):
        clear();n=420;th=np.linspace(0,2*np.pi,n);da=math.radians(30);dx,dy=math.cos(da),-math.sin(da)*1
        for k in range(17):
            age=(k+(t*3.2)%1)*.31
            R=30+age*36;cx=C[0]-dx*age*22;cy=C[1]-dy*age*22;x=cx+R*np.cos(th);y=cy+R*np.sin(th);g_=np.cos(th)*dx+np.sin(th)*dy;sq=np.clip(.5+.5*g_,0,1);fade=np.exp(-age*.42)*min(1,k*.9+.1);r2=np.hypot(x-C[0],y-C[1]);ok=sm((r2-31)/5)*sm((y+22)/16)*sm((205-y)/14)*sm((x-6)/14);h=3+15*sq**2;V=np.linspace(0,1,14)[None]
            col=np.array([.10,.38,1.])*(1-sq[:,None,None])+np.array([1.,.93,.80])*sq[:,None,None];B0=O_+x[:,None]*EX+y[:,None]*EY+1.2*EZ;P=B0[:,None]+(V[...,None]*h[:,None,None])*EZ;sheet(P,(1-V)**2.2*(ok*fade*(.10+1.5*sq**2))[:,None]*1.5,np.broadcast_to(col,(n,1,3)),raw=True);line(B0,ok*fade*(.7+5.0*sq**2),np.broadcast_to(col,(n,1,3)),.55*np.linalg.norm(EX),raw=True)
if K=='ringo':
    STILL=1.62
    for l_ in [o for o in bpy.data.objects if o.type=='LIGHT']: l_.data.energy*=0.55
    dg=bpy.data.objects['Display glass'];b=bounds(dg);import wave;w_=wave.open(B+'r4n.ringo-comparison.wav');r=np.frombuffer(w_.readframes(w_.getnframes()),np.uint8).reshape(-1,3).astype(np.int32);r=r[:,0]|(r[:,1]<<8)|(r[:,2]<<16);r=np.where(r>=1<<23,r-(1<<24),r)/2**23;r=r[9*48000:9*48000+84000*2];q_=np.array_split(np.abs(r),7*90);env=np.array([v.max() for v in q_])/np.abs(r).max();env=env**.75;x0,x1=b[0][0]+.06,b[1][0]-.06;yc=(b[0][1]+b[1][1])/2;z0=b[1][2];dh=(b[1][1]-b[0][1]);ORD=[0,3,1,5,2,6,4];ld,le=lamp(((x0+x1)/2,yc-.3,1.2),26,(1,.5,.16),1.5)
    def step(t):
        clear();bw=(x1-x0)/7;tot=0
        for i in range(7):
            t0=.25+ORD[i]*.215;q=t-t0;up=(1-math.exp(-max(0,q)*7)*math.cos(max(0,q)*15)) if q>0 else 0;fl=hit(t,t0,3.2);tot+=fl;hz=up*(.06+.055*((i*3)%7));e=env[i*90:(i+1)*90];n=90;U=np.linspace(0,1,n);X=x0+bw*(i+.06+.88*U);nv=41;V=np.linspace(-1,1,nv)[None];hh=dh*.50;a=np.maximum(e,.02)[:,None];tilt=.55*up
            cz=z0+.03+hz+hh*.55*up;P=np.stack([np.broadcast_to(X[:,None],(n,nv)),yc+V*hh*(1-tilt*.9)*np.ones((n,1)),cz+V*hh*tilt*1.1*np.ones((n,1))],2);comb=.55+.45*np.sign(np.sin(U*n*np.pi*.5+.2))[:,None];I=(np.abs(V)<a)*comb*(2.6+7*fl)+.035*(1+3*fl)+.55*((np.abs(V)>.955)|(U[:,None]<.022)|(U[:,None]>.978));sheet(P,I*(.25+.75*min(1,up)),(1,.42,.09))
            if up>.05: m=20;Vb=np.linspace(0,1,m)[None];Pb=np.stack([np.broadcast_to(X[:,None],(n,m)),np.full((n,m),yc),np.broadcast_to(z0+.02+Vb*(hz+.02),(n,m))],2);sheet(Pb,(.10+.9*fl)*(.25+a)*(1-Vb*.6)*.7,(1,.32,.05),glossy=False)
        ld.energy=le*(.25+min(1.3,tot))
if K=='atelier':
    STILL=1.7;RC=[('g',331,701,441,802,.55),('t',492,714,641,790,1.0),('p',678,601,827,678,1.75),('e',678,714,827,790,1.35),('c',865,714,1013,790,1.0),('d',865,839,1013,914,.70),('o',1158,701,1269,802,1.30)];pap=imat('card',U,0,0,1600,1000,.75,side=(.80,.72,.56));cards={}
    nt=pap.node_tree;gn=next(n for n in nt.nodes if n.type=='NEW_GEOMETRY');tc=nt.nodes.new('ShaderNodeTexCoord')
    for l_ in list(nt.links):
        if l_.from_node==gn and l_.from_socket.name=='Position': nt.links.new(tc.outputs['Object'],l_.to_socket)
    for k,xa,ya,xb,yb_,h in RC: cards[k]=(box(xa,ya,xb,yb_,0,.035,pap,2,.012),h,((xa+xb)/200,-(ya+yb_)/200,(xb-xa)/200))
    def lift(k,t): i='gtpecdo'.index(k);q=t-.15-i*.13;return 0 if q<=0 else (1-math.exp(-q*4.2)*math.cos(q*5.5))+.035*math.sin(t*2+i)
    ld,le=lamp((8,-7.3,.5),16,(1,.62,.22),2)
    def step(t):
        clear();pos={}
        for k,(o,h,c) in cards.items(): L=lift(k,t);i='gtpecdo'.index(k);a,bb=math.radians(5*math.sin(i*2.3)*L),math.radians(-6*math.cos(i*1.7)*L);M_=Matrix.Translation((c[0],c[1],.03+h*L*.72))@Euler((a,bb,0)).to_matrix().to_4x4()@Matrix.Translation((-c[0],-c[1],0));o.matrix_world=M_;pos[k]=(np.array(M_@Vector((c[0]-c[2],c[1],.02))),np.array(M_@Vector((c[0]+c[2],c[1],.02))))
        for j,(a_,b_) in enumerate((('g','t'),('t','e'),('e','c'),('c','o'),('e','d'),('d','o'))):
            p0,p1=pos[a_][1],pos[b_][0];w=np.linspace(0,1,160);s_=w*w*(3-2*w);P=p0+(p1-p0)*np.stack([w,s_,s_],1);P[:,2]-=.22*np.sin(np.pi*w)*(1 if j<4 else 2.0);L=min(1,max(0,lift(b_,t)));run=np.exp(-(((w-(t*1.1-j*.18)%1.25))/.09)**2);line(P,L*(1.6+13*run),(1,.50,.13),.017)
        ld.energy=le
exec(compile(open(ROOT+'fx5.py').read(),'fx5','exec'))
exec(compile(open(ROOT+'fx6.py').read(),'fx6','exec'))
PORT=os.environ.get('PORT')
if PORT: exec(compile(open(ROOT+'port.py').read(),'port','exec'))
cm_=sc.camera;bpy.context.view_layer.update();L0=cm_.location.copy();R0=cm_.matrix_world.to_quaternion();cm_.rotation_mode='QUATERNION'
def go(t,path,seed=0):
    step(t);w=ease(t/3.4)*.55+.45*t/3.4;cm_.location=L0+Vector(CP[0])*u*((w-.5) if K!='cry' else (w-.5)*.0);cm_.rotation_quaternion=R0@Euler((CP[1][1]*(w-.5),CP[1][2]*(w-.5),.012*math.sin(t*1.3))).to_quaternion()
    s=sc;s.render.engine='CYCLES';s.cycles.device='CPU';s.cycles.samples=SM;s.cycles.use_denoising=True;s.cycles.denoiser='OPENIMAGEDENOISE';s.cycles.max_bounces=6;s.cycles.transparent_max_bounces=96;s.cycles.transmission_bounces=6;s.cycles.glossy_bounces=4;s.cycles.diffuse_bounces=3;s.cycles.use_adaptive_sampling=True;s.cycles.sample_clamp_indirect=5;s.cycles.seed=seed;s.render.resolution_x,s.render.resolution_y=(int(983*Q),int(1400*Q)) if PORT else (int(1600*Q),int(1000*Q));s.render.resolution_percentage=100;s.render.use_border=False;s.render.film_transparent=False;s.view_settings.view_transform='AgX';s.view_settings.look='AgX - Medium High Contrast';s.view_settings.exposure=EXP;s.render.image_settings.file_format='PNG';s.render.image_settings.color_mode='RGB';s.render.filepath=path;bpy.ops.render.render(write_still=True)
for m_ in bpy.data.materials:
    if m_.use_nodes:
        for n_ in m_.node_tree.nodes:
            if n_.type=='BEVEL' and m_.name[:5]!='ghost': n_.samples=2 if os.environ.get('ANIM') else 5
            if n_.type=='AMBIENT_OCCLUSION' and os.environ.get('ANIM'): n_.samples=1
if os.environ.get('ANIM'):
    a,b=[int(v) for v in os.environ['ANIM'].split('-')];FD='frp/' if PORT else 'fr6/';os.makedirs(ROOT+FD+K,exist_ok=True)
    for f in range(a,b):
        p=f'{ROOT}{FD}{K}/{f:03d}.png'
        if not os.path.exists(p): go(f/FPS,p,f);print('FRAME',f,flush=True)
else: go(float(os.environ.get('FT',STILL)),f'{ROOT}{"sp-" if PORT else "s-"}{K}.png')
