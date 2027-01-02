#!/usr/bin/python3
# Copyright 2025 sanCore, SanForge Studio
# Created By: Sander Kerkhoff
"""
Runs the desktop, and lets you change it while it runs.

Every part of the desktop is a Python file in ~/sanCore, which is yours to change. This program
starts each part as a process of its own, and watches the files. When one changes, only the
parts that use it start again. A change that does not work is put back, so a mistake can never
leave you without a desktop. Every change that does work is kept in a git history.

This file itself is not in ~/sanCore on purpose: it is what saves you.
"""
import ctypes
import os
import shutil
import signal
import subprocess
import sys
import time
from pathlib import Path

ORIGINAL = Path(os.environ.get("SANCORE_ORIGINAL", "/usr/share/sancore/shell"))
HOME = Path(os.environ.get("SANCORE_HOME", Path.home() / "sanCore"))
RUNTIME = Path(os.environ.get("XDG_RUNTIME_DIR", "/tmp")) / "sancore"
PARTS = ["desktop", "taskbar"]  # the ones that always run. Apps start when you open them.
SHARED = {"common.py", "style.css"}
# An old PC can need long. A part that stops with an error does not wait for this
START_SECONDS = 45
MOST_CRASHES = 3
CRASH_SECONDS = 60


def git(*arguments):
    return subprocess.run(["git", "-C", str(HOME), *arguments], capture_output=True, text=True)


def log(text):
    print(time.strftime("%H:%M:%S"), text, flush=True)


def tell(title, text):
    try:
        subprocess.Popen(["notify-send", "-a", "sanCore", "-i", "sancore", title, text], stderr=subprocess.DEVNULL)
    except OSError as error:
        log(f"could not show a message: {error}")


def end_with_parent():
    """Makes Linux stop a part when this program is gone, so there are never two taskbars."""
    ctypes.CDLL(None).prctl(1, signal.SIGTERM)


def prepare():
    """Gives the user a copy of the desktop, with a history."""
    HOME.mkdir(parents=True, exist_ok=True)
    for file in ORIGINAL.iterdir():
        if file.is_file() and not (HOME / file.name).exists():
            shutil.copy(file, HOME / file.name)
    if not (HOME / ".git").exists():
        git("init", "-q", "-b", "main")
        git("config", "user.name", "sanCore")
        git("config", "user.email", "sancore@localhost")
        (HOME / ".gitignore").write_text("__pycache__/\nbroken/\n")
        save("The desktop as it came")
        git("tag", "original")


def save(message):
    git("add", "-A")
    if git("status", "--porcelain").stdout.strip():
        git("commit", "-q", "-m", message)


def snapshot():
    """When every file was last changed."""
    return {file.name: file.stat().st_mtime_ns for file in HOME.iterdir() if file.suffix in (".py", ".css", ".svg")}


def mistake_in(file):
    """The first mistake in a Python file that can be seen without running it, or None."""
    if file.suffix != ".py" or not file.exists():
        return None
    try:
        compile(file.read_text(), file.name, "exec")
    except (SyntaxError, UnicodeDecodeError, ValueError) as error:
        return f"{file.name}, line {getattr(error, 'lineno', '?')}: {getattr(error, 'msg', error)}"
    return None


class Part:
    def __init__(self, name):
        self.name = name
        self.process = None
        self.crashes = []

    @property
    def is_running(self):
        return self.process is not None and self.process.poll() is None

    def start(self):
        """Starts the part and waits until it is on the screen. Returns what went wrong, or None."""
        ready = RUNTIME / f"{self.name}.ready"
        errors = RUNTIME / f"{self.name}.log"
        ready.unlink(missing_ok=True)
        environment = dict(os.environ, SANCORE_READY=str(ready), SANCORE_HOME=str(HOME), PYTHONDONTWRITEBYTECODE="1")
        with open(errors, "w") as output:
            self.process = subprocess.Popen([sys.executable, str(HOME / f"{self.name}.py")], env=environment, stderr=output, cwd=Path.home(),
                                            preexec_fn=end_with_parent)
        end = time.monotonic() + START_SECONDS
        while time.monotonic() < end:
            if ready.exists():
                return None
            if not self.is_running:
                break
            time.sleep(0.05)
        self.stop()
        lines = [line for line in errors.read_text(errors="replace").splitlines() if line.strip()]
        return lines[-1] if lines else "it did not start in time"

    def stop(self):
        if self.is_running:
            self.process.terminate()
            try:
                self.process.wait(3)
            except subprocess.TimeoutExpired:
                self.process.kill()
                self.process.wait()

    def has_crashed_often(self):
        now = time.monotonic()
        self.crashes = [moment for moment in self.crashes if now - moment < CRASH_SECONDS] + [now]
        return len(self.crashes) >= MOST_CRASHES


