# Copyright 2025 sanCore, SanForge Studio
# Created By: Sander Kerkhoff
"""The App Store: apps from Debian, Flathub and the web. Everything in it can also be removed again."""
import re
import subprocess
import urllib.parse
from pathlib import Path

from common import AppWindow, GLib, Gtk, button, confirm, icon_image, in_background, label, message, run_part, start_part, styled

WEB_APPS = Path.home() / ".local" / "share" / "applications"
HELPER = "/usr/lib/sancore/install"

# Name, icon, how it is installed, what to install, what it is. Add a line to add an app.
#   apt      a package of Debian
#   flatpak  an app from flathub.org
#   web      a website in a window of its own. Needs the internet
#   special  a recipe in /usr/lib/sancore/install
APPS = {
    "AI": [
        ("Claude", "claude-desktop", "special", "claude", "The app of Anthropic. Needs the internet and an account"),
        ("Claude (web)", "claude", "web", "https://claude.ai", "The website in its own window, without installing"),
        ("ChatGPT", "chatgpt", "web", "https://chatgpt.com", "The website of OpenAI in its own window"),
    ],
    "Games": [
        ("Steam", "steam", "special", "steam", "Your Steam games. Windows games run through Proton, DirectX 12 included"),
        ("Heroic", "com.heroicgameslauncher.hgl", "flatpak", "com.heroicgameslauncher.hgl", "Games of Epic, GOG and Amazon"),
        ("Lutris", "lutris", "flatpak", "net.lutris.Lutris", "Other games and older Windows programs"),
        ("MangoHud", "utilities-system-monitor", "apt", "mangohud", "Frames per second in the corner of a game"),
    ],
    "Make things": [
        ("Blender", "blender", "apt", "blender", "3D models, animation and film"),
        ("Godot", "godot", "flatpak", "org.godotengine.Godot", "Make your own games"),
        ("VSCodium", "vscodium", "flatpak", "com.vscodium.codium", "Write programs. VS Code without the Microsoft parts"),
        ("GIMP", "gimp", "apt", "gimp", "Change photos and draw"),
        ("Krita", "krita", "apt", "krita", "Paint"),
        ("Inkscape", "inkscape", "apt", "inkscape", "Logos and drawings that stay sharp"),
        ("Audacity", "audacity", "apt", "audacity", "Record and cut sound"),
        ("OBS Studio", "obs", "apt", "obs-studio", "Record or stream your screen"),
        ("Kdenlive", "kdenlive", "apt", "kdenlive", "Cut video"),
    ],
    "Program": [
        ("Python tools", "python", "apt", "python3-pip python3-venv idle", "Extra packages, and a simple editor to learn with"),
        ("Lua tools", "text-x-lua", "apt", "lua5.4 luajit luarocks", "Lua, the fast LuaJIT, and packages for them"),
        ("C and C++", "text-x-c++src", "apt", "build-essential cmake gdb", "Compilers and a debugger"),
        ("Vulkan development", "applications-graphics", "apt", "libvulkan-dev glslang-tools vulkan-tools vulkan-validationlayers", "Write your own 3D graphics"),
        ("Rust", "text-rust", "apt", "rustc cargo", "The language Rust"),
        ("Node.js", "text-x-javascript", "apt", "nodejs npm", "JavaScript outside the browser"),
    ],
    "Every day": [
        ("Firefox", "firefox-esr", "apt", "firefox-esr", "Another browser"),
        ("LibreOffice", "libreoffice-startcenter", "apt", "libreoffice libreoffice-gtk3", "Letters, spreadsheets, presentations"),
        ("Thunderbird", "thunderbird", "apt", "thunderbird", "E-mail and calendar"),
        ("VLC", "vlc", "apt", "vlc", "Plays every film and song"),
        ("KeePassXC", "keepassxc", "apt", "keepassxc", "Keeps your passwords, on this PC only"),
        ("Discord", "discord", "flatpak", "com.discordapp.Discord", "Talk with friends"),
        ("Signal", "signal-desktop", "flatpak", "org.signal.Signal", "Private messages"),
    ],
    "Emergency": [
        ("Offline library", "kiwix-desktop", "apt", "kiwix", "Wikipedia and medical books without the internet"),
        ("Radio", "gqrx", "apt", "gqrx-sdr", "Listen to radio with a USB receiver (RTL-SDR)"),
        ("Maps without internet", "organicmaps", "flatpak", "app.organicmaps.desktop", "Download your country once, and find your way"),
        ("Messages without internet", "briar", "flatpak", "org.briarproject.Briar", "Secret messages over Wi-Fi or Bluetooth nearby"),
    ],
    "Security": [
        ("Wireshark", "wireshark", "apt", "wireshark", "See what goes over your network"),
        ("Nmap", "network-workgroup", "apt", "nmap", "Find devices and open ports. Only on your own network, or with permission"),
        ("ClamAV", "security-high", "apt", "clamav clamtk", "Looks for viruses, also Windows ones"),
    ],
    "Drivers": [
        ("NVIDIA driver", "nvidia", "special", "nvidia", "The driver of NVIDIA itself, which games need. AMD and Intel work already. Only on an installed sanCore, and restart after it"),
        ("Printers", "printer", "apt", "cups system-config-printer printer-driver-all", "Use a printer"),
    ],
}


