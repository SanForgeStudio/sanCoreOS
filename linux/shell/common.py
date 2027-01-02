# Copyright 2025 sanCore, SanForge Studio
# Created By: Sander Kerkhoff
"""What all parts of the desktop share. A change here starts the desktop and the taskbar again."""
import os
import shlex
import subprocess
import sys
import threading
from pathlib import Path

import gi

gi.require_version("Gtk", "3.0")
gi.require_version("Gdk", "3.0")
from gi.repository import Gdk, Gio, GLib, Gtk  # noqa: E402

HERE = Path(__file__).resolve().parent
RUNTIME = Path(os.environ.get("XDG_RUNTIME_DIR", "/tmp")) / "sancore"
SETTINGS = Path.home() / ".config" / "sancore" / "settings.ini"

# The red gradient of sanCore, from top to bottom. Change these to give everything another color.
WALLPAPER_TOP = "#0e0d12"
WALLPAPER_BOTTOM = "#5c0f18"
ACCENT = "#c8242c"


def start_part(name):
    """Call this first in every part: it gives the part its name and its look."""
    GLib.set_prgname("sancore-" + name)
    GLib.set_application_name("sanCore")
    Gtk.Settings.get_default().set_property("gtk-theme-name", "Adwaita")
    Gtk.Settings.get_default().set_property("gtk-application-prefer-dark-theme", True)
    provider = Gtk.CssProvider()
    provider.load_from_path(str(HERE / "style.css"))
    Gtk.StyleContext.add_provider_for_screen(Gdk.Screen.get_default(), provider, Gtk.STYLE_PROVIDER_PRIORITY_USER)


def run_part():
    """Call this last: it says that the part works, and then runs it."""
    def say_ready():
        if os.environ.get("SANCORE_READY"):
            Path(os.environ["SANCORE_READY"]).touch()
        return False

    GLib.idle_add(say_ready, priority=GLib.PRIORITY_LOW)
    GLib.unix_signal_add(GLib.PRIORITY_DEFAULT, 15, Gtk.main_quit)
    Gtk.main()


def launch(command):
    """Starts a program that goes on when this part stops."""
    environment = {key: value for key, value in os.environ.items() if key != "SANCORE_READY"}
    subprocess.Popen(command if isinstance(command, list) else shlex.split(command), start_new_session=True, env=environment,
                     stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL, cwd=Path.home())


def launch_part(name, *arguments):
    """Opens one of the apps in this folder, such as 'taskmanager'."""
    launch([sys.executable, str(HERE / (name + ".py")), *arguments])


def ask(command, timeout=5):
    """What a command prints, or "" when it fails or is not there."""
    try:
        return subprocess.run(command, capture_output=True, text=True, timeout=timeout).stdout.strip()
    except (OSError, subprocess.TimeoutExpired):
        return ""


def in_background(work, done=None):
    """Runs slow work without freezing the window. 'done' gets the result, and may change the window."""
    def go():
        try:
            result = work()
        except Exception as error:  # the window should hear about every problem
            result = error
        if done:
            GLib.idle_add(lambda: done(result) and False)

    threading.Thread(target=go, daemon=True).start()


def settings():
    file = GLib.KeyFile()
    try:
        file.load_from_file(str(SETTINGS), GLib.KeyFileFlags.NONE)
    except GLib.Error:
        pass
    return file


def get_list(key, usual):
    try:
        return list(settings().get_string_list("desktop", key))
    except GLib.Error:
        return list(usual)


def set_list(key, values):
    file = settings()
    file.set_string_list("desktop", key, values)
    SETTINGS.parent.mkdir(parents=True, exist_ok=True)
    file.save_to_file(str(SETTINGS))


# Apps that do the same as an app of sanCore
DOUBLE = ("thunar.desktop", "xfce4-file-manager.desktop", "xfce4-terminal.desktop", "xfce4-terminal-emulator.desktop",
          "xfce4-web-browser.desktop", "xfce4-mail-reader.desktop", "calamares-install-debian.desktop")


def all_apps():
    apps = [app for app in Gio.AppInfo.get_all() if app.should_show() and app.get_id() not in DOUBLE]
    return sorted(apps, key=lambda app: app.get_display_name().lower())


def find_app(name):
    try:
        return Gio.DesktopAppInfo.new(name)
    except TypeError:
        return None


def open_app(app):
    context = Gdk.Display.get_default().get_app_launch_context()
    try:
        app.launch([], context)
    except GLib.Error as error:
        message("This app could not start", str(error.message))


def icon_image(icon, size, usual="application-x-executable"):
    """A picture of an exact size, from an app or from the name of an icon."""
    theme = Gtk.IconTheme.get_default()
    found = None
    if isinstance(icon, str):
        found = theme.lookup_icon(icon, size, Gtk.IconLookupFlags.FORCE_SIZE)
    elif icon is not None:
        found = theme.lookup_by_gicon(icon, size, Gtk.IconLookupFlags.FORCE_SIZE)
    found = found or theme.lookup_icon(usual, size, Gtk.IconLookupFlags.FORCE_SIZE)
    try:
        return Gtk.Image.new_from_pixbuf(found.load_icon()) if found else Gtk.Image()
    except GLib.Error:
        return Gtk.Image()


def styled(widget, *classes):
    for name in classes:
        widget.get_style_context().add_class(name)
    return widget


def label(text, *classes, wrap=False):
    made = Gtk.Label(label=text, xalign=0)
    if wrap:
        made.set_line_wrap(True)
        made.set_max_width_chars(60)
    return styled(made, *classes)


def button(text, action, *classes):
    made = Gtk.Button(label=text)
    made.connect("clicked", lambda *_: action())
    return styled(made, *classes)


def menu(items):
    """A menu at the mouse. Items are (text, action), or None for a line."""
    made = Gtk.Menu()
    for item in items:
        if item is None:
            made.append(Gtk.SeparatorMenuItem())
            continue
        entry = Gtk.MenuItem(label=item[0])
        entry.connect("activate", lambda _, action=item[1]: action())
        made.append(entry)
    made.show_all()
    event = Gtk.get_current_event()
    widget = event and Gtk.get_event_widget(event)
    if widget:
        made.attach_to_widget(widget, None)
    made.popup_at_pointer(event)
    made.connect("deactivate", lambda *_: GLib.timeout_add(500, made.destroy) and None)
    return made


def message(title, text, parent=None):
    dialog = Gtk.MessageDialog(transient_for=parent, modal=True, buttons=Gtk.ButtonsType.OK, text=title, secondary_text=text)
    dialog.run()
    dialog.destroy()


def confirm(title, text, yes, parent=None):
    dialog = Gtk.MessageDialog(transient_for=parent, modal=True, text=title, secondary_text=text)
    dialog.add_button("Cancel", Gtk.ResponseType.CANCEL)
    styled(dialog.add_button(yes, Gtk.ResponseType.OK), "accent")
    answer = dialog.run()
    dialog.destroy()
    return answer == Gtk.ResponseType.OK


def change_item(part):
    """The menu item that every part of the desktop has: change it, while it runs."""
    return ("Change this part...", lambda: launch_part("live", part + ".py"))


class AppWindow(Gtk.Window):
    """A window for the apps in this folder."""

    def __init__(self, title, icon, width, height):
        super().__init__(title=title)
        self.set_icon_name(icon)
        area = Gdk.Display.get_default().get_monitor(0).get_workarea()
        self.set_default_size(min(width, area.width - 20), min(height, area.height - 50))
        self.set_position(Gtk.WindowPosition.CENTER)
        styled(self, "sancore-app")
        self.connect("destroy", Gtk.main_quit)
