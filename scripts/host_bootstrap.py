# Rhino IronPython startup script, evaluated only in the runner's blank document.
import os
import traceback
from System.Diagnostics import Process
import Rhino
import scriptcontext as sc

request = os.environ["LINE_CS_PROBE_DIR"]
expected = os.path.join(request, "probe.3dm")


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
    stage("requesting-application-exit")
    with open(os.path.join(request, "exit-requested.txt"), "w") as marker:
        marker.write(str(Process.GetCurrentProcess().Id))
    Rhino.RhinoApp.RunScript(doc.RuntimeSerialNumber, "_Exit", False)


def run_after_startup(sender, args):
    # The startup script may run before macOS assigns a key window to the document.
    # Defer the command until the ordinary Rhino event loop is accepting input.
    doc = Rhino.RhinoDoc.ActiveDoc
    if not our_process() or not doc or not doc.Path or os.path.realpath(doc.Path) != expected:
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
        with open(os.path.join(request, "error.txt"), "w") as log:
            log.write(traceback.format_exc())


stage("startup-script")
Rhino.RhinoApp.Idle += run_after_startup
