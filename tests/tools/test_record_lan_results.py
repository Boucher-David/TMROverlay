import json
import sys
import tempfile
import unittest
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parents[2] / "tools" / "analysis"))
import record_lan as recorder


class RecordLanResultsTests(unittest.TestCase):
    def test_active_mirror_downloads_session_yaml_and_retries_after_the_file_appears(self):
        capture_id = "capture-20261213-120000-000"
        payload_bytes = 4
        file_header = recorder.FILE_HEADER.pack(b"TMRCAP01", 1, 60, payload_bytes, 1, 0)
        frame = recorder.FRAME_HEADER.pack(0, 0, 100, 86, 10.0, payload_bytes) + b"TEST"

        class Link:
            calls = []
            next_yaml_available = False

            def get(self, path, byte_range=None):
                self.calls.append(path)
                headers = {"x-tmr-capture-id": capture_id}
                if path.endswith("telemetry.bin") and byte_range == "0-31":
                    return 206, headers, file_header
                if path.endswith("telemetry.bin"):
                    last = len(file_header) + len(frame)
                    return 206, headers | {"content-range": f"bytes 32-{last - 1}/{last}"}, frame
                assert path.endswith("session-0086.yaml")
                if not self.next_yaml_available:
                    return 404, headers, b""
                return 200, headers, b"SessionInfo:\n CurrentSessionNum: 2\n"

        link = Link()
        updates, attempts = set(), {}
        with tempfile.TemporaryDirectory() as directory:
            capture = Path(directory) / capture_id
            recorder.mirror(link, capture, updates)
            self.assertEqual(updates, {86})
            recorder.mirror_session_snapshots(link, capture, updates, attempts, now=1)
            recorder.mirror_session_snapshots(link, capture, updates, attempts, now=2)
            self.assertEqual(len(link.calls), 3)
            link.next_yaml_available = True
            recorder.mirror_session_snapshots(link, capture, updates, attempts, now=6)
            self.assertEqual(updates, set())
            self.assertIn("CurrentSessionNum: 2", (capture / "session-info/session-0086.yaml").read_text())

    def test_late_results_are_archived_under_the_original_capture_and_updated(self):
        capture_id = "capture-20261213-120000-000"
        artifact = {
            "id": "track-map-result", "relativePath": "post-session/track-map-result.json",
            "lastModifiedUtc": "2026-12-13T20:00:00Z",
        }

        class Link:
            payload = b'{"state":"pending"}'
            download_count = 0

            def get(self, path, byte_range=None):
                size = len(self.payload)
                if path == "/api/results":
                    manifest = {"schemaVersion": 1, "captures": [{
                        "captureId": capture_id, "artifacts": [artifact | {"bytes": size}],
                    }]}
                    return 200, {}, json.dumps(manifest).encode()
                assert path == f"/api/results/{capture_id}/track-map-result"
                assert byte_range == f"0-{size - 1}"
                self.download_count += 1
                return 206, {"x-tmr-capture-id": capture_id, "content-range": f"bytes 0-{size - 1}/{size}"}, self.payload

        link = Link()
        revisions = {}
        with tempfile.TemporaryDirectory() as directory:
            output = Path(directory)
            recorder.mirror_results(link, output, {"capture-20261213-130000-000"}, revisions)
            self.assertEqual(link.download_count, 0)
            recorder.mirror_results(link, output, {capture_id}, revisions)
            recorder.mirror_results(link, output, {capture_id}, revisions)
            self.assertEqual(link.download_count, 1)

            artifact["lastModifiedUtc"] = "2026-12-13T20:01:00Z"
            link.payload = b'{"state":"generated"}'
            recorder.mirror_results(link, output, {capture_id}, revisions)
            result = output / "captures" / capture_id / artifact["relativePath"]
            self.assertEqual(json.loads(result.read_text())["state"], "generated")
            self.assertEqual(link.download_count, 2)
