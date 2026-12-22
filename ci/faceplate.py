"""Opens a VST3's editor in a plain window and saves pictures of it: faceplate.py PLUGIN.vst3 OUT_PREFIX
A minimal host: factory, component, controller, connect the two, view. No audio runs. Windows and pillow only."""
import ctypes, faulthandler, os, sys, tkinter, uuid
from ctypes import POINTER, WINFUNCTYPE, byref, c_char, c_int32, c_long, c_void_p, cast
from PIL import ImageGrab

faulthandler.enable()
ctypes.windll.user32.SetProcessDPIAware()
ctypes.OleDLL("ole32").OleInitialize(None)
bundle, out = sys.argv[1:3]
dll = os.path.join(bundle, "Contents", "x86_64-win", os.path.basename(bundle))
iid = lambda s: (c_char * 16)(*[bytes([b]) for b in uuid.UUID(s).bytes_le])
COMPONENT, CONTROLLER, LINK = map(iid, ("E831FF31F2D54301928EBBEE25697802", "DCD7BBE37742448DA874AACC979C759E", "70A4156F6E6E4026989148BFAA60D8D1"))


def call(obj, slot, *args, result=c_long, types=None):
    f = cast(cast(obj, POINTER(c_void_p))[0], POINTER(c_void_p))[slot]
    return WINFUNCTYPE(result, c_void_p, *(types or [c_void_p] * len(args)))(f)(obj, *args)


class ClassInfo(ctypes.Structure):
    _fields_ = [("cid", ctypes.c_ubyte * 16), ("many", c_int32), ("category", c_char * 32), ("name", c_char * 64)]


lib = ctypes.WinDLL(dll)
lib.InitDll.restype = ctypes.c_bool
print("loaded", os.path.getsize(dll), "bytes, InitDll", lib.InitDll())
lib.GetPluginFactory.restype = c_void_p
factory = lib.GetPluginFactory()
classes = []
for i in range(call(factory, 4, result=c_int32)):
    c = ClassInfo(); call(factory, 5, i, byref(c), types=[c_int32, c_void_p]); classes.append(c)
    print("class", c.name.decode(), "/", c.category.decode())


def make(category, interface):
    c, p = next(c for c in classes if c.category.decode() == category), c_void_p()
    r = call(factory, 6, byref(c.cid), byref(interface), byref(p)); print(category, "created", hex(r & 0xffffffff), "initialized", call(p, 3, None))
    return p


def link(p):
    q = c_void_p(); call(p, 0, byref(LINK), byref(q)); return q


component, controller = make("Audio Module Class", COMPONENT), make("Component Controller Class", CONTROLLER)
a, b = link(component), link(controller)
print("connected", call(a, 3, b), call(b, 3, a), "parameters", call(controller, 8, result=c_int32))
view = c_void_p(call(controller, 17, b"editor", result=c_void_p, types=[ctypes.c_char_p]))
if not view: sys.exit("no editor")
size = (c_int32 * 4)(); call(view, 9, byref(size)); w, h = size[2] - size[0], size[3] - size[1]
print("editor", w, h)
root = tkinter.Tk(); root.overrideredirect(True); root.geometry(f"{w}x{h}+20+20"); root.attributes("-topmost", True)
frame = tkinter.Frame(root, width=w, height=h); frame.pack(); root.update()
print("attached", call(view, 4, frame.winfo_id(), b"HWND", types=[c_void_p, ctypes.c_char_p]))


def shoot(i):
    x, y = root.winfo_rootx(), root.winfo_rooty()
    ImageGrab.grab((x, y, x + w, y + h)).save(f"{out}-{i}.png"); print("saved", i, flush=True)
    if i: sys.stdout.flush(); os._exit(0)
    root.after(5000, shoot, 1)


root.after(5000, shoot, 0)
root.mainloop()
