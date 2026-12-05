"""Draws the long goals' pictures (#188) as Pixelorama sources: art_source/pixelorama/goals/<id>.pxo and <id>_grey.pxo, 96x96.

    python tools/art/make_goal_art.py     then   python tools/art/export_art.py

The Kardashev totem's three levels (type_one: a world ringed with stations; type_two: a star in a Dyson shell; type_three: a galaxy
threaded with your lanes), and the other goals (precursors: their obelisk; united: worlds of many peoples joined round a star).
The game shows each grey and fills it with its colour from the bottom as you rise. Original procedural art, project-owned.
"""
import math
import os
import random
import sys

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import pxo  # noqa: E402

N = 96
C = (N - 1) / 2
OUT = os.path.join("art_source", "pixelorama", "goals")
CLEAR = (0, 0, 0, 0)


def mix(a, b, t):
    t = max(0.0, min(1.0, t))
    return tuple(round(a[i] + (b[i] - a[i]) * t) for i in range(len(a)))


class Pic:
    def __init__(self, seed):
        self.rows = [[CLEAR] * N for _ in range(N)]
        self.rng = random.Random(seed)
        for y in range(N):  # a rounded frame of deep space, with stars
            for x in range(N):
                corner = max(0, abs(x - C) - (C - 6)) ** 2 + max(0, abs(y - C) - (C - 6)) ** 2
                if corner > 36:
                    continue
                self.rows[y][x] = mix((14, 20, 42, 255), (4, 6, 14, 255), math.hypot(x - C, y - C) / 70)
        for _ in range(70):
            x, y = self.rng.randrange(4, N - 4), self.rng.randrange(4, N - 4)
            b = self.rng.choice((90, 130, 180))
            self.put(x, y, (b, b, b + 20, 255))

    def put(self, x, y, c, a=1.0):
        x, y = int(round(x)), int(round(y))
        if 0 <= x < N and 0 <= y < N and self.rows[y][x][3]:
            self.rows[y][x] = mix(self.rows[y][x], c, a) if a < 1 else c

    def disc(self, cx, cy, r, colour_at):
        for y in range(int(cy - r - 1), int(cy + r + 2)):
            for x in range(int(cx - r - 1), int(cx + r + 2)):
                d = math.hypot(x - cx, y - cy)
                if d <= r:
                    self.put(x, y, colour_at(x, y, d))

    def glow(self, cx, cy, r, c, strength=0.8):
        for y in range(int(cy - r), int(cy + r + 1)):
            for x in range(int(cx - r), int(cx + r + 1)):
                d = math.hypot(x - cx, y - cy)
                if d < r:
                    self.put(x, y, c, strength * (1 - d / r) ** 2)

    def line(self, x0, y0, x1, y1, c, a=1.0):
        steps = int(max(abs(x1 - x0), abs(y1 - y0))) + 1
        for i in range(steps + 1):
            t = i / steps
            self.put(x0 + (x1 - x0) * t, y0 + (y1 - y0) * t, c, a)

    def border(self, c):
        for y in range(N):
            for x in range(N):
                if not self.rows[y][x][3]:
                    continue
                edge = any(not (0 <= x + dx < N and 0 <= y + dy < N) or not self.rows[y + dy][x + dx][3] for dx, dy in ((1, 0), (-1, 0), (0, 1), (0, -1)))
                if edge:
                    self.rows[y][x] = c


def type_one():
    p = Pic(1)
    noise = [[p.rng.random() for _ in range(12)] for _ in range(12)]

    def land(x, y):
        gx, gy = x / 8, y / 8
        i, j = int(gx) % 11, int(gy) % 11
        fx, fy = gx - int(gx), gy - int(gy)
        top = noise[j][i] * (1 - fx) + noise[j][i + 1] * fx
        bottom = noise[j + 1][i] * (1 - fx) + noise[j + 1][i + 1] * fx
        return top * (1 - fy) + bottom * fy

    def world(x, y, d):
        lit = 1 - max(0.0, ((x - C) + (y - C)) / 40)
        base = (46, 140, 84, 255) if land(x, y) > 0.55 else (34, 84, 168, 255)
        if (y - C) < -22 + p.rng.random() * 3:
            base = (220, 232, 240, 255)
        return mix((6, 10, 24, 255), base, 0.25 + 0.75 * max(0.0, lit))

    p.glow(C, C, 38, (80, 160, 255, 255), 0.5)
    p.disc(C, C, 25, world)
    for i in range(14):  # the night side's lights
        a = p.rng.uniform(0.2, 1.4)
        r = p.rng.uniform(6, 22)
        p.put(C + math.cos(a) * r, C + math.sin(a) * r, (255, 214, 120, 255))
    for i in range(360):  # the orbital ring, tilted, behind then in front
        a = math.radians(i)
        x, y = C + math.cos(a) * 40, C + math.sin(a) * 11
        if math.sin(a) < 0 and math.hypot(x - C, y - C) < 25:
            continue
        p.put(x, y, (200, 210, 226, 255))
        p.put(x, y + 1, (120, 130, 150, 255))
    for a in (0.3, 1.9, 3.6, 5.0):  # stations on it
        x, y = C + math.cos(a) * 40, C + math.sin(a) * 11
        for dx in (-1, 0, 1):
            p.put(x + dx, y - 1, (110, 230, 255, 255))
    return p


