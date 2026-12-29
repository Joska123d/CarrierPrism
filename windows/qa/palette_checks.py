"""WCAG 2.2 ratios as design criteria for the native desktop palette.

Controls in motion, user-defined contrast colours and gradients need additional
inspection at runtime. Never round a ratio before comparing it with the target.
"""
import re
import unittest
from pathlib import Path

SOURCE=Path(__file__).resolve().parents[1]/"app"/"Views"/"Palette.cs"


def palettes(path=SOURCE):
    pairs=re.findall(r'Set\("(\w+)","([A-F0-9]{6})","([A-F0-9]{6})"',path.read_text("utf-8-sig"))
    assert len(pairs)>=35 and len(set(k for k,_,_ in pairs))==len(pairs)
    return [{k:p[theme] for k,*p in pairs} for theme in (0,1)]


def luminance(value):
    def linear(channel):
        x=channel/255
        return x/12.92 if x<=.04045 else ((x+.055)/1.055)**2.4
    r,g,b=map(linear,bytes.fromhex(value))
    return .2126*r+.7152*g+.0722*b


def ratio(a,b):
    first,second=sorted((luminance(a),luminance(b)))
    return (second+.05)/(first+.05)


def text_pairs():
    base="Page Rail Surface Raised Field Subtle Tint Hint NavPick NavHover Hover RailMiddle RailBase".split()
    for ink in ["Ink","Secondary","Muted","AccentInk"]:
        for background in base:
            yield ink,background
    # Navigation now has dedicated active and idle ink. NavEdge is a 1 DIP outline.
    for surface in ["NavPlate","NavHot"]:
        yield "NavText",surface
    for surface in ["Rail","RailMiddle","RailBase","NavHover"]:
        yield "NavInk",surface
    # Search hints and captions on cosmetic and functional controls.
    for ink in ["Tertiary","Icon","Accent"]:
        for background in ["Surface","Field","Page","Tint"]:
            yield ink,background
    for ink in ["Good","Warning","Danger","Purple","International"]:
        for background in ["Surface","Page","Raised","Subtle","Tint","Hover",ink+"Tint"]:
            yield ink,background
    for name in ["Action","OverAction"]:
        yield "ActionText",name
    for surface in ["DisabledFill","Surface","Field","Page","Raised","Hover"]:
        yield "DisabledInk",surface
    yield "CloseInk","CloseWash"
    yield "CloseInk","Alert"
    yield "CloseInk","OverAlert"
    yield "White","Hero"


def glyph_pairs():
    for ink in ["Scroll","ScrollOver","Tertiary","Accent","Action","OverAction","Icon","Focus"]:
        for background in ["Surface","Field","Page","Rail","Raised","Subtle","Tint","Hover"]:
            yield ink,background,3
    yield "Focus","FocusGap",3
    # A two-colour focus ring has a light and a dark edge. Its inner
    # separator must also stand out on the primary filled action.
    for background in ["Action","OverAction"]:
        yield "FocusGap",background,3
    for ink in ["ActionText","CloseInk"]:
        for background in (["Action","OverAction"] if ink=="ActionText" else ["CloseWash"]):
            yield ink,background,3


class Reading(unittest.TestCase):
    def test_interactive_states(self):
        for theme,p in zip(["light","dark"],palettes()):
            for a,b,minimum in glyph_pairs():
                with self.subTest(theme=theme,ink=a,base=b):
                    self.assertGreaterEqual(ratio(p[a],p[b]),minimum)

    def test_reference(self):
        self.assertAlmostEqual(ratio("FFFFFF","000000"),21)
        self.assertAlmostEqual(ratio("FFFFFF","777777"),4.478,places=3)
        self.assertEqual(ratio("121213","121213"),1)

    def test_body_and_caption(self):
        for theme,p in zip(["light","dark"],palettes()):
            for a,b in text_pairs():
                with self.subTest(theme=theme,ink=a,base=b):
                    self.assertGreaterEqual(ratio(p[a],p[b]),4.5)


if __name__=="__main__":
    unittest.main(verbosity=2)
