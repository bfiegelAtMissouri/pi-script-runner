"""
Tests for runner_io's draw object: the messages it prints, the checks on what it is given, and the SVG it saves.
(The app's tests check that the app saves the same SVG from the same messages.)

    python3 -m unittest discover -s tests -v
"""
import contextlib
import io
import json
import os
import sys
import tempfile
import time
import unittest
import xml.etree.ElementTree as ElementTree

sys.path.insert(0, os.path.join(os.path.dirname(os.path.dirname(os.path.abspath(__file__))), "runner"))
import runner_io  # noqa: E402

SVG = "{http://www.w3.org/2000/svg}"


def messages(action):
    """The draw messages printed while action runs."""
    out = io.StringIO()
    with contextlib.redirect_stdout(out):
        action()
    lines = out.getvalue().splitlines()
    assert all(line.startswith("@@runner draw ") for line in lines), lines
    return [json.loads(line[len("@@runner draw "):]) for line in lines]


class DrawTests(unittest.TestCase):

    def setUp(self):
        self.draw = runner_io.Drawing()

    def test_messages(self):
        sent = messages(lambda: (self.draw.canvas(0, 2, 0, 1, grid=0.5),
                                 self.draw.rect(1, 1, -0.5, -0.25, color="Gray", fill="#FC0"),
                                 self.draw.marker(1, 2, name="robot"),
                                 self.draw.text(0, 0, "two\nlines", size=500),
                                 self.draw.remove("robot"),
                                 self.draw.clear()))
        self.assertEqual({"op": "canvas", "bounds": [0.0, 2.0, 0.0, 1.0], "grid": 0.5, "background": "none"}, sent[0])
        self.assertEqual({"op": "rect", "x": 0.5, "y": 0.75, "w": 0.5, "h": 0.25, "color": "gray", "fill": "#fc0",
                          "width": 2.0}, sent[1])                       # a negative width or height is turned around
        self.assertEqual({"op": "marker", "points": [[1.0, 2.0]], "shape": "circle", "size": 10.0, "color": "black",
                          "name": "robot"}, sent[2])
        self.assertEqual(("two lines", 96), (sent[3]["text"], sent[3]["size"]))   # one line; size kept readable
        self.assertEqual([{"op": "remove", "name": "robot"}, {"op": "clear"}], sent[4:])

    def test_mistakes_are_explained(self):
        cases = [(lambda: self.draw.line(0, 0, "a", 1), "line: x of point 2 must be a number, not 'a'"),
                 (lambda: self.draw.line(0, 0, 1, float("nan")), "finite"),
                 (lambda: self.draw.marker(0, 0, shape="star"), "not one of circle"),
                 (lambda: self.draw.circle(0, 0, 1, color="bleu"), "is not a color"),
                 (lambda: self.draw.polygon([(0, 0), (1, 1)]), "at least 3 points"),
                 (lambda: self.draw.polyline([(0, 0), (1, 1, 2)]), "must be a pair"),
                 (lambda: self.draw.canvas(0, 1, 0), "all four"),
                 (lambda: self.draw.canvas(1, 0, 0, 1), "xmin < xmax"),
                 (lambda: self.draw.markers([(0, 0)] * 5001), "at most 5000")]
        for action, words in cases:
            with self.assertRaises(ValueError) as caught:
                messages(action)
            self.assertIn(words, str(caught.exception))

    def test_names_replace_and_save_svg(self):
        def make():
            self.draw.canvas(0, 4, 0, 2, grid=1)
            self.draw.marker(1, 1, shape="triangle", color="red", name="robot")
            self.draw.circle(2, 1, 0.5, fill="lightgreen")
            self.draw.marker(3, 1, shape="triangle", color="red", name="robot")
            self.draw.text(0.5, 0.5, "A & <B>")
        messages(make)
        with tempfile.TemporaryDirectory() as folder:
            path = os.path.join(folder, "map.svg")
            self.assertEqual(path, self.draw.save_svg(path))
            root = ElementTree.parse(path).getroot()
        self.assertEqual(("800", "420"), (root.get("width"), root.get("height")))   # 4 x 2 units at 190 pixels each
        polygons = root.findall(SVG + "polygon")
        self.assertEqual(1, len(polygons), "the named marker replaced the first one")
        self.assertTrue(polygons[0].get("points").startswith("590,"), "at x = 3: 20 + 3 * 190")
        circle = root.find(SVG + "circle")
        self.assertEqual(("400", "210", "95"), (circle.get("cx"), circle.get("cy"), circle.get("r")))  # y up
        self.assertEqual("A & <B>", root.findall(SVG + "text")[-1].text)

    def test_sectors_and_arcs(self):
        sent = messages(lambda: (self.draw.sector(0, 0, 1.5, 45, 27, fill="lightskyblue"),
                                 self.draw.sector(0, 0, 1, 0, 30, inner=0.5, angles="math"),
                                 self.draw.arc(1, 1, 0.5, -90, 90)))
        self.assertEqual({"op": "sector", "x": 0.0, "y": 0.0, "r": 1.5, "inner": 0.0, "direction": 45.0,
                          "spread": 27.0, "color": "black", "fill": "lightskyblue", "width": 2.0}, sent[0])
        self.assertEqual(90.0, sent[1]["direction"], "math 0 (to the right) is compass 90")
        self.assertEqual(270.0, sent[2]["direction"], "directions are sent from 0 to 360")
        # The view fits the sector's edge, not just its point: a wedge pointing right from (0, 0) reaches x = 1.5.
        only = runner_io.Drawing()
        messages(lambda: only.sector(0, 0, 1.5, 90, 20))
        self.assertAlmostEqual(1.5 + 0.075, only._view()[1])
        for action, words in [(lambda: self.draw.sector(0, 0, 1, 0, 360), "less than 360"),
                              (lambda: self.draw.sector(0, 0, 1, 0, 27, inner=1), "inner < r"),
                              (lambda: self.draw.arc(0, 0, 1, 0, 27, angles="radians"), 'angles must be "compass" or "math"')]:
            with self.assertRaises(ValueError) as caught:
                messages(action)
            self.assertIn(words, str(caught.exception))

    def test_opacity(self):
        sent = messages(lambda: (self.draw.sector(0, 0, 1, 0, 27, fill="skyblue", opacity=0.2),
                                 self.draw.marker(0, 0, opacity=1),
                                 self.draw.text(0, 0, "A > B", opacity=3)))
        self.assertEqual(0.2, sent[0]["opacity"])
        self.assertNotIn("opacity", sent[1], "solid is the default and is not sent")
        self.assertNotIn("opacity", sent[2], "kept from 0 to 1")
        svg = self.draw.svg()
        self.assertIn('stroke-linejoin="round" opacity="0.2"/>', svg)
        self.assertIn('fill="black">A &gt; B</text>', svg)
        with self.assertRaises(ValueError):
            messages(lambda: self.draw.line(0, 0, 1, 1, opacity="half"))

    def test_background(self):
        messages(lambda: self.draw.marker(0, 0))
        self.assertNotIn("<rect", self.draw.svg(), "transparent unless a background is set")
        messages(lambda: self.draw.canvas(background="Navy"))
        root = ElementTree.fromstring(self.draw.svg())
        self.assertEqual("navy", root[0].get("fill"), "the background is the first thing drawn")
        with self.assertRaises(ValueError):
            messages(lambda: self.draw.canvas(background="transparent-ish"))

    def test_save_and_load_carry_on(self):
        def make():
            self.draw.canvas(-1, 3, -1, 2, grid=0.5, background="ivory")
            self.draw.rect(0, 0, 2, 1, color="gray", fill="whitesmoke")
            self.draw.polyline([(0, 0), (1, 0.5), (2, 0)], color="royalblue", name="path")
            self.draw.text(0.1, 0.9, "kitchen & hall")
            self.draw.markers([(0.5, 0.5), (1.5, 0.5)], shape="x", color="red")
            self.draw.sector(1, 0.5, 0.8, 300, 27, fill="lightskyblue", inner=0.1, angles="math", name="cone",
                             opacity=0.25)
            self.draw.marker(1, 0.5, shape="triangle", name="robot")
        messages(make)
        with tempfile.TemporaryDirectory() as folder:
            path = os.path.join(folder, "maps", "room.json")         # the folder is made when needed
            self.assertEqual(path, self.draw.save(path))
            later = runner_io.Drawing()
            counts = []
            sent = messages(lambda: counts.append(later.load(path)))
        self.assertEqual([6], counts)
        self.assertEqual(self.draw.svg(), later.svg(), "the same drawing, settings and all")
        self.assertEqual(["clear", "canvas", "rect", "polyline", "text", "marker", "sector", "marker"],
                         [m["op"] for m in sent])
        messages(lambda: later.marker(2, 1, shape="triangle", name="robot"))      # names still replace
        self.assertEqual(1, later.svg().count("<polygon"))

    def test_load_explains_a_wrong_file(self):
        with tempfile.TemporaryDirectory() as folder:
            cases = [("notes.txt", "hello", "not JSON"),
                     ("other.json", '{"shapes": []}', "not a drawing saved by draw.save()"),
                     ("bad.json", '{"format": "runner_io drawing", "version": 1, "shapes": [{"op": "circle", "x": 0}]}',
                      "shape 1 could not be loaded")]
            for name, text, words in cases:
                path = os.path.join(folder, name)
                with open(path, "w") as file:
                    file.write(text)
                with self.assertRaises(ValueError) as caught:
                    messages(lambda: self.draw.load(path))
                self.assertIn(words, str(caught.exception))
            with self.assertRaises(OSError):
                self.draw.load(os.path.join(folder, "missing.json"))

    def test_fits_everything_drawn_without_canvas(self):
        messages(lambda: (self.draw.line(0, 0, 10, 0), self.draw.marker(5, 5)))
        root = ElementTree.fromstring(self.draw.svg())
        # x from 0 to 10 and y from 0 to 5, with 0.5 of room on each side: 11 x 6 units at 760 / 11 pixels each
        self.assertEqual(("800", "454.55"), (root.get("width"), root.get("height")))