def run(*command):
    return subprocess.run(command, capture_output=True, text=True)


def what_is_installed():
    """Everything at once, because asking per app is slow."""
    packages = run("dpkg-query", "-W", "-f", "${db:Status-Status} ${Package}\n").stdout.splitlines()
    found = {line.split(" ", 1)[1] for line in packages if line.startswith("installed ")}
    try:
        found |= set(run("flatpak", "list", "--user", "--columns=application").stdout.split())
    except OSError:
        pass
    return found | {file.name for file in WEB_APPS.glob("sancore-web-*.desktop")}


def web_file(address):
    return "sancore-web-" + re.sub(r"[^a-z0-9]+", "-", urllib.parse.urlsplit(address).netloc.lower()) + ".desktop"


def is_installed(kind, what, installed):
    if kind == "web":
        return web_file(what) in installed
    if kind == "special":
        return {"steam": "steam-installer", "claude": "claude-desktop", "nvidia": "nvidia-driver"}[what] in installed
    return set(what.split()) <= installed


class Store(AppWindow):
    def __init__(self):
        super().__init__("App Store", "sancore-store", 1000, 700)
        self.installed = set()
        self.is_busy = False
        self.search = Gtk.SearchEntry(placeholder_text="Search")
        self.search.connect("search-changed", lambda *_: self.fill())
        bar = Gtk.Box(spacing=8, margin=12)
        bar.pack_start(label("App Store", "title"), True, True, 0)
        bar.pack_end(button("Update everything", lambda: self.work("Updating", [["pkexec", HELPER, "update"], ["flatpak", "update", "--user", "-y", "--noninteractive"]])), False, False, 0)
        bar.pack_end(button("Make an app of a website...", self.add_website), False, False, 0)
        bar.pack_end(self.search, False, False, 0)
        self.groups = styled(Gtk.ListBox(), "side")
        self.groups.set_size_request(170, -1)
        for name in ("All", *APPS):
            row = Gtk.ListBoxRow()
            words = label(name)
            words.set_property("margin", 10)
            row.add(words)
            row.group = name
            self.groups.add(row)
        self.groups.connect("row-selected", lambda *_: self.fill())
        self.list = Gtk.Box(orientation=Gtk.Orientation.VERTICAL, spacing=8, margin=14)
        scroll = Gtk.ScrolledWindow(hscrollbar_policy=Gtk.PolicyType.NEVER)
        scroll.add(self.list)
        self.status = label("", "muted")
        self.status.set_ellipsize(3)
        self.status.set_property("margin", 10)
        self.spinner = Gtk.Spinner()
        bottom = Gtk.Box()
        bottom.pack_start(self.status, True, True, 0)
        bottom.pack_end(self.spinner, False, False, 12)
        middle = Gtk.Box()
        middle.pack_start(self.groups, False, False, 0)
        middle.pack_start(scroll, True, True, 0)
        box = Gtk.Box(orientation=Gtk.Orientation.VERTICAL)
        box.pack_start(bar, False, False, 0)
        box.pack_start(middle, True, True, 0)
        box.pack_start(bottom, False, False, 0)
        self.add(box)
        self.groups.select_row(self.groups.get_row_at_index(0))
        self.show_all()
        self.look_again()

    def look_again(self):
        def done(found):
            self.installed = found if isinstance(found, set) else set()
            self.fill()

        in_background(what_is_installed, done)

    def fill(self):
        for child in self.list.get_children():
            child.destroy()
        row = self.groups.get_selected_row()
        group, wanted = row.group if row else "All", self.search.get_text().lower()
        for name, apps in APPS.items():
            shown = [app for app in apps if group in ("All", name) and wanted in (app[0] + app[4]).lower()]
            if shown:
                self.list.pack_start(label(name, "heading"), False, False, 4)
            for app in shown:
                self.list.pack_start(self.card(*app), False, False, 0)
        self.list.show_all()

    def card(self, name, icon, kind, what, text):
        box = styled(Gtk.Box(spacing=14), "card")
        box.pack_start(icon_image(icon, 40, "web-browser"), False, False, 0)
        words = Gtk.Box(orientation=Gtk.Orientation.VERTICAL)
        words.pack_start(label(name, "heading"), False, False, 0)
        words.pack_start(label(text, "muted", wrap=True), False, False, 0)
        box.pack_start(words, True, True, 0)
        if is_installed(kind, what, self.installed):
            made = button("Remove", lambda: self.remove(name, kind, what))
        else:
            made = button("Install", lambda: self.install(name, icon, kind, what), "accent")
        made.set_valign(Gtk.Align.CENTER)
        made.set_sensitive(not self.is_busy)
        box.pack_end(made, False, False, 0)
        return box

    def install(self, name, icon, kind, what):
        if kind == "web":
            self.make_web_app(name, icon, what)
        elif kind == "flatpak":
            self.work("Installing " + name, [["flatpak", "remote-add", "--user", "--if-not-exists", "flathub", "https://dl.flathub.org/repo/flathub.flatpakrepo"],
                                             ["flatpak", "install", "--user", "-y", "--noninteractive", "flathub", what]])
        else:
            self.work("Installing " + name, [["pkexec", HELPER, *(["apt", *what.split()] if kind == "apt" else [what])]])

    def remove(self, name, kind, what):
        if not confirm(f"Remove {name}?", "Your own files stay.", "Remove", self):
            return
        if kind == "web":
            (WEB_APPS / web_file(what)).unlink()
            self.look_again()
        elif kind == "flatpak":
            self.work("Removing " + name, [["flatpak", "uninstall", "--user", "-y", "--noninteractive", what]])
        else:
            self.work("Removing " + name, [["pkexec", HELPER, "remove", *what.split()]])

    def work(self, title, commands):
        """Runs the commands one after another, and shows what they say."""
        if self.is_busy:
            return
        self.is_busy = True
        self.fill()
        self.spinner.start()
        self.status.set_text(title + "...")

        def go():
            lines = []
            for command in commands:
                process = subprocess.Popen(command, stdout=subprocess.PIPE, stderr=subprocess.STDOUT, text=True, errors="replace")
                for line in process.stdout:
                    if line.strip():
                        lines.append(line.strip())
                        GLib.idle_add(self.status.set_text, f"{title}: {line.strip()}")
                if process.wait() != 0:
                    raise RuntimeError("\n".join(lines[-6:]) or "it was stopped")

        def done(error):
            self.is_busy = False
            self.spinner.stop()
            self.status.set_text("" if error else title + ": done")
            self.look_again()
            if error:
                message(title + " did not work", str(error), self)

        in_background(go, done)

    def make_web_app(self, name, icon, address):
        WEB_APPS.mkdir(parents=True, exist_ok=True)
        host = urllib.parse.urlsplit(address).netloc
        file = GLib.KeyFile()
        for key, value in {"Type": "Application", "Name": name, "Icon": icon if Gtk.IconTheme.get_default().has_icon(icon) else "web-browser",
                           "Exec": f"chromium --app={address.replace('%', '%%')}", "Categories": "Network;", "StartupWMClass": host}.items():
            file.set_string("Desktop Entry", key, value)
        file.save_to_file(str(WEB_APPS / web_file(address)))
        self.status.set_text(f"{name} is in the start menu")
        self.look_again()

    def add_website(self):
        dialog = Gtk.Dialog(title="Make an app of a website", transient_for=self, modal=True)
        area = dialog.get_content_area()
        area.set_spacing(8)
        area.set_border_width(14)
        name, address = Gtk.Entry(placeholder_text="Name", width_chars=40), Gtk.Entry(placeholder_text="https://")
        area.add(name)
        area.add(address)
        dialog.add_button("Cancel", Gtk.ResponseType.CANCEL)
        styled(dialog.add_button("Make it", Gtk.ResponseType.OK), "accent")
        dialog.show_all()
        answer = dialog.run()
        title, link = name.get_text().strip(), address.get_text().strip()
        dialog.destroy()
        if answer != Gtk.ResponseType.OK:
            return
        link = link if "://" in link else "https://" + link
        if not title or not re.fullmatch(r"https?://[^\s\"'`$\\]+", link):
            message("This is not a website", "Fill in a name and an address such as https://example.com", self)
            return
        self.make_web_app(title, "web-browser", link)


start_part("store")
Store()
run_part()
