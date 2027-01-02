# Copyright 2025 sanCore, SanForge Studio
# Created By: Sander Kerkhoff
"""The wallpaper and the icons on the desktop."""
import cairo

from common import (WALLPAPER_BOTTOM, WALLPAPER_TOP, Gdk, Gtk, ask, change_item, confirm, find_app, get_list, icon_image, label, launch,
                    launch_part, menu, open_app, run_part, set_list, start_part, styled)

ICONS = ["sancore-install.desktop", "sancore-files.desktop", "sancore-bin.desktop", "sancore-internet.desktop", "sancore-store.desktop", "steam.desktop",
         "sancore-assistant.desktop", "sancore-live.desktop", "sancore-surveillance.desktop", "sancore-emergency.desktop"]
CELL_WIDTH = 124
CELL_HEIGHT = 100
ICON_SIZE = 52
TASKBAR_HEIGHT = 56


def color(text):
    made = Gdk.RGBA()
    made.parse(text)
    return made.red, made.green, made.blue


class Desktop(Gtk.Window):
    def __init__(self):
        super().__init__(title="sanCore desktop")
        self.set_type_hint(Gdk.WindowTypeHint.DESKTOP)
        self.set_decorated(False)
        self.set_app_paintable(True)
        styled(self, "desktop")
        self.add_events(Gdk.EventMask.BUTTON_PRESS_MASK)
        self.connect("draw", self.draw_wallpaper)
        self.connect("button-press-event", self.pressed)
        self.place = Gtk.Fixed()
        self.add(self.place)
        self.get_screen().connect("size-changed", lambda *_: self.fit())
        self.get_screen().connect("monitors-changed", lambda *_: self.fit())
        self.fit()
        self.show_all()
        self.get_window().lower()

    def fit(self):
        """Covers all screens. The icons go on the first one."""
        display = Gdk.Display.get_default()
        self.screens = [display.get_monitor(n).get_geometry() for n in range(display.get_n_monitors())]
        width = max(area.x + area.width for area in self.screens)
        height = max(area.y + area.height for area in self.screens)
        self.move(0, 0)
        self.set_size_request(width, height)
        self.resize(width, height)
        self.show_icons()
        self.queue_draw()

    def draw_wallpaper(self, _, canvas):
        for area in self.screens:
            canvas.save()
            canvas.rectangle(area.x, area.y, area.width, area.height)
            canvas.clip()
            gradient = cairo.LinearGradient(0, area.y, 0, area.y + area.height)
            gradient.add_color_stop_rgb(0, *color(WALLPAPER_TOP))
            gradient.add_color_stop_rgb(1, *color(WALLPAPER_BOTTOM))
            canvas.set_source(gradient)
            canvas.paint()
            glow = cairo.RadialGradient(area.x + area.width / 2, area.y + area.height, 0, area.x + area.width / 2, area.y + area.height, area.width * 0.6)
            glow.add_color_stop_rgba(0, 0.95, 0.2, 0.22, 0.35)
            glow.add_color_stop_rgba(1, 0.95, 0.2, 0.22, 0)
            canvas.set_source(glow)
            canvas.paint()
            self.draw_logo(canvas, area)
            canvas.restore()
        return False

    def draw_logo(self, canvas, area):
        """The sails of the sanCore logo."""
        size = area.height * 0.3
        canvas.translate(area.x + area.width / 2 - size / 2, area.y + area.height * 0.44 - size / 2)
        canvas.scale(size / 100, size / 100)
        paint = cairo.LinearGradient(0, 0, 0, 100)
        paint.add_color_stop_rgb(0, 0.95, 0.28, 0.32)
        paint.add_color_stop_rgb(1, 0.55, 0.07, 0.11)
        canvas.set_source(paint)
        canvas.move_to(46, 2)
        canvas.curve_to(18, 10, 6, 40, 8, 68)
        canvas.line_to(46, 68)
        canvas.close_path()
        canvas.fill()
        canvas.move_to(88, 26)
        canvas.curve_to(66, 32, 56, 50, 54, 68)
        canvas.line_to(82, 68)
        canvas.curve_to(76, 52, 78, 38, 88, 26)
        canvas.fill()
        canvas.set_line_width(6)
        canvas.set_line_cap(cairo.LINE_CAP_ROUND)
        for height in (80, 92):
            canvas.move_to(4, height)
            canvas.curve_to(30, height - 9, 40, height + 9, 62, height)
            canvas.curve_to(76, height - 6, 84, height - 4, 96, height)
            canvas.stroke()

    def show_icons(self):
        for child in self.place.get_children():
            child.destroy()
        area = self.screens[0]
        rows = max(1, (area.height - TASKBAR_HEIGHT - 20) // CELL_HEIGHT)
        apps = [app for app in map(find_app, get_list("icons", ICONS)) if app]
        for n, app in enumerate(apps):
            self.place.put(self.icon(app), area.x + 12 + n // rows * CELL_WIDTH, area.y + 12 + n % rows * CELL_HEIGHT)
        self.place.show_all()

    def icon(self, app):
        box = Gtk.Box(orientation=Gtk.Orientation.VERTICAL, spacing=4)
        box.pack_start(icon_image(app.get_icon(), ICON_SIZE), False, False, 0)
        name = label(app.get_display_name())
        name.set_xalign(0.5)
        name.set_ellipsize(3)
        name.set_width_chars(13)
        name.set_max_width_chars(15)
        box.pack_start(name, False, False, 0)
        made = styled(Gtk.Button(), "icon")
        made.add(box)
        made.set_size_request(CELL_WIDTH - 8, CELL_HEIGHT - 8)
        made.connect("button-press-event", self.icon_pressed, app)
        made.connect("activate", lambda *_: open_app(app))
        return made

    def icon_pressed(self, widget, event, app):
        if event.button == 1 and event.type == Gdk.EventType._2BUTTON_PRESS:
            open_app(app)
        elif event.button == 3:
            items = [("Open", lambda: open_app(app)), ("Remove from desktop", lambda: self.remove(app))]
            if app.get_id() == "sancore-bin.desktop":
                items.insert(1, ("Empty Recycle Bin", self.empty_bin))
            menu(items)
        else:
            widget.grab_focus()
        return True

    def remove(self, app):
        set_list("icons", [name for name in get_list("icons", ICONS) if name != app.get_id()])
        self.show_icons()

    def empty_bin(self):
        if confirm("Empty the Recycle Bin?", "Everything in it is deleted for good.", "Empty"):
            ask(["gio", "trash", "--empty"], 60)

    def pressed(self, _, event):
        if event.button == 3:
            menu([
                ("Open Files", lambda: launch("thunar")),
                ("Open Terminal", lambda: launch("x-terminal-emulator")),
                None,
                ("Screen settings", lambda: launch("xfce4-display-settings")),
                ("All settings", lambda: launch("xfce4-settings-manager")),
                ("Refresh", self.show_icons),
                None,
                change_item("desktop"),
                ("Change the colors...", lambda: launch_part("live", "common.py")),
            ])
        return event.button == 3


start_part("desktop")
Desktop()
run_part()
