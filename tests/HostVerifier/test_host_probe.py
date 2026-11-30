import sys
from pathlib import Path
import unittest

sys.path.insert(0, str(Path(__file__).resolve().parents[2] / "scripts"))
from host_probe import verify


class ProbeTests(unittest.TestCase):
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
