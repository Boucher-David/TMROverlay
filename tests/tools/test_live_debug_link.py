import json
import struct
import unittest
from base64 import b64encode
from contextlib import redirect_stdout
from io import StringIO
from types import SimpleNamespace
from unittest.mock import patch

from tools.analysis import live_debug_link


class LiveDebugLinkTests(unittest.TestCase):
    def test_lan_watch_uses_the_link_token_and_matches_sdk_types(self):
        snapshot = {
            "generatedAtUtc": "2026-12-13T12:00:00Z",
            "raw": {
                "captureId": "capture-20261213-120000-000",
                "frame": {
                    "sessionTick": 121,
                    "payload": b64encode(struct.pack("<fii", 42.5, 3, -1)).decode(),
                },
                "schema": [
                    {"name": "FuelLevel", "typeName": "irFloat", "count": 1, "offset": 0},
                    {"name": "CarIdxPosition", "typeName": "irInt", "count": 2, "offset": 4},
                ],
            },
            "live": {
                "sourceId": "session-preview-race",
                "isConnected": True,
                "latestSample": {"sessionTick": 120},
            },
            "overlayModels": {"pit-wall": {"model": {"shouldRender": True}}},
            "diagnostics": {
                "recentOverlayFailures": [{"overlayId": "relative"}, {"overlayId": "flags"}],
            },
        }
        token = "a" * 48
        output = StringIO()
        with (
            patch.object(live_debug_link, "getpass", return_value=f"http://192.168.0.4:1234/#{token}"),
            patch.object(live_debug_link, "request", return_value=json.dumps(snapshot).encode()) as request,
            redirect_stdout(output),
        ):
            live_debug_link.watch_lan(SimpleNamespace(once=True), ["FuelLevel", "CarIdxPosition[1]"])

        self.assertEqual(request.call_args.args[1], "http://192.168.0.4:1234/api/live")
        self.assertEqual(request.call_args.kwargs["token"], token)
        evidence = json.loads(output.getvalue())
        self.assertEqual(evidence["raw"]["fields"], {"FuelLevel": 42.5, "CarIdxPosition[1]": -1})
        self.assertEqual(evidence["raw"]["sessionTick"], 121)
        self.assertEqual(evidence["interpreted"]["sessionTick"], 120)
        self.assertEqual(evidence["interpreted"]["sourceId"], "session-preview-race")
        self.assertEqual(evidence["latestOverlayFailure"]["overlayId"], "flags")
        self.assertTrue(evidence["overlayModels"]["pit-wall"]["shouldRender"])
        self.assertNotIn(token, output.getvalue())
