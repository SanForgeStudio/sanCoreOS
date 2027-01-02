# Copyright 2025 sanCore, SanForge Studio
# Created By: Sander Kerkhoff
"""The taskbar at the bottom, with the start menu, quick settings and the clock."""
import re
import time

import gi
import psutil

gi.require_version("Wnck", "3.0")
from gi.repository import Wnck  # noqa: E402

from common import (Gdk, GLib, Gtk, all_apps, ask, button, change_item, find_app, get_list, icon_image, in_background, label,  # noqa: E402
                    launch, launch_part, menu, open_app, run_part, set_list, start_part, styled)

HEIGHT = 56
ICON_SIZE = 32
PINNED = ["sancore-files.desktop", "sancore-internet.desktop", "sancore-store.desktop", "sancore-assistant.desktop", "sancore-terminal.desktop"]
START_WIDTH = 640
START_HEIGHT = 620
COLUMNS = 6
OWN_WINDOWS = ("sancore-desktop", "sancore-taskbar")


def first_screen():
    display = Gdk.Display.get_default()
    return (display.get_primary_monitor() or display.get_monitor(0)).get_geometry()


class Popup(Gtk.Window):
    """A panel above the taskbar that closes when you click somewhere else."""

    def __init__(self, width, height, on_right):
        super().__init__(type=Gtk.WindowType.TOPLEVEL)
        self.set_type_hint(Gdk.WindowTypeHint.POPUP_MENU)
        self.set_decorated(False)
        self.set_skip_taskbar_hint(True)
        self.set_keep_above(True)
        self.set_resizable(False)
        styled(self, "popup")
        self.size = (width, height)
        self.on_right = on_right
        self.closed_at = 0
        self.connect("size-allocate", self.place)
        self.connect("focus-out-event", lambda *_: self.close_popup())
        self.connect("key-press-event", lambda _, event: event.keyval == Gdk.KEY_Escape and self.close_popup())

    def close_popup(self):
        self.closed_at = time.monotonic()
        self.hide()
        return False

    def toggle(self):
        # A click on the button also takes the focus away, so the panel has just closed itself then
        if self.get_visible() or time.monotonic() - self.closed_at < 0.25:
            self.hide()
            return
        area = first_screen()
        width, height = self.size
        height = min(height, area.height - HEIGHT - 20)
        self.set_size_request(width, height)
        self.place()
        self.opening()
        self.show_all()
        self.place()
        self.present_with_time(Gtk.get_current_event_time())

    def place(self, *_):
        """Right above the taskbar, also when the panel gets higher."""
        area = first_screen()
        width, height = self.get_size()
        self.move(area.x + (area.width - width - 8 if self.on_right else 8), area.y + area.height - HEIGHT - height - 8)

    def opening(self):
        pass


