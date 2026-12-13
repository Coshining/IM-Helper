from __future__ import annotations

import base64
import io
import logging
import sys
import unittest
from importlib import import_module
from pathlib import Path
from types import ModuleType
from typing import TypedDict, cast
from unittest.mock import patch

from PIL import Image

ROOT = Path(__file__).resolve().parents[1]
REVIEW = ROOT / '.codex' / 'review'
DESKTOP = REVIEW / 'xiaoli' / 'xiaoli_desktop'
LOG = logging.getLogger('provider-check')


class Selector(TypedDict, total=False):
    control_type: str
    title: str
    auto_id: str


class RecognizedLine(TypedDict):
    text: str
    x: int
    y: int
    w: int
    h: int


def selectors() -> bool:
    package = ModuleType('pyweixin')
    package.__path__ = [str(REVIEW / 'pywechat' / 'src' / 'pyweixin')]
    sys.modules[package.__name__] = package
    config = import_module('pyweixin.Config').GlobalConfig
    config.language = '简体中文'
    config.Version = '4.2.1.11'
    elements = import_module('pyweixin.Uielements')
    targets: tuple[Selector, ...] = (
        elements.Lists.FriendChatList, elements.Lists.ConversationList,
        elements.Lists.MomentsList, elements.Edits.CurrentChatEdit,
    )
    contracts = (
        ('List', '消息'), ('List', '会话'), ('List', 'sns_list'), ('Edit', 'chat_input_field'),
    )
    matched = sum(
        control.get('control_type') == role and name in (control.get('title'), control.get('auto_id'))
        for control, (role, name) in zip(targets, contracts, strict=True)
    )
    LOG.info('selector_definitions=%d/%d', matched, len(contracts))
    return matched == len(contracts)


def forbid_input(*args: object, **kwargs: object) -> None:
    raise RuntimeError('Desktop input disabled')


def vision() -> bool:
    sys.path.insert(0, str(DESKTOP / 'tests'))
    names = (
        'test_visual_scale', 'test_visual_theme', 'test_unread_geometric',
        'test_visual_backend.TestBubbleDetection', 'test_visual_backend.TestRegionChanged',
        'test_quote_detect.TestDetectQuoteLine', 'test_quote_detect.TestQuoteContentBox',
    )
    stub = ModuleType('pyautogui')
    setattr(stub, 'click', forbid_input)
    sys.modules[stub.__name__] = stub
    with patch('wx_backend.visual_backend.VisualBackend.enforce_window_geometry', return_value=False):
        suite = unittest.defaultTestLoader.loadTestsFromNames(names)
        result = unittest.TextTestRunner(verbosity=1).run(suite)
    LOG.info('tests=%d failures=%d errors=%d skipped=%d', result.testsRun,
             len(result.failures), len(result.errors), len(result.skipped))
    return result.wasSuccessful() and result.testsRun > 0


def verify_frame(image: Image.Image, expected: int) -> bool:
    from wx_backend import visual_backend as backend
    colors = backend.detect_bubble_colors(image)
    boxes = backend.find_bubble_boxes(image, colors)
    own = sorted(box for box in boxes if box[4])
    LOG.info('theme=%s own_boxes=%d other_boxes=%d', colors['theme'], len(own), len(boxes) - len(own))
    lines = cast(list[RecognizedLine], backend.ocr_image(image))
    matched = sum(
        any(top <= row['y'] + row['h'] / 2 <= bottom and left <= row['x'] + row['w'] / 2 <= right
            and row['text'] == 'IM测试123' for row in lines)
        for top, bottom, left, right, _ in own
    )
    LOG.info('ocr_rows=%d expected=%d matched=%d', len(lines), expected, matched)
    return (len(boxes) == len(own) == matched == expected
            and sum(row['text'] == 'IM测试123' for row in lines) == expected
            and all(first[1] < second[0] for first, second in zip(own, own[1:])))


def replay() -> bool:
    from wx_backend.visual_scale import set_active_scale

    data = base64.b64decode(sys.stdin.buffer.readline(2_000_000).strip(), validate=True)
    with Image.open(io.BytesIO(data)) as source:
        if source.size != (600, 420):
            raise ValueError('Expected the test conversation region only')
        image = source.convert('RGB')
    set_active_scale(100)
    outcomes = [verify_frame(image, 2)]
    for expected, cutoff in ((1, 96), (0, 40)):
        control = image.copy()
        control.paste(image.getpixel((20, 380)), (0, cutoff, 600, 420))
        outcomes.append(verify_frame(control, expected))
    return all(outcomes)


def main(mode: str, log_path: Path) -> bool:
    sys.dont_write_bytecode = True
    sys.path.insert(0, str(DESKTOP))
    logging.basicConfig(level=logging.WARNING)
    LOG.setLevel(logging.INFO)
    LOG.addHandler(logging.FileHandler(log_path, encoding='utf-8'))
    if mode == 'Selectors':
        return selectors()
    if mode == 'Vision':
        return vision()
    if mode == 'Models':
        from wx_backend.visual_backend import _get_ocr_engine
        return bool(_get_ocr_engine())
    if mode == 'Replay':
        return replay()
    raise ValueError('Unsupported evaluation mode')


if __name__ == '__main__':
    raise SystemExit(0 if main(sys.argv[1], Path(sys.argv[2])) else 1)
