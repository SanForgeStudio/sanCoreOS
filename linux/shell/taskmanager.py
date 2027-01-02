# Copyright 2025 sanCore, SanForge Studio
# Created By: Sander Kerkhoff
"""The Task Manager: what runs, what it uses, and a way to end it."""
import os
import signal
import subprocess
from collections import deque

import gi
import psutil

gi.require_version("Wnck", "3.0")
from gi.repository import Wnck  # noqa: E402

from common import AppWindow, GLib, Gtk, button, confirm, icon_image, label, message, run_part, start_part, styled  # noqa: E402

SECONDS = 60
MB = 1024 * 1024


class Graph(Gtk.DrawingArea):
    """A line of the last minute. Values go from 0 to 'top'; without a top it fits itself."""

    def __init__(self, top=None):
        super().__init__()
        self.values = deque([0] * SECONDS, maxlen=SECONDS)
        self.top = top
        self.set_size_request(-1, 110)
        self.connect("draw", self.draw_graph)

    def add_value(self, value):
        self.values.append(value)
        self.queue_draw()

    def draw_graph(self, _, canvas):
        width, height = self.get_allocated_width(), self.get_allocated_height()
        canvas.set_source_rgb(0.07, 0.06, 0.08)
        canvas.paint()
        canvas.set_line_width(1)
        canvas.set_source_rgba(1, 0.3, 0.35, 0.15)
        for n in range(1, 4):
            canvas.move_to(0, height * n / 4)
            canvas.line_to(width, height * n / 4)
            canvas.stroke()
        top = self.top or max(1, *self.values) * 1.2
        canvas.move_to(0, height)
        for n, value in enumerate(self.values):
            canvas.line_to(width * n / (SECONDS - 1), height - min(1, value / top) * (height - 4))
        canvas.line_to(width, height)
        canvas.set_source_rgba(0.85, 0.16, 0.2, 0.35)
        canvas.fill()
        for n, value in enumerate(self.values):
            canvas.line_to(width * n / (SECONDS - 1), height - min(1, value / top) * (height - 4))
        canvas.set_source_rgb(0.95, 0.3, 0.34)
        canvas.set_line_width(2)
        canvas.stroke()


def gpu_percent():
    """How busy the graphics card is, when its driver tells."""
    for card in sorted(os.listdir("/sys/class/drm")) if os.path.isdir("/sys/class/drm") else []:
        try:
            with open(f"/sys/class/drm/{card}/device/gpu_busy_percent") as file:
                return float(file.read())
        except (OSError, ValueError):
            continue
    try:
        text = subprocess.run(["nvidia-smi", "--query-gpu=utilization.gpu", "--format=csv,noheader,nounits"], capture_output=True, text=True, timeout=2).stdout
        return float(text.split()[0])
    except (OSError, IndexError, ValueError, subprocess.TimeoutExpired):
        return None


