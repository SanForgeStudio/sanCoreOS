# Copyright 2025 sanCore, SanForge Studio
# Created By: Sander Kerkhoff
"""
Surveillance: webcams in your area that their owners put on the internet for everyone, and your own cameras.

The public ones come from OpenStreetMap, where people list webcams that are meant to be seen: traffic, weather, harbours,
squares. Cameras that happen to be reachable because nobody set a password are left out on purpose. Looking into those
is not allowed, and it is somebody's home.
"""
import ipaddress
import json
import math
import urllib.parse
import urllib.request
from pathlib import Path

import gi

gi.require_version("WebKit2", "4.1")
from gi.repository import WebKit2  # noqa: E402

from common import (HERE, AppWindow, Gtk, button, get_list, in_background, label, launch, menu, message, run_part, set_list,  # noqa: E402
                    start_part, styled)

PLACES = "https://nominatim.openstreetmap.org/search"
# Three servers with the same map. The next one is used when one is busy
CAMERAS = ["https://overpass-api.de/api/interpreter", "https://overpass.private.coffee/api/interpreter", "https://overpass.kumi.systems/api/interpreter"]
WINDY = "https://api.windy.com/webcams/api/v3/webcams"
NAME = "sanCore-Surveillance/1.0"
LEAFLET = Path("/usr/share/javascript/leaflet")
RADIUS = ["2", "5", "10", "25", "50"]

MAP = """<!DOCTYPE html><html><head><meta charset="utf-8"><link rel="stylesheet" href="leaflet.css"><script src="leaflet.js"></script>
<style>html,body,#map{height:100%;margin:0;background:#17161c}.leaflet-tile-pane{filter:invert(1) hue-rotate(180deg) brightness(.85) contrast(.9)}</style></head>
<body><div id="map"></div><script>
L.Icon.Default.imagePath = 'images/';
var map = L.map('map').setView([52.1, 5.3], 7), marks = L.layerGroup().addTo(map);
L.tileLayer('https://tile.openstreetmap.org/{z}/{x}/{y}.png', {maxZoom: 19, attribution: '&copy; OpenStreetMap contributors'}).addTo(map);
function show(lat, lon, km, cameras) {
  marks.clearLayers();
  var area = L.circle([lat, lon], {radius: km * 1000, color: '#ea4650', weight: 1, fillOpacity: 0.05}).addTo(marks);
  cameras.forEach(function (camera, n) {
    var mark = camera.link ? L.circleMarker([camera.lat, camera.lon], {radius: 9, color: '#fff', weight: 2, fillColor: '#c8242c', fillOpacity: 1})
                           : L.circleMarker([camera.lat, camera.lon], {radius: 4, color: '#999', weight: 1, fillOpacity: 0.6});
    mark.addTo(marks).bindTooltip(document.createTextNode(camera.name));
    if (camera.link) mark.on('click', function () { window.webkit.messageHandlers.camera.postMessage(n); });
  });
  map.fitBounds(area.getBounds());
}
</script></body></html>"""


def fetch(address, data=None, headers=None):
    request = urllib.request.Request(address, data=data, headers={"User-Agent": NAME, **(headers or {})})
    with urllib.request.urlopen(request, timeout=40) as answer:
        return json.load(answer)


def is_published(link):
    """Whether a link is a page or stream under a real name. A bare number is nearly always a device that nobody meant to show."""
    parts = urllib.parse.urlsplit(link)
    if parts.scheme not in ("http", "https") or not parts.hostname or "." not in parts.hostname:
        return False
    try:
        ipaddress.ip_address(parts.hostname)
        return False
    except ValueError:
        return not parts.username


def distance(lat, lon, other_lat, other_lon):
    """In kilometres."""
    a, b = math.radians(lat), math.radians(other_lat)
    half = math.sin((b - a) / 2) ** 2 + math.cos(a) * math.cos(b) * math.sin(math.radians(other_lon - lon) / 2) ** 2
    return 12742 * math.asin(math.sqrt(half))


def find_place(text):
    found = fetch(PLACES + "?" + urllib.parse.urlencode({"q": text, "format": "json", "limit": 1}))
    if not found:
        raise LookupError("There is no place with this name")
    return float(found[0]["lat"]), float(found[0]["lon"]), found[0]["display_name"]


