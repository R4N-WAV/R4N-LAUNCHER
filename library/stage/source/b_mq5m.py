import sys,os,math
D='/tmp/claude-0/s/081460740519/scratchpad/hw/';f=D+'src/mq-5/ui/blender/panel030.py';sys.path.insert(0,os.path.dirname(f));ns={'__name__':'p','__file__':f};exec(compile(open(f).read(),f,'exec'),ns)
import bpy;from mathutils import Vector
S=ns['S'];BY=ns['BY'];bpy.ops.wm.read_factory_settings(use_empty=True);m=ns['mats_030']();ns['build_panel'](m);W,H=ns['W'],ns['H'];CELL,HT=ns['CELL'],ns['HW_TOP']
def em(n,c,s): 
    q=bpy.data.materials.new(n);q.use_nodes=True;b=q.node_tree.nodes['Principled BSDF'];b.inputs['Base Color'].default_value=(0,0,0,1);b.inputs['Emission Color'].default_value=(*c,1);b.inputs['Emission Strength'].default_value=s;return q
wt=em('w',(1,.98,.95),1.6);am=em('a',(1,.45,.06),3);bl=em('b',(.12,.42,1),3);rd=em('r',(1,.10,.06),3);gy=em('g',(.55,.55,.55),.7)
def knob(name,D_,x,y,a,z,seed):
    before=set(bpy.data.objects);S.knob(name,D_,x,BY(y),a,m,seed)
    for o in set(bpy.data.objects)-before: o.location.z+=z
gr=em('gr',(.10,.62,.18),3);bands=[('EQ','+4.0 dB','70.00 Hz','0.70',0,(48,-100,-30),gy,'GAIN'),('PUMP','−9.0 dB','250.0 Hz','0.70',0,(-85,-28,-30),am,'DEPTH'),('COMP','40 %','900.0 Hz','0.70',0,(55,15,-30),bl,'COMP'),('EXPAND','60 %','3.500 kHz','1.20',0,(-80,62,10),gr,'EXPAND'),('CLIP','60 %','11.00 kHz','0.70',0,(80,105,-30),rd,'CLIP')]
AMT,FRQ,QK=ns['AMT'],ns['FRQ'],ns['QK'];aw,fw,qw=ns['AMT_WIN'],ns['FRQ_WIN'],ns['Q_WIN'];ink=ns['ink']
for b,(mode,v,fr,q,tg,an,c,lab) in enumerate(bands):
    x0=CELL*b
    for i,((cx,cy),a) in enumerate(zip((AMT,FRQ,QK),an)): knob(f'k{b}{i}',ns['KNOB_D'],x0+cx,HT+cy,a,-1.8,40+b*3+i)
    mi=['EQ','PUMP','COMP','CLIP'].index(mode.replace('EXPAND','COMP'));ang=ns['ANG'][mi];before=set(bpy.data.objects);ns['lever_sprite'](m,ang,x0+ns['LEVER'][0],HT+ns['LEVER'][1],-1.8)
    kx,ky,ks=x0+ns['KEY'][0],HT+ns['KEY'][1],ns['KEY'][2];S.box(f'key{b}',kx,BY(ky),-2.6+3.4,ks-1.6,ks-1.6,6,m['key'],bevel=2.0)
    o=bpy.data.objects.get(f'mled{b}{mi}');
    if o: o.data=o.data.copy();o.data.materials.clear();o.data.materials.append(em('l',{'EQ':(1,1,1),'PUMP':(1,.45,.06),'COMP':(.12,.42,1),'EXPAND':(.10,.72,.2),'CLIP':(1,.10,.06)}[mode],5))
    z=-2.5;ink(f'v{b}',v,x0+aw[0]+9,HT+aw[1]+32,z,22,wt,'LEFT',True);ink(f'n{b}',lab,x0+aw[0]+9,HT+aw[1]+11,z,12.5,c,'LEFT');ink(f'f{b}',fr,x0+fw[0]+fw[2]-9,HT+fw[1]+fw[3]/2,z,18,wt,'RIGHT',True);ink(f'q{b}',q,x0+qw[0]+qw[2]-9,HT+qw[1]+qw[3]/2,z,18,wt,'RIGHT',True);ink(f'ql{b}','Q',x0+qw[0]+9,HT+qw[1]+qw[3]/2,z,12.5,gy,'LEFT')
    if tg:
        tx,ty=x0+ns['TOGGLE'][0],HT+ns['TOGGLE'][1];a=math.radians(50);d=Vector((math.sin(a),0,math.cos(a)));p=Vector((tx,BY(ty),2.8));t=S.cylinder('tb',1.7,15,32,m['metal'],0,0,0,bevel=.5);t.location=p+d*7.5;t.rotation_euler=(0,a,0)
