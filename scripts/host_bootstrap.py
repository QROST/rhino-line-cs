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


def finish_async(sender, args):
    if not our_process() or not os.path.exists(os.path.join(request, "loaded.json")):
        return
    doc = Rhino.RhinoDoc.ActiveDoc
    if not doc or not doc.Path or os.path.realpath(doc.Path) != expected or doc.Modified:
        return
    Rhino.RhinoApp.Idle -= finish_async
    Rhino.RhinoApp.RunScript("_Exit", False)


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
        if os.environ.get("LINE_CS_PROBE_SCENE") == "command-return":
            Rhino.RhinoApp.Idle += finish_async
        stage("calling-probe")
        Rhino.RhinoApp.RunScript("_LineCsHostProbe", False)
    except Exception:
        with open(os.path.join(request, "error.txt"), "w") as log:
            log.write(traceback.format_exc())
    if os.path.exists(os.path.join(request, "loaded.json")) and not doc.Modified:
        Rhino.RhinoApp.RunScript("_Exit", False)


stage("startup-script")
Rhino.RhinoApp.Idle += run_after_startup