def ask_map(query):
    problem = None
    for server in CAMERAS:
        try:
            return fetch(server, urllib.parse.urlencode({"data": query}).encode())["elements"]
        except (OSError, ValueError, KeyError) as error:
            problem = error
    raise OSError(f"the map servers do not answer now, try again in a minute ({problem})")


def find_cameras(lat, lon, km, with_all, key):
    around = f"(around:{km * 1000},{lat},{lon})"
    query = f'[out:json][timeout:35];(nwr["contact:webcam"]{around};nwr["webcam"]{around};nwr["man_made"="surveillance"]["surveillance"="webcam"]{around};'
    query += f'node["man_made"="surveillance"]["surveillance:type"="camera"]{around};' if with_all else ""
    cameras = []
    for item in ask_map(query + ");out center 3000;"):
        tags, place = item.get("tags", {}), item.get("center", item)
        link = next((tags[name] for name in ("contact:webcam", "webcam", "contact:website", "website", "url") if is_published(tags.get(name, ""))), "")
        if tags.get("man_made") == "surveillance" and tags.get("surveillance") != "webcam" and not tags.get("contact:webcam"):
            link = ""  # a security camera: its place is known, its picture is not for us
        if link or with_all:
            name = tags.get("name") or tags.get("description") or tags.get("operator") or ("Webcam" if link else "Security camera")
            cameras.append({"name": name, "link": link, "lat": place["lat"], "lon": place["lon"]})
    if key:
        address = WINDY + "?" + urllib.parse.urlencode({"nearby": f"{lat},{lon},{km}", "limit": 50, "include": "location,urls"})
        for item in fetch(address, headers={"x-windy-api-key": key}).get("webcams", []):
            cameras.append({"name": item["title"], "link": item["urls"]["detail"], "lat": item["location"]["latitude"], "lon": item["location"]["longitude"]})
    for camera in cameras:
        camera["km"] = distance(lat, lon, camera["lat"], camera["lon"])
    return sorted(cameras, key=lambda camera: camera["km"])


