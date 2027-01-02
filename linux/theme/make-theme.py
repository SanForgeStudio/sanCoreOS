#!/usr/bin/python3
# Copyright 2025 sanCore, SanForge Studio
# Created By: Sander Kerkhoff
"""Draws the frames around windows, in the red gradient of sanCore. Use: make-theme.py <folder> [<picture for the start menu and the sign-in screen>]"""
import math
import sys
from pathlib import Path

import cairo

HEIGHT, BUTTON, EDGE, ROUND = 32, 34, 3, 9
TOP, BOTTOM = {"active": (0.36, 0.08, 0.13), "inactive": (0.15, 0.14, 0.17)}, {"active": (0.17, 0.06, 0.09), "inactive": (0.11, 0.10, 0.13)}
RIM = {"active": (0.55, 0.15, 0.21), "inactive": (0.24, 0.23, 0.27)}
SETTINGS = """button_layout=O|HMC
button_offset=2
button_spacing=0
full_width_title=true
title_alignment=left
title_horizontal_offset=6
title_shadow_active=false
title_shadow_inactive=false
active_text_color=#ffffff
inactive_text_color=#9a98a4
show_app_icon=true
shadow_opacity=60
shadow_delta_y=-4
frame_border_top=0
"""


def picture(folder, name, width, height, paint, form=cairo.FORMAT_ARGB32):
    surface = cairo.ImageSurface(form, width, height)
    paint(cairo.Context(surface))
    surface.write_to_png(str(folder / (name + ".png")))


def title(state, left=False, right=False, width=8):
    def paint(canvas):
        gradient = cairo.LinearGradient(0, 0, 0, HEIGHT)
        gradient.add_color_stop_rgb(0, *TOP[state])
        gradient.add_color_stop_rgb(1, *BOTTOM[state])

        def shape(inset):
            canvas.new_path()
            if left:
                canvas.move_to(inset, HEIGHT)
                canvas.arc(ROUND, ROUND, ROUND - inset, math.pi, 1.5 * math.pi)
                canvas.line_to(width, inset)
                canvas.line_to(width, HEIGHT)
            elif right:
                canvas.move_to(0, HEIGHT)
                canvas.line_to(0, inset)
                canvas.arc(width - ROUND, ROUND, ROUND - inset, 1.5 * math.pi, 2 * math.pi)
                canvas.line_to(width - inset, HEIGHT)
            else:
                canvas.rectangle(0, inset, width, HEIGHT)

        canvas.set_source_rgb(*RIM[state])
        shape(0)
        canvas.fill()
        canvas.set_source(gradient)
        shape(1)
        canvas.fill()
    return paint


def edge(state, sides):
    def paint(canvas):
        canvas.set_source_rgb(*BOTTOM[state])
        canvas.paint()
        canvas.set_source_rgb(*RIM[state])
        width, height = canvas.get_target().get_width(), canvas.get_target().get_height()
        for side in sides:
            canvas.rectangle(*{"left": (0, 0, 1, height), "right": (width - 1, 0, 1, height), "bottom": (0, height - 1, width, 1)}[side])
        canvas.fill()
    return paint


def sign(kind, state):
    """A button on the title bar: a cross, a square or a line."""
    frame = "inactive" if state == "inactive" else "active"

    def paint(canvas):
        title(frame, width=BUTTON)(canvas)
        if state in ("prelight", "pressed"):
            canvas.set_source_rgba(*((0.92, 0.27, 0.31) if kind == "close" else (1, 1, 1)), {"prelight": 1, "pressed": 0.7}[state] if kind == "close" else {"prelight": 0.16, "pressed": 0.28}[state])
            canvas.rectangle(0, 1, BUTTON, HEIGHT - 1)
            canvas.fill()
        canvas.set_source_rgb(*((0.6, 0.6, 0.64) if state == "inactive" else (1, 1, 1)))
        canvas.set_line_width(1.4)
        x, y, half = BUTTON / 2, HEIGHT / 2, 4.5
        if kind == "close":
            canvas.move_to(x - half, y - half)
            canvas.line_to(x + half, y + half)
            canvas.move_to(x + half, y - half)
            canvas.line_to(x - half, y + half)
        elif kind == "maximize":
            canvas.rectangle(x - half, y - half, 2 * half, 2 * half)
        elif kind == "restore":
            canvas.rectangle(x - half, y - half + 2, 2 * half - 2, 2 * half - 2)
            canvas.move_to(x - half + 2, y - half + 2)
            canvas.line_to(x - half + 2, y - half)
            canvas.line_to(x + half, y - half)
            canvas.line_to(x + half, y + half - 2)
            canvas.line_to(x + half - 2, y + half - 2)
        else:
            canvas.move_to(x - half, y)
            canvas.line_to(x + half, y)
        canvas.stroke()
    return paint


def main():
    folder = Path(sys.argv[1]) / "xfwm4"
    folder.mkdir(parents=True, exist_ok=True)
    (folder / "themerc").write_text(SETTINGS)
    for state in ("active", "inactive"):
        for number in range(1, 6):
            picture(folder, f"title-{number}-{state}", 8, HEIGHT, title(state))
        picture(folder, f"top-left-{state}", 10, HEIGHT, title(state, left=True, width=10))
        picture(folder, f"top-right-{state}", 10, HEIGHT, title(state, right=True, width=10))
        picture(folder, f"left-{state}", EDGE, 8, edge(state, ["left"]))
        picture(folder, f"right-{state}", EDGE, 8, edge(state, ["right"]))
        picture(folder, f"bottom-{state}", 8, EDGE, edge(state, ["bottom"]))
        picture(folder, f"bottom-left-{state}", 10, EDGE, edge(state, ["left", "bottom"]))
        picture(folder, f"bottom-right-{state}", 10, EDGE, edge(state, ["right", "bottom"]))
    for state in ("active", "inactive", "prelight", "pressed"):
        for kind, name in (("close", "close"), ("maximize", "maximize"), ("restore", "maximize-toggled"), ("hide", "hide")):
            picture(folder, f"{name}-{state}", BUTTON, HEIGHT, sign(kind, state))


def background(canvas):
    """The same red gradient as the desktop."""
    gradient = cairo.LinearGradient(0, 0, 0, 1080)
    gradient.add_color_stop_rgb(0, 0.055, 0.05, 0.07)
    gradient.add_color_stop_rgb(1, 0.36, 0.06, 0.094)
    canvas.set_source(gradient)
    canvas.paint()


main()
if len(sys.argv) > 2:
    file = Path(sys.argv[2])
    picture(file.parent, file.stem, 1920, 1080, background, cairo.FORMAT_RGB24)  # the start menu can not show transparency
