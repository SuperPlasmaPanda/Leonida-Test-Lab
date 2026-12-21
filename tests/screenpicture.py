"""A small picture (JPEG bytes) of an X screen, for press-everything.py."""
import ctypes as c, io
from PIL import Image
_x = c.CDLL("libX11.so.6"); _x.XOpenDisplay.restype = c.c_void_p; _x.XDefaultRootWindow.restype = c.c_ulong; _x.XGetImage.restype = c.c_void_p; _open = {}
class _Image(c.Structure): _fields_ = [(n, c.c_int) for n in ("w", "h", "xo", "f")] + [("data", c.c_void_p)] + [(n, c.c_int) for n in ("bo", "bu", "bbo", "bp", "dep", "bpl", "bpp")]
def picture(screen, size=(1920, 1200)):
    d = _open.get(screen) or _open.setdefault(screen, c.c_void_p(_x.XOpenDisplay(screen.encode())))
    i = _x.XGetImage(d, c.c_ulong(_x.XDefaultRootWindow(d)), 0, 0, *size, c.c_ulong(0xffffffff), 2); im = c.cast(i, c.POINTER(_Image)).contents
    p = Image.frombuffer("RGB", size, c.string_at(im.data, im.bpl * size[1]), "raw", "BGRX", im.bpl, 1).resize((size[0] // 2, size[1] // 2)); _x.XFree(c.c_void_p(im.data)); _x.XFree(c.c_void_p(i))
    b = io.BytesIO(); p.save(b, "jpeg", quality=80); return b.getvalue()