class StartMenu(Popup):
    def __init__(self):
        super().__init__(START_WIDTH, START_HEIGHT, False)
        box = Gtk.Box(orientation=Gtk.Orientation.VERTICAL)
        self.search = Gtk.Entry(placeholder_text="Type to search for apps and files")
        self.search.connect("changed", lambda *_: self.fill())
        self.search.connect("activate", lambda *_: self.open_first())
        self.search.set_margin_top(16)
        self.search.set_margin_bottom(8)
        self.search.set_margin_start(16)
        self.search.set_margin_end(16)
        box.pack_start(self.search, False, False, 0)
        self.grid = Gtk.FlowBox(max_children_per_line=COLUMNS, min_children_per_line=COLUMNS, selection_mode=Gtk.SelectionMode.NONE,
                                homogeneous=True, valign=Gtk.Align.START)
        scroll = Gtk.ScrolledWindow(hscrollbar_policy=Gtk.PolicyType.NEVER, margin_start=12, margin_end=4)
        scroll.add(self.grid)
        box.pack_start(scroll, True, True, 0)
        footer = styled(Gtk.Box(spacing=4), "footer")
        footer.pack_start(label(GLib.get_real_name() if GLib.get_real_name() != "Unknown" else GLib.get_user_name()), True, True, 0)
        for text, action in (("Settings", lambda: launch("xfce4-settings-manager")), ("Lock", lambda: launch("light-locker-command -l")),
                             ("Sign out", lambda: launch("sancore-power logout")), ("Restart", lambda: launch("sancore-power reboot")),
                             ("Shut down", lambda: launch("sancore-power poweroff"))):
            footer.pack_start(button(text, lambda action=action: (self.close_popup(), action()), "row"), False, False, 0)
        box.pack_start(footer, False, False, 0)
        self.add(box)
        self.shown = []

    def opening(self):
        self.apps = all_apps()
        self.search.set_text("")
        self.fill()
        self.search.grab_focus()

    def fill(self):
        words = self.search.get_text().lower().split()
        for child in self.grid.get_children():
            child.destroy()

        def fits(app):
            # The many small settings windows are behind Settings, and come up in a search
            if not words and "Settings" in (app.get_categories() or "").split(";") and app.get_id() != "blueman-manager.desktop":
                return False
            text = " ".join(filter(None, [app.get_display_name(), app.get_description(), app.get_id()])).lower()
            return all(word in text for word in words)

        # A match in the name goes before a match in the description
        self.shown = sorted(filter(fits, self.apps), key=lambda app: not (words and app.get_display_name().lower().startswith(words[0])))
        for app in self.shown:
            self.grid.add(self.entry(app))
        if words and not self.shown:
            self.grid.add(label("No app has this name"))
        self.grid.show_all()

    def entry(self, app):
        box = Gtk.Box(orientation=Gtk.Orientation.VERTICAL, spacing=6)
        box.pack_start(icon_image(app.get_icon(), 40), False, False, 0)
        name = label(app.get_display_name())
        name.set_xalign(0.5)
        name.set_ellipsize(3)
        name.set_max_width_chars(11)
        box.pack_start(name, False, False, 0)
        made = styled(Gtk.Button(tooltip_text=app.get_description() or app.get_display_name()), "app")
        made.add(box)
        made.connect("clicked", lambda *_: self.open(app))
        made.connect("button-press-event", lambda _, event: event.button == 3 and bool(self.app_menu(app)))
        return made

    def app_menu(self, app):
        name = app.get_id()
        pinned = get_list("pinned", PINNED)
        icons = get_list("icons", [])
        return menu([("Open", lambda: self.open(app)),
              ("Unpin from taskbar", lambda: bar.pin(name, False)) if name in pinned else ("Pin to taskbar", lambda: bar.pin(name, True)),
              ("Show on desktop", lambda: self.to_desktop(name)) if name not in icons else None])

    def to_desktop(self, name):
        from pathlib import Path
        # The desktop knows which icons it starts with
        usual = re.findall(r'"([^"]+\.desktop)"', (Path(__file__).parent / "desktop.py").read_text().split("CELL_WIDTH")[0])
        set_list("icons", [*get_list("icons", usual), name])
        ask(["pkill", "-f", "desktop.py"])  # it comes back by itself, with the new icon

    def open(self, app):
        self.close_popup()
        open_app(app)

    def open_first(self):
        if self.shown:
            self.open(self.shown[0])