def type_two():
    p = Pic(2)
    p.glow(C, C, 46, (255, 190, 90, 255), 0.6)
    p.disc(C, C, 14, lambda x, y, d: mix((255, 255, 220, 255), (255, 170, 60, 255), d / 14))
    for ring in range(3):  # the shell: panels in bands, gaps letting light through
        r0 = 22 + ring * 7
        for i in range(0, 360, 2):
            a = math.radians(i + ring * 15)
            if (i // 24 + ring) % 4 == 3:
                continue
            for dr in range(0, 5):
                r = r0 + dr
                x, y = C + math.cos(a) * r, C + math.sin(a) * r * 0.92
                shade = 0.55 + 0.45 * max(0.0, -math.cos(a + 0.8))
                c = mix((60, 46, 30, 255), (214, 170, 90, 255), shade)
                if dr == 0 or i % 24 == 0:
                    c = mix(c, (255, 224, 150, 255), 0.5)
                p.put(x, y, c)
    for i in range(8):  # beams through the gaps
        a = math.radians(i * 45 + 10)
        for r in range(16, 44):
            p.put(C + math.cos(a) * r, C + math.sin(a) * r, (255, 230, 150, 255), 0.35 * (1 - r / 44))
    return p


def type_three():
    p = Pic(3)
    p.glow(C, C, 20, (255, 236, 200, 255), 0.95)
    nodes = []
    for arm in range(2):
        for i in range(900):
            t = i / 900 * 3.2
            r = 5 + t * 12.5
            a = arm * math.pi + t * 1.9 + p.rng.gauss(0, 0.16)
            rr = r + p.rng.gauss(0, 2.2)
            x, y = C + math.cos(a) * rr, C + math.sin(a) * rr * 0.8
            c = mix((255, 240, 220, 255), (150, 120, 255, 255), t / 3.2)
            p.put(x, y, c, 0.55)
            if i % 150 == 75:
                nodes.append((x, y))
    nodes.sort(key=lambda n: math.atan2(n[1] - C, n[0] - C))
    for (x0, y0), (x1, y1) in zip(nodes, nodes[1:] + nodes[:1]):  # your lanes between your systems
        p.line(x0, y0, x1, y1, (92, 214, 255, 255), 0.55)
    for x, y in nodes:
        p.glow(x, y, 4, (92, 214, 255, 255), 0.9)
        p.put(x, y, (220, 250, 255, 255))
    return p


def precursors():
    p = Pic(4)
    for y in range(66, N):  # the ground
        for x in range(N):
            p.put(x, y, mix((70, 58, 52, 255), (34, 28, 26, 255), (y - 66) / 30))
    p.glow(C, 40, 30, (80, 220, 230, 255), 0.45)
    for y in range(14, 70):  # the obelisk, narrowing up
        half = 6 + (y - 14) * 0.12
        for x in range(int(C - half), int(C + half) + 1):
            side = (x - (C - half)) / (2 * half)
            p.put(x, y, mix((96, 100, 112, 255), (40, 42, 52, 255), side))
    for y in range(20, 64, 6):  # its glyphs
        for x in range(int(C - 3), int(C + 4)):
            if (x * 7 + y * 3) % 5 < 3:
                p.put(x, y, (110, 240, 240, 255))
    for i in range(4):  # broken stones about it
        x, y = p.rng.choice((14, 24, 70, 80)) + i, 70 + p.rng.randrange(0, 10)
        for dx in range(5):
            for dy in range(3):
                p.put(x + dx, y + dy, (88, 80, 76, 255))
    return p


def united():
    p = Pic(5)
    p.glow(C, C, 22, (255, 220, 150, 255), 0.8)
    p.disc(C, C, 6, lambda x, y, d: (255, 240, 200, 255))
    colours = [(92, 214, 255, 255), (122, 226, 140, 255), (255, 206, 92, 255), (255, 108, 92, 255), (190, 150, 255, 255), (240, 240, 250, 255)]
    points = [(C + math.cos(math.radians(i * 60 - 90)) * 32, C + math.sin(math.radians(i * 60 - 90)) * 32) for i in range(6)]
    for i, (x, y) in enumerate(points):
        x1, y1 = points[(i + 1) % 6]
        p.line(x, y, x1, y1, (200, 210, 230, 255), 0.6)
        p.line(x, y, C, C, (200, 210, 230, 255), 0.3)
    for (x, y), c in zip(points, colours):
        p.glow(x, y, 9, c, 0.6)
        p.disc(x, y, 6, lambda px, py, d, c=c: mix(c, (10, 12, 20, 255), max(0.0, ((px - x) + (py - y)) / 10)))
    return p


PICTURES = {"type_one": type_one, "type_two": type_two, "type_three": type_three, "precursors": precursors, "united": united}


def grey(rows):
    out = []
    for row in rows:
        line = []
        for r, g, b, a in row:
            v = round((r * 0.3 + g * 0.59 + b * 0.11) * 0.7)
            line.append((v, v, v, a))
        out.append(line)
    return out


def main():
    os.makedirs(OUT, exist_ok=True)
    for name, draw in PICTURES.items():
        p = draw()
        p.border((70, 90, 120, 255))
        pxo.write_pxo(os.path.join(OUT, name + ".pxo"), N, N, [("picture", p.rows)])
        pxo.write_pxo(os.path.join(OUT, name + "_grey.pxo"), N, N, [("picture", grey(p.rows))])
    print(f"{len(PICTURES) * 2} pictures written to {OUT}")


if __name__ == "__main__":
    main()
