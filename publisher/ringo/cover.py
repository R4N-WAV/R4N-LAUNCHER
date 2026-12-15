"""Render the original wordmark from Ringo.blend in the kit's lighting."""
import bpy
from pathlib import Path
s = bpy.context.scene
for obj in s.objects:
    if obj.type in ('FONT', 'MESH') and obj.name not in ('ringo', 'Vermilion dot', 'Front housing'):
        obj.hide_render = True
# The front plate fills a 180-unit square centred on the printed mark.
bpy.ops.mesh.primitive_cube_add(location=(-366,-55,-1.01))
plane = bpy.context.object
plane.scale = (95,95,1)
plane.data.materials.append(s.objects['Front housing'].data.materials[0])
s.objects['Front housing'].hide_render = True
s.camera.location = (-366,-54,1000)
s.camera.data.ortho_scale = 180
s.render.resolution_x = s.render.resolution_y = 1200
s.cycles.samples = 10
s.render.image_settings.file_format = 'JPEG'
s.render.image_settings.quality = 94
s.render.filepath = str(Path('catalog/presentation/assets/r4n.ringo/cover.jpg').resolve())
bpy.ops.render.render(write_still=True)