class QuickSettings(Popup):
    """Wi-Fi, Bluetooth, sound and brightness."""

    def __init__(self):
        super().__init__(380, 0, True)
        self.box = Gtk.Box(orientation=Gtk.Orientation.VERTICAL, spacing=10, margin=16)
        tiles = Gtk.Grid(column_spacing=8, row_spacing=8, column_homogeneous=True)
        self.wifi = self.tile("Wi-Fi", self.switch_wifi)
        self.bluetooth = self.tile("Bluetooth", self.switch_bluetooth)
        self.saver = self.tile("Battery saver", self.switch_saver)
        self.night = self.tile("Night light", self.switch_night)
        for n, tile in enumerate((self.wifi, self.bluetooth, self.saver, self.night)):
            tiles.attach(tile, n % 2, n // 2, 1, 1)
        self.box.pack_start(tiles, False, False, 0)
        self.volume = self.slider("audio-volume-high", lambda value: ask(["wpctl", "set-volume", "@DEFAULT_AUDIO_SINK@", f"{value}%"]))
        self.brightness = self.slider("display-brightness", lambda value: ask(["brightnessctl", "set", f"{max(5, value)}%"]))
        self.list_title = label("", "heading")
        self.box.pack_start(self.list_title, False, False, 0)
        self.list = Gtk.Box(orientation=Gtk.Orientation.VERTICAL)
        scroll = Gtk.ScrolledWindow(hscrollbar_policy=Gtk.PolicyType.NEVER, propagate_natural_height=True, max_content_height=300)
        scroll.add(self.list)
        self.box.pack_start(scroll, True, True, 0)
        self.add(self.box)
        self.is_filling = False
        self.is_night = False

    def tile(self, text, action):
        made = button(text, action, "tile")
        made.get_child().set_xalign(0)
        return made

    def slider(self, icon, action):
        row = Gtk.Box(spacing=10)
        row.pack_start(icon_image(icon, 20, "audio-card"), False, False, 0)
        scale = Gtk.Scale.new_with_range(Gtk.Orientation.HORIZONTAL, 0, 100, 1)
        scale.set_draw_value(False)
        scale.connect("value-changed", lambda *_: self.is_filling or action(int(scale.get_value())))
        row.pack_start(scale, True, True, 0)
        self.box.pack_start(row, False, False, 0)
        scale.row = row
        return scale

    def opening(self):
        self.refresh()

    def refresh(self):
        def read():
            volume = re.search(r"([\d.]+)", ask(["wpctl", "get-volume", "@DEFAULT_AUDIO_SINK@"]))
            light = ask(["brightnessctl", "-m", "-c", "backlight"]).split(",")
            return {
                "wifi": ask(["nmcli", "radio", "wifi"]) == "enabled",
                "networks": ask(["nmcli", "-t", "-f", "IN-USE,SIGNAL,SECURITY,SSID", "device", "wifi", "list", "--rescan", "no"]).splitlines(),
                "bluetooth": "Powered: yes" in ask(["bluetoothctl", "show"]),
                "volume": float(volume.group(1)) * 100 if volume else None,
                "light": int(light[3].rstrip("%")) if len(light) > 3 else None,
                "saver": ask(["powerprofilesctl", "get"]) == "power-saver",
            }

        in_background(read, self.fill)

    def fill(self, state):
        if isinstance(state, Exception):
            return
        self.is_filling = True
        for tile, is_on in ((self.wifi, state["wifi"]), (self.bluetooth, state["bluetooth"]), (self.saver, state["saver"]), (self.night, self.is_night)):
            (tile.get_style_context().add_class if is_on else tile.get_style_context().remove_class)("on")
        for scale, value in ((self.volume, state["volume"]), (self.brightness, state["light"])):
            scale.row.set_visible(value is not None)
            scale.set_value(value or 0)
        for child in self.list.get_children():
            child.destroy()
        seen = set()
        for line in state["networks"]:
            in_use, signal, security, name = (line.split(":", 3) + [""] * 4)[:4]
            name = name.replace("\\:", ":")
            if not name or name in seen:
                continue
            seen.add(name)
            text = f"{name}   {signal}%" + ("   connected" if in_use == "*" else "")
            self.list.pack_start(button(text, lambda name=name, lock=security: self.join(name, lock), "row"), False, False, 0)
        self.list_title.set_text("Wi-Fi networks" if seen else "")
        self.list.pack_start(button("Network settings...", lambda: launch("nm-connection-editor"), "row"), False, False, 0)
        self.list.pack_start(button("Bluetooth devices...", lambda: launch("blueman-manager"), "row"), False, False, 0)
        self.list.pack_start(button("Sound settings...", lambda: launch("pavucontrol"), "row"), False, False, 0)
        for row in self.list.get_children():
            if isinstance(row, Gtk.Button):
                row.get_child().set_xalign(0)
        self.list.show_all()
        self.is_filling = False

    def join(self, name, lock):
        self.close_popup()
        known = name in ask(["nmcli", "-t", "-f", "NAME", "connection", "show"]).splitlines()
        command = ["nmcli", "device", "wifi", "connect", name]
        if lock and not known:
            password = self.ask_password(name)
            if not password:
                return
            command += ["password", password]

        def done(answer):
            if "successfully" not in str(answer):
                message(f"Could not connect to {name}", "Look whether the password is right, and try again.")

        in_background(lambda: ask(command, 60), done)

    def ask_password(self, name):
        dialog = Gtk.Dialog(title="Connect to " + name, modal=True, window_position=Gtk.WindowPosition.CENTER)
        entry = Gtk.Entry(visibility=False, placeholder_text="Password", width_chars=36, activates_default=True, margin=16)
        dialog.get_content_area().add(entry)
        dialog.add_button("Cancel", Gtk.ResponseType.CANCEL)
        styled(dialog.add_button("Connect", Gtk.ResponseType.OK), "accent")
        dialog.set_default_response(Gtk.ResponseType.OK)
        dialog.show_all()
        answer = dialog.run() == Gtk.ResponseType.OK and entry.get_text()
        dialog.destroy()
        return answer

    def switch(self, command):
        in_background(lambda: ask(command, 10), lambda _: self.refresh())

    def switch_wifi(self):
        self.switch(["nmcli", "radio", "wifi", "off" if self.wifi.get_style_context().has_class("on") else "on"])

    def switch_bluetooth(self):
        self.switch(["bluetoothctl", "power", "off" if self.bluetooth.get_style_context().has_class("on") else "on"])

    def switch_saver(self):
        self.switch(["powerprofilesctl", "set", "balanced" if self.saver.get_style_context().has_class("on") else "power-saver"])

    def switch_night(self):
        self.is_night = not self.is_night
        self.switch(["redshift", "-P", "-O", "3800"] if self.is_night else ["redshift", "-x"])


class Task:
    """A button on the taskbar: an app, and all its windows."""

    def __init__(self, key, app):
        self.key = key
        self.app = app
        self.windows = []
        self.image = Gtk.Box()
        self.button = styled(Gtk.Button(), "task")
        box = Gtk.Box(orientation=Gtk.Orientation.VERTICAL, spacing=4)
        box.pack_start(self.image, True, True, 0)
        box.pack_start(styled(Gtk.Box(), "mark"), False, False, 0)
        self.button.add(box)
        self.button.connect("clicked", lambda *_: self.clicked())
        self.button.connect("button-press-event", lambda _, event: self.pressed(event))
        self.has_image = False

    def update(self, focused):
        style = self.button.get_style_context()
        for name, is_on in (("open", bool(self.windows)), ("focused", focused in self.windows)):
            (style.add_class if is_on else style.remove_class)(name)
        names = [window.get_name() for window in self.windows]
        self.button.set_tooltip_text("\n".join(names) or self.app.get_display_name())
        if not self.has_image:
            self.has_image = True
            picture = icon_image(self.app.get_icon(), ICON_SIZE) if self.app else Gtk.Image.new_from_pixbuf(
                self.windows[0].get_icon().scale_simple(ICON_SIZE, ICON_SIZE, 2))
            self.image.set_center_widget(picture)
            self.image.show_all()

    def clicked(self):
        now = Gtk.get_current_event_time()
        if not self.windows:
            open_app(self.app)
        elif len(self.windows) == 1:
            window = self.windows[0]
            window.minimize() if window.is_active() else window.activate(now)
        else:
            menu([(window.get_name()[:70], lambda window=window: window.activate(Gtk.get_current_event_time())) for window in self.windows])

    def pressed(self, event):
        if event.button == 2 and self.app:
            open_app(self.app)
        if event.button != 3:
            return False
        name = self.app.get_id() if self.app else None
        items = [("New window", lambda: open_app(self.app))] if self.app else []
        if name:
            is_pinned = name in get_list("pinned", PINNED)
            items.append(("Unpin from taskbar" if is_pinned else "Pin to taskbar", lambda: bar.pin(name, not is_pinned)))
        if self.windows:
            items.append(("Close", lambda: [window.close(Gtk.get_current_event_time()) for window in self.windows]))
        menu(items)
        return True


class Taskbar(Gtk.Window):
    def __init__(self):
        super().__init__(title="sanCore taskbar")
        self.set_type_hint(Gdk.WindowTypeHint.DOCK)
        self.set_decorated(False)
        self.set_resizable(False)
        self.stick()
        self.set_keep_above(True)
        styled(self, "taskbar")
        self.start_menu = StartMenu()
        self.quick = QuickSettings()
        self.tasks = {}
        self.apps_by_class = {}

        row = Gtk.Box()
        row.pack_start(button("sanCore", self.start_menu.toggle, "start"), False, False, 0)
        self.task_row = Gtk.Box()
        row.pack_start(self.task_row, True, True, 0)
        self.state = Gtk.Box(spacing=8)
        quick = Gtk.Button()
        quick.add(self.state)
        quick.connect("clicked", lambda *_: self.quick.toggle())
        row.pack_start(quick, False, False, 0)
        row.pack_start(self.make_clock(), False, False, 0)
        edge = styled(Gtk.Button(tooltip_text="Show the desktop"), "edge")
        edge.connect("clicked", lambda *_: self.screen.toggle_showing_desktop(not self.screen.get_showing_desktop()))
        row.pack_start(edge, False, False, 0)
        events = Gtk.EventBox()
        events.add(row)
        events.connect("button-press-event", lambda _, event: event.button == 3 and bool(self.own_menu()))
        self.add(events)

        Wnck.set_client_type(Wnck.ClientType.PAGER)
        self.screen = Wnck.Screen.get_default()
        self.screen.force_update()
        for signal in ("window-opened", "window-closed", "active-window-changed"):
            self.screen.connect(signal, lambda *_: self.update_tasks())
        self.screen.connect("window-opened", lambda _, window: window.connect("name-changed", lambda *_: self.update_tasks()))
        self.screen.connect("showing-desktop-changed", lambda *_: None)
        self.get_screen().connect("monitors-changed", lambda *_: self.fit())
        self.get_screen().connect("size-changed", lambda *_: self.fit())
        self.show_all()
        self.fit()
        self.update_tasks()
        self.tick()
        self.update_state()
        GLib.timeout_add_seconds(1, self.tick)
        GLib.timeout_add_seconds(5, self.update_state)
        # The Windows key and Ctrl+Shift+Esc come in through a signal of the window manager
        GLib.unix_signal_add(GLib.PRIORITY_DEFAULT, 10, self.key_pressed)

    def key_pressed(self):
        self.start_menu.toggle()
        return True

    def fit(self):
        area = first_screen()
        self.set_size_request(area.width, HEIGHT)
        self.resize(area.width, HEIGHT)
        self.move(area.x, area.y + area.height - HEIGHT)
        total = self.get_screen().get_height()
        space = total - (area.y + area.height) + HEIGHT
        number = str(self.get_window().get_xid())
        places = f"0, 0, 0, {space}, 0, 0, 0, 0, 0, 0, {area.x}, {area.x + area.width - 1}"
        ask(["xprop", "-id", number, "-f", "_NET_WM_STRUT_PARTIAL", "32c", "-set", "_NET_WM_STRUT_PARTIAL", places])

    def make_clock(self):
        box = Gtk.Box(orientation=Gtk.Orientation.VERTICAL, valign=Gtk.Align.CENTER)
        self.time = label("")
        self.date = label("", "date")
        for line in (self.time, self.date):
            line.set_xalign(1)
            box.pack_start(line, False, False, 0)
        made = styled(Gtk.Button(), "clock")
        made.add(box)
        self.calendar = Popup(300, 0, True)
        self.calendar.add(Gtk.Calendar(margin=12))
        made.connect("clicked", lambda *_: self.calendar.toggle())
        return made

    def tick(self):
        self.time.set_text(time.strftime("%H:%M"))
        self.date.set_text(time.strftime("%d-%m-%Y"))
        return True

    def update_state(self):
        def read():
            online = ask(["nmcli", "-t", "-f", "TYPE,STATE", "device"])
            kind = "network-wireless" if "wifi:connected" in online else "nm-device-wired" if "ethernet:connected" in online else "network-offline"
            volume = ask(["wpctl", "get-volume", "@DEFAULT_AUDIO_SINK@"])
            icons = [kind]
            if "Powered: yes" in ask(["bluetoothctl", "show"]):
                icons.append("bluetooth-active")
            icons.append("audio-volume-muted" if not volume or "MUTED" in volume else "audio-volume-high")
            battery = psutil.sensors_battery()
            return icons, battery and f"{battery.percent:.0f}%{' +' if battery.power_plugged else ''}"

        def show(result):
            if isinstance(result, Exception) or result == getattr(self, "shown_state", None):
                return
            self.shown_state = result
            for child in self.state.get_children():
                child.destroy()
            for icon in result[0]:
                self.state.pack_start(icon_image(icon + "-symbolic", 18, icon), False, False, 0)
            if result[1]:
                self.state.pack_start(label(result[1]), False, False, 0)
            self.state.show_all()

        in_background(read, show)
        return True

    def app_of(self, window):
        """Which app a window belongs to, by the name that the window gives."""
        names = [name.lower() for name in (window.get_class_instance_name(), window.get_class_group_name()) if name]
        key = names[0] if names else str(window.get_xid())
        if key not in self.apps_by_class:
            found = None
            for app in all_apps():
                own = {(app.get_startup_wm_class() or "").lower(), app.get_id().lower().removesuffix(".desktop"),
                       app.get_id().lower().removesuffix(".desktop").split(".")[-1], (app.get_executable() or "").split("/")[-1].lower()}
                if own & set(names):
                    found = app
                    break
            self.apps_by_class[key] = found
        return key, self.apps_by_class[key]

    def update_tasks(self):
        pinned = [(name, find_app(name)) for name in get_list("pinned", PINNED)]
        wanted = {name: app for name, app in pinned if app}
        windows = {}
        for window in self.screen.get_windows():
            if window.is_skip_tasklist() or window.get_class_instance_name() in OWN_WINDOWS:
                continue
            key, app = self.app_of(window)
            key = app.get_id() if app else key
            wanted.setdefault(key, app)
            windows.setdefault(key, []).append(window)
        for key in [key for key in self.tasks if key not in wanted]:
            self.tasks.pop(key).button.destroy()
        for place, (key, app) in enumerate(wanted.items()):
            if key not in self.tasks:
                self.tasks[key] = Task(key, app)
                self.task_row.pack_start(self.tasks[key].button, False, False, 0)
                self.tasks[key].button.show_all()
            task = self.tasks[key]
            self.task_row.reorder_child(task.button, place)
            task.windows = windows.get(key, [])
            task.update(self.screen.get_active_window())

    def pin(self, name, is_pinned):
        pinned = [other for other in get_list("pinned", PINNED) if other != name]
        set_list("pinned", pinned + [name] if is_pinned else pinned)
        self.update_tasks()

    def own_menu(self):
        return menu([("Task Manager", lambda: launch_part("taskmanager")), ("Settings", lambda: launch("xfce4-settings-manager")), None,
              change_item("taskbar"), ("Change the look...", lambda: launch_part("live", "style.css"))])
        return True


start_part("taskbar")
bar = Taskbar()
run_part()