class Session:
    def __init__(self):
        self.parts = [Part(name) for name in PARTS]
        self.seen = {}
        self.is_over = False

    def put_back(self, changed, reason):
        """Undoes changes that do not work. What the user wrote is kept in the folder 'broken'."""
        broken = HOME / "broken" / time.strftime("%Y-%m-%d %H.%M.%S")
        broken.mkdir(parents=True, exist_ok=True)
        for name in changed:
            if (HOME / name).exists():
                shutil.copy(HOME / name, broken / name)
            if git("checkout", "HEAD", "--", name).returncode != 0:
                (HOME / name).unlink(missing_ok=True)
        (RUNTIME / "last-error").write_text(reason)
        log(f"put back {changed}: {reason}")
        tell("Your change was undone", f"{reason}\n\nWhat you wrote is in {broken}")

    def start_all(self):
        for part in self.parts:
            problem = part.start()
            if problem is None:
                continue
            log(f"{part.name} does not start: {problem}")
            changed = git("diff", "--name-only", "HEAD").stdout.split()
            if changed:
                self.put_back(changed, problem)
                problem = part.start()
            if problem is not None:
                self.restore_original(part)

    def restore_original(self, part):
        """The last way out: the part as it came with sanCore."""
        for name in [f"{part.name}.py", *SHARED]:
            shutil.copy(ORIGINAL / name, HOME / name)
        save(f"Put back the original {part.name}, because it did not work any more")
        tell("sanCore repaired itself", f"The {part.name} did not work any more, so the original is back.")
        problem = part.start()
        if problem is not None:
            log(f"even the original {part.name} does not start: {problem}")

    def apply(self, changed):
        (RUNTIME / "last-error").unlink(missing_ok=True)
        for name in changed:
            mistake = mistake_in(HOME / name)
            if mistake:
                self.put_back(changed, mistake)
                return
        touched = [part for part in self.parts if SHARED & set(changed) or f"{part.name}.py" in changed]
        for part in touched:
            part.stop()
            problem = part.start()
            if problem is not None:
                self.put_back(changed, problem)
                for again in touched:
                    again.stop()
                    again.start()
                return
        save("Changed " + ", ".join(sorted(changed)))
        (RUNTIME / "applied").write_text(str(time.time()))
        log(f"applied {sorted(changed)}")

    def watch(self):
        self.seen = snapshot()
        while not self.is_over:
            time.sleep(0.5)
            now = snapshot()
            if now != self.seen:
                time.sleep(0.3)  # an editor can need a moment to write everything
                now = snapshot()
                changed = [name for name in {*now, *self.seen} if now.get(name) != self.seen.get(name)]
                self.apply(changed)
                self.seen = snapshot()
            for part in self.parts:
                if self.is_over or part.is_running:
                    continue
                log(f"{part.name} stopped by itself")
                if part.has_crashed_often():
                    part.crashes.clear()
                    self.restore_original(part)
                    self.seen = snapshot()
                else:
                    part.start()

    def end(self, *_):
        self.is_over = True


def main():
    RUNTIME.mkdir(parents=True, exist_ok=True)
    prepare()
    session = Session()
    signal.signal(signal.SIGTERM, session.end)
    signal.signal(signal.SIGINT, session.end)
    (RUNTIME / "session.pid").write_text(str(os.getpid()))
    session.start_all()
    session.watch()
    for part in session.parts:
        part.stop()


if __name__ == "__main__":
    main()
