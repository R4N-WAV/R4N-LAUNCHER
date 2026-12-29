import sys,os
R='/tmp/claude-0/s/081460740519/scratchpad/hw/src/anbu';os.environ['FOUR_UI_KIT_DIR']='/home/user/r4n-wav/4-ui-kit';f=R+'/tools/face3d/anbu3d.py';sys.argv=[f,'none'];ns={'__name__':'a','__file__':f};exec(compile(open(f).read(),f,'exec'),ns)
ns['METER']=ns['meter_geom']();ns['part_maps']();st=ns['state_with'](needle=6.5,COMPRESS=True,lamp_COMPRESS=True);print({k:v for k,v in st.items() if k!='_meter'})
ns['build'](st);import bpy;bpy.ops.wm.save_as_mainfile(filepath=os.path.join(R,'../../bl/anbu.blend'));print('SAVED',ns['W'],ns['H'])
