"""The admin window's snow (the owner, 2026-12-12: "snow (from christmas mod) to be in /grid admin panel as a toggle").

Takes the falling snow out of the Christmas mod's own effect (va0004, the VFX project's tools/grid_christmas_snow.py) and
makes it an effect the deck can stand in the world by itself: the same clouds of flakes, picture and speeds, without the
tree's bulbs and lights, and without the binder that held it to the mannequin's ring. The deck stands it where the venue's
mannequin stands (Stage/Snowfall.cs), which is what the flakes were laid out from.

How it starts and stops (the scheduler and the two timelines) is copied from the deck's stage_haze, which is known to show
when stood by VfxObject.Create. Flakes that would fall through a roof put up since the snow was made are left out: every
flake's lowest point is held against a height map of the house (tools/grid_christmas_heights.py there).

    python build_snow.py <VFX repository> <Christmas mod folder> <heights.npy> <deck's WorldProps/Assets/Stage>

Writes DeckEffects/stage_snow_{light,medium,heavy}.avfx.gz and stage_snow.atex.gz; DeckEffects/snow.json lists them. The game
keeps a file it has loaded by its path: a rebuilt effect needs a new name (VERSION).
"""
import copy, gzip, os, struct, sys

import numpy as np

vfx, mod, heights, stage = sys.argv[1:5]
sys.path.insert(0, os.path.join(vfx, "tools"))
import avfxlib as A  # noqa: E402

VERSION = ""
TEXTURE = "vfx/gridstage/tex/stage_snow%s.atex" % VERSION
MANNEQUIN = np.array((0.0, 7.0, -20.0))          # the house's place the effect is laid out from; Stage/Snowfall.cs At
DOME, HALF, CELL, GROUND = (3.5, 4.5), 32.0, 0.1, 20.55   # the height map's middle, reach and cell; where the open air's flakes end
THROUGH = 0.2                                    # a flake ending this far under what stands there falls through it
STRIDE = 36                                      # bytes a vertex
H = np.maximum(np.load(heights), GROUND)


def keys(node):
    data = node.find("Keys").data
    return [struct.unpack_from("<hhfff", data, i)[4] for i in range(0, len(data), 16)]


def children(node, tag):
    return [c for c in node.children if c.tag == tag]


def count(root, tag, n):
    root.find(tag).data = struct.pack("<i", n)


def thin(model, pos):
    """The cloud without the flakes that would end under a roof: (flakes kept, dropped)."""
    vertices = model.find("VDrw")
    v = np.frombuffer(vertices.data, np.uint8).reshape(-1, STRIDE)
    if len(v) % 4:
        raise SystemExit("a flake is not four vertices")
    at = v[:, :8].copy().view("<f2").astype(float)[:, :3].reshape(-1, 4, 3).mean(1) + MANNEQUIN
    x, y, z = (np.array(keys(pos.find(k))) for k in "XYZ")
    at += (x.mean(), y.min(), z.mean())
    i, j = (np.clip(((at[:, k] - DOME[n] + HALF) / CELL).astype(int), 0, H.shape[0] - 1) for n, k in enumerate((0, 2)))
    keep = at[:, 1] > H[i, j] - THROUGH
    index = np.frombuffer(model.find("VIdx").data, "<u2").reshape(-1, 6)
    if len(index) != len(keep) or (index // 4 != np.arange(len(keep))[:, None]).any():
        raise SystemExit("a flake is not two triangles of its own four vertices")
    vertices.data = v.reshape(-1, 4, STRIDE)[keep].tobytes()
    new = index[:int(keep.sum())]                # every flake's triangles are the same six numbers, four further on
    model.find("VIdx").data = new.tobytes()
    return int(keep.sum()), int((~keep).sum())


def build(strength, haze):
    r = A.load(os.path.join(mod, "effects", "va0004_snow_%s.avfx" % strength))
    emitters, particles, models, textures = (r.find_all(t) for t in ("Emit", "Ptcl", "Modl", "Tex"))
    if b"snowflakes" not in textures[0].data:
        raise SystemExit("the first texture is not the flakes'")
    snow, kept, kept_models, flakes, dropped = emitters[:2], [], [], 0, 0
    for e in snow:
        for item in children(e, "ItPr"):
            p = particles[item.get_int("TgtB")]
            m = copy.deepcopy(models[p.find("Data").find("MdNo").data[0]])
            n, gone = thin(m, p.find("Pos"))
            flakes, dropped = flakes + n, dropped + gone
            if p.find("TC1").find("TLst").data[0] != 0:
                raise SystemExit("a cloud that is not snow")
            if n == 0:
                raise SystemExit("a cloud with no flakes left")
            p.find("Data").find("MdNo").data = bytes([len(kept_models)])
            item.set_int("TgtB", len(kept))
            kept.append(p)
            kept_models.append(m)

    # started and stopped as stage_haze is: one looping timeline with no binder, here with an item an emitter
    schedule, timelines = haze.find_all("Schd"), haze.find_all("TmLn")
    main, stop = copy.deepcopy(timelines[0]), copy.deepcopy(timelines[1])
    item = children(main, "Item")[0]
    second = copy.deepcopy(item)
    second.set_int("EmNo", 1)
    main.children.insert(main.children.index(item) + 1, second)
    count(main, "TICn", 2)

    body = dict(Schd=[copy.deepcopy(schedule[0])], TmLn=[main, stop], Emit=snow, Ptcl=kept, Efct=[], Bind=[],
                Tex=[textures[0]], Modl=kept_models)
    textures[0].data = TEXTURE.encode() + b"\0"
    for tag, nodes in body.items():
        at = [i for i, c in enumerate(r.children) if c.tag == tag]
        if not at or at[-1] - at[0] + 1 != len(at):
            raise SystemExit("%s chunks are not together" % tag)
        r.children[at[0]:at[-1] + 1] = nodes
    for tag, key in (("ScCn", "Schd"), ("TlCn", "TmLn"), ("EmCn", "Emit"), ("PrCn", "Ptcl"), ("EfCn", "Efct"),
                     ("BdCn", "Bind"), ("TxCn", "Tex"), ("MdCn", "Modl")):
        count(r, tag, len(body[key]))
    r.set_int("bCul", 0)                         # no clip box: it reaches all round the venue, always in view
    return A.serialize(r), flakes, dropped


def write(name, data):
    out = os.path.join(stage, "DeckEffects", name + ".gz")
    with open(out, "wb") as f, gzip.GzipFile("", "wb", 9, f, mtime=0) as z:
        z.write(data)
    return os.path.getsize(out)


source = os.path.join(stage, "Effects", "stage_haze.avfx.gz")
haze_file = os.path.join(os.path.dirname(heights), "haze_in.avfx")
open(haze_file, "wb").write(gzip.open(source).read())
for strength in ("light", "medium", "heavy"):
    data, flakes, dropped = build(strength, A.load(haze_file))
    check = os.path.join(os.path.dirname(heights), "snow_%s.avfx" % strength)
    open(check, "wb").write(data)
    back = A.load(check)
    if A.serialize(back) != data or back.find_all("Bind") or back.find_all("Efct") or len(back.find_all("Tex")) != 1:
        raise SystemExit("the file does not read back as it was written")
    size = write("stage_snow_%s%s.avfx" % (strength, VERSION), data)
    print("%-7s %6d flakes (%d left out), %d clouds, %d bytes, %d in the deck"
          % (strength, flakes, dropped, len(back.find_all("Ptcl")), len(data), size))
print("picture", write("stage_snow%s.atex" % VERSION, open(os.path.join(mod, "textures", "snowflakes.atex"), "rb").read()))
