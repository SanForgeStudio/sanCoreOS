# Copyright 2025 sanCore, SanForge Studio
# Created By: Sander Kerkhoff
"""Change sanCore: the source code of the desktop, to change while it runs. By yourself, or with the AI on this PC."""
import difflib
import subprocess
import sys
import time

import gi

gi.require_version("GtkSource", "4")
from gi.repository import GtkSource, Pango  # noqa: E402

import ai  # noqa: E402
from common import HERE, RUNTIME, AppWindow, GLib, Gtk, button, confirm, in_background, label, message, run_part, start_part, styled  # noqa: E402

PARTS = [
    ("style.css", "Look", "Colors, gradients and round corners"),
    ("common.py", "Colors and shared code", "The red gradient of the wallpaper"),
    ("desktop.py", "Desktop", "Wallpaper and icons"),
    ("taskbar.py", "Taskbar", "Start menu, tasks, quick settings, clock"),
    ("taskmanager.py", "Task Manager", "What runs, and graphs"),
    ("assistant.py", "Assistant", "The chat with the AI"),
    ("surveillance.py", "Surveillance", "Public webcams and your own cameras"),
    ("emergency.py", "Emergency", "Tools for when the internet is gone"),
    ("store.py", "App Store", "The list of apps"),
    ("ai.py", "AI engine", "How the AI is used"),
    ("live.py", "This window", "Yes, this one too"),
]


def git(*arguments):
    return subprocess.run(["git", "-C", str(HERE), *arguments], capture_output=True, text=True).stdout


