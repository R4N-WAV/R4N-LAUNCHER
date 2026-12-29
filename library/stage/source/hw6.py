import bpy,bmesh,math,sys,os,random,json
from mathutils import Vector
K=sys.argv[1];V='';FULL=K
if '-' in K: K,V=K.split('-')
Q=float(sys.argv[2]) if len(sys.argv)>2 else 1; SM=int(sys.argv[3]) if len(sys.argv)>3 else 64
sys.argv=[sys.argv[0]]
R4='/home/user/r4n-wav/'; T='/tmp/claude-0/s/081460740519/scratchpad/hw/tex/'; B='/tmp/claude-0/s/081460740519/scratchpad/boards/img/'
S=.01
def reset(): bpy.ops.wm.read_factory_settings(use_empty=True)
def link(o): bpy.context.scene.collection.objects.link(o); return o
def inp(b,n,v):
    if n in b.inputs: b.inputs[n].default_value=v
def mat(name,c=(.5,.5,.5),rough=.5,metal=0,coat=0,emit=None,es=0,trans=0,bump=None,ior=1.45,alpha=1):
    m=bpy.data.materials.new(name);m.use_nodes=True;b=m.node_tree.nodes['Principled BSDF'];inp(b,'Base Color',(*c,1));inp(b,'Roughness',rough);inp(b,'Metallic',metal);inp(b,'Coat Weight',coat);inp(b,'Coat Roughness',.08);inp(b,'Transmission Weight',trans);inp(b,'IOR',ior)
    if emit: inp(b,'Emission Color',(*emit,1));inp(b,'Emission Strength',es)
    if bump:
        nt=m.node_tree;n=nt.nodes.new('ShaderNodeTexNoise');n.inputs['Scale'].default_value=bump[0];n.inputs['Detail'].default_value=5;g=nt.nodes.new('ShaderNodeBump');g.inputs['Strength'].default_value=bump[1];g.inputs['Distance'].default_value=.02;nt.links.new(n.outputs[0],g.inputs['Height']);nt.links.new(g.outputs[0],b.inputs['Normal'])
    return m
def imat(name,path,x0,y0,w,h,rough=.45,es=0,side=None,metal=0,coat=0,bump=.0,gain=1,thr=None):
    """texture fixed to the panel: world x,y -> picture; walls take one plain colour"""
    m=bpy.data.materials.new(name);m.use_nodes=True;nt=m.node_tree;b=nt.nodes['Principled BSDF'];N=nt.nodes.new;L=nt.links.new
    geo=N('ShaderNodeNewGeometry');mp=N('ShaderNodeMapping');mp.vector_type='POINT';mp.inputs['Scale'].default_value=(1/(w*S),1/(h*S),1);mp.inputs['Location'].default_value=(-x0/w,1+y0/h,0);L(geo.outputs['Position'],mp.inputs['Vector'])
    im=N('ShaderNodeTexImage');im.image=bpy.data.images.load(path);im.interpolation='Cubic';im.extension='EXTEND';L(mp.outputs[0],im.inputs[0]);col=im.outputs[0]
    if gain!=1:
        g=N('ShaderNodeMix');g.data_type='RGBA';g.blend_type='MULTIPLY';g.inputs[0].default_value=1;g.inputs[7].default_value=(gain,gain,gain,1);L(col,g.inputs[6]);col=g.outputs[2]
    if side:
        sp=N('ShaderNodeSeparateXYZ');L(geo.outputs['True Normal'],sp.inputs[0]);mr=N('ShaderNodeMapRange');mr.inputs[1].default_value=.55;mr.inputs[2].default_value=.9;L(sp.outputs[2],mr.inputs[0]);mx=N('ShaderNodeMix');mx.data_type='RGBA';L(mr.outputs[0],mx.inputs[0]);mx.inputs[6].default_value=(*side,1);L(col,mx.inputs[7]);col=mx.outputs[2]
    L(col,b.inputs['Base Color']);inp(b,'Roughness',rough);inp(b,'Metallic',metal);inp(b,'Coat Weight',coat);inp(b,'Coat Roughness',.06)
    if es: L(col,b.inputs['Emission Color']);inp(b,'Emission Strength',es)
    if bump:
        g=N('ShaderNodeBump');g.inputs['Strength'].default_value=bump;g.inputs['Distance'].default_value=.02;L(im.outputs[0],g.inputs['Height']);L(g.outputs[0],b.inputs['Normal'])
    return m
def obj(bm,name,m,smooth=35):
    me=bpy.data.meshes.new(name);bm.to_mesh(me);bm.free();o=link(bpy.data.objects.new(name,me))
    if m: me.materials.append(m)
    for p in me.polygons:p.use_smooth=True
    me.set_sharp_from_angle(angle=math.radians(smooth));return o
