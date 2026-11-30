# Rhino IronPython startup script, evaluated only in the runner's blank document.
import os
import traceback
import Rhino
import scriptcontext as sc

request = os.environ["LINE_CS_PROBE_DIR"]
expected = os.path.join(request, "probe.3dm")


def run_after_startup(sender, args):
    # The startup script may run before macOS assigns a key window to the document.
    # Defer the command until the ordinary Rhino event loop is accepting input.
    Rhino.RhinoApp.Idle -= run_after_startup
    doc = Rhino.RhinoDoc.ActiveDoc
    if not doc or os.path.realpath(doc.Path) != expected:
        return
    try:
        result, plugin_id = Rhino.PlugIns.PlugIn.LoadPlugIn(os.environ["LINE_CS_PROBE_PLUGIN"])
        with open(os.path.join(request, "bootstrap.txt"), "w") as log:
            log.write(str(result) + " " + str(plugin_id) + "\n")
        Rhino.RhinoApp.RunScript("_LineCsHostProbe", False)
    except Exception:
        with open(os.path.join(request, "error.txt"), "w") as log:
            log.write(traceback.format_exc())
    if os.path.exists(os.path.join(request, "loaded.json")) and not doc.Modified:
        Rhino.RhinoApp.RunScript("_Exit", False)


if os.path.realpath(sc.doc.Path) == expected:
    Rhino.RhinoApp.Idle += run_after_startup
