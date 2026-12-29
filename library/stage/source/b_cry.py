import sys,os,re
f='/tmp/claude-0/s/081460740519/scratchpad/hw/src/cry-vst/ui/src/scene.py';s=open(f).read().replace('bpy.ops.render.render(write_still=True)','pass');sys.argv=[f,'--','--out','/tmp/x.png','--pitch','7','--formant','follow','--inout','in','--blend','/tmp/claude-0/s/081460740519/scratchpad/hw/bl/cry16.blend'];exec(compile(s,f,'exec'),{'__name__':'__main__','__file__':f})