class TaskManager(AppWindow):
    def __init__(self):
        super().__init__("Task Manager", "sancore-taskmanager", 860, 620)
        self.processes = {}
        self.search = Gtk.SearchEntry(placeholder_text="Search")
        self.search.connect("search-changed", lambda *_: self.update())
        self.stack = Gtk.Stack()
        self.apps = self.make_list("apps", "Apps")
        self.all = self.make_list("all", "Processes")
        self.make_performance()
        side = styled(Gtk.StackSidebar(stack=self.stack), "side")
        self.end_button = button("End task", self.end_selected, "accent")
        self.summary = label("", "muted")
        bottom = Gtk.Box(spacing=12, margin=10)
        bottom.pack_start(self.summary, True, True, 0)
        bottom.pack_end(self.end_button, False, False, 0)
        right = Gtk.Box(orientation=Gtk.Orientation.VERTICAL)
        self.search.set_margin_top(10)
        self.search.set_margin_start(10)
        self.search.set_margin_end(10)
        right.pack_start(self.search, False, False, 0)
        right.pack_start(self.stack, True, True, 10)
        right.pack_end(bottom, False, False, 0)
        row = Gtk.Box()
        row.pack_start(side, False, False, 0)
        row.pack_start(right, True, True, 0)
        self.add(row)
        self.screen = Wnck.Screen.get_default()
        self.last_disk = psutil.disk_io_counters()
        self.last_net = psutil.net_io_counters()
        psutil.cpu_percent()
        self.update()
        self.show_all()
        GLib.timeout_add_seconds(1, self.update)

    def make_list(self, name, title):
        # What is shown, and behind it the numbers to sort by
        store = Gtk.ListStore(int, str, str, str, str, float, float)
        view = Gtk.TreeView(model=store, enable_search=False)
        view.store = store
        for n, (heading, key) in enumerate((("Name", 1), ("Processor", 5), ("Memory", 6), ("User", 4)), 1):
            column = Gtk.TreeViewColumn(heading, Gtk.CellRendererText(ellipsize=3 if n == 1 else 0, xalign=0 if n in (1, 4) else 1), text=n)
            column.set_expand(n == 1)
            column.set_min_width(90)
            column.set_sort_column_id(key)
            view.append_column(column)
        store.set_sort_column_id(5, Gtk.SortType.DESCENDING)
        view.connect("button-press-event", lambda _, event: event.button == 3 and GLib.idle_add(self.end_selected) and False)
        scroll = Gtk.ScrolledWindow()
        scroll.add(view)
        self.stack.add_titled(scroll, name, title)
        return view

    def make_performance(self):
        box = Gtk.Box(orientation=Gtk.Orientation.VERTICAL, spacing=6, margin=10)
        self.graphs = {}
        for name, top in (("Processor", 100), ("Memory", 100), ("Graphics card", 100), ("Disk", None), ("Network", None)):
            title = label(name, "heading")
            graph = Graph(top)
            self.graphs[name] = (title, graph)
            box.pack_start(title, False, False, 0)
            box.pack_start(graph, False, False, 0)
        scroll = Gtk.ScrolledWindow()
        scroll.add(box)
        self.stack.add_titled(scroll, "performance", "Performance")

    def show_graph(self, name, value, text):
        title, graph = self.graphs[name]
        title.set_text(f"{name}:  {text}")
        graph.add_value(value)

    def read_processes(self):
        cores = psutil.cpu_count() or 1
        seen = {}
        for process in psutil.process_iter():
            # Keeping the same object is what makes the processor time of the last second known
            process = self.processes.get(process.pid, process)
            try:
                with process.oneshot():
                    seen[process.pid] = (process, process.name(), process.cpu_percent() / cores, process.memory_info().rss / MB, process.username(), process.ppid())
            except psutil.Error:
                continue
        self.processes = {pid: entry[0] for pid, entry in seen.items()}
        return seen

    def update(self):
        seen = self.read_processes()
        wanted = self.search.get_text().lower()
        rows = {pid: (name, cpu, memory, user) for pid, (_, name, cpu, memory, user, _) in seen.items() if wanted in name.lower() or wanted == str(pid)}
        self.fill(self.all, rows)

        # An app uses what its own process uses, and what the processes that it started use
        children = {}
        for pid, entry in seen.items():
            children.setdefault(entry[5], []).append(pid)

        def family(pid):
            found, left = set(), [pid]
            while left:
                one = left.pop()
                if one not in found:
                    found.add(one)
                    left += children.get(one, [])
            return found

        apps = {}
        for window in self.screen.get_windows():
            pid = window.get_pid()
            if window.is_skip_tasklist() or pid not in seen or wanted not in window.get_name().lower():
                continue
            members = [seen[one] for one in family(pid) if one in seen]
            apps[pid] = (window.get_name(), sum(one[2] for one in members), sum(one[3] for one in members), seen[pid][4])
        self.fill(self.apps, apps)
        self.update_graphs(len(seen))
        return True

    def update_graphs(self, count):
        cpu, memory, disk, net = psutil.cpu_percent(), psutil.virtual_memory(), psutil.disk_io_counters(), psutil.net_io_counters()
        self.show_graph("Processor", cpu, f"{cpu:.0f}% of {psutil.cpu_count()} cores")
        self.show_graph("Memory", memory.percent, f"{(memory.total - memory.available) / 1024 / MB:.1f} of {memory.total / 1024 / MB:.1f} GB")
        gpu = gpu_percent()
        self.show_graph("Graphics card", gpu or 0, f"{gpu:.0f}%" if gpu is not None else "this driver does not tell how busy it is")
        if disk and self.last_disk:
            speed = (disk.read_bytes + disk.write_bytes - self.last_disk.read_bytes - self.last_disk.write_bytes) / MB
            self.show_graph("Disk", speed, f"{speed:.1f} MB per second")
        speed = (net.bytes_recv + net.bytes_sent - self.last_net.bytes_recv - self.last_net.bytes_sent) / MB
        self.show_graph("Network", speed, f"{speed:.2f} MB per second")
        self.last_disk, self.last_net = disk, net
        self.summary.set_text(f"{count} processes,  processor {cpu:.0f}%,  memory {memory.percent:.0f}%")

    def fill(self, view, rows):
        """Changes the list in place, so that what you selected stays selected."""
        store, left = view.store, dict(rows)
        row = store.get_iter_first()
        while row:
            pid = store[row][0]
            if pid in left:
                name, cpu, memory, user = left.pop(pid)
                store.set(row, [1, 2, 3, 4, 5, 6], [name, f"{cpu:.1f}%", f"{memory:.0f} MB", user, cpu, memory])
                row = store.iter_next(row)
            elif not store.remove(row):
                break
        for pid, (name, cpu, memory, user) in left.items():
            store.append([pid, name, f"{cpu:.1f}%", f"{memory:.0f} MB", user, cpu, memory])

    def end_selected(self):
        view = {"apps": self.apps, "all": self.all}.get(self.stack.get_visible_child_name())
        store, row = view.get_selection().get_selected() if view else (None, None)
        if not row:
            return
        pid, name = store[row][0], store[row][1]
        if not confirm(f"End {name}?", "What is not saved in it is lost.", "End task", self):
            return
        try:
            process = psutil.Process(pid)
            process.send_signal(signal.SIGTERM)
            # A program that hangs does not listen to that
            GLib.timeout_add(2000, lambda: process.is_running() and process.kill() and False)
        except psutil.AccessDenied:
            message("You cannot end this", "It belongs to the system.", self)
        except psutil.NoSuchProcess:
            pass


start_part("taskmanager")
TaskManager()
run_part()
