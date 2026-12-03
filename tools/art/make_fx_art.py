"""Draws the effect sprites (#130) as Pixelorama sources: art_source/pixelorama/fx/<name>.pxo, 16x16, one layer.

Run from the repository root:  python tools/art/make_fx_art.py   then   python tools/art/export_art.py
Flames, flashes and sparks are drawn white-to-grey so the game tints them (an ion drive blue, a rocket orange); explosions,
debris, smoke and dust have their own colours. Pixels are fully opaque or clear; the game fades them. Original art, project-owned.
"""
import math
import os
import random
import sys

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import pxo  # noqa: E402

N = 16
CLEAR = (0, 0, 0, 0)


def blank():
    return [[CLEAR] * N for _ in range(N)]


def put(px, x, y, c):
    if 0 <= x < N and 0 <= y < N: px[y][x] = c


def grey(v):
    v = max(0, min(255, int(v)))
    return (v, v, v, 255)


def flame(frame):
    """A flame pointing down from the top edge (the nozzle), white at its root and greying out; three flickers."""
    px = blank()
    rng = random.Random(10 + frame)
    length = 13 + frame
    for y in range(N):
        if y >= length: break
        t = y / length
        half = (3.5 - 2.5 * t) * (1 + 0.15 * math.sin(frame * 2.1 + y * 0.9))
        for x in range(N):
            d = abs(x + 0.5 - 8)
            if d <= half and rng.random() > t * 0.35:
                put(px, x, y, grey(255 - 140 * t - 40 * d / max(half, 0.5)))
    return px


