# Copyright 2025 sanCore, SanForge Studio
# Created By: Sander Kerkhoff
"""Emergency: what helps when the power or the internet is gone. Nothing here needs the internet, except downloading."""
import json
import os
import secrets
import shutil
import socket
import string
import time
from pathlib import Path

import psutil

from common import AppWindow, GLib, Gtk, ask, button, confirm, in_background, label, launch, message, run_part, start_part, styled

CHAT_PORT = 47777
MORSE = {"s": "...", "o": "---"}
UNIT_MS = 200
NOTES = Path.home() / "Documents" / "Emergency information.txt"
NOTES_START = """Emergency information
=====================
Name:
Blood type:
Allergies and medicines:
Who to call:
Doctor:
Where we meet when we cannot reach each other:
"""
HOTSPOT = "sanCore emergency"


class Light(Gtk.Window):
    """The whole screen as a lamp. It can also blink SOS."""

    def __init__(self, is_sos):
        super().__init__(title="Light")
        self.fullscreen()
        self.is_on = True
        self.set_app_paintable(True)
        self.connect("draw", self.paint)
        self.connect("key-press-event", lambda *_: self.destroy())
        self.connect("button-press-event", lambda *_: self.destroy())
        self.add_events(256)
        self.is_open = True
        self.connect("destroy", lambda *_: setattr(self, "is_open", False))
        self.brightness = ask(["brightnessctl", "get"])
        ask(["brightnessctl", "set", "100%"])
        self.connect("destroy", lambda *_: self.brightness and ask(["brightnessctl", "set", self.brightness]))
        self.show_all()
        if is_sos:
            self.steps = []
            self.blink()

    def paint(self, _, canvas):
        canvas.set_source_rgb(*((1, 1, 1) if self.is_on else (0, 0, 0)))
        canvas.paint()
        return True

    def blink(self):
        if not self.is_open:
            return False
        if not self.steps:
            for letter in "sos":
                for sign in MORSE[letter]:
                    self.steps += [(True, 1 if sign == "." else 3), (False, 1)]
                self.steps.append((False, 2))
            self.steps.append((False, 4))
        self.is_on, length = self.steps.pop(0)
        self.queue_draw()
        GLib.timeout_add(length * UNIT_MS, self.blink)
        return False


class Chat(Gtk.Box):
    """Messages between sanCore PCs on the same network or hotspot, without the internet or a server."""

    def __init__(self):
        super().__init__(orientation=Gtk.Orientation.VERTICAL, spacing=8, margin=16)
        self.pack_start(label("Messages without internet", "title"), False, False, 0)
        self.pack_start(label("Everyone with sanCore on the same network or hotspot can read these. They are not secret.", "muted", wrap=True), False, False, 0)
        self.text = Gtk.TextView(editable=False, wrap_mode=Gtk.WrapMode.WORD, cursor_visible=False)
        scroll = Gtk.ScrolledWindow()
        scroll.add(self.text)
        self.pack_start(scroll, True, True, 0)
        row = Gtk.Box(spacing=8)
        self.name = Gtk.Entry(text=GLib.get_user_name(), width_chars=12)
        self.field = Gtk.Entry(placeholder_text="Message")
        self.field.connect("activate", lambda *_: self.send())
        row.pack_start(self.name, False, False, 0)
        row.pack_start(self.field, True, True, 0)
        row.pack_start(button("Send", self.send, "accent"), False, False, 0)
        self.pack_start(row, False, False, 0)
        self.socket = socket.socket(socket.AF_INET, socket.SOCK_DGRAM)
        self.socket.setsockopt(socket.SOL_SOCKET, socket.SO_REUSEADDR, 1)
        self.socket.setsockopt(socket.SOL_SOCKET, socket.SO_BROADCAST, 1)
        self.socket.bind(("", CHAT_PORT))
        self.socket.setblocking(False)
        self.seen = set()
        GLib.io_add_watch(self.socket.fileno(), GLib.IO_IN, lambda *_: self.receive())

    def addresses(self):
        """Where everyone on each network hears it."""
        return {address.broadcast for name, all_of_it in psutil.net_if_addrs().items() for address in all_of_it
                if address.family == socket.AF_INET and address.broadcast and name != "lo"} or {"127.0.0.1"}

    def send(self):
        text = self.field.get_text().strip()
        if not text:
            return
        self.field.set_text("")
        packet = json.dumps({"id": secrets.token_hex(8), "from": self.name.get_text()[:30], "text": text[:1000]}).encode()
        for address in self.addresses():
            try:
                self.socket.sendto(packet, (address, CHAT_PORT))
            except OSError as error:
                self.add_line(f"({error})")

    def receive(self):
        try:
            packet = json.loads(self.socket.recv(8192))
            number, name, text = str(packet["id"]), str(packet["from"])[:30], str(packet["text"])[:1000]
        except (OSError, ValueError, KeyError, TypeError):
            return True
        if number not in self.seen:
            self.seen.add(number)
            self.add_line(f"{time.strftime('%H:%M')}  {name}: {text}")
        return True

    def add_line(self, text):
        buffer = self.text.get_buffer()
        buffer.insert(buffer.get_end_iter(), text + "\n")
        self.text.scroll_mark_onscreen(buffer.create_mark(None, buffer.get_end_iter(), False))


