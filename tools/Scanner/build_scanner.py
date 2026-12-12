"""The entrance's laser scanner, its light (the owner, 2026-12-12: "while you stand on the entrance, laser scanner from
wall scanning you"). Its body, two units on the wall either side of the door, is tools/PropBuilder/ScannerModel.cs; the
deck stands both and aims the light (EntranceScanner.cs).

Made with the VFX project's own effect writer (tools/stage_rig.py there), so each is built as the stage's lasers are:
white for the deck to tint, additive, no depth write, no binder, its particles immortal, running until it's removed.

  scan_fan.avfx    a flat fan of laser light from the origin along +Z: 1 long and 1 across at its end at scale 1, level
                   (in the XZ plane). Fine rays, the edges and the middle brighter, over a faint sheet; it fades over its
                   last part. The deck scales X = width at the end, Z = length. Where it meets a body, the body cuts it:
                   that edge is the line that runs over the person
  scan_ring.avfx   the light round the person at the same height: a thin bright band of radius 1 at scale 1 with a short
                   trace under it. The deck scales X and Z = the radius, Y = how long the trace is, and turns it over on
                   the way down

    python build_scanner.py <VFX repository> <work folder> <deck's WorldProps/Assets/Scanner>

Writes both gzipped; scanner.json beside them lists what the deck serves. The game keeps a file it has loaded by its
path: a rebuilt effect needs a new name (VERSION, scanner.json and EntranceScanner.cs).
"""
import gzip
import math
import os
import sys

vfx, work, out = sys.argv[1:4]
sys.path.insert(0, os.path.join(vfx, "tools"))
import stage_rig as S  # noqa: E402
from stage_rig import A, B, K, TEX, UVC  # noqa: E402,F401

VERSION = "2"
S.OUT = work                                     # the VFX project's own folders stay as they are
GAIN = 2.6                                       # the stage laser's core brightness

# the fan: rays across it (-0.5..0.5 of its width), each a core and a halo, two crossed planes so it shows from anywhere
RAYS = 13
RAY_CORE, RAY_HALO = (0.0012, 0.0030), (0.004, 0.012)     # half widths at the aperture / the end
HALO_LIGHT, EDGE_RAY, MIDDLE_RAY, RAY = 0.20, 1.0, 0.75, 0.30
SHEET = 0.050                                    # the sheet between the rays
ROWS = ((0.0, 1.0), (0.06, 1.0), (0.86, 0.9), (0.93, 0.35), (1.0, 0.0))      # (along, light): full as far as the person

# the ring: (height, light) from the trace's end up over the band
BAND = ((-0.26, 0.0), (-0.13, 0.06), (-0.03, 0.20), (-0.010, 0.45), (-0.004, 1.0), (0.004, 1.0), (0.010, 0.40), (0.030, 0.0))
SIDES = 48


class Shape:
    """Triangles with a light each corner, on the middle of the white texture."""

    def __init__(self):
        self.p, self.g = [], []

    def quad(self, a, b, c, d):
        for point, light in (a, b, c, a, c, d):
            self.p.append(point)
            self.g.append(light)

    def model(self, fx):
        grey = [(int(round(255 * min(1.0, g))),) * 3 + (255,) for g in self.g]
        return fx.model(self.p, [(0.0, 1.0, 0.0)] * len(self.p), [(0.5 - UVC, 0.5 - UVC)] * len(self.p), grey)[0]


def fan():
    s = Shape()
    n = RAYS - 1
    for (z0, l0), (z1, l1) in zip(ROWS, ROWS[1:]):
        # the sheet, in the same strips as the rays
        for k in range(n):
            a, b = -0.5 + k / n, -0.5 + (k + 1) / n
            s.quad(((a * z0, 0.0, z0), SHEET * l0), ((b * z0, 0.0, z0), SHEET * l0),
                   ((b * z1, 0.0, z1), SHEET * l1), ((a * z1, 0.0, z1), SHEET * l1))
        for k in range(RAYS):
            x = -0.5 + k / n
            light = EDGE_RAY if k in (0, n) else MIDDLE_RAY if k == n // 2 else RAY
            for (w0, w1), level in ((RAY_CORE, light), (RAY_HALO, light * HALO_LIGHT)):
                h0, h1 = w0 + (w1 - w0) * z0, w0 + (w1 - w0) * z1
                for dx, dy in ((1.0, 0.0), (0.0, 1.0)):
                    for side in (-1.0, 1.0):     # bright down the middle, nothing at either edge
                        s.quad(((x * z0, 0.0, z0), level * l0), ((x * z0 + side * dx * h0, side * dy * h0, z0), 0.0),
                               ((x * z1 + side * dx * h1, side * dy * h1, z1), 0.0), ((x * z1, 0.0, z1), level * l1))
    return s


def ring():
    s = Shape()
    for (y0, g0), (y1, g1) in zip(BAND, BAND[1:]):
        for k in range(SIDES):
            t0, t1 = 2 * math.pi * k / SIDES, 2 * math.pi * (k + 1) / SIDES
            s.quad(((math.cos(t0), y0, math.sin(t0)), g0), ((math.cos(t1), y0, math.sin(t1)), g0),
                   ((math.cos(t1), y1, math.sin(t1)), g1), ((math.cos(t0), y1, math.sin(t0)), g1))
    return s


def effect(name, shape, gain):
    fx = K.Effect(type("Args", (), dict(scale=1.0, x=0.0, z=0.0))(), TEX)
    fx.particle(name, 0, shape.model(fx), "ring", True, B.colour(gain, gain, gain, a=1.0))
    made = S.finish(fx, "scan_%s%s.avfx" % (name, VERSION), work)
    data = open(os.path.join(work, made["file"]), "rb").read()
    with open(os.path.join(out, made["file"] + ".gz"), "wb") as f, gzip.GzipFile("", "wb", 9, f, mtime=0) as z:
        z.write(data)
    print(made, len(shape.p) // 3, "triangles")


if __name__ == "__main__":
    os.makedirs(work, exist_ok=True)
    effect("fan", fan(), GAIN)
    effect("ring", ring(), 1.6)
