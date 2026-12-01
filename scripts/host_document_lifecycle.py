# IronPython fixture observer, loaded by the runner. Runs from ordinary Rhino idle
# after command return against the installed plugin; never calls a game handler.
import ctypes
import json
import os
import shutil
import traceback
from System import AppDomain, Guid
from System.Diagnostics import Process, Stopwatch
from System.Reflection import BindingFlags
import Rhino
from Rhino import RhinoApp, RhinoDoc
from Rhino.Commands import Command, Result
from Rhino.DocObjects import ObjectEnumeratorSettings
from Rhino.Geometry import Point3d


class DocumentLifecycle(object):
    def __init__(self, original, directory):
        self.original = original
        self.directory = directory
        self.path = os.path.join(directory, "modeling.3dm")
        self.doc = None
        self.serial = 0
        self.phase = "open"
        self.busy = False
        self.clock = Stopwatch.StartNew()
        self.log = {"commands": [], "closedSerials": [], "pid": Process.GetCurrentProcess().Id,
                    "nonce": os.path.basename(directory), "originalSerial": int(original.RuntimeSerialNumber)}
        self.flags = BindingFlags.Static | BindingFlags.NonPublic
        self.lib = ctypes.CDLL(os.path.join(directory, "liblinecstestevents.dylib"))
        self.lib.linecs_test_close_fixture.argtypes = (ctypes.c_void_p, ctypes.c_char_p)
        self.lib.linecs_test_close_fixture.restype = ctypes.c_int
        RhinoDoc.CloseDocument += self.on_close
        Command.EndCommand += self.on_end
        RhinoApp.Idle += self.on_idle

    def on_close(self, sender, event):
        self.log["closedSerials"].append(int(event.DocumentSerialNumber))

    def on_end(self, sender, event):
        if event.DocumentRuntimeSerialNumber == self.serial:
            self.log["commands"].append([str(event.CommandEnglishName), str(event.CommandResult)])

    def owned(self):
        active = RhinoDoc.ActiveDoc
        return active and active.RuntimeSerialNumber == self.serial and os.path.realpath(active.Path) == self.path

    def command(self, name, next_phase):
        if not self.owned():
            raise RuntimeError("Fixture is not the active document")
        self.phase = next_phase
        if not RhinoApp.RunScript(self.serial, "_" + name, False):
            raise RuntimeError("Failed to request " + name)

    def session(self):
        return self.session_prop.GetValue(None, None)

    def captured(self):
        return int(self.input_status.Invoke(None, None))

    def playing(self):
        game = self.session()
        if game is None or self.captured() != 1:
            return False
        snap = game.GetType().GetProperty("Snapshot", BindingFlags.Instance | BindingFlags.NonPublic)
        return snap.GetValue(game, None).Tick > 0

    def on_idle(self, sender, args):
        if self.busy or RhinoApp.InCommand != 0:
            return
        self.busy = True
        try:
            if self.clock.Elapsed.TotalSeconds > 22:
                raise RuntimeError("Document fixture timed out at " + self.phase)
            if self.phase == "open":
                if RhinoDoc.ActiveDoc.RuntimeSerialNumber != self.original.RuntimeSerialNumber:
                    raise RuntimeError("Runner no longer owns the active document")
                shutil.copyfile(self.original.Path, self.path)
                self.doc, already_open = RhinoDoc.Open(self.path)
                if already_open or not self.doc or os.path.realpath(self.doc.Path) != self.path:
                    raise RuntimeError("Could not open the new runner-owned copy")
                self.serial = self.doc.RuntimeSerialNumber
                self.log["scratchSerial"] = int(self.serial)
                RhinoApp.SetFocusToMainWindow(self.doc)
                self.phase = "start"
            elif self.phase == "start" and self.owned():
                self.eye = self.doc.Views.ActiveView.ActiveViewport.CameraLocation
                self.command("LineCsPlay", "playing")
            elif self.phase == "playing" and ["LineCsPlay","Success"] in self.log["commands"]:
                assembly = next(a for a in AppDomain.CurrentDomain.GetAssemblies()
                                if not a.IsDynamic and os.path.basename(a.Location) == "LineCs.RhinoHost.rhp")
                self.log["mvid"] = str(assembly.ManifestModule.ModuleVersionId)
                self.session_prop = assembly.GetType("LineCs.RhinoHost.PlaySession").GetProperty("Current", self.flags)
                self.input_status = assembly.GetType("LineCs.RhinoHost.MacInput").GetMethod("Status", self.flags)
                if self.playing():
                    self.command("LineCsStop", "model")
            elif self.phase == "model" and ["LineCsStop","Success"] in self.log["commands"]:
                if not self.owned() or self.session() is not None or self.captured() != 0:
                    raise RuntimeError("Stopped game still owns the scratch document")
                table = self.doc.Objects
                settings = ObjectEnumeratorSettings()
                settings.HiddenObjects = True
                settings.DeletedObjects = False
                model = self.log["model"] = {"liveBefore": table.ObjectCount(settings), "tableBefore": table.Count}
                p = Point3d(7,11,13)
                object_id = table.AddPoint(p)
                obj = table.FindId(object_id)
                model.update(id=str(object_id), readBack=object_id != Guid.Empty and obj is not None
                             and obj.Geometry.Location.DistanceTo(p) < 1e-7, liveWithPoint=table.ObjectCount(settings))
                model["deleted"] = table.Delete(object_id, True)
                model.update(gone=table.FindId(object_id) is None, liveAfter=table.ObjectCount(settings),
                             tableAfter=table.Count, eyeError=self.doc.Views.ActiveView.ActiveViewport.CameraLocation.DistanceTo(self.eye))
                # Save only this disposable copy, through the ordinary Rhino command,
                # so its real window can close without a save prompt.
                self.command("Save", "restart")
            elif self.phase == "restart" and ["Save","Success"] in self.log["commands"]:
                if self.doc.Modified:
                    raise RuntimeError("Scratch copy is still marked modified after Save")
                self.command("LineCsPlay", "close")
            elif self.phase == "close" and self.log["commands"].count(["LineCsPlay","Success"]) == 2 and self.playing():
                if not self.owned() or self.doc.Modified:
                    raise RuntimeError("Cannot close an unowned or modified window")
                self.log["beforeCloseCapture"] = self.captured()
                self.phase = "closed"
                handle = Rhino.UI.RhinoEtoApp.MainWindowForDocument(self.doc).NativeHandle.ToInt64()
                self.log["closeRequest"] = int(self.lib.linecs_test_close_fixture(handle, self.path.encode("utf-8")))
                if self.log["closeRequest"] != 1:
                    raise RuntimeError("Cocoa refused to close the expected document window")
            elif self.phase == "closed" and int(self.serial) in self.log["closedSerials"]:
                ui_docs = [int(d.RuntimeSerialNumber) for d in RhinoDoc.OpenDocuments(False)]
                if int(self.serial) in ui_docs or RhinoDoc.ActiveDoc is None:
                    return
                self.log.update(openAfter=ui_docs, sessionReleased=self.session() is None, afterCloseCapture=self.captured(),
                                originalActive=RhinoDoc.ActiveDoc.RuntimeSerialNumber == self.original.RuntimeSerialNumber,
                                originalObjects=self.original.Objects.Count, originalModified=self.original.Modified)
                self.finish()
        except Exception:
            self.log["error"] = traceback.format_exc()
            self.finish()
        finally:
            self.busy = False

    def finish(self):
        RhinoApp.Idle -= self.on_idle
        Command.EndCommand -= self.on_end
        RhinoDoc.CloseDocument -= self.on_close
        self.log.update(lastStage=self.phase, elapsedMs=int(self.clock.ElapsedMilliseconds))
        path = os.path.join(self.directory, "document.json")
        with open(path + ".tmp", "w") as output:
            json.dump(self.log, output)
        os.rename(path + ".tmp", path)
        if RhinoDoc.ActiveDoc is not None and RhinoDoc.ActiveDoc.RuntimeSerialNumber != self.original.RuntimeSerialNumber:
            RhinoApp.SetFocusToMainWindow(self.original)
