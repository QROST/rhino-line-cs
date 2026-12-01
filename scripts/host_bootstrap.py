# Rhino IronPython startup script, evaluated only in the runner's blank document.
from collections import deque
import json
import os
import sys
import traceback


# Match complete WriteLine messages from PlaySession and MacInput. Exception text
# following the stopped prefix is never persisted. This module also runs under IronPython 2.
PAUSE_REASONS = ("Rhino lost focus", "dialog opened", "document lost focus", "menu opened",
                 "keyboard shortcut", "another window received input", "input released",
                 "document changed", "viewport changed", "activate the model window")
PAUSE_LINES = dict(("Paused (" + reason + ")  |  LineCsResume to play or LineCsStop to exit.", reason)
                   for reason in PAUSE_REASONS)
STOPPED = "session-stopped"
MARKER_LIMIT = 32


def session_markers(strings):
    result = deque(maxlen=MARKER_LIMIT)
    for value in strings:
        line = value.rstrip("\r\n")
        if line in PAUSE_LINES:
            result.append(PAUSE_LINES[line])
        elif line.startswith("Line CS session stopped: "):
            result.append(STOPPED)
    return list(result)


def read_session_diagnostics(path):
    try:
        with open(path) as source:
            data = json.loads(source.read(4096))
        if not isinstance(data, dict) or not isinstance(data.get("markers"), list):
            raise ValueError()
        status = data.get("status")
        if status not in ("captured", "capture-in-use", "capture-unavailable"):
            raise ValueError()
        markers = data["markers"]
        if len(markers) > MARKER_LIMIT or any(m not in PAUSE_REASONS + (STOPPED,) for m in markers):
            raise ValueError()
        if markers and status != "captured":
            raise ValueError()
        return dict(status=status, markers=markers)
    except (IOError, OSError, ValueError, TypeError, RuntimeError):
        return dict(status="not-recorded", markers=[])


class SessionCapture(object):
    def __init__(self, app):
        self.app = app
        self.status = "capture-unavailable"
        self.owns_buffer = False
        try:
            # Preserve any capture already owned by a different observer.
            if app.CommandWindowCaptureEnabled or len(app.CapturedCommandWindowStrings(False) or []) > 0:
                self.status = "capture-in-use"
                return
            app.CommandWindowCaptureEnabled = True
            self.owns_buffer = True
        except Exception:
            pass

    def finish(self):
        markers = []
        if self.owns_buffer:
            self.owns_buffer = False
            try:
                markers = session_markers(self.app.CapturedCommandWindowStrings(True) or [])
                self.status = "captured"
            except Exception:
                self.status = "capture-unavailable"
            finally:
                try:
                    self.app.CommandWindowCaptureEnabled = False
                except Exception:
                    self.status, markers = "capture-unavailable", []
        return dict(status=self.status, markers=markers)


capture = None


def finish_capture():
    global capture
    if capture is None:
        return
    observer, capture = capture, None
    try:
        result = observer.finish()
        path = os.path.join(request, "session-markers.json")
        with open(path + ".tmp", "w") as output:
            json.dump(result, output)
        os.rename(path + ".tmp", path)
    except Exception:
        # A diagnostic I/O or native capture failure must never suppress _Exit or a probe receipt.
        pass


def stage(message):
    with open(os.path.join(request, "stage.txt"), "a") as log:
        log.write(message + "\n")


def our_process():
    marker = os.path.join(request, "owner.pid")
    if not os.path.exists(marker):
        return False
    with open(marker) as owner:
        return owner.read().strip() == str(Process.GetCurrentProcess().Id)


identity_requested = False


def finish_async(sender, args):
    global identity_requested
    if not our_process() or Rhino.RhinoApp.InCommand:
        return
    doc = Rhino.RhinoDoc.ActiveDoc
    if not doc or not doc.Path or doc.Modified:
        return
    if not os.path.exists(os.path.join(request, "loaded.json")):
        if os.path.realpath(doc.Path) != expected:
            return
        if not identity_requested and os.environ.get("LINE_CS_PROBE_SCENE") == "document-lifecycle" and os.path.exists(os.path.join(request, "document.json")):
            identity_requested = True
            Rhino.RhinoApp.RunScript(doc.RuntimeSerialNumber, "_LineCsHostProbe", False)
        return
    # Only request application exit for the runner-owned, clean documents.
    for other in Rhino.RhinoDoc.OpenDocuments(False):
        if not other.Path or os.path.dirname(os.path.realpath(other.Path)) != request or other.Modified:
            return
    Rhino.RhinoApp.Idle -= finish_async
    finish_capture()
    stage("requesting-application-exit")
    with open(os.path.join(request, "exit-requested.txt"), "w") as marker:
        marker.write(str(Process.GetCurrentProcess().Id))
    Rhino.RhinoApp.RunScript(doc.RuntimeSerialNumber, "_Exit", False)


def run_after_startup(sender, args):
    global capture
    # The startup script may run before macOS assigns a key window to the document.
    # Defer the command until the ordinary Rhino event loop is accepting input.
    doc = Rhino.RhinoDoc.ActiveDoc
    if not our_process() or not doc or not doc.Path or doc.Modified or os.path.realpath(doc.Path) != expected:
        return
    Rhino.RhinoApp.Idle -= run_after_startup
    stage("scratch-active")
    try:
        if os.environ.get("LINE_CS_TEST_INSTALLED") == "1":
            stage("installed-command-discovery")
        else:
            stage("loading-plugin")
            result, plugin_id = Rhino.PlugIns.PlugIn.LoadPlugIn(os.environ["LINE_CS_PROBE_PLUGIN"])
            with open(os.path.join(request, "bootstrap.txt"), "w") as log:
                log.write(str(result) + " " + str(plugin_id) + "\n")
        capture = SessionCapture(Rhino.RhinoApp)
        Rhino.RhinoApp.Idle += finish_async
        if os.environ.get("LINE_CS_PROBE_SCENE") == "document-lifecycle":
            namespace = {}
            execfile(os.environ["LINE_CS_DOCUMENT_OBSERVER"], namespace)
            namespace["DocumentLifecycle"](doc, request)
            stage("armed-document-observer")
        else:
            stage("calling-probe")
            Rhino.RhinoApp.RunScript("_LineCsHostProbe", False)
    except Exception:
        finish_capture()
        with open(os.path.join(request, "error.txt"), "w") as log:
            log.write(traceback.format_exc())


# IronPython can execute this as a Rhino script scope. CPython imports the allowlist for the report.
if __name__ == "__main__" or sys.platform == "cli":
    from System.Diagnostics import Process
    import Rhino
    request = os.environ["LINE_CS_PROBE_DIR"]
    expected = os.path.join(request, "probe.3dm")
    stage("startup-script")
    Rhino.RhinoApp.Idle += run_after_startup