class VideoTests(unittest.TestCase):

    def test_sends_the_port_and_path(self):
        out = io.StringIO()
        with contextlib.redirect_stdout(out):
            runner_io.video(8001)
            runner_io.video(8080, "/stream.mjpg")
        self.assertEqual(['@@runner video {"port": 8001, "path": "/video"}',
                          '@@runner video {"port": 8080, "path": "/stream.mjpg"}'], out.getvalue().splitlines())

    def test_rejects_what_the_app_cannot_open(self):
        for port in (0, 65536, "8001", 8001.0, True):
            with self.assertRaises(ValueError):
                runner_io.video(port)
        with self.assertRaises(ValueError):
            runner_io.video(8001, "video")


class ListenTests(unittest.TestCase):

    def setUp(self):
        self.folder = tempfile.mkdtemp()
        self.saved = os.environ.get("RUNNER_IO_HEARD_DIR")
        os.environ["RUNNER_IO_HEARD_DIR"] = self.folder
        self.listen = runner_io.Listener()

    def tearDown(self):
        if self.saved is None:
            os.environ.pop("RUNNER_IO_HEARD_DIR", None)
        else:
            os.environ["RUNNER_IO_HEARD_DIR"] = self.saved
        for name in os.listdir(self.folder):
            os.remove(os.path.join(self.folder, name))
        os.rmdir(self.folder)

    def deliver(self, number, phrase, finished=True):
        """As the app does: the next numbered file, renamed into place once written."""
        path = os.path.join(self.folder, "%06d.%s" % (number, "txt" if finished else "tmp"))
        with open(path, "w", encoding="utf-8") as file:
            file.write(phrase)

    def start(self, phrases):
        out = io.StringIO()
        with contextlib.redirect_stdout(out):
            self.listen.start(phrases)
        return out.getvalue()

    def test_start_asks_the_app_to_listen(self):
        self.assertEqual('@@runner listen {"phrases": ["stop", "go forward"]}\n', self.start(["stop", "  go   forward "]))
        self.assertEqual('@@runner listen {"phrases": null}\n', self.start(None))
        out = io.StringIO()
        with contextlib.redirect_stdout(out):
            self.listen.stop()
            self.listen.stop()                          # once is enough
        self.assertEqual("@@runner listen-stop \n", out.getvalue())

    def test_heard_returns_phrases_in_order_without_waiting(self):
        self.start(["stop", "go"])
        self.assertIsNone(self.listen.heard())
        self.deliver(2, "go")
        self.deliver(1, "stop")
        self.deliver(3, "half written", finished=False)
        self.assertEqual(["stop", "go", None], [self.listen.heard(), self.listen.heard(), self.listen.heard()])

    def test_start_forgets_earlier_phrases(self):
        self.deliver(1, "stop")
        self.start(["go"])
        self.assertIsNone(self.listen.heard())

    def test_wait(self):
        self.start(["stop"])
        began = time.monotonic()
        self.assertIsNone(self.listen.wait(0.2))
        self.assertLess(0.15, time.monotonic() - began)
        self.deliver(1, "stop")
        self.assertEqual("stop", self.listen.wait(5))

    def test_mistakes_are_explained(self):
        for phrases, words in [("stop", "not one string"), ([], "at least one phrase"), (["stop", " "], "must not be empty")]:
            with self.assertRaises(ValueError) as caught:
                self.start(phrases)
            self.assertIn(words, str(caught.exception))

    def test_says_when_not_run_from_the_app(self):
        del os.environ["RUNNER_IO_HEARD_DIR"]
        errors = io.StringIO()
        with contextlib.redirect_stderr(errors):
            self.start(["stop"])
        self.assertIn("only when the script runs from the Script Runner app", errors.getvalue())


