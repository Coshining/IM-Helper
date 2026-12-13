from __future__ import annotations

import base64
import io
import logging
import sys
from contextlib import redirect_stdout
from dataclasses import dataclass
from pathlib import Path
from typing import TypedDict, cast

from PIL import Image

ROOT = Path(__file__).resolve().parents[2]
sys.path.insert(0, str(ROOT / '.codex/review/xiaoli/xiaoli_desktop'))


def offline(event: str, args: tuple[object, ...]) -> None:
    if event in ('socket.connect', 'socket.getaddrinfo'):
        raise PermissionError('offline')


sys.addaudithook(offline)
logging.disable(logging.CRITICAL)
with redirect_stdout(sys.stderr):
    from wx_backend.visual_backend import _get_ocr_engine, ocr_image
    from wx_backend.visual_scale import set_active_scale
    from wx_backend.visual_vision import detect_boundary_x, detect_bubble_colors, find_bubble_boxes


class Line(TypedDict):
    x: int
    y: int
    w: int
    h: int
    text: str


@dataclass(frozen=True)
class Message:
    own: bool
    body: str


def lines(image: Image.Image) -> list[Line]:
    return sorted(cast(list[Line], ocr_image(image)), key=lambda line: (line['y'], line['x']))


def bubbles(image: Image.Image, scale: float) -> list[Message]:
    boxes = sorted(find_bubble_boxes(image, detect_bubble_colors(image)))
    selected: list[tuple[int, int, int, int, bool]] = []
    for top, bottom, left, right, own in boxes:
        margin = image.width - right if own else left
        if not 32 * scale <= margin <= 112 * scale or top <= 1 or bottom >= image.height - 1:
            continue
        if (own and left + right <= image.width) or (not own and left + right >= image.width):
            continue
        selected.append((top, bottom, left, right, own))
    if not selected:
        return []
    rows = lines(image)
    messages: list[Message] = []
    for top, bottom, left, right, own in selected:
        body = '\n'.join(row['text'] for row in rows
                         if top <= row['y'] + row['h'] / 2 <= bottom
                         and left <= row['x'] + row['w'] / 2 <= right)
        if body:
            messages.append(Message(own, body))
    return messages


def read(image: Image.Image, main: bool, dpi: int) -> tuple[str, list[Message]]:
    scale = dpi / 96
    set_active_scale(round(100 * scale))
    start = 0
    if main:
        boundary = detect_boundary_x(image)
        start = boundary if boundary and 235 * scale <= boundary <= 390 * scale else round(310 * scale)
    if image.width - start < 300 * scale or image.height < 340 * scale:
        return '', []
    header = image.crop((start + round(6 * scale), round(23 * scale),
                         image.width - round(115 * scale), round(76 * scale)))
    titles = [line['text'] for line in lines(header) if line['x'] < 64 * scale]
    if not titles:
        return '', []
    region = image.crop((start, round(80 * scale), image.width, image.height - round(141 * scale)))
    return titles[0], bubbles(region, scale)


def encode(text: str) -> str:
    return base64.b64encode(text.encode()).decode('ascii')


def request(line: bytes) -> str:
    kind, dpi, data = line.rstrip().split(b'\t', 2)
    if kind not in (b'Main', b'Chat') or not 72 <= int(dpi) <= 384:
        raise ValueError('invalid frame')
    with Image.open(io.BytesIO(base64.b64decode(data, validate=True))) as source:
        if source.width * source.height > 16_000_000:
            raise ValueError('oversize')
        title, messages = read(source.convert('RGB'), kind == b'Main', int(dpi))
    fields = [('R' if item.own else 'L') + encode(item.body) for item in messages]
    return '\t'.join(['OK', encode(title), *fields])


def serve() -> None:
    with redirect_stdout(sys.stderr):
        if not _get_ocr_engine():
            raise RuntimeError('missing model')
    print('READY', flush=True)
    for line in sys.stdin.buffer:
        try:
            with redirect_stdout(sys.stderr):
                reply = request(line)
        except Exception:
            reply = 'ERROR'
        print(reply, flush=True)


if __name__ == '__main__':
    serve()