class Emergency(AppWindow):
    def __init__(self):
        super().__init__("Emergency", "sancore-emergency", 940, 660)
        stack = Gtk.Stack()
        stack.add_titled(self.tools(), "tools", "Tools")
        stack.add_titled(Chat(), "chat", "Messages")
        row = Gtk.Box()
        row.pack_start(styled(Gtk.StackSidebar(stack=stack), "side"), False, False, 0)
        row.pack_start(stack, True, True, 0)
        self.add(row)
        self.show_all()

    def tools(self):
        box = Gtk.Box(orientation=Gtk.Orientation.VERTICAL, spacing=12, margin=18)
        box.pack_start(label("In danger? Call 112 first.", "title"), False, False, 0)
        battery = psutil.sensors_battery()
        if battery:
            left = "" if battery.power_plugged or battery.secsleft < 0 else f", about {battery.secsleft // 3600} h {battery.secsleft % 3600 // 60} min left"
            box.pack_start(label(f"Battery: {battery.percent:.0f}%{left}", "heading"), False, False, 0)
        self.status = label("", "warning", wrap=True)
        self.status.set_max_width_chars(90)
        self.status.set_selectable(True)
        box.pack_start(self.status, False, False, 0)
        grid = Gtk.FlowBox(max_children_per_line=3, min_children_per_line=2, selection_mode=Gtk.SelectionMode.NONE, homogeneous=True, column_spacing=10, row_spacing=10)
        for title, text, action in (
            ("Last longer", "Uses as little battery as possible", self.save_power),
            ("Lamp", "Makes the whole screen white", lambda: Light(False)),
            ("SOS light", "Blinks SOS with the screen", lambda: Light(True)),
            ("Hotspot", "A Wi-Fi network of your own, for messages without internet", self.hotspot),
            ("My emergency information", "Blood type, medicines, who to call", self.notes),
            ("Offline library", "Wikipedia and medical books without internet, once downloaded", lambda: self.tool("kiwix-desktop", "kiwix")),
            ("Radio", "Listen to radio with a USB receiver (RTL-SDR)", lambda: self.tool("gqrx", "gqrx-sdr")),
            ("Keep my files on this stick", "sanCore then remembers everything you save, install and change", self.keep),
            ("Get lost files back", "Finds deleted photos and files on a disk", lambda: self.terminal_tool("sudo photorec")),
            ("Repair a disk", "Finds lost partitions, makes a disk start again", lambda: self.terminal_tool("sudo testdisk")),
            ("Check the disks", "How healthy they are, and a full copy", lambda: self.tool("gnome-disks", "gnome-disk-utility")),
        ):
            made = Gtk.Button()
            inside = Gtk.Box(orientation=Gtk.Orientation.VERTICAL, spacing=4)
            inside.pack_start(label(title, "heading"), False, False, 0)
            words = label(text, "muted", wrap=True)
            words.set_max_width_chars(24)
            inside.pack_start(words, False, False, 0)
            made.add(inside)
            made.connect("clicked", lambda *_, action=action: action())
            grid.add(styled(made, "big"))
        box.pack_start(grid, False, False, 0)
        scroll = Gtk.ScrolledWindow(hscrollbar_policy=Gtk.PolicyType.NEVER)
        scroll.add(box)
        return scroll

    def tool(self, command, package):
        if shutil.which(command):
            launch(command)
        else:
            message("This tool is not installed", f"Install the package {package} while you have internet.", self)

    def terminal_tool(self, command):
        launch(["sancore-run", command])

    def keep(self):
        if not confirm("Remember everything on this USB stick?", "The empty space on the stick you started sanCore from becomes the place for your files. What is on it stays.", "Yes", self):
            return
        self.status.set_text("Making the space ready...")
        in_background(lambda: ask(["pkexec", "/usr/lib/sancore/keep"], 300), lambda text: self.status.set_text(text if isinstance(text, str) and text else "That did not work."))

    def save_power(self):
        def work():
            ask(["powerprofilesctl", "set", "power-saver"])
            ask(["brightnessctl", "set", "25%"])
            ask(["bluetoothctl", "power", "off"])

        in_background(work, lambda _: self.status.set_text("The screen is darker, Bluetooth is off and the processor is slower. Wi-Fi is still on: turn it off next to the clock if you do not need it."))

    def hotspot(self):
        password = "".join(secrets.choice(string.ascii_lowercase + string.digits) for _ in range(10))
        self.status.set_text("Starting the hotspot...")

        def done(text):
            if isinstance(text, str) and "successfully" in text:
                self.status.set_text(f"Hotspot is on.  Name: {HOTSPOT}   Password: {password}\nOther PCs with sanCore can join it and open Messages.")
            else:
                self.status.set_text("The hotspot could not start. The PC needs Wi-Fi that can do this.")

        in_background(lambda: ask(["nmcli", "device", "wifi", "hotspot", "ssid", HOTSPOT, "password", password], 30), done)

    def notes(self):
        if not NOTES.exists():
            NOTES.parent.mkdir(exist_ok=True)
            NOTES.write_text(NOTES_START)
            os.chmod(NOTES, 0o600)
        launch(["mousepad", str(NOTES)])


start_part("emergency")
Emergency()
run_part()
