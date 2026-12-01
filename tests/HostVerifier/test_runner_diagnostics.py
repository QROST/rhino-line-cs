import json
import os
import sys
import tempfile
import unittest
from pathlib import Path
from types import SimpleNamespace
from unittest.mock import patch

sys.path.insert(0, str(Path(__file__).resolve().parents[2] / "scripts"))
import host_bootstrap as bootstrap
import host_probe


class MapInputTests(unittest.TestCase):
    def test_missing_maps_write_receipt_without_queue_build_or_host_launch(self):
        for scene, missing in (("maps", "LINECS_DUST2_BSP"), ("iceworld", "LINECS_ICEWORLD_BSP"),
                               ("soak", "LINECS_ICEWORLD_BSP")):
            for installed in ("0", "1"):
                with self.subTest(scene=scene, installed=installed), tempfile.TemporaryDirectory() as tmp:
                    present = Path(tmp) / "fixture.bsp"
                    present.touch()
                    absent = str(Path(tmp) / "private-path-does-not-exist.bsp")
                    env = {"LINECS_ICEWORLD_BSP": str(present), "LINECS_DUST2_BSP": str(present),
                           missing: absent, "LINE_CS_TEST_INSTALLED": installed}
                    output = Path(tmp) / "receipts" / "result.json"
                    with patch.dict(os.environ, env, clear=True), patch.object(host_probe.fcntl, "flock") as lock, \
                            patch.object(host_probe, "run_host") as host:
                        self.assertFalse(host_probe.probe(output, 2, scene, Path(tmp)/"unpacked"))
                    lock.assert_not_called()
                    host.assert_not_called()
                    receipt = json.loads(output.read_text())
                    self.assertEqual(receipt["loadMethod"], "installed-command-discovery" if installed == "1"
                                     else "explicit-plugin-path")
                    self.assertEqual(receipt["mapInputs"][missing], "not-a-file")
                    self.assertEqual(receipt["failureStage"], "map-preflight")
                    self.assertEqual(receipt["scenarioResult"], "not-run")
                    self.assertEqual(receipt["hostOccupancySeconds"], 0)
                    self.assertIs(receipt["hostLaunched"], False)
                    self.assertEqual(receipt["applicationExitOutcome"], "not-started")
                    self.assertNotIn(absent, output.read_text())

    def test_required_files_and_normalized_environment_follow_scene(self):
        with tempfile.TemporaryDirectory() as tmp:
            ice = Path(tmp) / "map with spaces.bsp"
            ice.touch()
            env = {"LINECS_ICEWORLD_BSP": os.path.relpath(ice), "LINECS_DUST2_BSP": tmp}
            self.assertEqual(host_probe.map_inputs("maps", env),
                             ({"LINECS_ICEWORLD_BSP":str(ice.resolve())},
                              {"LINECS_ICEWORLD_BSP":"ready","LINECS_DUST2_BSP":"not-a-file"}))
            for scene in ("iceworld", "soak"):
                self.assertEqual(host_probe.map_inputs(scene, env),
                                 ({"LINECS_ICEWORLD_BSP": str(ice.resolve())}, {"LINECS_ICEWORLD_BSP":"ready"}))
            self.assertEqual(host_probe.map_inputs("maps", {"LINECS_ICEWORLD_BSP":"   "})[1],
                             {"LINECS_ICEWORLD_BSP":"not-configured", "LINECS_DUST2_BSP":"not-configured"})
            for scene in ("load", "render", "play", "command-return", "document-lifecycle"):
                self.assertEqual(host_probe.map_inputs(scene, env), ({}, {}))


class FakeCommandWindow:
    def __init__(self, enabled=False, entries=()):
        self.CommandWindowCaptureEnabled = enabled
        self.entries = list(entries)

    def CapturedCommandWindowStrings(self, clear):
        result = list(self.entries)
        if clear:
            self.entries.clear()
        return result