for (cx,cy),w in zip((ns['IN_K'],ns['OUT_K']),ns['IO_WIN']): knob('io%d'%cx,ns['IO_D'],cx,cy,0,0,900+int(cx));ink('iov%d'%cx,'+0.0 dB',w[0]+w[2]-7,w[1]+w[3]/2,-1.1,17,wt,'RIGHT',True)
P=ns['PRESET'];ink('pr','Init',P[0]+P[2]/2,P[1]+P[3]/2,-1.1,17,wt,'CENTER',True)
# the display, redrawn at full resolution in the released layout
from PIL import Image,ImageDraw,ImageFont,ImageFilter;import numpy as np
ax,ay,aw_,ah=ns['ACTIVE'];K=2.6;w,h=int(aw_*K),int(ah*K);im=Image.new('RGB',(w,h),(2,2,3));d=ImageDraw.Draw(im);F=ImageFont.truetype('/usr/share/fonts/opentype/inter/Inter-Medium.otf',int(12*K));L,Rr,Tp,Bt=44*K,w-46*K,20*K,h-26*K;fx=lambda f:L+(Rr-L)*math.log10(f/20)/3;gy_=lambda db:Tp+(Bt-Tp)*(6-db)/12
rg=np.random.default_rng(8);fs=np.geomspace(20,20000,900);base=np.interp(np.log10(fs),np.log10([20,30,45,52,62,72,100,125,170,250,380,700,2e3,2e4]),[-66,-61,-44,-33,-33,-54,-47,-58,-52,-42,-32,-29,-29,-31]);n=np.convolve(rg.normal(size=900),np.ones(5)/5,'same')*np.linspace(1,6,900)**.8;sp=base+n+15*np.exp(-((np.log(fs/2000))/.018)**2);ys=Tp+(Bt-Tp)*(-sp)/84;pts=list(zip([fx(f) for f in fs],ys));d.polygon(pts+[(Rr,Bt),(L,Bt)],fill=(24,26,34))
for f in [20,30,40,50,60,70,80,90,100,200,300,400,500,600,700,800,900,1e3,2e3,3e3,4e3,5e3,6e3,7e3,8e3,9e3,1e4,2e4]: d.line((fx(f),Tp,fx(f),Bt),fill=(52,53,60) if str(int(f))[0] in '125' else (30,31,36),width=3)
for db in range(-6,7,3): d.line((L,gy_(db),Rr,gy_(db)),fill=(52,53,60),width=3);d.text((Rr+8*K,gy_(db)),f'{db:+d}' if db else '0',font=F,fill=(150,150,155),anchor='lm')
for f,t in((20,'20'),(50,'50'),(100,'100'),(200,'200'),(500,'500'),(1e3,'1k'),(2e3,'2k'),(5e3,'5k'),(1e4,'10k'),(2e4,'20k')): d.text((fx(f),Bt+13*K),t,font=F,fill=(170,170,172),anchor='mm')
d.line(pts,fill=(150,156,172),width=5,joint='curve');lx=np.log(fs);cv=lambda f0,g,wd:g*np.exp(-((lx-math.log(f0))/wd)**2)
a_=cv(120,-9,.75);b_=cv(1966,4.2,.42);e=a_+b_+2.2/(1+np.exp(-(lx-math.log(9000))*3));e=np.clip(e,-6,6);y0=gy_(0)
gl=im.filter(ImageFilter.GaussianBlur(14));im=Image.fromarray(np.clip(np.asarray(im,float)+.30*np.asarray(gl,float),0,255).astype('uint8'));im.save(D+'mqdisp5.png')
q=bpy.data.materials.new('disp');q.use_nodes=True;nt=q.node_tree;t=nt.nodes.new('ShaderNodeTexImage');t.image=bpy.data.images.load(D+'mqdisp5.png');bs=nt.nodes['Principled BSDF'];bs.inputs['Base Color'].default_value=(0,0,0,1);nt.links.new(t.outputs[0],bs.inputs['Emission Color']);bs.inputs['Emission Strength'].default_value=2.6
me=bpy.data.meshes.new('dp');me.from_pydata([(ax,BY(ay+ah),-2.3),(ax+aw_,BY(ay+ah),-2.3),(ax+aw_,BY(ay),-2.3),(ax,BY(ay),-2.3)],[],[(0,1,2,3)]);me.uv_layers.new();[setattr(me.uv_layers[0].data[i],'uv',u) for i,u in enumerate(((0,0),(1,0),(1,1),(0,1)))];me.materials.append(q);S.link(bpy.data.objects.new('dp',me))
for o in list(bpy.data.objects):
    if o.name.startswith('softbox'): bpy.data.objects.remove(o)
bpy.ops.wm.save_as_mainfile(filepath=D+'bl/mq5m.blend');print('SAVED',W,H,len(bpy.data.objects))
