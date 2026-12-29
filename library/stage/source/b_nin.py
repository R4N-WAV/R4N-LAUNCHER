import sys,os
D='/tmp/claude-0/s/081460740519/scratchpad/hw/';R=D+'src/ninaivu/'
os.environ['NNV_KIT_ROOT']='/home/user/r4n-wav/4-ui-kit';sys.path.insert(0,R+'ui/studio');sys.argv=['x']
from PIL import ImageFont as _F
_o=_F.truetype
def _t(f,*a,**k):
    if not os.path.exists(str(f)): print('MISSING',f)
    return _o(f,*a,**k)
_F.truetype=_t
import concepts as C,studio as S,bpy
print('PALETTE',C.A);S.begin(8,2.0);L=C.Matchbox();L.build('seated',1,0);bpy.ops.file.pack_all();bpy.ops.wm.save_as_mainfile(filepath=D+'bl/nin.blend');print('SAVED',S.W,S.H,len(bpy.data.objects))
