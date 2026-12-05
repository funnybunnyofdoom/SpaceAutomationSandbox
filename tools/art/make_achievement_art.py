"""Draws the achievement badges (#189) as Pixelorama sources: art_source/pixelorama/achievements/<id>.pxo and <id>_locked.pxo, 64x64.

    python tools/art/make_achievement_art.py     then   python tools/art/export_art.py

Each is a round badge with the milestone's interface icon (assets/art/icons/<name>.png, drawn by make_ui_art.py) at three times its
size: a gold rim on deep blue when earned, grey when not. The same files are the icons for the Steamworks page (docs/13_ACHIEVEMENTS.md).
Every milestone in scripts/simulation/SectorState.Milestones.cs needs one (a test checks). Original art, project-owned.
"""
import math
import os
import sys

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import pxo  # noqa: E402

N = 64
OUT = os.path.join("art_source", "pixelorama", "achievements")
ICONS = os.path.join("assets", "art", "icons")

# Milestone id -> interface icon.
BADGES = {
    "automated": "work", "ships_10": "fleet", "researched": "research", "new_star": "gate", "stars_5": "star", "contact": "message",
    "friend": "ok", "trade": "trade", "victory": "weapon", "life": "life", "thriving": "planet", "swarm_1000": "swarm", "ships_1000": "fleet",
    "giant_ship": "shipyard", "fusion": "power", "antimatter": "mat_antimatter", "quantum": "speed", "dismantled": "mining",
    "megastructure": "mega", "moved_world": "planet", "colony": "landed", "garden": "mat_biomass", "precursors": "ruin",
    "nano_block": "fit", "replicator": "copy", "captured": "docked", "lifeboat": "kit", "starlifted": "gas", "moved_star": "gravity",
    "wormhole": "discovery", "oneill": "orbit", "dyson": "shield", "million": "crew",
    "type_one": "power", "type_two": "star", "type_three": "map", "united": "laws", "beat_dismantle": "cut", "beat_type_one": "clock",
}

CLEAR = (0, 0, 0, 0)


def mix(a, b, t):
    return tuple(round(a[i] + (b[i] - a[i]) * t) for i in range(4))


def badge(icon, earned):
    rim, rim_light, face_top, face_bottom = (
        ((214, 160, 58, 255), (255, 226, 140, 255), (34, 70, 104, 255), (12, 26, 44, 255)) if earned else
        ((92, 96, 104, 255), (140, 144, 152, 255), (44, 48, 56, 255), (22, 24, 30, 255)))
    rows = [[CLEAR] * N for _ in range(N)]
    c = (N - 1) / 2
    for y in range(N):
        for x in range(N):
            d = math.hypot(x - c, y - c)
            if d > 31:
                continue
            if d > 27.5:  # the rim, lit from the top left
                light = max(0.0, -((x - c) + (y - c)) / (d * math.sqrt(2)))
                rows[y][x] = mix(rim, rim_light, light * 0.8)
            elif d > 26.5:
                rows[y][x] = mix(rim, (0, 0, 0, 255), 0.5)
            else:
                rows[y][x] = mix(face_top, face_bottom, y / N)
    for y in range(16):  # the icon at 3x, centred
        for x in range(16):
            p = icon[y][x]
            if p[3] < 128:
                continue
            if not earned:
                g = round((p[0] * 0.3 + p[1] * 0.59 + p[2] * 0.11) * 0.55)
                p = (g, g, g, 255)
            for dy in range(3):
                for dx in range(3):
                    rows[8 + y * 3 + dy][8 + x * 3 + dx] = (p[0], p[1], p[2], 255)
    if earned:  # a glint on the rim
        for x, y in ((14, 9), (13, 10), (15, 10), (14, 11), (14, 8), (14, 12), (12, 10), (16, 10)):
            rows[y][x] = (255, 248, 220, 255)
    return rows


def main():
    os.makedirs(OUT, exist_ok=True)
    for milestone, name in sorted(BADGES.items()):
        icon = pxo.read_png(os.path.join(ICONS, name + ".png"))
        assert len(icon) == 16 and len(icon[0]) == 16, f"{name}: icons are 16x16"
        for earned in (True, False):
            path = os.path.join(OUT, milestone + ("" if earned else "_locked") + ".pxo")
            pxo.write_pxo(path, N, N, [("badge", badge(icon, earned))])
    print(f"{len(BADGES) * 2} badges written to {OUT}")


if __name__ == "__main__":
    main()
