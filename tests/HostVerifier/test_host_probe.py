import sys
from pathlib import Path
from subprocess import CompletedProcess
import unittest

sys.path.insert(0, str(Path(__file__).resolve().parents[2] / "scripts"))
from host_probe import exit_outcome, existing_rhinos, verify, verify_command_return, verify_document_lifecycle


class ProbeTests(unittest.TestCase):
    def test_existing_rhino_inventory_fails_closed(self):
        def inventory(code,out,err=""):
            return CompletedProcess(["pgrep"],code,out,err)
        self.assertEqual(existing_rhinos(inventory(1,""),False),[])
        self.assertEqual(existing_rhinos(inventory(0,"12\n13\n"),True),[12,13])
        for result,alongside in [(inventory(0,"12"),False),(inventory(0,""),True),
                (inventory(1,"12"),True),(inventory(0,"1"),True),(inventory(0,"12\nbad"),True),
                (inventory(1,"","permission denied"),True),(inventory(2,""),True)]:
            with self.subTest(result=result), self.assertRaises(RuntimeError):
                existing_rhinos(result,alongside)

    def test_post_command_receipt_requires_advancing_ticks_and_draws(self):
        keys = ("playReturned", "stopReturned", "naturalProgress", "downMoved", "upStopped",
                "spectator", "roundReturned", "roundCountdown", "gameplayChanged", "wireframe",
                "modeRestored", "cameraRestored", "documentRestored", "playerViewport")
        samples = [dict(Ms=i*300, Tick=i*18, Draws=i*10, Mode="wire", Paused=False) for i in range(8)]
        receipt = dict(passed=True, viewport="view", checks=dict.fromkeys(keys,True),
                       expectedWireframe="wire", startingMode="shaded", restoredMode="shaded", samples=samples)
        verify_command_return(receipt,"view")
        for field,value in [("Tick",3),("Draws",2),("Ms",0),("Mode","shaded"),("Paused",True)]:
            invalid = [dict(s, **{field:value}) for s in samples]
            with self.subTest(field=field), self.assertRaises(ValueError):
                verify_command_return(dict(receipt,samples=invalid),"view")
        for name,value in [("checks",{}),("restoredMode","wire"),("samples",samples[:5]),("viewport","other")]:
            with self.subTest(name=name), self.assertRaises(ValueError):
                verify_command_return(dict(receipt,**{name:value}),"view")

    def test_document_receipt_requires_point_and_real_close_event(self):
        loaded = dict(nonce="abc", pid=123, mvid="rhp", documentSerial=11)
        model = dict(id="3766cb7e-afeb-459e-a22d-be1a81ac3ce5", readBack=True,
                     deleted=True, gone=True, liveBefore=0, liveWithPoint=1, liveAfter=0,
                     tableAfter=1, eyeError=0.0)
        names = ("LineCsPlay", "LineCsStop", "Save", "LineCsPlay")
        receipt = dict(nonce="abc", pid=123, mvid="rhp", originalSerial=11, scratchSerial=12,
                       model=model, commands=[[n,"Success"] for n in names], beforeCloseCapture=1,
                       closeRequest=1, closedSerials=[12], openAfter=[11], sessionReleased=True,
                       afterCloseCapture=0, originalActive=True, originalObjects=0, originalModified=False)
        verify_document_lifecycle(receipt, loaded)
        for key,value in [("closedSerials",[11]),("originalSerial",12),("openAfter",[11,12]),
                          ("afterCloseCapture",1),("afterCloseCapture",False),("sessionReleased",False),
                          ("mvid","stale"),("commands",[]),("originalModified",True),
                          ("model",dict(model,readBack=False)),("model",dict(model,liveWithPoint=True))]:
            with self.subTest(key=key), self.assertRaises(ValueError):
                verify_document_lifecycle(dict(receipt, **{key:value}), loaded)

    def test_application_exit_is_distinct_from_runner_cleanup(self):
        self.assertEqual(exit_outcome(True, 0), "clean")
        self.assertEqual(exit_outcome(True, -6), "abnormal-exit")
        self.assertEqual(exit_outcome(True, None), "exit-timed-out")
        self.assertEqual(exit_outcome(False, None), "exit-not-requested")
        self.assertEqual(exit_outcome(False, -6), "abnormal-exit-before-request")
        self.assertEqual(exit_outcome(False, 0), "exited-without-request")

    def test_invalid_claims(self):
        expected = dict(mvid="a", buildId="b", artifactSha256="c")
        valid = dict(expected, uiThread=True, documentModified=False, documentObjectCount=0,
                     viewport="d641ac03-9771-49b3-b42b-aa9bd0ab2869", documentSerial=1, nonce="q", pid=13)
        verify(expected, valid, "q", 13)
        for key, value in [("uiThread","false"), ("documentModified",None), ("documentObjectCount",False),
                           ("nonce","old"), ("artifactSha256","old"), ("mvid","old"), ("buildId","old"),
                           ("pid",14), ("documentSerial",0), ("viewport","")]:
            with self.subTest(key=key), self.assertRaises(ValueError):
                verify(expected, dict(valid, **{key:value}), "q", 13)
        del valid["documentModified"]
        with self.assertRaises(ValueError):
            verify(expected, valid, "q", 13)

    def test_loaded_dependency_must_match_memory_and_disk(self):
        expected = dict(mvid="main-module", buildId="build", artifactSha256="main-sha",
            managedMvid={"LineCs.RhinoHost.rhp": "main-module", "GameCore.dll": "new-module"},
            runtimeSha256={"LineCs.RhinoHost.rhp":"main-sha", "GameCore.dll":"new-sha"})
        valid = dict(mvid="main-module", buildId="build", artifactSha256="main-sha", uiThread=True,
            documentModified=False, documentObjectCount=0, viewport="d641ac03-9771-49b3-b42b-aa9bd0ab2869",
            documentSerial=1, nonce="q", pid=13, runtime={
                "LineCs.RhinoHost.rhp": {"mvid":"main-module", "sha256":"main-sha"},
                "GameCore.dll": {"mvid":"new-module", "sha256":"new-sha"}})
        verify(expected, valid, "q", 13)
        for key in ("mvid","sha256"):
            stale = dict(valid["runtime"]["GameCore.dll"], **{key:"stale"})
            with self.subTest(key=key), self.assertRaises(ValueError):
                verify(expected, dict(valid, runtime=dict(valid["runtime"], **{"GameCore.dll": stale})), "q", 13)
        with self.assertRaises(ValueError):
            verify(expected, valid, "q", 13, "play")
