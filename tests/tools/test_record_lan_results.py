import json
import sys
import tempfile
import unittest
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parents[2] / "tools" / "analysis"))
import record_lan as recorder


class RecordLanResultsTests(unittest.TestCase):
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
