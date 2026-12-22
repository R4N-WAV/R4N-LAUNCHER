"""Golden data for LibraryTests: what library/orbs.py makes of a synthetic picture, and the sphere/layout numbers of the
web client. Run after a deliberate change of the recipe:  python tests/make_library_fixtures.py"""
import gzip, pathlib, sys
import numpy as np
ROOT = pathlib.Path(__file__).resolve().parent.parent
sys.path.insert(0, str(ROOT / "library"))
import orbs

y, x = np.mgrid[0:200, 0:300]
src = np.stack([(x * 5) % 256, (y * 3 + x) % 256, np.where((x // 20 + y // 20) % 2, 230, 25)], -1).astype(np.uint8)
out = ROOT / "tests" / "R4N.Launcher.Tests" / "data" / "library-screens.bin.gz"
data = orbs.screen(src, (0.7, 0.4), n=128).tobytes() + orbs.screen(src, (0.5, 0.5), inset=True, gain=1.6, n=128).tobytes()
out.write_bytes(gzip.compress(data, mtime=0))
print(out.stat().st_size)