class Live(AppWindow):
    def __init__(self, name):
        super().__init__("Change sanCore", "sancore-live", 1120, 720)
        self.ai = ai.LocalAI()
        self.name = None
        self.saved = ""
        self.proposal = None

        side = styled(Gtk.ListBox(), "side")
        side.set_size_request(240, -1)
        for file, title, text in PARTS:
            box = Gtk.Box(orientation=Gtk.Orientation.VERTICAL, margin=8)
            box.pack_start(label(title), False, False, 0)
            box.pack_start(label(text, "muted"), False, False, 0)
            row = Gtk.ListBoxRow()
            row.add(box)
            row.file = file
            side.add(row)
        side.connect("row-selected", lambda _, row: row and self.open(row.file))

        self.buffer = GtkSource.Buffer()
        self.buffer.set_style_scheme(GtkSource.StyleSchemeManager.get_default().get_scheme("oblivion"))
        self.view = GtkSource.View(buffer=self.buffer, show_line_numbers=True, auto_indent=True, insert_spaces_instead_of_tabs=True, tab_width=4,
                                   highlight_current_line=True, monospace=True)
        self.view.modify_font(Pango.FontDescription("monospace 11"))
        scroll = Gtk.ScrolledWindow()
        scroll.add(self.view)

        bar = Gtk.Box(spacing=8, margin=10)
        self.title = label("", "title")
        bar.pack_start(self.title, True, True, 0)
        bar.pack_end(button("Apply", self.save, "accent"), False, False, 0)
        bar.pack_end(button("History...", self.show_history), False, False, 0)
        bar.pack_end(button("Undo last change", self.undo), False, False, 0)

        self.wish = Gtk.Entry(placeholder_text="Or tell the AI what to change, for example: make the taskbar taller")
        self.wish.connect("activate", lambda *_: self.ask_ai())
        self.ask_button = button("Ask AI", self.ask_ai, "accent")
        ask = Gtk.Box(spacing=8, margin=10)
        ask.pack_start(self.wish, True, True, 0)
        ask.pack_start(self.ask_button, False, False, 0)
        self.status = label("Changes work right away. One that does not work is undone by itself.", "muted", wrap=True)
        self.status.set_margin_start(12)
        self.status.set_margin_bottom(10)

        right = Gtk.Box(orientation=Gtk.Orientation.VERTICAL)
        right.pack_start(bar, False, False, 0)
        right.pack_start(scroll, True, True, 0)
        right.pack_start(ask, False, False, 0)
        right.pack_start(self.status, False, False, 0)
        row = Gtk.Box()
        row.pack_start(side, False, False, 0)
        row.pack_start(right, True, True, 0)
        self.add(row)
        self.connect("delete-event", lambda *_: not self.may_leave())
        self.connect("key-press-event", self.key_pressed)
        self.show_all()
        places = [file for file, _, _ in PARTS]
        side.select_row(side.get_row_at_index(places.index(name) if name in places else 0))

    def key_pressed(self, _, event):
        if event.state & 4 and event.keyval in (ord("s"), ord("S")):
            self.save()
            return True
        return False

    def text(self):
        return self.buffer.get_text(self.buffer.get_start_iter(), self.buffer.get_end_iter(), True)

    def may_leave(self):
        return self.text() == self.saved or confirm("Leave without applying?", "What you changed in this file is lost.", "Leave", self)

    def open(self, name):
        if name == self.name:
            return
        if self.name and not self.may_leave():
            return
        self.name = name
        self.title.set_text(name)
        self.buffer.set_language(GtkSource.LanguageManager.get_default().guess_language(name, None))
        self.show_file()

    def show_file(self):
        self.saved = (HERE / self.name).read_text()
        self.buffer.begin_not_undoable_action()
        self.buffer.set_text(self.saved)
        self.buffer.end_not_undoable_action()
        self.buffer.place_cursor(self.buffer.get_start_iter())

    def save(self):
        """Writes the file. The program behind the desktop sees that, tries it, and keeps it or puts it back."""
        text = self.text()
        if text == self.saved:
            self.status.set_text("Nothing changed yet.")
            return
        started = time.time()
        (HERE / self.name).write_text(text)
        self.status.set_text("Trying it...")

        def look():
            error, applied = RUNTIME / "last-error", RUNTIME / "applied"
            if error.exists() and error.stat().st_mtime >= started - 0.1:
                self.status.set_text("This does not work, so the desktop kept the old version. " + error.read_text())
                self.saved = (HERE / self.name).read_text()
                return False
            if applied.exists() and applied.stat().st_mtime >= started - 0.1:
                self.saved = text
                self.status.set_text("Done, and it works. 'Undo last change' brings the old version back.")
                return False
            if time.time() - started > 40:
                self.saved = text
                self.status.set_text("Saved. The desktop is not watching, so it works after you sign in again.")
                return False
            return True

        GLib.timeout_add(300, look)

    def undo(self):
        last = git("log", "-2", "--format=%h %s").splitlines()
        if len(last) < 2:
            self.status.set_text("There is nothing to undo.")
            return
        if confirm("Undo this change?", last[0].split(" ", 1)[1], "Undo", self):
            self.go_back_to("HEAD~1")

    def go_back_to(self, version):
        git("checkout", version, "--", ".")
        self.show_file()
        self.status.set_text("The old version is back.")

    def show_history(self):
        dialog = Gtk.Dialog(title="Every change to your desktop", transient_for=self, modal=True)
        dialog.set_default_size(620, 420)
        rows = Gtk.ListBox(selection_mode=Gtk.SelectionMode.NONE)
        for line in git("log", "--format=%h|%ad|%s", "--date=format:%d-%m-%Y %H:%M").splitlines():
            version, when, text = line.split("|", 2)
            box = Gtk.Box(spacing=12, margin=6)
            box.pack_start(label(when, "muted"), False, False, 0)
            what = label(text)
            what.set_ellipsize(3)
            box.pack_start(what, True, True, 0)
            box.pack_end(button("Go back to this", lambda version=version: (self.go_back_to(version), dialog.destroy())), False, False, 0)
            rows.add(box)
        scroll = Gtk.ScrolledWindow(hscrollbar_policy=Gtk.PolicyType.NEVER)
        scroll.add(rows)
        dialog.get_content_area().pack_start(scroll, True, True, 0)
        dialog.show_all()
        dialog.run()
        dialog.destroy()

    def ask_ai(self):
        wish = self.wish.get_text().strip()
        if not wish:
            return
        if not ai.models():
            message("There is no AI model on this PC yet", "Open the Assistant and download one. After that it works without the internet.", self)
            return
        self.ask_button.set_sensitive(False)
        source, name, written = self.text(), self.name, [0]

        def show(piece):
            written[0] += len(piece)
            GLib.idle_add(self.status.set_text, f"The AI is writing... {written[0]} letters")

        def done(result):
            self.ask_button.set_sensitive(True)
            if isinstance(result, Exception):
                self.status.set_text(str(result))
            elif name == self.name:
                self.show_proposal(wish, source, *result)

        self.status.set_text("The AI is reading the file. That can take a minute...")
        in_background(lambda: self.ai.change(name, source, wish, show), done)

    def show_proposal(self, wish, source, summary, changed):
        lines = list(difflib.unified_diff(source.splitlines(), changed.splitlines(), lineterm="", n=2))[2:]
        dialog = Gtk.Dialog(title="What the AI wants to change", transient_for=self, modal=True)
        dialog.set_default_size(820, 480)
        text = Gtk.TextView(editable=False, monospace=True)
        buffer = text.get_buffer()
        buffer.create_tag("+", foreground="#7ee08a", background="#16301b")
        buffer.create_tag("-", foreground="#ff8f96", background="#3a1519")
        for line in lines:
            end = buffer.get_end_iter()
            if line[:1] in "+-":
                buffer.insert_with_tags_by_name(end, line + "\n", line[0])
            else:
                buffer.insert(end, line + "\n")
        scroll = Gtk.ScrolledWindow()
        scroll.add(text)
        area = dialog.get_content_area()
        area.set_spacing(8)
        area.pack_start(label(summary or wish, wrap=True), False, False, 8)
        area.pack_start(scroll, True, True, 0)
        dialog.add_button("Do not change", Gtk.ResponseType.CANCEL)
        styled(dialog.add_button("Change it", Gtk.ResponseType.OK), "accent")
        dialog.show_all()
        answer = dialog.run()
        dialog.destroy()
        if answer == Gtk.ResponseType.OK:
            self.buffer.set_text(changed)
            self.wish.set_text("")
            self.save()
        else:
            self.status.set_text("Nothing changed.")


start_part("live")
Live(sys.argv[1] if len(sys.argv) > 1 else "")
run_part()