class Surveillance(AppWindow):
    def __init__(self):
        super().__init__("Surveillance", "sancore-surveillance", 1180, 740)
        self.cameras = []
        self.place = None

        self.field = Gtk.Entry(placeholder_text="Town or address", width_chars=24)
        self.field.set_text("".join(get_list("surveillance place", [])))
        self.field.connect("activate", lambda *_: self.search())
        self.radius = Gtk.ComboBoxText()
        for km in RADIUS:
            self.radius.append(km, km + " km")
        self.radius.set_active_id("10")
        self.with_all = Gtk.CheckButton(label="Also show where security cameras hang", tooltip_text="Only their place, not their picture")
        bar = Gtk.Box(spacing=8, margin=10)
        for widget in (self.field, self.radius, button("Search", self.search, "accent"), self.with_all):
            bar.pack_start(widget, False, False, 0)
        bar.pack_end(button("Windy key...", self.ask_key), False, False, 0)

        self.list = styled(Gtk.ListBox(), "side")
        self.list.connect("row-activated", lambda _, row: self.look(row.camera))
        scroll = Gtk.ScrolledWindow(hscrollbar_policy=Gtk.PolicyType.NEVER)
        scroll.add(self.list)
        scroll.set_size_request(300, -1)
        left = Gtk.Box(orientation=Gtk.Orientation.VERTICAL)
        left.pack_start(scroll, True, True, 0)
        left.pack_start(button("Add your own camera...", self.add_own), False, False, 8)

        manager = WebKit2.UserContentManager()
        manager.connect("script-message-received::camera", lambda _, result: self.look(self.cameras[result.get_js_value().to_int32()]))
        manager.register_script_message_handler("camera")
        self.map = WebKit2.WebView(user_content_manager=manager)
        self.map.load_html(MAP, LEAFLET.as_uri() + "/")
        self.camera = WebKit2.WebView()
        self.camera.load_html("<body style='background:#17161c;color:#a4a4b0;font:15px sans-serif;padding:40px'>Choose a camera.</body>", None)
        views = Gtk.Paned(orientation=Gtk.Orientation.VERTICAL)
        views.pack1(self.map, True, False)
        views.pack2(self.camera, True, False)
        views.set_position(320)

        self.status = label("Type where you are. That goes to OpenStreetMap to find the webcams, and nowhere else.", "muted", wrap=True)
        self.status.set_margin_start(12)
        self.status.set_margin_bottom(8)
        row = Gtk.Box()
        row.pack_start(left, False, False, 0)
        row.pack_start(views, True, True, 0)
        box = Gtk.Box(orientation=Gtk.Orientation.VERTICAL)
        box.pack_start(bar, False, False, 0)
        box.pack_start(row, True, True, 0)
        box.pack_start(self.status, False, False, 4)
        self.add(box)
        self.fill()
        self.show_all()

    def own(self):
        pairs = get_list("own cameras", [])
        return [{"name": name, "link": link, "own": True} for name, link in zip(pairs[::2], pairs[1::2])]

    def fill(self):
        for child in self.list.get_children():
            child.destroy()
        for camera in self.own() + [camera for camera in self.cameras if camera["link"]]:
            box = Gtk.Box(orientation=Gtk.Orientation.VERTICAL, margin=8)
            name = label(camera["name"])
            name.set_ellipsize(3)
            box.pack_start(name, False, False, 0)
            box.pack_start(label("Your own camera" if "own" in camera else f"{camera['km']:.1f} km, {urllib.parse.urlsplit(camera['link']).hostname}", "muted"), False, False, 0)
            row = Gtk.ListBoxRow()
            row.add(box)
            row.camera = camera
            row.connect("button-press-event", self.row_pressed, camera)
            self.list.add(row)
        self.list.show_all()

    def row_pressed(self, _, event, camera):
        if event.button != 3:
            return False
        items = [("Open in the browser", lambda: launch(["xdg-open", camera["link"]]))]
        if "own" in camera:
            items.append(("Remove", lambda: self.remove_own(camera)))
        menu(items)
        return True

    def search(self):
        text = self.field.get_text().strip()
        if not text:
            return
        km, with_all, key = int(self.radius.get_active_id()), self.with_all.get_active(), "".join(get_list("windy key", []))
        self.status.set_text("Searching...")

        def work():
            lat, lon, name = find_place(text)
            return lat, lon, name, find_cameras(lat, lon, km, with_all, key)

        def done(result):
            if isinstance(result, Exception):
                self.status.set_text(f"That did not work: {result}")
                return
            lat, lon, name, self.cameras = result
            set_list("surveillance place", [text])
            self.map.run_javascript(f"show({lat}, {lon}, {km}, {json.dumps(self.cameras)})", None, None)
            count = sum(bool(camera["link"]) for camera in self.cameras)
            self.status.set_text(f"{count} public webcams within {km} km of {name}" + ("" if count else ". Try a larger distance"))
            self.fill()

        in_background(work, done)

    def look(self, camera):
        if camera["link"].startswith("rtsp"):
            launch(["mpv", "--no-terminal", "--profile=low-latency", "--title=" + camera["name"], camera["link"]])
            return
        self.status.set_text(camera["name"])
        self.camera.load_uri(camera["link"])

    def ask_text(self, title, *fields):
        dialog = Gtk.Dialog(title=title, transient_for=self, modal=True)
        area = dialog.get_content_area()
        area.set_spacing(8)
        area.set_border_width(14)
        entries = []
        for text, value in fields:
            area.add(label(text, wrap=True))
            entries.append(Gtk.Entry(text=value, width_chars=50))
            area.add(entries[-1])
        dialog.add_button("Cancel", Gtk.ResponseType.CANCEL)
        styled(dialog.add_button("Save", Gtk.ResponseType.OK), "accent")
        dialog.show_all()
        answer = dialog.run() == Gtk.ResponseType.OK and [entry.get_text().strip() for entry in entries]
        dialog.destroy()
        return answer

    def add_own(self):
        answer = self.ask_text("Your own camera", ("Name", ""), ("Address, from the manual of the camera. For example rtsp://name:password@192.168.1.20/stream1", "rtsp://"))
        if not answer or not answer[0]:
            return
        if not answer[1].startswith(("rtsp://", "rtsps://", "http://", "https://")):
            message("This is not an address of a camera", "It starts with rtsp:// or http://", self)
            return
        set_list("own cameras", [*get_list("own cameras", []), *answer])
        self.fill()

    def remove_own(self, camera):
        set_list("own cameras", [text for other in self.own() if other != camera for text in (other["name"], other["link"])])
        self.fill()

    def ask_key(self):
        answer = self.ask_text("More webcams from Windy", ("Windy.com has many more webcams. Make a free key on api.windy.com/keys and paste it here.", "".join(get_list("windy key", []))))
        if answer:
            set_list("windy key", answer)


start_part("surveillance")
Surveillance()
run_part()