def cyl(cx,cy,r,z0,z1,m,top=None,bev=.02,seg=128,ribs=0,rd=.04):
    """lathe at picture position cx,cy (pixels), heights in units"""
    bm=bmesh.new();r*=S;top=(top*S if top else r*.96);n=ribs*4 if ribs else seg;prof=[(r,z0),(top+(r-top)*.1,z1-bev)]+[(top-bev+bev*math.cos(a),z1-bev+bev*math.sin(a)) for a in(math.pi/8,math.pi/4,3*math.pi/8,math.pi/2)]
    rings=[]
    for k,(q,z) in enumerate(prof):
        rings.append([bm.verts.new(((cx*S+(q*(1-(rd if ribs and k<2 and (i//2)%2 else 0)))*math.cos(2*math.pi*i/n)),(-cy*S+(q*(1-(rd if ribs and k<2 and (i//2)%2 else 0)))*math.sin(2*math.pi*i/n)),z)) for i in range(n)])
    for a,b in zip(rings,rings[1:]):
        for i in range(n): bm.faces.new((a[i],a[(i+1)%n],b[(i+1)%n],b[i]))
    bm.faces.new(rings[-1]);return obj(bm,'cyl',m)
def box(x0,y0,x1,y1,z0,z1,m,rad=4,bev=.02,rot=0,about=None,top_scale=1):
    n=8;rad=max(rad,.5)*S;X0,X1,Y0,Y1=x0*S,x1*S,-y1*S,-y0*S;bm=bmesh.new()
    def ring(ins,z):
        v=[]
        for cx,cy,a0 in((X1-rad,Y1-rad,0),(X0+rad,Y1-rad,90),(X0+rad,Y0+rad,180),(X1-rad,Y0+rad,270)):
            for i in range(n+1): a=math.radians(a0+90*i/n);v.append(bm.verts.new((cx+(rad-ins)*math.cos(a),cy+(rad-ins)*math.sin(a),z)))
        return v
    bev=min(bev,rad*.98,(z1-z0)*.9);rs=[ring(0,z0),ring(0,z1-bev)]+[ring(bev*(1-math.cos(a)),z1-bev+bev*math.sin(a)) for a in(math.pi/8,math.pi/4,3*math.pi/8,math.pi/2)]
    for a,b in zip(rs,rs[1:]):
        for i in range(len(a)): j=(i+1)%len(a);bm.faces.new((a[i],a[j],b[j],b[i]))
    bm.faces.new(rs[-1]);o=obj(bm,'box',m)
    if rot:
        c=Vector(((about or ((x0+x1)/2,(y0+y1)/2))[0]*S,-(about or ((x0+x1)/2,(y0+y1)/2))[1]*S,0));o.data.transform(__import__('mathutils').Matrix.Translation(c)@__import__('mathutils').Matrix.Rotation(-math.radians(rot),4,'Z')@__import__('mathutils').Matrix.Translation(-c))
    return o
def pane(x0,y0,x1,y1,z,m):
    bm=bmesh.new();v=[bm.verts.new(p) for p in((x0*S,-y1*S,z),(x1*S,-y1*S,z),(x1*S,-y0*S,z),(x0*S,-y0*S,z))];bm.faces.new(v);return obj(bm,'pane',m)
G=[1,0,0]
def gp(p): return ((p[0]-G[1])/G[0],(p[1]-G[2])/G[0],p[2]/G[0])
def area(loc,aim,sx,sy,e,c=(1,1,1),spread=180,mir=True,own=False):
    if V=='b' and not own: return None
    loc,aim,sx,sy,e=gp(loc),gp(aim),sx/G[0],sy/G[0],e/G[0]**2
    l=bpy.data.lights.new('a','AREA');l.shape='RECTANGLE';l.size=sx;l.size_y=sy;l.energy=e;l.color=c;l.spread=math.radians(spread);o=link(bpy.data.objects.new('a',l));o.location=loc;o.rotation_euler=(Vector(aim)-Vector(loc)).to_track_quat('-Z','Y').to_euler();o.visible_glossy=mir;o.visible_camera=False;return o
def cam(loc,aim,lens=60,f=1.2,focus=None,sx=0,sy=0,roll=0,own=False):
    if K in NEW and not own:
        n=NEW[K]
        if K=='cry': q=lambda p:tuple(ns['P'](*p));n=(q(n[0]),q(n[1]),n[2],n[3],q(n[4]))+tuple(n[5:])
        return cam_(*n)
    return cam_(loc,aim,lens,f,focus,sx,sy,roll)
def cam_(*a,**k):
    a=list(a);a[0],a[1]=gp(a[0]),gp(a[1]);foc=k.pop('focus',None)
    if len(a)>4: a[4]=gp(a[4])
    elif foc: k['focus']=gp(foc)
    a[3]=a[3]*G[0] if len(a)>3 else 1.2*G[0]
    return cam0(*a,**k)
def cam0(loc,aim,lens=60,f=1.2,focus=None,sx=0,sy=0,roll=0):
    c=bpy.data.cameras.new('c');c.lens=lens;c.shift_x=sx;c.shift_y=sy;c.clip_end=500/G[0];c.clip_start=.02/G[0];o=link(bpy.data.objects.new('c',c));o.location=loc;q=(Vector(aim)-Vector(loc)).to_track_quat('-Z','Y');o.rotation_euler=q.to_euler();o.rotation_euler.rotate_axis('Z',math.radians(roll))
    c.dof.use_dof=True;c.dof.focus_distance=(Vector(focus or aim)-Vector(loc)).dot(Vector(aim)-Vector(loc))/(Vector(aim)-Vector(loc)).length;c.dof.aperture_fstop=f;bpy.context.scene.camera=o;return o
NEW=dict(
 sample=((10.6,-21.6,8.6),(4.3,-7.2,.6),46,1.5,(4.3,-8.6,.6),-.17,-.01,7),
 gallery=((10.4,-21.6,7.4),(4.2,-6.9,1.35),42,1.7,(4.0,-6.6,2.4),-.17,.0,6),
 arai=((14.8,-15.6,6.3),(9.3,-5.6,.75),44,1.6,(9.4,-6.0,.6),-.11,-.01,5),
 cry=((420,440,330),(262,84,4),46,1.6,(266,95,20),-.10,-.02,5),
 ninaivu=((13.8,-14.0,6.8),(8.3,-2.6,.5),42,1.2,(8.8,-3.2,.6),-.10,-.02,6),
 isai=((10.3,-8.4,3.7),(6.4,-2.7,.0),45,1.1,(7.3,-3.3,.1),-.12,-.08,5),
 kural=((14.6,-14.6,6.0),(8.6,-4.9,.1),45,1.2,(9.0,-4.9,.3),-.12,-.07,5),
 neethi=((12.8,-12.4,4.7),(7.2,-3.9,.1),45,1.0,(7.8,-3.6,.1),-.12,-.07,5),
 ih1=((11.6,-15.2,6.8),(7.6,-4.1,.5),42,1.3,(8.2,-4.0,.6),-.07,-.05,5),
 atelier=((13.0,-15.4,6.2),(8.4,-5.3,.1),45,1.4,(8.6,-6.6,.1),-.11,-.06,5),
 ringo=((4.4,-9.4,4.2),(-.1,-.3,.2),44,1.0,(-.2,-.6,.2),-.12,-.03,6),
 thudi=((9.8,-20.4,9.2),(5.0,-6.9,.1),43,1.4,(5.0,-8.6,.4),-.19,-.05,5),
 mq5=((14.0,-15.6,7.6),(8.35,-4.6,.3),40,2.4,(7.4,-4.4,.6),-.09,-.03,5))
BL='/tmp/claude-0/s/081460740519/scratchpad/hw/bl/'
def load(n,k,dx=0,dy=0,dz=0):
    bpy.ops.wm.open_mainfile(filepath=BL+n+'.blend',load_ui=False);strip();G[:]=[k,dx,dy]
    for o in bpy.data.objects: o.visible_camera=True
def cam_up(loc,aim,lens,f,focus,sx=0,sy=0,roll=0):
    o=cam_(loc,aim,lens,f,focus,sx,sy,0);loc,aim=gp(loc),gp(aim);fw=(Vector(aim)-Vector(loc)).normalized();rt=fw.cross(Vector((0,1,0))).normalized();u=rt.cross(fw);from mathutils import Matrix;o.matrix_world=Matrix.Translation(loc)@Matrix((rt,u,-fw)).transposed().to_4x4()@Matrix.Rotation(math.radians(roll),4,'Z');return o
def dust(*a,**k): return None
def dust_old(C,r,m):
    import numpy as np
    C=np.asarray(C,np.float32);n=len(C);r=np.broadcast_to(r,(n,)).astype(np.float32);rg=np.random.default_rng(7);T0=np.array([[1,1,1],[-1,-1,1],[-1,1,-1],[1,-1,-1]],np.float32)*.62;q=rg.normal(size=(n,3,3)).astype(np.float32);Qm=np.linalg.qr(q)[0];v=C[:,None]+np.einsum('nij,kj->nki',Qm,T0)*r[:,None,None]
    F=np.array([[0,1,2],[0,3,1],[0,2,3],[1,3,2]]);f=(F[None]+4*np.arange(n)[:,None,None]).reshape(-1,3);me=bpy.data.meshes.new('d');me.vertices.add(n*4);me.vertices.foreach_set('co',v.ravel());me.loops.add(f.size);me.loops.foreach_set('vertex_index',f.ravel().astype(np.int32));me.polygons.add(len(f));me.polygons.foreach_set('loop_start',np.arange(0,f.size,3,dtype=np.int32));me.update();o=link(bpy.data.objects.new('d',me));me.materials.append(m);return o
def world(c,s=1):
    if V=='b': s=s*.12
    w=bpy.data.worlds.new('w');w.use_nodes=True;b=w.node_tree.nodes['Background'];b.inputs[0].default_value=(*c,1);b.inputs[1].default_value=s;bpy.context.scene.world=w
def strip():
    for o in list(bpy.data.objects):
        if o.type in('LIGHT','CAMERA'): bpy.data.objects.remove(o)
def shrink(k):
    e=link(bpy.data.objects.new('root',None))
    for o in list(bpy.data.objects):
        if o is not e and not o.parent: o.parent=e
    e.scale=(k,k,k);return e
def desk(z,c,rough=.35,size=400):
    if G[0]!=1:
        q=size/2/G[0];bm=bmesh.new();bm.faces.new([bm.verts.new(p) for p in((-q,-q,z/G[0]),(q,-q,z/G[0]),(q,q,z/G[0]),(-q,q,z/G[0]))]);return obj(bm,'desk',mat('desk',c,rough))
    return pane(-size/S/2,-size/S/2,size/S/2,size/S/2,z,mat('desk',c,rough,bump=(3,.05)))
def variant():
    if K=='cry':
        q=lambda x,y,z=0:tuple(ns['P'](x,y,z));u=ns['U'];k=(u/.88)**2
        if V=='a': cam_(q(318,196,34),q(262,88,15),62,1,q(292,122,20),-.14,.04,8);AFTER.append(6)
        else:
            area(q(330,-520,40),q(266,88,10),.9*u,.006*u,2.6*k,(.45,.65,1),own=True);area(q(640,60,30),q(266,88,10),.03*u,.3*u,.8*k,(.35,.55,1),own=True)
            cam_(q(330,330,120),q(236,90,6),52,1,q(266,95,20),-.10,.04,6);AFTER.append(7)
    if K=='ninaivu':
        if V=='a': cam_((10.9,-6.3,1.75),(8.95,-2.7,.12),58,.42,(9.0,-3.1,.2),-.14,.03,8)
        else:
            area((5,4.5,.9),(6,-3,0),12,.25,130,(.72,1,.74),own=True);area((8.1,-2.55,-.36),(8.1,-2.4,2),.45,2.3,26,(1,.42,.10),own=True);area((15,-2,.8),(8,-3,0),.2,5,40,(1,.5,.2),own=True)
            cam_((11.0,-11.5,3.6),(7.0,-2.7,.1),46,1.0,(7.6,-3.0,.3),-.10,.05,5)
    if K=='anbu':
        if V=='a': cam_((7.5,-9.6,1.25),(5.35,-6.35,.06),58,.40,(5.7,-6.35,.1),-.14,.02,-8)
        else:
            area((5.2,-5.9,.24),(5.2,-7.2,.1),4.0,.05,16,(1,.80,.55),own=True);area((5,.6,.9),(5,-8,0),8,.15,50,(1,.62,.42),own=True);area((13,-10,.9),(4,-10,.3),.15,5,26,(1,.45,.28),own=True)
            cam_((8.4,-18.4,5.4),(4.8,-7.8,.1),52,1.0,(4.8,-8.6,.4),-.13,.02,-6)
AFTER=[]
def grid(x0,y0,x1,y1,f,m,nx=1000,ny=640):
    import numpy as np
    xs=np.linspace(x0,x1,nx);ys=np.linspace(y0,y1,ny);gx,gy=np.meshgrid(xs,ys);z=f(gx,gy);co=np.stack([gx*S,-gy*S,z],-1).reshape(-1,3).astype(np.float32);i=np.arange(nx*ny).reshape(ny,nx);q=np.stack([i[1:,:-1],i[1:,1:],i[:-1,1:],i[:-1,:-1]],-1).reshape(-1,4)
    me=bpy.data.meshes.new('g');me.vertices.add(len(co));me.vertices.foreach_set('co',co.ravel());me.loops.add(q.size);me.loops.foreach_set('vertex_index',q.ravel().astype(np.int32));me.polygons.add(len(q));me.polygons.foreach_set('loop_start',np.arange(0,q.size,4,dtype=np.int32));me.polygons.foreach_set('use_smooth',np.ones(len(q),bool));me.update();me.validate();o=link(bpy.data.objects.new('g',me));me.materials.append(m);return o
def UP(rad=.02,wear=.35,dust_=.05,rough_=.16,scr=.5,skip=(),sss=()):
    '''nothing perfectly cut, nothing perfectly clean'''
    u=1/G[0]
    for m in bpy.data.materials:
        if not m.use_nodes or m.name.startswith(('desk','sh','gl','pk','g.','g','pw','lk','dd')) and not m.name.startswith(('green','grip')) or m.name.split('.')[0] in skip: continue
        nt=m.node_tree;b=next((n for n in nt.nodes if n.type=='BSDF_PRINCIPLED'),None)
        if not b or b.inputs['Transmission Weight'].default_value>.3 or (b.inputs['Emission Strength'].default_value>.8 and m.name[:2] not in('p.','p','ca')): continue
        N=nt.nodes.new;L=nt.links.new
        def math_(op,a,c,clamp=False):
            n=N('ShaderNodeMath');n.operation=op;n.use_clamp=clamp
            for i,v in enumerate((a,c)):
                if isinstance(v,(int,float)): n.inputs[i].default_value=v
                else: L(v,n.inputs[i])
            return n.outputs[0]
        geo=N('ShaderNodeNewGeometry');mp=N('ShaderNodeMapping');mp.inputs['Scale'].default_value=(G[0],)*3;L(geo.outputs['Position'],mp.inputs[0]);P=mp.outputs[0]
        def noise(sc,det=6,dist=0,vec=None):
            n=N('ShaderNodeTexNoise');n.inputs['Scale'].default_value=sc;n.inputs['Detail'].default_value=det;n.inputs['Distortion'].default_value=dist;L(vec or P,n.inputs['Vector']);return n.outputs[0]
        def ramp(v,a,c):
            n=N('ShaderNodeMapRange');n.inputs[1].default_value=a;n.inputs[2].default_value=c;n.interpolation_type='SMOOTHSTEP';L(v,n.inputs[0]);return n.outputs[0]
        smudge=ramp(noise(3.2,10,1.0),.30,.80);fine=noise(38,4)
        sc=0
        for rot,seed in((.5,0),(-.9,3),(1.9,7)):
            q=N('ShaderNodeMapping');q.inputs['Rotation'].default_value=(0,0,rot);q.inputs['Scale'].default_value=(1.1,95,1);q.inputs['Location'].default_value=(seed,seed,0);L(P,q.inputs[0]);x=ramp(noise(1.0,2,.15,q.outputs[0]),.715,.735);sc=x if sc is 0 else math_('MAXIMUM',sc,x)
        sc=math_('MULTIPLY',sc,ramp(noise(.9,3),.45,.62))
        # roughness map
        ri=b.inputs['Roughness'];r0=ri.links[0].from_socket if ri.is_linked else ri.default_value
        v=math_('ADD',r0,math_('MULTIPLY',math_('SUBTRACT',smudge,.45),rough_));v=math_('ADD',v,math_('MULTIPLY',math_('SUBTRACT',fine,.5),.10));v=math_('ADD',v,math_('MULTIPLY',sc,-.10*scr),True);L(v,ri)
        # rounded edges + micro relief, in front of whatever relief the material already has
        bv=N('ShaderNodeBevel');bv.samples=6;bv.inputs['Radius'].default_value=rad*u;ni=b.inputs['Normal'];old=ni.links[0].from_node if ni.is_linked else None
        bp=N('ShaderNodeBump');bp.inputs['Strength'].default_value=.10;bp.inputs['Distance'].default_value=.004*u;L(math_('SUBTRACT',fine,math_('MULTIPLY',sc,.8*scr)),bp.inputs['Height'])
        if old is None: L(bv.outputs[0],bp.inputs['Normal'])
        else:
            t=old
            while t.type=='BUMP' and t.inputs['Normal'].is_linked: t=t.inputs['Normal'].links[0].from_node
            if t.type=='BUMP': L(bv.outputs[0],t.inputs['Normal'])
            L(old.outputs[0] if old.type!='BUMP' else old.outputs['Normal'],bp.inputs['Normal'])
        L(bp.outputs[0],ni)
        # edge wear, dust that settles, grime that collects in corners
        d=N('ShaderNodeVectorMath');d.operation='DOT_PRODUCT';L(bv.outputs[0],d.inputs[0]);L(geo.outputs['Normal'],d.inputs[1]);edge=math_('MULTIPLY',ramp(math_('SUBTRACT',1.0,d.outputs['Value']),.03,.22),ramp(noise(7,8),.40,.62))
        ao=N('ShaderNodeAmbientOcclusion');ao.samples=4;ao.inputs['Distance'].default_value=.22*u;grime=math_('MULTIPLY',ramp(math_('SUBTRACT',1.0,ao.outputs['AO']),.15,.85),.55)
        up=N('ShaderNodeSeparateXYZ');L(geo.outputs['Normal'],up.inputs[0]);du=math_('MULTIPLY',math_('MULTIPLY',ramp(up.outputs[2],.5,.98),ramp(noise(9,10,.3),.35,.95)),dust_);pass
        ci=b.inputs['Base Color'];base=ci.links[0].from_socket if ci.is_linked else None;c0=tuple(ci.default_value)
        def mix(fac,A_,B_,mode='MIX'):
            n=N('ShaderNodeMix');n.data_type='RGBA';n.blend_type=mode;L(fac,n.inputs[0]);
            for i,vv in((6,A_),(7,B_)):
                if isinstance(vv,tuple): n.inputs[i].default_value=vv
                else: L(vv,n.inputs[i])
            return n.outputs[2]
        c=base if base else c0;lum=sum(c0[:3])/3
        hi=(.30,.29,.28,1) if (not base and lum<.12) else (min(1,c0[0]*1.5+.12),min(1,c0[1]*1.5+.12),min(1,c0[2]*1.5+.12),1)
        c=mix(math_('MULTIPLY',edge,wear*(.4 if base else 1)),c,hi);c=mix(grime,c,(.55,.52,.48,1),'MULTIPLY');c=mix(du,c,(.62,.58,.52,1));L(c,ci)
        if m.name.split('.')[0] in sss: b.inputs['Subsurface Weight'].default_value=.22;b.inputs['Subsurface Radius'].default_value=(.10*u,.06*u,.035*u);b.inputs['Subsurface Scale'].default_value=1.0
def turned(x,y,r,an,body,cap,idx,z=0,h=.0092,ribs=44):
    '''a knob off a lathe: flange, knurled grip, chamfer, dished cap, inlaid line'''
    bm=bmesh.new();n=ribs*6;R_=r*S;H_=h*r;prof=[(1,0,0),(1,.10,0),(.985,.14,0),(.90,.17,0),(.875,.21,.5),(.865,.26,1),(.835,.80,1),(.825,.84,.5),(.80,.90,0),(.765,.965,0),(.735,.99,0),(.70,1.0,0),(.68,.985,0),(.40,.965,0),(.001,.96,0)];rg=[]
    for q,zz,f in prof: rg.append([bm.verts.new((x*S+R_*q*(1-.045*f*(.5-.5*math.cos(2*math.pi*(i%6)/6))**.7)*math.cos(2*math.pi*i/n),-y*S+R_*q*(1-.045*f*(.5-.5*math.cos(2*math.pi*(i%6)/6))**.7)*math.sin(2*math.pi*i/n),z+zz*H_)) for i in range(n)])
    for k,(a,b) in enumerate(zip(rg,rg[1:])):
        for i in range(n): f_=bm.faces.new((a[i],a[(i+1)%n],b[(i+1)%n],b[i]));f_.material_index=1 if k>=9 else 0
    o=obj(bm,'turned',body,60);o.data.materials.append(cap);box(x-r*.030,y-r*.80,x+r*.030,y-r*.20,z+H_*.955,z+H_*1.012,idx,1,.004,rot=an,about=(x,y));return o
def nee():
    from PIL import Image
    import numpy as np
    im=Image.open(B+'r4n.neethi-panel.jpg').convert('RGB');a=np.asarray(im).astype(float).copy();k=im.width/1320;y0,y1,x0,x1=[int(v*k) for v in(284,313,538,784)]
    top=a[y0-3:y0,x0:x1].mean(0);bot=a[y1:y1+3,x0:x1].mean(0);f=np.linspace(0,1,y1-y0)[:,None,None];a[y0:y1,x0:x1]=top*(1-f)+bot*f
    p='/tmp/claude-0/s/081460740519/scratchpad/hw/nee.png';Image.fromarray(a.astype('uint8')).save(p);return p
def render(exp=0,**k): exec(compile(open('/tmp/claude-0/s/081460740519/scratchpad/hw/vfx6.py').read(),'vfx','exec'),dict(globals(),EXP=exp))
def render_(exp=0,look='AgX - Medium High Contrast'):
    if AFTER: bpy.data.cameras['c'].dof.aperture_fstop=AFTER[-1]
    s=bpy.context.scene;s.render.engine='CYCLES';s.cycles.device='CPU';s.cycles.samples=SM;s.cycles.use_denoising=True;s.cycles.denoiser='OPENIMAGEDENOISE';s.cycles.max_bounces=8;s.cycles.transparent_max_bounces=12;s.cycles.transmission_bounces=8;s.cycles.glossy_bounces=4;s.cycles.diffuse_bounces=4;s.cycles.use_adaptive_sampling=True;s.cycles.sample_clamp_indirect=6;s.render.resolution_x=int(1600*Q);s.render.resolution_y=int(1000*Q);s.render.resolution_percentage=100;s.render.use_border=False;s.render.film_transparent=False
    s.view_settings.view_transform='AgX'
    try:s.view_settings.look=look
    except Exception:pass
    s.view_settings.exposure=exp;s.render.image_settings.file_format='PNG';s.render.image_settings.color_mode='RGB';s.render.filepath=f'/tmp/claude-0/s/081460740519/scratchpad/hw/q-{FULL}.png';bpy.ops.render.render(write_still=True)
glass=lambda: mat('gl',(1,1,1),.02,trans=1,ior=1.45)
def sheen():   # thin clear pane: only its reflections show
    m=bpy.data.materials.new('sh');m.use_nodes=True;nt=m.node_tree;o=nt.nodes['Material Output'];t=nt.nodes.new('ShaderNodeBsdfTransparent');g=nt.nodes.new('ShaderNodeBsdfGlossy');g.inputs['Roughness'].default_value=.03;f=nt.nodes.new('ShaderNodeFresnel');f.inputs[0].default_value=1.45;x=nt.nodes.new('ShaderNodeMixShader');nt.links.new(f.outputs[0],x.inputs[0]);nt.links.new(t.outputs[0],x.inputs[1]);nt.links.new(g.outputs[0],x.inputs[2]);nt.links.new(x.outputs[0],o.inputs[0]);return m

if V=='c':
    import numpy as np
    reset()
    def cream_knob(x,y,z,a,cr,ink):
        cyl(x,y,44,z,z+.17,cr,42,.05);box(x-16,y-42,x+16,y+34,z+.15,z+.60,cr,9,.07,rot=a,about=(x,y));box(x-2.5,y-40,x+2.5,y-6,z+.58,z+.612,ink,1,.004,rot=a,about=(x,y))
if FULL=='cry-c':   # the cobalt plate carries the Doppler wave, the knob is its source
    m=imat('p','/tmp/claude-0/s/081460740519/scratchpad/hw/t-cry.png',0,0,2320,800,.24,coat=.45);cx,cy=1064,352
    def f(x,y):
        dx=(x-cx)*S;dy=(y-cy)*S;M=.52;R=(M*dx+np.sqrt(dx*dx+(1-M*M)*dy*dy))/(1-M*M);r=np.hypot(dx,dy);return .20*np.cos(4.6*(R-1.0))*np.clip((r-1.15)/1.2,0,1)**1.5/np.sqrt(.7+.30*R)
    grid(-1400,-1500,3700,2300,f,m,1500,1100);k1=mat('k1',(.012,.013,.016),.30,coat=.4);k2=mat('k2',(.022,.023,.026),.55,bump=(60,.15));cyl(cx,cy,118,-.1,.34,k1,110,.05,seg=9*8,ribs=0);cyl(cx,cy,92,.3,.92,k2,89,.05);box(cx-7,cy-86,cx+7,cy-22,.90,.932,mat('w',(.85,.86,.9),.5),1,.005,rot=79,about=(cx,cy))
    world((.012,.018,.05),1);area((-2,9,7),(10,-4,0),6,4,2300,(1,.97,.94),mir=False);area((22,2,2.4),(10,-4,0),.8,12,420,(.55,.74,1));area((8,14,3),(10,-4,0),18,.9,300,(.8,.9,1))
    cam_((15.6,-15.8,7.4),(9.4,-3.4,.1),46,1.0,(10.4,-4.4,.6),-.12,0,6);render(.3)
if FULL=='ninaivu-c': # the pistachio plate remembers: each ring returns weaker and changed
    F=R4+'ninaivu/plugin/resource/face/';m=imat('p','/tmp/claude-0/s/081460740519/scratchpad/hw/t-nin.png',0,0,1200,560,.34,coat=.30);cx,cy=448,226
    def f(x,y):
        dx=(x-cx)*S;dy=(y-cy)*S;r=np.hypot(dx,dy);t=np.arctan2(dy,dx);h=0
        for i in range(8):
            R0=5.6-i*.66;c=i/7;rr=r+c*(.11*np.sin(5*t+i)+.06*np.sin(11*t-i*1.7)*c+.03*np.sin(23*t+2*i)*c);h=h+.86**i*.24*np.exp(-((rr-R0)/.17)**2)*(R0>.8)
        return h*np.clip((r-.62)/.5,0,1)
    grid(-1100,-1500,2400,1300,f,m,1500,1300);cr=mat('cream',(.80,.72,.55),.34,coat=.3);ink=mat('ink',(.012,.066,.052),.5);gr=mat('green',(.012,.066,.052),.42,coat=.15)
    for (x,y),a in(((448,226),-135),): cream_knob(x,y,float(f(np.array(float(x)),np.array(float(y)+.01)))-.02,a,cr,ink)
    for x in(): z=float(f(np.array(float(x)),np.array(458.)))-.02;cyl(x,458,31,z,z+.46,gr,27,.06,ribs=26,rd=.03)
    world((.05,.07,.05),1);area((-6,5,6),(5,-3,0),5,5,900,(1,.96,.88),mir=False);area((13,-3,1.6),(5,-3,0),.7,9,620,(1,.42,.12));area((5,9,3),(5,-3,0),14,.7,220,(.9,1,.9))
    cam_((7.6,-9.4,4.4),(4.5,-2.5,.1),46,1.0,(4.55,-2.6,.4),-.10,-.02,6);render(.25)
if FULL=='anbu-c':  # uneven swells reach the knob; past it they are level
    m=imat('p','/tmp/claude-0/s/081460740519/scratchpad/hw/t-anbu.png',0,0,1040,2480,.42,coat=.2);cx,cy=392,1095;am=np.array([1.5,.35,2.2,.5,1.9,.3,2.5,.45,1.7]+[.80]*30)
    def f(x,y):
        q=(x+.22*(y-cy)+30*np.sin(y*.006))*S*1.15+5.0;i=np.floor(q).astype(int);g=q-i;a=am[np.clip(i,0,38)];r=np.hypot(x-cx,y-cy)*S;return .19*a*np.sin(np.pi*g)**2*np.clip((r-1.35)/.9,0,1)
    grid(-1100,-200,2400,2700,f,m,1500,1300);Pk=mat('k',(.008,.008,.009),.26,coat=.5);Pm=imat('pm',T+'anbu-panel.jpg',0,0,1040,2480,.25,metal=.85,side=(.25,.25,.26),gain=2.2);cyl(cx,cy,130,-.05,.55,Pk,122,.05);cyl(cx,cy,79,.4,1.02,Pm,76,.03)
    world((.03,.02,.016),1);area((-8,-2,5),(4,-11,0),4,7,900,(1,.92,.80),mir=False);area((15,-9,2.2),(4,-11,0),.7,9,380,(1,.50,.34));area((4,3,3),(4,-11,0),12,.7,200,(1,.85,.7))
    cam_((8.4,-21.6,7.4),(3.9,-10.4,.1),46,1.2,(4.0,-11.2,.6),-.12,0,-5);render(.15)
if V=='c': sys.exit()
if K=='anbu':   # 2.0.0-beta.4, its own Blender scene
    load('anbu',.02,5.2,-12.4,-.10);bm=bmesh.new();bmesh.ops.create_cube(bm,size=1);bmesh.ops.scale(bm,vec=(519,1239,50),verts=bm.verts);bmesh.ops.translate(bm,vec=(0,0,-25.3),verts=bm.verts);obj(bm,'bd',mat('bd',(.42,.38,.30),.5));desk(-1.0,(.055,.006,.008),.4);UP(.02,.35,.05,.16,.5);world((.022,.013,.011),1);area((-9,-1,8),(5,-8,0),4,7,900,(1,.93,.82),mir=False);area((14,-3,3),(5,-9,0),.6,9,380,(1,.55,.40));area((4,6,5),(5,-7,0),9,.8,300,(1,.88,.74),mir=False);area((-6,6,7),(5,-6,0),3,.5,120,(1,.95,.9))
    area((5.2,-5.0,1.4),(5.2,-6.0,0),3.6,.2,22,(1,.72,.38),mir=False);area((-3,-14,4),(4,-10,0),1.2,5,160,(1,.9,.8))
    cam_((10.6,-20.4,9.2),(5.2,-6.9,.1),46,1.2,(5.2,-7.8,.4),-.20,-.06,3);render(.4)
if K=='ninaivu': # 0.4.0, its own Blender scene
    load('nin',.01,6,-2.72);dx=150;bpy.data.objects['cart'].location.x+=dx
    cm=mat('case',(.33,.47,.30),.5)
    def blk(x0,x1,y0,y1,z0,z1,o_=6):
        bm=bmesh.new();bmesh.ops.create_cube(bm,size=1);bmesh.ops.scale(bm,vec=(x1-x0,y1-y0,z1-z0),verts=bm.verts);bmesh.ops.translate(bm,vec=((x0+x1)/2,(y0+y1)/2,(z0+z1)/2),verts=bm.verts);bmesh.ops.bevel(bm,geom=list(bm.edges),offset=o_,segments=5,affect='EDGES');obj(bm,'case',cm)
    blk(-617,617,-289,289,-104,-6);blk(-617,617,-289,-262,-6.2,18.5,4);blk(-617,617,262,289,-6.2,18.5,4);blk(-617,-590,-289,289,-6.2,18.5,4);blk(596,617,-289,-126,-6.2,18.5,4);blk(596,617,170,289,-6.2,18.5,4)
    for o in bpy.data.objects:
        if o.name.split('.')[0] in('rail','wall','floor'):
            xs=[v[0] for v in o.bound_box];lo,hi=min(xs)+o.location.x,max(xs)+o.location.x
            if hi>612: a=(606-lo)/(hi-lo);o.scale.x=a;o.location.x=lo-a*(min(xs))
    gs=sheen()
    for m in bpy.data.materials:
        if m.name.split('.')[0]=='scale': m.node_tree.nodes['Principled BSDF'].inputs['Emission Strength'].default_value=2.2
    for o in bpy.data.objects:
        if any(m and m.name.split('.')[0]=='glass' for m in getattr(o.data,'materials',[])): o.data.materials.clear();o.data.materials.append(gs)
    desk(-1.05,(.075,.125,.072),.42);UP(.028,.45,.06,.18,.6,sss=('knob','ks','paper'));world((.045,.060,.045),1);area((-5,6,8),(7,-3,0),3,4,1150,(1,.95,.86),mir=False);area((-2,5,5),(8,-3,0),2.4,.5,260,(1,.97,.9),mir=False);area((18,1,3.4),(9,-3,0),.7,6,330,(1,.60,.30));area((5,-14,6),(8,-3,0),10,1.5,200,(.9,1,.92),mir=False)
    cam(0,0);render(.25)
if K=='x':      # 0.5.2 VANTA unit, its own Blender scene
    load('x',1,0,-10,0)
    for o in list(bpy.data.objects):
        if o.name.startswith(('reflector','wall','floor','leg_','desk','apron')): bpy.data.objects.remove(o)
        elif any(m and m.name=='trace' for m in getattr(o.data,'materials',[])): bpy.data.objects.remove(o)
    am=bpy.data.materials.new('amber');am.use_nodes=True;nt=am.node_tree;b=nt.nodes['Principled BSDF'];tc=nt.nodes.new('ShaderNodeNewGeometry');mp=nt.nodes.new('ShaderNodeMapping');mp.inputs['Scale'].default_value=(.55,1.5,1.5);mp.inputs['Rotation'].default_value=(0,.2,.5);no=nt.nodes.new('ShaderNodeTexNoise');no.inputs['Scale'].default_value=1.5;no.inputs['Detail'].default_value=7;no.inputs['Distortion'].default_value=1.4;rp=nt.nodes.new('ShaderNodeValToRGB');el=rp.color_ramp.elements;el[0].position=.44;el[0].color=(.010,.003,.001,1);el[1].position=.78;el[1].color=(1,.50,.13,1);e=el.new(.58);e.color=(.75,.17,.015,1)
    nt.links.new(tc.outputs['Position'],mp.inputs[0]);nt.links.new(mp.outputs[0],no.inputs['Vector']);nt.links.new(no.outputs[0],rp.inputs[0]);nt.links.new(rp.outputs[0],b.inputs['Emission Color']);inp(b,'Emission Strength',2.0);inp(b,'Base Color',(.02,.006,.002,1))
    for o in bpy.data.objects:
        if o.name.startswith('vflux'): print('VF',o.name,[m.name for m in o.data.materials],[round(v,2) for v in o.dimensions])
    c=bpy.data.objects['vflux_core'];c.data.materials.clear();c.data.materials.append(am)
    desk(-1.6,(.030,.018,.012),.5);world((.020,.015,.011),1);area((2,5,9),(8,-4.5,.6),6,2.4,760,(1,.90,.78),mir=False);area((-1,-10,5),(8,-4.5,.6),1,8,170,(1,.72,.48));area((19,1,6),(9,-5,.6),1.5,6,380,(1,.82,.66),mir=False);area((8,7,4),(8,-5,.6),14,.6,240,(1,.9,.8))
    cam_((13.8,-15.0,7.6),(8.9,-4.2,1.0),45,1.1,(8.6,-4.8,1.7),-.17,-.05,5);render(.25)
if K=='isai':   # 1.0.0, its own Blender scene
    e=load('isai',.006);[bpy.data.objects.remove(o) for o in list(bpy.data.objects) if o.name=='surround'];desk(-.30,(.028,.012,.008),.95);world((.030,.022,.017),1);area((-1,3,4.5),(5,-2.4,0),2,4,420,(1,.90,.76),mir=False);area((14,1.5,3.4),(8,-3.5,0),2.2,3.5,260,(1,.78,.50));area((5,3,2.5),(5,-3,0),7,.5,170,(1,.88,.74));area((6,-9,5),(6,-3,0),6,1,130,(1,.8,.65),mir=False)
    cam(0,0);render(.4)
if K in('kural','neethi','ih1','atelier','sample','gallery','arai'):
    reset()
if K=='sample':
    U=T+'pads.jpg';a=(0,0,786,1542);P=imat('p',U,*a,.30,side=(.55,.555,.56),coat=.35);PD=imat('pad',U,*a,.38,side=(.60,.60,.61),coat=.25);k_=786/458
    box(-26,-26,812,1568,-.62,-.02,mat('fr',(.02,.02,.022),.28,metal=1),92,.10);box(0,0,786,1542,-.1,.02,P,70,.04);PADS=[]
    for j,(y0,y1) in enumerate(((337,434),(446,543),(555,652),(664,762))):
        for i,(x0,x1) in enumerate(((19,117),(128,226),(237,335),(346,444))): PADS.append((box(x0*k_,y0*k_,x1*k_,y1*k_,0,.30,PD,38,.09),(x0+x1)/2*k_*S,-(y0+y1)/2*k_*S,(x1-x0)/2*k_*S))
    UP(.02,.25,.03,.10,.3);desk(-.62,(.050,.052,.056),.32);world((.035,.037,.041),1);area((-4,5,9),(4,-7,0),6,5,560,(.95,.97,1),mir=False);area((-6,-14,6),(3,-9,0),3,3,170,(.9,.94,1),mir=False);area((16,-4,5),(4,-8,0),.9,9,300,(1,.93,.84),mir=False);cam((0,0,9),(0,0,0));render(-.1)
if K=='gallery':
    U=T+'phone.jpg';a=(0,0,786,1704);P=imat('p',U,*a,.10,es=1.6,side=(.02,.02,.022),coat=.9)
    box(-24,-24,810,1728,-.62,-.02,mat('fr',(.10,.10,.105),.26,metal=1),96,.10);box(0,0,786,1704,-.1,.02,P,78,.03)
    UP(.02,.3,.03,.08,.35);desk(-.62,(.010,.010,.011),.22);world((.012,.012,.013),1);area((-3,4,9),(4,-7,0),5,2,260,(.9,.95,1),mir=False);area((17,-3,5),(4,-8,0),.8,9,300,(1,.96,.90),mir=False);cam((0,0,9),(0,0,0));render(.1)
if K=='arai':
    U=T+'comments.jpg';a=(0,0,1600,1075);P=imat('p',U,*a,.12,es=1.5,side=(.014,.010,.012),coat=.8);box(0,0,1600,1075,-.5,0,P,22,.05)
    UP(.018,.3,.035,.10,.4);desk(-.5,(.014,.007,.010),.2);world((.012,.007,.010),1);area((-2,4,8),(8,-5,0),5,1.2,230,(1,.86,.90),mir=False);area((24,-2,5),(9,-5,0),.8,8,300,(1,.45,.60),mir=False);cam((0,0,9),(0,0,0));render(.1)
if K in('kural','neethi','ih1','atelier'):
    pass
if K=='kural':
    U=T+'kural-harmony.jpg';a=(0,0,1600,1018);P=imat('p',U,*a,.22,side=(.55,.66,.70),coat=.7);Sc=imat('s',U,*a,.12,es=1.5);cap=imat('cap',U,*a,.3,side=(.55,.68,.73),coat=.4);bl=mat('bl',(.012,.055,.10),.3,coat=.5)
    box(0,72,1600,978,-.8,0,P,26,.08);pane(77,92,1020,551,.012,Sc);box(70,85,1027,95,0,.07,bl,4,.02);box(70,548,1027,558,0,.07,bl,4,.02);box(70,85,80,558,0,.07,bl,4,.02);box(1017,85,1027,558,0,.07,bl,4,.02);pane(80,95,1017,548,.055,sheen())
    en=mat('en',(.56,.66,.70),.30,coat=.5);cp=mat('cp',(.66,.76,.80),.22,coat=.8);iv=mat('iv',(.010,.045,.085),.35)
    for (x,y,r),an in zip(((1152,245,69),(1129,439,38),(1278,439,38),(1428,439,38),(852,690,38),(951,690,38),(852,846,38),(951,846,38),(1325,716,38),(1441,716,38),(1110,883,27),(1217,883,27),(1334,883,27),(1447,883,27)),(-45,135,-135,-135,62,-55,-55,-40,68,0,0,0,80,45)): turned(x,y,r,an,en,cp,iv,h=.0088)
    # the sung line leaves the glass, and four voices follow
    import numpy as np
    from PIL import Image
    UP(.02,.3,.05,.14,.4);desk(-.8,(.030,.075,.095),.25);world((.05,.08,.10),1);area((-3,5,9),(8,-5,0),6,6,1100,(.92,.98,1),mir=False);area((22,-2,6),(8,-5,0),1,9,420,(.7,.92,1),mir=False);cam((14.6,-14.6,6.0),(8.6,-4.9,.1),46,1.2,focus=(9.0,-4.9,.3),sx=-.13,sy=0,roll=5);render(.0)
if K=='neethi':
    U=nee();a=(0,0,1320,836);P=imat('p',U,*a,.16,es=3.2,side=(.012,.010,.012),coat=.8);cap=imat('cap',U,*a,.32,es=2.2,side=(.018,.016,.018),coat=.3);box(0,52,1320,836,-.5,0,P,14,.05)
    kb=mat('kb',(.013,.012,.014),.42);kc=mat('kc',(.020,.018,.021),.26,coat=.4);ki=mat('ki',(1,.5,.7),.4,emit=(1,.42,.62),es=3)
    for (x,y,r),an in zip(((114,704,49),(288,704,29),(431,704,29),(594,704,29),(732,704,29),(1042,704,21),(1155,704,29)),(0,-42,0,-75,120,-68,0)): turned(x,y,r,an,kb,kc,ki,h=.0105)
    pk=mat('pk',(1,.12,.40),.4,emit=(1,.10,.34),es=5);pw=mat('pw',(.9,.25,.5),.6);import numpy as np
    rg=np.random.default_rng(3);n=230000;x=150+1073*rg.random(n)**.9;yl=203+(x-150)*(322-203)/1073;h=rg.exponential(1,n)*np.minimum(1,(x-140)/160)*(.03+.17*(.5+.5*np.sin(x*.012+1))**2);h[:90000]*=.18;h=h*np.clip((1223-x)/170,0,1)**.6;y=yl+rg.normal(size=n)*(4+26*h);dust(np.stack([x*S,-y*S,.008+h],1),.0032+.0055*rg.random(n)**3,mat('pk',(1,.12,.40),.4,emit=(1,.09,.32),es=1.5))
    UP(.018,.3,.035,.10,.4,skip=('ki',));desk(-.5,(.020,.006,.012),.22);world((.012,.008,.010),1);area((-2,4,7),(6,-4,0),5,1.2,260,(1,.8,.88),mir=False);area((20,-2,5),(7,-4,0),.8,8,300,(1,.35,.6),mir=False);cam((12.6,-12.0,4.4),(7.2,-3.9,.1),46,.95,focus=(7.8,-3.4,.1),sx=-.13,sy=.0,roll=5);render(.1)
if K=='ih1':
    from PIL import Image
    import numpy as np
    U=T+'ih1-editor.jpg';a=(0,0,1177,900);P=imat('p',U,*a,.12,es=1.5,side=(.010,.010,.014),coat=.8);box(0,0,1177,900,-.4,0,P,16,.05);A=np.asarray(Image.open(U).convert('RGB'),float)/255;L=A.sum(2)/3;L[:, :440]=0;L[850:]=0;L[:60]=0;p=(np.maximum(L-.10,0)**1.5).ravel();p/=p.sum();rg=np.random.default_rng(1);n=260000;ix=rg.choice(p.size,n,p=p);ys,xs=np.divmod(ix,1177);l=L.ravel()[ix]
    xs=xs+rg.normal(0,1,n)*rg.exponential(9,n);ys=ys+rg.normal(0,1,n)*rg.exponential(9,n);w=np.sin(xs*.012)*np.cos(ys*.014)+.5*np.sin(xs*.031+ys*.02);z=np.maximum(.015,(rg.exponential(1,n)*.34+.22*w+.22)*l*1.25);C=np.stack([xs*S,-ys*S,z],1);R=.003+.006*rg.random(n)**4
    for lo,hi,c,e in((0,.26,(.20,.10,1),.55),(.26,.42,(.46,.20,1),.75),(.42,9,(1,.50,1),1.15)): k=(l>=lo)&(l<hi);dust(C[k],R[k],mat('g',c,.5,emit=c,es=e))
    UP(.018,.3,.035,.10,.4);desk(-.4,(.008,.007,.016),.2);world((.008,.007,.012),1);area((-2,3,7),(6,-4,0),5,1,130,(.8,.78,1),mir=False);area((19,-1,5),(7,-4,0),.8,8,240,(.6,.42,1),mir=False);cam((11.2,-14.6,6.4),(6.9,-4.3,.3),46,1.3,focus=(7.6,-4.0,.5),sx=-.12,sy=0,roll=5);render(.15)
if K=='atelier':
    from PIL import Image as I_,ImageOps;U='/tmp/claude-0/s/081460740519/scratchpad/hw/at.png';I_.open(T+'atelier-main.jpg').convert('RGB').point(lambda v:int(255*(v/255)**2.6*1.12) if v<240 else 255).save(U);a=(0,0,1600,1000);P=imat('p',U,*a,.8,side=(.75,.66,.5));bm=bmesh.new();nx,ny=120,80;V=[]
    def curl(u,v): return .02+.9*max(0,u-.80)**2*7*(.6+.4*v)+.5*max(0,.12-v)**2*30+.03*math.sin(u*5+v*3)
    for j in range(ny+1): V.append([bm.verts.new((16*i/nx,-10*j/ny,curl(i/nx,j/ny))) for i in range(nx+1)])
    for j in range(ny):
        for i in range(nx): bm.faces.new((V[j+1][i],V[j+1][i+1],V[j][i+1],V[j][i]))
    obj(bm,'paper',P,80);br=mat('br',(.72,.50,.20),.25,metal=1)
    # the blocks stand up from the drawing
    pa=imat('bk',U,*a,.75,side=(.80,.72,.56));gold=mat('au',(.70,.47,.17),.3,metal=1)
    from PIL import Image
    for q in((811,668,882,700)): pass
    BL=[(810,725,921,824),(970,725,1080,824),(1150,725,1260,824),(1330,725,1440,824)]
    for q in((807,722,914,822),(966,722,1078,822),(1130,722,1242,822),(1130,866,1242,962),(1130,592,1242,690)): pass
    desk(-.02,(.16,.105,.060),.55);world((.12,.10,.08),1);area((-4,7,7),(9,-6,0),2.0,2.0,900,(1,.90,.74),60);area((18,3,8),(8,-6,0),6,6,220,(.85,.92,1))
    cam((13.0,-15.4,6.2),(8.4,-5.3,.1),46,1.4,focus=(8.6,-6.6,.1),sx=-.12,sy=0,roll=5);render(-.55)
if K=='thudi':
    src=open(R4+'thudi/art/blender/render_ui.py').read();ns={'__name__':'t','__file__':R4+'thudi/art/blender/render_ui.py'};ns_out='/tmp/claude-0/s/081460740519/scratchpad/hw/tout';sys.argv=['x','--',ns_out];exec(compile(src,'t','exec'),ns);ns['render']=lambda p:None;ns['build_panel']();strip()
    U=T+'thudi-kits.jpg';a=(0,0,940,1210);pane(213,56,767,234,.054,imat('lcd',U,*a,.12,es=1.9));[setattr(o,'data',o.data) or o.data.materials.clear() or o.data.materials.append(mat('em',(.60,.60,.62),.42,metal=.45)) for o in bpy.data.objects if o.name.startswith('emblem')];rub=lambda c,e=None,s=0:mat('rb',c,.8,bump=(220,.12),emit=e,es=s)
    lay=ns['LAY'];pl=lay['pads'];lit={2:.95,7:.45,9:.25}
    for i in range(16):
        c,r=i%4,3-i//4;x=pl['left']+c*(pl['size']+pl['gapX']);y=pl['top']+r*(pl['labelH']+pl['size']+pl['rowGap'])+pl['labelH'];z=-.055;e=lit.get(i);box(x,y,x+150,y+150,z,.17 if e else .21,rub((.30,.05,.03),(1,.10,.035),e*1.3) if e else rub((.115,.115,.112)),7,.09)
    lb=imat('lab',U,*a,.8,gain=1.6)
    for r in range(4): y=pl['top']+r*(26+150+16);pane(194,y+2,912,y+25,-.052,lb)
    kb=mat('kb',(.012,.012,.013),.42);kr=mat('kr',(.30,.018,.014),.35,coat=.3);w=mat('w',(.8,.8,.78),.5)
    def kn(x,y,r,top,an): turned(x,y,r,an,kb,top,w,h=.0125,ribs=30)
    def kn_(x,y,r,top,an): cyl(x,y,r,0,.011*r,kb,r*.9,.03,ribs=36,rd=.045);cyl(x,y,r*.7,.009*r,.0165*r,top,r*.66,.03);box(x-1.6,y-r*.62,x+1.6,y-r*.25,.0163*r,.0170*r,w,1,.002,rot=an,about=(x,y))
    kn(100,118,44,kr,110);kn(100,238,32,kb,-95)
    for i,an in enumerate((105,-135,0,-28,-40,-135,-30,-135)): kn(232+92.5*i,352,30,kb,an)
    al=mat('al',(.55,.55,.57),.35,metal=1,bump=(300,.05));cyl(858,132,56,0,.18,al,53,.03,ribs=60,rd=.02);cyl(858,132,51,.16,.21,al,50,.02)
    for x,y,w_,h in [tuple(b) for b in lay['softKeys']]+[(52,300,96,32),(52,426,96,30),(812,210,92,32)]: box(x,y,x+w_,y+h,0,.07,rub((.17,.17,.165)),4,.03)
    for q in((222,271,336,294),(362,271,476,294),(502,271,616,294),(642,271,756,294)): pass
    # powder thrown by the pads that were just hit
    import numpy as np
    rg=np.random.default_rng(5);PC=[]
    for cx,cy,h,n in((648,1107,2.1,190000),(835,915,1.25,90000),(462,723,.75,45000)):
        t=rg.random(n)*2*np.pi;u=rg.random(n);zz=h*u**1.5*(1+.16*np.sin(5*t+cx)+.10*np.sin(11*t));q=.30+.52*zz/h*(1+.22*np.sin(5*t+cx))+rg.normal(size=n)*(.03+.09*u);PC.append(np.stack([cx*S+q*np.cos(t),-cy*S+q*np.sin(t),.2+zz],1))
        k=n//5;q=.62*np.sqrt(rg.random(k));t=rg.random(k)*2*np.pi;PC.append(np.stack([cx*S+q*np.cos(t),-cy*S+q*np.sin(t),.215+rg.exponential(.012,k)],1))
    PC=np.concatenate(PC);dust(PC,.0030+.0055*rg.random(len(PC))**4,mat('pw',(.95,.93,.9),.8,emit=(1,.88,.80),es=.13));UP(.025,.5,.035,.16,.7,sss=('rb',));desk(-.30,(.008,.008,.010),.3);world((.012,.012,.015),1);area((-4,3,7),(5,-8,0),3,5,1150,(1,.96,.9),mir=False);area((-5,-4,7),(4,-9,0),.6,8,330,(.8,.88,1),mir=False);area((16,-5,5),(5,-9,0),.6,8,420,(.45,.62,1),mir=False);area((4,3,3),(5,-7,0),8,.6,120,(.8,.88,1))
    cam((8.6,-20.0,8.4),(5.0,-7.4,.1),46,1.4,focus=(4.7,-10.0,.4),sx=-.14,sy=.03,roll=-5);render(.3)
if K=='cry':
    src=open(R4+'cry-vst/ui/src/scene.py').read().rstrip();assert src.endswith('main()');src=src[:-6];ns={'__name__':'c','__file__':R4+'cry-vst/ui/src/scene.py'};exec(compile(src,'c','exec'),ns);CB=BL+'cry16.blend';reset();pal=ns['palette']('cobalt');
    if os.path.exists(CB): ns['build_panel']=ns['build_screw']=ns['build_knob']=ns['build_inout']=ns['build_switch']=lambda *a:None;(bpy.ops.wm.open_mainfile(filepath=CB),strip())
    ns['build_panel'](pal)
    for i,(x,y) in enumerate(ns['L']['screws']): ns['build_screw'](x,y,[.35,1.1][i],pal)
    ns['build_knob'](7,pal);ns['build_inout'](True,pal);ns['build_switch'](False,pal);bpy.ops.wm.save_as_mainfile(filepath=CB);U_=ns['U'];PP=ns['P'];g=lambda x,y,z=0:tuple(PP(x,y,z));u=U_
    print('U',U_)
    box_m=mat('d',(.012,.030,.13),.28);bm=bmesh.new();v=[bm.verts.new(p) for p in((-9,-9,-.03*u),(9,-9,-.03*u),(9,9,-.03*u),(-9,9,-.03*u))];bm.faces.new(v);obj(bm,'desk',box_m);world((.012,.018,.045),1);k=(u/.88)**2
    area((-.55*u,.45*u,.75*u),g(300,90),.28*u,.5*u,5.0*k,(1,.97,.93),mir=False);area((.75*u,-.05*u,.20*u),g(330,100),.05*u,.7*u,2.6*k,(.55,.75,1));area((0,.5*u,.32*u),g(290,90),1.1*u,.05*u,1.6*k)
    cam(g(420,430,300),g(255,98,4),52,2,focus=g(266,95,20),sx=-.12,sy=0,roll=5);bpy.data.cameras['c'].dof.aperture_fstop=9;render(.1)
if K=='mq5':    # 0.3.0-beta.2, its own Blender scene
    load('mq5m',.012,0,-9.24,0);bpy.data.materials['disp'].node_tree.nodes['Principled BSDF'].inputs['Emission Strength'].default_value=.95;desk(-.06,(.006,.006,.008),.25);world((.013,.014,.018),1);area((-4,5,8),(7,-5,0),5,4,1500,(1,.96,.9),mir=False);area((26,-2,7),(7,-6,0),.8,12,900,(1,.76,.46));area((7,6,3.5),(7,-5,0),13,.6,300,(.78,.86,1),mir=False);area((3,-15,6),(7,-7,0),8,2,300,(.95,.96,1),mir=False)
    area((9,-13,5),(8,-7,0),7,1,240,(1,.95,.88),mir=False);cam(0,0);render(1.25)
if K=='ringo':
    bpy.ops.wm.open_mainfile(filepath=R4+'time-signature-vst3/assets/studio/Ringo.blend',load_ui=False);strip();[setattr(o,'visible_camera',True) for o in bpy.data.objects]
    import wave,numpy as np
    from PIL import Image,ImageDraw
    w=wave.open(B+'r4n.ringo-comparison.wav');r=np.frombuffer(w.readframes(w.getnframes()),np.uint8).reshape(-1,3).astype(np.int32);r=r[:,0]|(r[:,1]<<8)|(r[:,2]<<16);r=np.where(r>=1<<23,r-(1<<24),r)/2**23;r=r[9*48000:9*48000+84000*2];im=Image.new('RGB',(2768,528),(5,3,2));d=ImageDraw.Draw(im);q=np.array_split(r,640);mx=np.abs(r).max()
    for i,c in enumerate(q): a_,b_=c.min()/mx,c.max()/mx;x=60+i*4.14;d.rectangle((x,264-b_*205-1,x+2.4,264-a_*205+1),fill=(255,140,30))
    p='/tmp/claude-0/s/081460740519/scratchpad/hw/rd.png';im.save(p);root=shrink(.01)
    dg=bpy.data.objects['Display glass'];bb=[dg.matrix_world@Vector(c) for c in dg.bound_box];bpy.context.view_layer.update();bb=[dg.matrix_world@Vector(c) for c in dg.bound_box];xs=[b.x for b in bb];ys=[b.y for b in bb];zs=[b.z for b in bb];print('disp',min(xs),max(xs),min(ys),max(ys),max(zs));x0,x1,y0,y1=min(xs)*100+6,max(xs)*100-6,-(max(ys)*100-6),-(min(ys)*100+6)
    pane(x0,y0,x1,y1,max(zs)+.004,imat('dd',p,x0,y0,x1-x0,y1-y0,.1,es=6))
    for nm,t in(('LCD glass','4/4'),('LCD glass.001','7/8')):
        o=bpy.data.objects[nm];b_=[o.matrix_world@Vector(c) for c in o.bound_box];cx=sum(v.x for v in b_)/8;cy=sum(v.y for v in b_)/8;z=max(v.z for v in b_);f=bpy.data.curves.new('t','FONT');f.body=t;f.size=.40;f.align_x='CENTER';f.align_y='CENTER';f.font=bpy.data.fonts.load(R4+'xbass/design/fonts/IBMPlexMono-Bold.ttf');q_=link(bpy.data.objects.new('t',f));q_.location=(cx,cy,z+.006);f.materials.append(mat('lk',(.008,.010,.004),.9))
    desk(-.44,(.25,.235,.21),.5);world((.05,.047,.042),1);area((-6,4,6),(0,-1,0),3,4,360,(1,.95,.88),mir=False);area((7,0,2.0),(1,-1,0),.5,6,130,(1,.62,.35));area((0,6,4),(0,0,0),8,.8,130,(.9,.95,1))
    cam((4.0,-8.4,3.6),(-.15,-.75,0),50,.95,focus=(-.3,-1.2,.1),sx=-.13,sy=.01,roll=6);render(.15)
