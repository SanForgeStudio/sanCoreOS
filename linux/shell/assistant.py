# Copyright 2025 sanCore, SanForge Studio
# Created By: Sander Kerkhoff
"""The assistant: a chat with the AI on this PC. Nothing you type leaves the PC."""
import re
import urllib.request
from pathlib import Path

import psutil

import ai
from common import AppWindow, GLib, Gtk, button, in_background, label, launch, run_part, start_part, styled

RULES = """You are the assistant of sanCore, an operating system based on Linux. You run on the PC of the user, without the internet.
Be short and clear. Say so when you are not sure. When a command can help, put it in a ```sh block, and the user can run it with a button.
Call 112 or the local emergency number is the first advice when someone is in danger."""
LONGEST = 24000  # letters of the conversation that go to the model


class Assistant(AppWindow):
    def __init__(self):
        super().__init__("Assistant", "sancore-assistant", 760, 680)
        self.ai = ai.LocalAI()
        self.messages = []
        self.is_busy = False
        self.stack = Gtk.Stack()
        self.add(self.stack)
        self.make_chat()
        self.make_download()
        self.show_all()
        self.stack.set_visible_child_name("chat" if ai.models() else "download")

    def make_chat(self):
        box = Gtk.Box(orientation=Gtk.Orientation.VERTICAL)
        bar = Gtk.Box(spacing=8, margin=10)
        self.models = Gtk.ComboBoxText()
        self.fill_models()
        bar.pack_start(self.models, True, True, 0)
        bar.pack_start(button("New chat", self.new_chat), False, False, 0)
        bar.pack_start(button("More models", lambda: self.stack.set_visible_child_name("download")), False, False, 0)
        box.pack_start(bar, False, False, 0)
        self.talk = Gtk.Box(orientation=Gtk.Orientation.VERTICAL, spacing=10, margin=14)
        self.scroll = Gtk.ScrolledWindow(hscrollbar_policy=Gtk.PolicyType.NEVER)
        self.scroll.add(self.talk)
        box.pack_start(self.scroll, True, True, 0)
        self.field = Gtk.Entry(placeholder_text="Ask something. 'Remember that...' keeps something for next time")
        self.field.connect("activate", lambda *_: self.send())
        self.send_button = button("Send", self.send_or_stop, "accent")
        row = Gtk.Box(spacing=8, margin=12)
        row.pack_start(self.field, True, True, 0)
        row.pack_start(self.send_button, False, False, 0)
        box.pack_start(row, False, False, 0)
        self.stack.add_named(box, "chat")

    def fill_models(self):
        self.models.remove_all()
        self.files = ai.models()
        for file in self.files:
            self.models.append_text(file.stem)
        self.models.set_active(0)

    def make_download(self):
        box = Gtk.Box(orientation=Gtk.Orientation.VERTICAL, spacing=12, margin=30)
        box.pack_start(label("Choose an AI for this PC", "title"), False, False, 0)
        memory = psutil.virtual_memory().total / 1e9
        box.pack_start(label(f"It is downloaded once, and then works without the internet. This PC has {memory:.0f} GB of memory.", "muted", wrap=True), False, False, 0)
        for name, size, needed, file, address in ai.DOWNLOADS:
            row = styled(Gtk.Box(spacing=12), "card")
            text = f"{name}\n{size}, needs a PC with {needed} GB of memory" + ("" if memory >= needed * 0.9 else ". Too much for this PC")
            row.pack_start(label(text), True, True, 0)
            row.pack_end(button("Download", lambda file=file, address=address: self.download(file, address), "accent"), False, False, 0)
            box.pack_start(row, False, False, 0)
        self.progress = Gtk.ProgressBar(show_text=True, no_show_all=True)
        box.pack_start(self.progress, False, False, 0)
        box.pack_start(label("Or put a .gguf file in the folder Models yourself.", "muted"), False, False, 0)
        box.pack_start(button("Back to the chat", self.to_chat), False, False, 0)
        self.stack.add_named(box, "download")

    def to_chat(self):
        self.fill_models()
        self.stack.set_visible_child_name("chat")

    def download(self, name, address):
        target = Path.home() / "Models" / name
        target.parent.mkdir(exist_ok=True)
        part = target.with_suffix(".part")
        self.progress.show()
        self.progress.set_text("Starting...")

        def work():
            with urllib.request.urlopen(address, timeout=30) as source, open(part, "wb") as file:
                total, done = int(source.headers["Content-Length"]), 0
                while piece := source.read(1 << 20):
                    file.write(piece)
                    done += len(piece)
                    GLib.idle_add(self.progress.set_fraction, done / total)
                    GLib.idle_add(self.progress.set_text, f"{done / 1e9:.2f} of {total / 1e9:.2f} GB")
            if done < total:
                raise OSError("the connection broke off")
            part.rename(target)

        in_background(work, lambda error: self.progress.set_text(f"That did not work: {error}") if error else self.to_chat())

    def new_chat(self):
        self.messages = []
        for child in self.talk.get_children():
            child.destroy()

    def bubble(self, text, is_mine):
        made = label(text, "chat-me" if is_mine else "chat-ai", wrap=True)
        made.set_selectable(not is_mine)
        made.set_halign(Gtk.Align.END if is_mine else Gtk.Align.START)
        self.talk.pack_start(made, False, False, 0)
        self.talk.show_all()
        return made

    def to_end(self):
        place = self.scroll.get_vadjustment()
        GLib.idle_add(lambda: place.set_value(place.get_upper()) and False)

    def send_or_stop(self):
        if self.is_busy:
            self.ai.stop = True
        else:
            self.send()

    def send(self):
        text = self.field.get_text().strip()
        if not text or self.is_busy:
            return
        self.field.set_text("")
        self.bubble(text, True)
        fact = re.match(r"(?:remember|onthoud)(?: that| dat)?[: ]+(.+)", text, re.IGNORECASE)
        if fact:
            ai.remember(fact.group(1))
            self.bubble("I will remember that. It is in ~/.config/sancore/memory.txt, where you can change it.", False)
            return
        if not self.files:
            self.stack.set_visible_child_name("download")
            return
        self.messages.append({"role": "user", "content": text})
        rules = RULES + ("\nWhat you know about the user:\n" + ai.remembered() if ai.remembered() else "")
        recent = self.messages[:]
        while len(recent) > 1 and sum(len(one["content"]) for one in recent) > LONGEST:
            recent.pop(0)
        bubble = self.bubble("Thinking...", False)
        self.is_busy = True
        self.send_button.set_label("Stop")
        shown = [""]

        def add(piece):
            shown[0] += piece
            bubble.set_text(shown[0])
            self.to_end()
            return False

        def work():
            self.ai.load(self.files[max(0, self.models.get_active())])
            return self.ai.answer([{"role": "system", "content": rules}, *recent], lambda piece: GLib.idle_add(add, piece))

        def done(result):
            self.is_busy = False
            self.send_button.set_label("Send")
            if isinstance(result, Exception):
                bubble.set_text(f"That did not work: {result}")
                self.messages.pop()
                return
            self.messages.append({"role": "assistant", "content": result})
            for command in re.findall(r"```(?:sh|bash|shell)\n(.*?)```", result, re.DOTALL):
                self.offer(command.strip())
            self.to_end()

        in_background(work, done)
        self.to_end()

    def offer(self, command):
        """A command only runs when the user presses the button, in a terminal where it can be followed."""
        row = Gtk.Box(spacing=8)
        row.pack_start(button("Run in the terminal:  " + command[:70], lambda: launch(["sancore-run", command])), False, False, 0)
        self.talk.pack_start(row, False, False, 0)
        self.talk.show_all()


start_part("assistant")
Assistant()
run_part()
