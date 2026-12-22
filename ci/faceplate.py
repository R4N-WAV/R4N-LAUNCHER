"""Opens a VST3's editor and saves pictures of it: faceplate.py PLUGIN.vst3 OUT_PREFIX [name]. Windows, pedalboard, pillow."""
import ctypes, ctypes.wintypes as w, sys, threading, time
from PIL import ImageGrab
import pedalboard

ctypes.windll.user32.SetProcessDPIAware()
path, out, name = sys.argv[1], sys.argv[2], (sys.argv[3] if len(sys.argv) > 3 else None)
plugin = pedalboard.load_plugin(path, plugin_name=name)
print(plugin.name, plugin.version, "instrument" if plugin.is_instrument else "effect", len(plugin.parameters), "parameters")
done = threading.Event()


def shoot():
    u, pid = ctypes.windll.user32, ctypes.windll.kernel32.GetCurrentProcessId()
    for i, wait in enumerate((6, 6)):
        time.sleep(wait)
        found = []

        def each(h, _):
            p = w.DWORD(); u.GetWindowThreadProcessId(h, ctypes.byref(p)); r = w.RECT(); u.GetClientRect(h, ctypes.byref(r))
            if p.value == pid and u.IsWindowVisible(h) and r.right > 100 and r.bottom > 100: found.append((r.right * r.bottom, h, r.right, r.bottom))
            return True
        u.EnumWindows(ctypes.WINFUNCTYPE(w.BOOL, w.HWND, w.LPARAM)(each), 0)
        if not found: print("no window yet"); continue
        _, h, cw, ch = max(found)
        u.SetWindowPos(h, -1, 20, 20, 0, 0, 1); time.sleep(.7)
        c = w.POINT(0, 0); u.ClientToScreen(h, ctypes.byref(c))
        ImageGrab.grab((c.x, c.y, c.x + cw, c.y + ch)).save(f"{out}-{i}.png"); print("saved", cw, ch)
    done.set()


threading.Thread(target=shoot, daemon=True).start()
plugin.show_editor(done)