class BoardTests(unittest.TestCase):
    """On a CircuitPython board, heard phrases and remote_execute() answers arrive as lines on the USB serial."""

    def setUp(self):
        self.incoming = []
        self.serial = runner_io._Serial()
        self.serial._available = lambda: bool(self.incoming)
        self.serial._read = lambda: self.incoming.pop(0)
        self.saved = (runner_io._BOARD, runner_io._serial)
        runner_io._BOARD, runner_io._serial = True, self.serial

    def tearDown(self):
        runner_io._BOARD, runner_io._serial = self.saved

    def send(self, text):
        self.incoming.extend(text)

    def test_heard_and_answers_share_the_serial(self):
        listen = runner_io.Listener()
        out = io.StringIO()
        with contextlib.redirect_stdout(out):
            listen.start(["go", "stop"])
            self.assertIsNone(listen.heard())
            self.send("@@runner heard go\rtyped text\r@@runner heard stop\r")
            self.assertEqual(["go", "stop", None], [listen.heard(), listen.heard(), listen.heard()])
            # A phrase heard during a call waits for heard(); an answer to another call is skipped.
            self.send('@@runner reply {"id": 99, "ok": true, "value": 0}\r@@runner heard go\r')
            call_id = runner_io._next_call_id[0] + 1
            self.send('@@runner reply {"id": %d, "ok": true, "value": [1, 2]}\r' % call_id)
            self.assertEqual([1, 2], runner_io.remote_execute("detect", 0.5))
            self.assertEqual("go", listen.heard())
            self.send('@@runner reply {"id": %d, "ok": false, "error": "boom"}\r' % (call_id + 1))
            with self.assertRaisesRegex(runner_io.RemoteExecutionError, "boom"):
                runner_io.remote_execute("bad")
            # start() forgets phrases heard before it.
            self.send("@@runner heard go\r")
            listen.start(["go"])
            self.assertIsNone(listen.heard())
            # Keys typed in the console (without Enter) before a phrase do not hide it.
            self.send("half typed@@runner heard go\r")
            self.assertEqual("go", listen.heard())
            # stop() keeps a phrase that arrives just after it for heard(), so input() reads only typed text.
            self.send("@@runner heard stop\r")
            listen.stop()
            self.assertEqual("stop", listen.heard())
            self.assertEqual([], self.incoming)
        self.assertIn('@@runner listen {"phrases": ["go", "stop"]}', out.getvalue())
        self.assertIn('@@runner call {"id": %d, "function": "detect", "args": [0.5]}' % call_id, out.getvalue())


if __name__ == "__main__":
    unittest.main()
