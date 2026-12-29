#!/usr/bin/env python3
"""The pictures of the website, from those of Scripts/captures.sh: captures-site.py <its folder>/en-light <new folder>

Each has the name of the picture of the Mac client it goes with, after "windows-". The corners are rounded, as Windows 11
draws them on a computer with a graphics card, which the machines of GitHub have not. Nothing else is changed.
In "framed", the same ones with an empty margin and a shadow, as macOS puts around its own.
"""
import importlib.util
import pathlib
import sys

NAMES = ('public-chat', 'private-messages', 'boards', 'files', 'server-info', 'administration', 'accounts-permissions', 'favorite-edit', 'file-info',
         'identity-changed', 'identity-refused', 'new-board', 'new-connection', 'settings-events', 'trackers', 'transfers', 'user-menu',
         'chat-about', 'chat-card')
# At 175 %: the corners of a window and of a dialog are of 8 points.
CORNER = 14
SIDE, ABOVE, BELOW = 80, 52, 108

here = pathlib.Path(__file__).resolve().parent
spec = importlib.util.spec_from_file_location('icon', here / 'icon.py')
icon = importlib.util.module_from_spec(spec)
spec.loader.exec_module(icon)


def cover(x, y, width, height, corner):
    """How much of a point is inside, from 0 to 1."""
    across, down = min(x, width - 1 - x), min(y, height - 1 - y)
    if across >= corner or down >= corner: return 1.0
    seen = sum((corner - across - a) ** 2 + (corner - down - b) ** 2 <= corner ** 2 for a in (.125, .375, .625, .875) for b in (.125, .375, .625, .875))
    return seen / 16


def farther(x, y, width, height):
    """On the last point before the edge, or after it."""
    across, down = min(x, width - 1 - x) + .5, min(y, height - 1 - y) + .5
    if across > CORNER or down > CORNER: return False
    return (CORNER - across) ** 2 + (CORNER - down) ** 2 > (CORNER - 1) ** 2


def blurred(line, reach):
    total, result = sum(line[:reach]), []
    for index in range(len(line)):
        if index + reach < len(line): total += line[index + reach]
        if index - reach - 1 >= 0: total -= line[index - reach - 1]
        result.append(total / (2 * reach + 1))
    return result


def main():
    source, target = pathlib.Path(sys.argv[1]), pathlib.Path(sys.argv[2])
    if target.exists(): sys.exit(f'{target} exists already')
    (target / 'framed').mkdir(parents=True)
    for name in NAMES:
        if not (source / f'{name}.png').exists(): print(f'missing: {name}'); continue
        width, height, rows = icon.read(source / f'{name}.png')
        for y in list(range(CORNER)) + list(range(height - CORNER, height)):
            # The line around the window goes round the corner too.
            edge = rows[0 if y < CORNER else height - 1][CORNER * 4:CORNER * 4 + 4]
            for x in list(range(CORNER)) + list(range(width - CORNER, width)):
                if farther(x, y, width, height): rows[y][x * 4:x * 4 + 4] = edge
                rows[y][x * 4 + 3] = round(rows[y][x * 4 + 3] * cover(x, y, width, height, CORNER))
        (target / f'windows-{name}.png').write_bytes(icon.png(width, height, b''.join(rows)))
        # The shadow of a rectangle is the product of those of its two sides.
        wide, high = width + 2 * SIDE, height + ABOVE + BELOW
        across, down = [1.0 if SIDE <= x < SIDE + width else 0.0 for x in range(wide)], [1.0 if ABOVE + 24 <= y < ABOVE + 24 + height else 0.0 for y in range(high)]
        for _ in range(3): across, down = blurred(across, 18), blurred(down, 18)
        sheet = []
        for y in range(high):
            line = bytearray(b''.join(bytes((0, 0, 0, round(255 * .34 * down[y] * part))) for part in across))
            if ABOVE <= y < ABOVE + height:
                row = rows[y - ABOVE]
                line[(SIDE + CORNER) * 4:(SIDE + width - CORNER) * 4] = row[CORNER * 4:(width - CORNER) * 4]
                for x in list(range(CORNER)) + list(range(width - CORNER, width)):
                    at, there = x * 4, (SIDE + x) * 4
                    solid = row[at + 3] / 255
                    under = line[there + 3] / 255 * (1 - solid)
                    whole = solid + under
                    line[there:there + 4] = bytes((*(round(row[at + part] * solid / whole) if whole else 0 for part in range(3)), round(255 * whole)))
            sheet.append(line)
        (target / 'framed' / f'windows-{name}.png').write_bytes(icon.png(wide, high, b''.join(sheet)))
        print(f'windows-{name}.png: {width} x {height}')


main()
