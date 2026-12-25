"""Remove the part between two times (in seconds) of the first track, by editing the track rather than the frames like some video editors.

Usage: cut-video.py input.mov output.mov start end. The moov box must be at the end of the file.
"""
import struct
import sys

data = bytearray(open(sys.argv[1], 'rb').read())
start, end = float(sys.argv[3]), float(sys.argv[4])


def find(*path):
    """Offsets of the nested boxes."""
    offsets, offset, limit = [], 0, len(data)
    for name in path:
        while True:
            assert offset < limit, name
            size, box = struct.unpack('>I4s', data[offset:offset + 8])
            if box == name:
                break
            offset += size
        offsets.append(offset)
        limit = offset + size
        offset += 8
    return offsets


def timescale(offset):
    return struct.unpack('>I', data[offset + 20:offset + 24])[0]


movie = timescale(find(b'moov', b'mvhd')[-1])
media = timescale(find(b'moov', b'trak', b'mdia', b'mdhd')[-1])
*parents, edits = find(b'moov', b'trak', b'edts', b'elst')
size, = struct.unpack('>I', data[edits:edits + 4])
duration, first = struct.unpack('>Ii', data[edits + 16:edits + 24])

entries = struct.pack('>IiI', int(start * movie), first, 0x10000)
if duration > int(end * movie):
    entries += struct.pack('>IiI', duration - int(end * movie), first + int(end * media), 0x10000)
box = struct.pack('>I4sII', 16 + len(entries), b'elst', 0, len(entries) // 12) + entries
data[edits:edits + size] = box
for parent in parents:
    old, = struct.unpack('>I', data[parent:parent + 4])
    data[parent:parent + 4] = struct.pack('>I', old + len(box) - size)

open(sys.argv[2], 'wb').write(data)
