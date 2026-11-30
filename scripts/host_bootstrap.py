# Rhino IronPython startup script, evaluated only in the runner's blank document.
import os
import traceback
import Rhino
import scriptcontext as sc

request = os.environ["LINE_CS_PROBE_DIR"]
if os.path.realpath(sc.doc.Path) == os.path.join(request, "probe.3dm"):
    try:
        result, plugin_id = Rhino.PlugIns.PlugIn.LoadPlugIn(os.environ["LINE_CS_PROBE_PLUGIN"])
        with open(os.path.join(request, "bootstrap.txt"), "w") as log:
            log.write(str(result) + " " + str(plugin_id) + "\n")
        Rhino.RhinoApp.RunScript("_LineCsHostProbe", False)
    except Exception:
        with open(os.path.join(request, "error.txt"), "w") as log:
            log.write(traceback.format_exc())
    if os.path.exists(os.path.join(request, "loaded.json")) and not sc.doc.Modified:
        Rhino.RhinoApp.RunScript("_Exit", False)