class SessionMarkerTests(unittest.TestCase):
    def test_only_exact_plugin_messages_survive_and_exception_details_are_dropped(self):
        pause = "Paused (menu opened)  |  LineCsResume to play or LineCsStop to exit."
        output = ["Command: " + pause, "Unknown command", pause + " private-file-name", "Some other output\n"+pause,
                  "Paused (private-document)  |  LineCsResume to play or LineCsStop to exit.",
                  pause + "\r\n", "Line CS session stopped: personal document path\nprivate stack trace", pause]
        self.assertEqual(bootstrap.session_markers(output), ["menu opened", "session-stopped", "menu opened"])
        self.assertEqual(len(bootstrap.session_markers([pause]*100)), bootstrap.MARKER_LIMIT)

    def test_capture_releases_its_buffer_and_preserves_existing_capture(self):
        own = FakeCommandWindow()
        capture = bootstrap.SessionCapture(own)
        self.assertTrue(own.CommandWindowCaptureEnabled)
        own.entries.extend(["non-game text", "Line CS session stopped: private error"])
        self.assertEqual(capture.finish(), {"status":"captured", "markers":["session-stopped"]})
        self.assertFalse(own.CommandWindowCaptureEnabled)
        self.assertEqual(own.entries, [])
        for active in (False, True):
            existing = FakeCommandWindow(active, ["private older text"])
            self.assertEqual(bootstrap.SessionCapture(existing).finish(), {"status":"capture-in-use", "markers":[]})
            self.assertEqual(existing.CommandWindowCaptureEnabled, active)
            self.assertEqual(existing.entries, ["private older text"])

    def test_dedicated_installed_command_writes_only_filtered_receipt(self):
        class Idle:
            def __iadd__(self, callback): return self
            def __isub__(self, callback): return self

        with tempfile.TemporaryDirectory() as root:
            request = os.path.realpath(root)
            expected = os.path.join(request, "probe.3dm")
            app = FakeCommandWindow()
            app.Idle = Idle()
            issued = []
            def command(*args):
                issued.append(args[-2])
                return True
            app.RunScript = command
            app.InCommand = False
            doc = SimpleNamespace(Path=expected, Modified=False, RuntimeSerialNumber=42)
            rhino = SimpleNamespace(RhinoApp=app, RhinoDoc=SimpleNamespace(ActiveDoc=doc, OpenDocuments=lambda ui:[doc]))
            process = SimpleNamespace(GetCurrentProcess=lambda: SimpleNamespace(Id=123))
            with patch.object(bootstrap, "Rhino", rhino, create=True), \
                 patch.object(bootstrap, "request", request, create=True), \
                 patch.object(bootstrap, "expected", expected, create=True), \
                 patch.object(bootstrap, "Process", process, create=True), \
                 patch.object(bootstrap, "our_process", return_value=False) as owner, \
                 patch.dict(os.environ, {"LINE_CS_TEST_INSTALLED":"1", "LINE_CS_PROBE_SCENE":"maps"}):
                bootstrap.run_after_startup(None, None)
                self.assertEqual(issued, [])
                owner.return_value = True
                doc.Path = os.path.join(request, "wrong.3dm")
                bootstrap.run_after_startup(None, None)
                self.assertEqual(issued, [])
                doc.Path = expected
                bootstrap.run_after_startup(None, None)
                self.assertEqual(issued, ["_LineCsHostProbe"])
                self.assertTrue(app.CommandWindowCaptureEnabled)
                # RunScript may return before the scheduled command actually runs.
                app.entries.extend(["sensitive note", "Line CS session stopped: confidential error"])
                (Path(request)/"loaded.json").touch()
                bootstrap.finish_async(None, None)
            self.assertEqual(issued, ["_LineCsHostProbe", "_Exit"])
            self.assertFalse(app.CommandWindowCaptureEnabled)
            result = Path(request) / "session-markers.json"
            self.assertEqual(bootstrap.read_session_diagnostics(result), {"status":"captured", "markers":["session-stopped"]})
            for file in Path(request).iterdir():
                self.assertNotIn("sensitive", file.read_text())
                self.assertNotIn("confidential", file.read_text())

    def test_failed_diagnostics_do_not_suppress_normal_exit(self):
        class Idle:
            def __isub__(self, callback): return self

        for failure in ("read", "disable", "write"):
            with self.subTest(failure=failure), tempfile.TemporaryDirectory() as directory:
                path = Path(directory).resolve()
                doc = SimpleNamespace(Path=str(path/"probe.3dm"), Modified=False, RuntimeSerialNumber=4)
                class FailingWindow(FakeCommandWindow):
                    def CapturedCommandWindowStrings(self, clear):
                        if clear and failure == "read":
                            raise OSError("private read failure")
                        return super().CapturedCommandWindowStrings(clear)
                    def __setattr__(self, name, value):
                        if (name=="CommandWindowCaptureEnabled" and not value and
                                getattr(self,name,False) and failure=="disable"):
                            raise OSError("private release failure")
                        super().__setattr__(name,value)
                app = FailingWindow()
                issued = []
                app.InCommand, app.Idle = False, Idle()
                app.RunScript = lambda serial,name,echo: issued.append(name)
                rhino = SimpleNamespace(RhinoApp=app, RhinoDoc=SimpleNamespace(ActiveDoc=doc,OpenDocuments=lambda _: [doc]))
                process = SimpleNamespace(GetCurrentProcess=lambda: SimpleNamespace(Id=123))
                (path/"loaded.json").touch()
                if failure=="write":
                    (path/"session-markers.json.tmp").mkdir()
                with patch.object(bootstrap, "capture", bootstrap.SessionCapture(app)), \
                     patch.object(bootstrap,"request",str(path),create=True), \
                     patch.object(bootstrap,"Rhino",rhino,create=True), \
                     patch.object(bootstrap,"Process",process,create=True), \
                     patch.object(bootstrap,"our_process",return_value=True):
                    bootstrap.finish_async(None, None)
                self.assertEqual(issued, ["_Exit"])
                self.assertEqual((path/"exit-requested.txt").read_text(), "123")
                saved = bootstrap.read_session_diagnostics(path/"session-markers.json")
                self.assertEqual(saved["status"], "not-recorded" if failure=="write" else "capture-unavailable")
                self.assertFalse(saved["markers"])

    def test_report_will_not_echo_unrecognized_sidecar_content(self):
        fallback = {"status":"not-recorded", "markers":[]}
        with tempfile.TemporaryDirectory() as root:
            p = Path(root) / "session-markers.json"
            self.assertEqual(bootstrap.read_session_diagnostics(p), fallback)
            for data in (["unrelated"], {"status":"private name","markers":[]},
                         {"status":"captured", "markers":["file contents"]},
                         {"status":"capture-in-use", "markers":["menu opened"]}):
                p.write_text(json.dumps(data))
                self.assertEqual(bootstrap.read_session_diagnostics(p), fallback)
            p.write_text(json.dumps({"status":"captured","markers":[],"private":"omit this"}))
            self.assertEqual(bootstrap.read_session_diagnostics(p), {"status":"captured","markers":[]})
