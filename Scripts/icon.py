#!/usr/bin/env python3
"""Makes App/src/Wired.App/Wired.ico, and Wired.png for the pages, from the icon of Wired Client for the Mac.

    python3 Scripts/icon.py <Wired-macOS>/"Wired 3"/Assets.xcassets/AppIcon.appiconset [--look folder]

The drawing is in https://github.com/nark/Wired-macOS. Nothing in it is changed: the empty margin that the Mac wants around
an icon is cut, by the same width on the four sides, since Windows adds its own; then it is made smaller, each time from the
nearest drawing that is at least as large. --look also writes the sizes on a light and on a dark ground, to be looked at.
"""
import pathlib
import struct
import sys
import zlib

SIZES = (16, 20, 24, 32, 40, 48, 64, 128, 256)
DRAWINGS = ('icon_16x16', 'icon_32x32', 'icon_32x32@2x', 'icon_128x128', 'icon_256x256', 'icon_512x512', 'icon_512x512@2x')
# Fainter than this, nobody sees it: it does not count as drawn.
SEEN = 8


def read(path):
    """The rows of a PNG of 8 bits with transparency, the only kind there is here."""
    data = path.read_bytes()
    at, packed, size = 8, b'', None
    while at < len(data):
        length, kind = struct.unpack('>I4s', data[at:at + 8])
        body = data[at + 8:at + 8 + length]
        if kind == b'IHDR':
            width, height, depth, colour, _, _, interlace = struct.unpack('>IIBBBBB', body)
            if (depth, colour, interlace) != (8, 6, 0): sys.exit(f'{path.name} is not a PNG of 8 bits with transparency')
            size = (width, height)
        elif kind == b'IDAT': packed += body
        at += 12 + length
    (width, height), rows = size, []
    raw, stride, above = zlib.decompress(packed), width * 4, bytearray(width * 4)
    for number in range(height):
        start = number * (stride + 1)
        how, row = raw[start], bytearray(raw[start + 1:start + 1 + stride])
        for index in range(stride):
            left = row[index - 4] if index >= 4 else 0
            up = above[index]
            corner = above[index - 4] if index >= 4 else 0
            if how == 1: row[index] = (row[index] + left) & 255
            elif how == 2: row[index] = (row[index] + up) & 255
            elif how == 3: row[index] = (row[index] + (left + up) // 2) & 255
            elif how == 4:
                guess = left + up - corner
                near = min((abs(guess - left), 0, left), (abs(guess - up), 1, up), (abs(guess - corner), 2, corner))[2]
                row[index] = (row[index] + near) & 255
        rows.append(row)
        above = row
    return width, height, rows


def margin(size, _, rows):
    """The width that is empty on the four sides, as a part of the whole."""
    seen = [(x, y) for y, row in enumerate(rows) for x in range(size) if row[x * 4 + 3] > SEEN]
    xs, ys = [x for x, _ in seen], [y for _, y in seen]
    return min(min(xs), min(ys), size - 1 - max(xs), size - 1 - max(ys)) / size


def smaller(size, rows, cut, wanted):
    """Each new point is the mean of what it covers. The colour of what is transparent does not count."""
    first, step = cut * size, (1 - 2 * cut) * size / wanted
    parts = []
    for index in range(wanted):
        begin, end = first + index * step, first + (index + 1) * step
        parts.append([(place, min(end, place + 1) - max(begin, place)) for place in range(int(begin), min(size, int(end) + 1)) if min(end, place + 1) > max(begin, place)])
    result = bytearray()
    for lines in parts:
        for columns in parts:
            red = green = blue = alpha = total = 0.0
            for y, high in lines:
                row = rows[y]
                for x, wide in columns:
                    share, at = high * wide, x * 4
                    solid = row[at + 3] * share
                    red += row[at] * solid; green += row[at + 1] * solid; blue += row[at + 2] * solid
                    alpha += solid; total += share
            result += bytes((round(red / alpha), round(green / alpha), round(blue / alpha), round(alpha / total)) if alpha > 0 else (0, 0, 0, 0))
    return bytes(result)


def png(width, height, points):
    def chunk(kind, body): return struct.pack('>I', len(body)) + kind + body + struct.pack('>I', zlib.crc32(kind + body))
    rows = b''.join(b'\0' + points[y * width * 4:(y + 1) * width * 4] for y in range(height))
    return b'\x89PNG\r\n\x1a\n' + chunk(b'IHDR', struct.pack('>IIBBBBB', width, height, 8, 6, 0, 0, 0)) + chunk(b'IDAT', zlib.compress(rows, 9)) + chunk(b'IEND', b'')


def bitmap(size, points):
    """What every program reads, for the small sizes: from the last row up, then a mask of one bit for the old ones."""
    colours, mask = bytearray(), bytearray()
    for y in range(size - 1, -1, -1):
        row = points[y * size * 4:(y + 1) * size * 4]
        for x in range(size): colours += bytes((row[x * 4 + 2], row[x * 4 + 1], row[x * 4], row[x * 4 + 3]))
        bits = ''.join('1' if row[x * 4 + 3] == 0 else '0' for x in range(size)).ljust((size + 31) // 32 * 32, '0')
        mask += int(bits, 2).to_bytes(len(bits) // 8, 'big')
    return struct.pack('<IiiHHIIiiII', 40, size, size * 2, 1, 32, 0, len(colours) + len(mask), 0, 0, 0, 0) + colours + mask


def look(folder, images):
    folder.mkdir(parents=True, exist_ok=True)
    width, height = sum(size + 16 for size in images) + 16, max(images) + 32
    for name, ground in (('light', 243), ('dark', 32)):
        sheet, left = bytearray(bytes((ground, ground, ground, 255)) * (width * height)), 16
        for size, points in images.items():
            for y in range(size):
                for x in range(size):
                    here, there = (y * size + x) * 4, ((y + 16) * width + left + x) * 4
                    solid = points[here + 3] / 255
                    for part in range(3): sheet[there + part] = round(points[here + part] * solid + ground * (1 - solid))
            left += size + 16
        (folder / f'{name}.png').write_bytes(png(width, height, bytes(sheet)))


def main():
    source = pathlib.Path(sys.argv[1])
    drawings = [read(source / f'{name}.png') for name in DRAWINGS]
    # From the largest: the same cut for all, or the icon would move from one size to the next.
    cut = margin(*drawings[-1])
    images = {}
    for wanted in SIZES:
        size, _, rows = next(drawing for drawing in drawings if drawing[0] * (1 - 2 * cut) >= wanted)
        images[wanted] = smaller(size, rows, cut, wanted)
        print(f'{wanted} px, from {size} px')
    entries, bodies = b'', b''
    for size, points in images.items():
        body = png(size, size, points) if size == 256 else bitmap(size, points)
        entries += struct.pack('<BBBBHHII', size % 256, size % 256, 0, 0, 1, 32, len(body), 6 + 16 * len(images) + len(bodies))
        bodies += body
    target = pathlib.Path(__file__).resolve().parent.parent / 'App/src/Wired.App/Wired.ico'
    target.with_suffix('.png').write_bytes(png(256, 256, images[256]))
    target.write_bytes(struct.pack('<HHH', 0, 1, len(images)) + entries + bodies)
    print(f'{cut:.1%} cut on each side; {target.name}: {target.stat().st_size} bytes')
    if sys.argv[2:3] == ['--look']: look(pathlib.Path(sys.argv[3]), images)


if __name__ == '__main__': main()