def flash(frame):
    """A muzzle flash: a bright cross, then a smaller one."""
    px = blank()
    size = 7 - frame * 3
    for i in range(-size, size + 1):
        put(px, 8 + i, 8, grey(255 - abs(i) * 18)); put(px, 8, 8 + i, grey(255 - abs(i) * 18))
    for d in range(-size // 2, size // 2 + 1):
        put(px, 8 + d, 8 + d, grey(220)); put(px, 8 + d, 8 - d, grey(220))
    return px


def spark(frame):
    """A few sparks flying apart."""
    px = blank()
    rng = random.Random(20 + frame)
    for _ in range(7):
        a = rng.uniform(0, 2 * math.pi)
        r = 2 + frame * 2.5 + rng.uniform(0, 2)
        put(px, int(8 + math.cos(a) * r), int(8 + math.sin(a) * r), grey(255 - frame * 30))
    return px


FIRE = [(255, 250, 220, 255), (255, 220, 120, 255), (250, 160, 60, 255), (220, 90, 40, 255), (140, 60, 50, 255), (90, 80, 80, 255)]


def explosion(frame):
    """Six frames: a white core, a fireball, then smoke breaking up."""
    px = blank()
    rng = random.Random(30 + frame)
    radius = 2.5 + frame * 1.2
    for y in range(N):
        for x in range(N):
            d = math.hypot(x + 0.5 - 8, y + 0.5 - 8) + rng.uniform(-0.8, 0.8)
            if d > radius: continue
            if frame >= 4 and rng.random() < 0.25 * (frame - 3): continue  # breaking up
            k = min(len(FIRE) - 1, int(d / radius * 3 + frame * 0.8))
            put(px, x, y, FIRE[k])
    return px


DEBRIS = [(120, 126, 140, 255), (88, 92, 104, 255), (60, 62, 72, 255), (150, 110, 80, 255)]


def debris(frame):
    """A chunk of hull: small, jagged."""
    px = blank()
    rng = random.Random(40 + frame)
    cx, cy = 8, 8
    for _ in range(9 + frame * 2):
        x, y = cx + rng.randint(-2, 2), cy + rng.randint(-2, 2)
        put(px, x, y, DEBRIS[rng.randint(0, 2)])
    put(px, cx - 1, cy - 1, DEBRIS[0]); put(px, cx + 1, cy + 1, DEBRIS[2]); put(px, cx, cy, DEBRIS[3] if frame == 3 else DEBRIS[1])
    return px


def smoke(frame):
    """A puff of grey smoke, larger each frame."""
    px = blank()
    rng = random.Random(50 + frame)
    radius = 2 + frame * 1.5
    for y in range(N):
        for x in range(N):
            d = math.hypot(x + 0.5 - 8, y + 0.5 - 8)
            if d <= radius and rng.random() < 0.85 - frame * 0.15:
                put(px, x, y, grey(120 - d * 6 + rng.randint(-10, 10)))
    return px


def dust(frame):
    """Rock dust kicked up by a drill."""
    px = blank()
    rng = random.Random(60 + frame)
    for _ in range(10 + frame * 4):
        a = rng.uniform(math.pi * 1.1, math.pi * 1.9)
        r = rng.uniform(1, 3 + frame * 2)
        v = rng.randint(110, 160)
        put(px, int(8 + math.cos(a) * r), int(12 + math.sin(a) * r), (v, v - 15, v - 35, 255))
    return px


def missile():
    """A missile pointing up."""
    px = blank()
    for y in range(4, 13): put(px, 7, y, (200, 205, 215, 255)); put(px, 8, y, (160, 165, 175, 255))
    put(px, 7, 3, (230, 80, 70, 255)); put(px, 8, 3, (200, 60, 50, 255))
    for x in (6, 9): put(px, x, 11, (120, 125, 135, 255)); put(px, x, 12, (120, 125, 135, 255))
    return px


def glint():
    """A four-pointed glint, for something done or jumping."""
    px = blank()
    for i in range(-6, 7):
        put(px, 8 + i, 8, grey(255 - abs(i) * 30)); put(px, 8, 8 + i, grey(255 - abs(i) * 30))
    for d in (-1, 1): put(px, 8 + d, 8 + d, grey(200)); put(px, 8 + d, 8 - d, grey(200))
    return px


def streak():
    """A speed streak for cruising: a thin line fading back."""
    px = blank()
    for y in range(N): put(px, 8, y, grey(255 - y * 12))
    return px


# --- Damage overlays (#183): drawn over a damaged part, in their own colours ---

SOOT = [(28, 24, 26, 255), (44, 38, 36, 255), (62, 52, 46, 255)]
FRAME = (96, 102, 116, 255)
FRAME_D = (58, 62, 74, 255)
HOLE = (12, 12, 18, 255)
LIP = (170, 176, 190, 255)


def scorch(variant, heavy):
    """Soot from a hit: blotches, darker at their heart. Heavy scorch covers more of the part."""
    px = blank()
    rng = random.Random(100 + variant + 10 * heavy)
    for _ in range(2 + heavy * 2):
        cx, cy, r = rng.uniform(3, 13), rng.uniform(3, 13), rng.uniform(2.0, 3.2 + heavy * 1.6)
        for y in range(N):
            for x in range(N):
                d = math.hypot(x + 0.5 - cx, y + 0.5 - cy) / r
                if d < 1 and rng.random() < 1.15 - d * 0.9: put(px, x, y, SOOT[0 if d < 0.4 else 1 if d < 0.75 else 2])
    return px


def torn(variant, big):
    """Plating torn open: a dark hole with a jagged lip, the frame beneath showing through."""
    px = blank()
    rng = random.Random(200 + variant + 10 * big)
    cx, cy = rng.uniform(6, 10), rng.uniform(6, 10)
    r = 3.2 + big * 2.2
    ang = [r * rng.uniform(0.45, 1.35) for _ in range(12)]
    def inside(x, y, grow=0.0):
        a = (math.atan2(y - cy, x - cx) + math.pi) / (2 * math.pi) * 12
        i = int(a) % 12
        t = a - int(a)
        edge = ang[i] * (1 - t) + ang[(i + 1) % 12] * t + grow
        return math.hypot(x - cx, y - cy) < edge
    for y in range(N):
        for x in range(N):
            if inside(x + 0.5, y + 0.5): put(px, x, y, HOLE)
            elif inside(x + 0.5, y + 0.5, 1.2): put(px, x, y, LIP if rng.random() < 0.6 else SOOT[rng.randrange(2)])
    beam = int(cy + rng.choice((-2, -1, 1, 2)))  # the frame: one beam across, where it shows through the hole
    for x in range(N):
        y = beam + (x * (variant % 2)) // 6  # some beams run at a slant
        if inside(x + 0.5, y + 0.5): put(px, x, y, FRAME); put(px, x, y + 1, FRAME_D) if inside(x + 0.5, y + 1.5) else None
    return px


def torn_edge():
    """Where a neighbour broke off (the top edge): a jagged tear with frame stubs."""
    px = blank()
    rng = random.Random(300)
    for x in range(N):
        depth = rng.choice((1, 1, 2, 2, 3))
        for y in range(depth): put(px, x, y, HOLE)
        put(px, x, depth, LIP if x % 3 else SOOT[1])
    for x in (3, 8, 12):  # stubs of the frame
        put(px, x, 0, FRAME); put(px, x, 1, FRAME_D)
    return px


# --- Stations at work (#182) ---

def crate():
    """A small cargo crate, seen from above: banded, with a lit corner."""
    px = blank()
    wood, band, dark, lit = (176, 132, 72, 255), (108, 82, 52, 255), (40, 30, 22, 255), (214, 176, 112, 255)
    for y in range(4, 12):
        for x in range(4, 12): put(px, x, y, wood)
    for i in range(4, 12): put(px, i, 7, band); put(px, i, 8, band); put(px, 7, i, band); put(px, 8, i, band)
    for i in range(3, 13): put(px, i, 3, dark); put(px, i, 12, dark); put(px, 3, i, dark); put(px, 12, i, dark)
    put(px, 4, 4, lit); put(px, 5, 4, lit); put(px, 4, 5, lit)
    return px


def clamp(frame):
    """Docking clamps: four claws round the port, open (0) to closed (2)."""
    px = blank()
    steel, edge, light = (150, 158, 176, 255), (60, 64, 78, 255), (120, 255, 170, 255)
    reach = (5, 3, 1)[frame]  # how far out the claws still are
    for dx, dy in ((0, -1), (1, 0), (0, 1), (-1, 0)):
        for k in range(3):
            cx = 8 + dx * (reach + 3 + k) - (1 if dx == 0 else 0)
            cy = 8 + dy * (reach + 3 + k) - (1 if dy == 0 else 0)
            for a in range(2):
                put(px, cx + (a if dx == 0 else 0), cy + (a if dy == 0 else 0), steel if k < 2 else edge)
    if frame == 2:
        for x, y in ((7, 7), (8, 7), (7, 8), (8, 8)): put(px, x, y, light)  # locked
    return px


def shimmer(frame):
    """A teleport's shimmer: a ring of motes, wider each frame, drawn white for the game to tint."""
    px = blank()
    rng = random.Random(400 + frame)
    r = 2.5 + frame * 2.2
    for i in range(18):
        a = i / 18 * 2 * math.pi + rng.uniform(-0.1, 0.1)
        x, y = 8 + math.cos(a) * r, 8 + math.sin(a) * r
        if (i + frame) % 2 == 0: put(px, int(x), int(y), grey(255 - 30 * frame))
    put(px, 8, 8, grey(255)) if frame == 0 else None
    return px


# --- Megastructures (#185): pieces laid along a structure, its length running left to right ---

STEEL, STEEL_L, STEEL_D, LAMP = (150, 160, 180, 255), (200, 208, 222, 255), (70, 76, 92, 255), (150, 220, 255, 255)


def mega_ring():
    """A ring's truss: two rails, cross bracing, a lamp."""
    px = blank()
    for x in range(N):
        put(px, x, 4, STEEL_L); put(px, x, 5, STEEL); put(px, x, 10, STEEL); put(px, x, 11, STEEL_D)
    for i in range(5):
        put(px, 2 + i, 6 + i, STEEL); put(px, 9 + i, 10 - i, STEEL)  # a V of bracing
    put(px, 8, 6, LAMP); put(px, 7, 6, STEEL_D)
    return px


def mega_scaffold():
    """Scaffolding: a lighter open frame where a stage is being built."""
    px = blank()
    c, d = (210, 190, 120, 255), (120, 104, 60, 255)
    for x in range(N):
        if x % 2 == 0: put(px, x, 4, c); put(px, x, 11, c)
    for y in range(4, 12): put(px, 0, y, d); put(px, 8, y, d)
    for i in range(7): put(px, 1 + i, 5 + i, d)
    return px


def mega_coil():
    """A warp engine's coil: a squat ring of windings with a violet glow."""
    px = blank()
    glow = (190, 140, 255, 255)
    for x in range(N):
        put(px, x, 3, STEEL_D); put(px, x, 12, STEEL_D)
        for y in range(4, 12):
            put(px, x, y, glow if (x % 4 == 1 and 6 <= y <= 9) else STEEL if x % 2 else STEEL_L)
    return px


def mega_cable():
    """An elevator's cable: a braided strand with a guide every so often."""
    px = blank()
    for x in range(N):
        put(px, x, 7, STEEL_L if x % 3 else STEEL); put(px, x, 8, STEEL if x % 3 else STEEL_D)
    for y in range(5, 11): put(px, 12, y, STEEL_D)
    return px


def mega_climber():
    """A climber riding the cable: a boxy car with a light."""
    px = blank()
    body = (210, 180, 110, 255)
    for x in range(4, 12):
        for y in range(4, 12): put(px, x, y, body if 5 <= x <= 10 and 5 <= y <= 10 else STEEL_D)
    put(px, 7, 6, LAMP); put(px, 8, 6, LAMP)
    return px


def mega_collector():
    """A swarm collector: a small mirror on a hub, its face catching the star."""
    px = blank()
    face, edge = (240, 210, 120, 255), (130, 100, 50, 255)
    for x in range(3, 13):
        for y in range(5, 11): put(px, x, y, face if 4 <= x <= 11 and 6 <= y <= 9 else edge)
    put(px, 7, 7, (255, 250, 220, 255))
    return px


def mega_girder():
    """A dock's girder: a heavy beam with rivets."""
    px = blank()
    for x in range(N):
        for y in range(5, 11): put(px, x, y, STEEL_L if y == 5 else STEEL_D if y == 10 else STEEL)
        if x % 4 == 2: put(px, x, 7, STEEL_D); put(px, x, 8, STEEL_L)
    return px


def dome():
    """A colony dome (#190), seen from above: a glass bubble over green, with a lit rim and a bright highlight."""
    px = blank()
    rim, glass, green, lit, frame = (60, 70, 84, 255), (120, 180, 210, 255), (96, 168, 84, 255), (210, 240, 250, 255), (150, 160, 176, 255)
    for y in range(N):
        for x in range(N):
            d = math.hypot(x + 0.5 - 8, y + 0.5 - 8)
            if d <= 7.2: put(px, x, y, rim)
            if d <= 6.2: put(px, x, y, green if (x * 7 + y * 3) % 5 and d > 2 else glass)
    for i in range(3, 13): put(px, i, 8, frame); put(px, 8, i, frame)
    put(px, 5, 4, lit); put(px, 6, 4, lit); put(px, 4, 5, lit)
    return px


SPRITES = {}
for i in range(3): SPRITES[f"flame_{i}"] = flame(i)
for i in range(2): SPRITES[f"flash_{i}"] = flash(i)
for i in range(3): SPRITES[f"spark_{i}"] = spark(i)
for i in range(6): SPRITES[f"explosion_{i}"] = explosion(i)
for i in range(4): SPRITES[f"debris_{i}"] = debris(i)
for i in range(3): SPRITES[f"smoke_{i}"] = smoke(i)
for i in range(2): SPRITES[f"dust_{i}"] = dust(i)
SPRITES["missile"] = missile()
SPRITES["glint"] = glint()
SPRITES["streak"] = streak()
for i in range(3): SPRITES[f"dmg_scorch_{i}"] = scorch(i, 0)
for i in range(3): SPRITES[f"dmg_scorch_heavy_{i}"] = scorch(i, 1)
for i in range(3): SPRITES[f"dmg_torn_{i}"] = torn(i, 0)
for i in range(2): SPRITES[f"dmg_torn_big_{i}"] = torn(i, 1)
SPRITES["dmg_edge"] = torn_edge()
SPRITES["crate"] = crate()
for i in range(3): SPRITES[f"clamp_{i}"] = clamp(i)
for i in range(3): SPRITES[f"shimmer_{i}"] = shimmer(i)
for name, draw in (("mega_ring", mega_ring), ("mega_scaffold", mega_scaffold), ("mega_coil", mega_coil), ("mega_cable", mega_cable),
                   ("mega_climber", mega_climber), ("mega_collector", mega_collector), ("mega_girder", mega_girder)):
    SPRITES[name] = draw()
SPRITES["dome"] = dome()


def main():
    out = os.path.join("art_source", "pixelorama", "fx")
    os.makedirs(out, exist_ok=True)
    for name, rows in SPRITES.items():
        target = os.path.join(out, name + ".pxo")
        if os.path.isfile(target):
            try:
                if [list(r) for r in pxo.read_pxo(target)[2][0][1]] == [list(r) for r in rows]: continue
            except Exception:
                pass
        pxo.write_pxo(target, N, N, [("fx", rows)])
    print(f"{len(SPRITES)} effect sprites in {out}")


if __name__ == "__main__":
    main()
