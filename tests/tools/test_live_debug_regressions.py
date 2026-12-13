from __future__ import annotations

import json
import struct
import subprocess
import sys
import tempfile
import unittest
from pathlib import Path


REPO_ROOT = Path(__file__).resolve().parents[2]
VALIDATOR = REPO_ROOT / "tools" / "analysis" / "validate_live_debug_regressions.py"


class LiveDebugRegressionTests(unittest.TestCase):
    def test_captured_window_and_graph_regressions_fail(self):
        with tempfile.TemporaryDirectory() as directory:
            journal = Path(directory) / "live.jsonl"
            write_journal(journal, [window_and_graph(100, bad=True), window_and_graph(160, bad=True)])

            code, report = validate(journal)

        self.assertEqual(2, code)
        failed = {name for name, check in report["checks"].items() if check["status"] == "fail"}
        self.assertEqual({
            "relative-visible-opacity", "relative-visibility-diagnostic", "standings-clock-only-window",
            "gap-focused-class-only", "gap-conflict-is-not-zero",
        }, failed)
        self.assertEqual(160, report["checks"]["relative-visible-opacity"]["examples"][0]["sdkTick"])

    def test_initial_fade_and_real_leader_zero_do_not_fail(self):
        with tempfile.TemporaryDirectory() as directory:
            journal = Path(directory) / "live.jsonl"
            first, second = window_and_graph(100), window_and_graph(160)
            first["diagnostics"]["windows"]["overlays"][0]["opacity"] = 0
            write_journal(journal, [first, second])

            code, report = validate(journal)

        self.assertEqual(0, code)
        self.assertEqual(0, report["statusCounts"].get("fail", 0))
        self.assertEqual("pass", report["checks"]["relative-visible-opacity"]["status"])
        self.assertEqual("pass", report["checks"]["gap-focused-class-only"]["status"])
        self.assertEqual("blocked", report["checks"]["gap-conflict-is-not-zero"]["status"])

    def test_clock_only_waits_for_paired_native_model_in_older_capture(self):
        row = window_and_graph(100)
        native = row["diagnostics"]["windows"]["overlays"][1]
        native.update(actualVisible=True, opacity=0, surfaceHeight=313, modelShouldRender=False,
                      inputTransparent=True, modelTelemetrySequence=99)
        row["diagnostics"]["performance"]["overlayWindows"] = [
            {"overlayId": "standings", "visible": True, "opacity": 1, "width": 600,
             "height": 313, "inputTransparent": False},
        ]
        with tempfile.TemporaryDirectory() as directory:
            journal = Path(directory) / "live.jsonl"
            write_journal(journal, [row])
            code, report = validate(journal, "--require", "standings-clock-only-window")

        self.assertEqual(2, code)
        self.assertEqual(["standings-clock-only-window"], report["requiredButBlocked"])
        self.assertEqual("blocked", report["checks"]["standings-clock-only-window"]["status"])
        self.assertEqual(1, report["observations"]["standings-clock-only-unpaired-native-model"])

    def test_native_clock_only_semantics_compare_the_applied_window_region(self):
        row = window_and_graph(100)
        row["overlayModels"].pop("standings")
        native = row["diagnostics"]["windows"]["overlays"][1]
        native.update(standingsHeaderOnlyHeight=40, surfaceHeight=40, appliedRegionHeight=313)
        with tempfile.TemporaryDirectory() as directory:
            journal = Path(directory) / "live.jsonl"
            write_journal(journal, [row])
            code, report = validate(journal)

        self.assertEqual(2, code)
        check = report["checks"]["standings-clock-only-window"]
        self.assertEqual("fail", check["status"])
        self.assertEqual(313, check["examples"][0]["nativeHeight"])

    def test_raw_join_requires_session_update_and_uses_reference_lap_distance(self):
        with tempfile.TemporaryDirectory() as directory:
            root = Path(directory)
            capture = root / "captures" / "capture-fixture"
            capture.mkdir(parents=True)
            (capture / "capture-manifest.json").write_text('{"frameCount": 0}')
            fields = [
                {"name": "PlayerCarIdx", "offset": 0, "typeName": "irInt", "byteSize": 4},
                {"name": "CamCarIdx", "offset": 4, "typeName": "irInt", "byteSize": 4},
                {"name": "CarIdxLapDistPct", "offset": 8, "typeName": "irFloat", "byteSize": 4},
            ]
            (capture / "telemetry-schema.json").write_text(json.dumps(fields))
            header = struct.pack("<8siiiiq", b"TMRCAP01", 1, 60, 12, len(fields), 0)
            first = struct.pack("<qiiidi", 1, 1, 100, 1, 10.0, 12) + struct.pack("<iif", 7, 0, 0.5)
            latest = struct.pack("<qiiidi", 2, 2, 100, 2, 10.0, 12) + struct.pack("<iif", 0, 0, -1.0)
            (capture / "telemetry.bin").write_bytes(header + first + latest)
            row = {
                "raw": {"captureId": "capture-fixture", "frame": {"sessionTick": 99}},
                "live": {
                    "latestSample": {"sessionTick": 100, "sessionInfoUpdate": 2, "playerCarIdx": 0, "lapDistPct": 0},
                    "models": {"reference": {"focusCarIdx": 0}},
                },
            }
            write_journal(root / "live.jsonl", [row])

            code, report = validate(root)
            row["live"]["latestSample"]["playerCarIdx"] = 1
            write_journal(root / "live.jsonl", [row])
            bad_code, bad_report = validate(root)

        self.assertEqual(0, code)
        self.assertEqual(1, report["checks"]["exact-raw-to-normalized"]["checked"])
        self.assertEqual("pass", report["checks"]["exact-raw-to-normalized"]["status"])
        self.assertEqual(1, report["observations"]["provisional-manifest-count"])
        self.assertEqual(2, bad_code)
        self.assertEqual(["PlayerCarIdx"], bad_report["checks"]["exact-raw-to-normalized"]["examples"][0]["fieldMismatches"])

    def test_native_radar_warnings_join_the_frame_that_was_painted(self):
        with tempfile.TemporaryDirectory() as directory:
            root = Path(directory)
            capture = root / "captures" / "capture-fixture"
            capture.mkdir(parents=True)
            fields = [{"name": "CarLeftRight", "offset": 0, "typeName": "irInt", "byteSize": 4}]
            (capture / "telemetry-schema.json").write_text(json.dumps(fields))
            header = struct.pack("<8siiiiq", b"TMRCAP01", 1, 60, 4, len(fields), 0)
            painted = struct.pack("<qiiidi", 1, 1, 100, 1, 10.0, 4) + struct.pack("<i", 2)
            latest = struct.pack("<qiiidi", 2, 2, 101, 1, 10.1, 4) + struct.pack("<i", 3)
            (capture / "telemetry.bin").write_bytes(header + painted + latest)
            paint = {
                "paintedAtUtc": "2026-12-13T22:38:01Z", "drawn": True, "preview": False,
                "hasCarLeft": True, "hasCarRight": False,
                "input": {"sourceId": "capture-fixture-g000001", "telemetrySequence": 99,
                          "sessionTick": 100, "sessionInfoUpdate": 1, "sdkCarLeftRight": 2,
                          "playerCarIdx": 3, "focusCarIdx": 3},
                "cars": [{"kind": "side-left", "carIdx": 6}],
            }
            row = window_and_graph(101)
            row["raw"] = {"captureId": "capture-fixture", "frame": {"sessionTick": 101}}
            row["diagnostics"]["windows"]["overlays"].append({"overlayId": "car-radar", "radarPaint": paint})
            journal = root / "live.jsonl"
            write_journal(journal, [row, row])
            code, report = validate(root, "--require", "native-radar-raw-signal")

            paint["input"]["sdkCarLeftRight"] = 3
            paint["input"]["focusCarIdx"] = 9
            write_journal(journal, [row])
            bad_code, bad = validate(root)
            paint["preview"] = True
            write_journal(journal, [row])
            preview_code, preview_report = validate(root, "--require", "native-radar-painted-sides")

        self.assertEqual(0, code)
        self.assertEqual(1, report["checks"]["native-radar-raw-signal"]["checked"])
        self.assertEqual("pass", report["checks"]["native-radar-painted-sides"]["status"])
        self.assertEqual(2, bad_code)
        self.assertEqual("fail", bad["checks"]["native-radar-raw-signal"]["status"])
        problems = bad["checks"]["native-radar-painted-sides"]["examples"][0]["problems"]
        self.assertIn("drawn for a different focused car", problems)
        self.assertIn("painted side warning has no matching SDK signal", problems)
        self.assertEqual(2, preview_code)
        self.assertEqual("blocked", preview_report["checks"]["native-radar-painted-sides"]["status"])

    def test_settings_click_requires_trace_and_reports_a_confirmed_timeout(self):
        with tempfile.TemporaryDirectory() as directory:
            root = Path(directory)
            journal = root / "live.jsonl"
            write_journal(journal, [window_and_graph(100), window_and_graph(160)])
            code, report = validate(journal, "--require", "settings-click-recovery")
            self.assertEqual(2, code)
            self.assertEqual(["settings-click-recovery"], report["requiredButBlocked"])

            trace = root / "input-trace.jsonl"
            write_journal(trace, [
                {"attemptId": "A", "event": "next-control-invoked"},
                {"attemptId": "B", "event": "car-radar-tab-click-requested"},
                {"attemptId": "B", "event": "car-radar-tab-activated"},
                {"attemptId": "B", "event": "next-control-timeout"},
                {"attemptId": "C", "event": "car-radar-tab-click-requested"},
                {"attemptId": "C", "event": "car-radar-tab-activation-timeout"},
                {"attemptId": "D", "event": "car-radar-tab-click-requested"},
            ])
            code, report = validate(journal, "--input-trace", str(trace))

        self.assertEqual(2, code)
        self.assertEqual(2, report["checks"]["settings-click-recovery"]["checked"])
        self.assertEqual("fail", report["checks"]["settings-click-recovery"]["status"])
        self.assertEqual(1, report["observations"]["settings-attempts-without-outcome"])

    def test_active_pit_service_assertion_requires_local_focus(self):
        with tempfile.TemporaryDirectory() as directory:
            journal = Path(directory) / "live.jsonl"
            local, remote = window_and_graph(100), window_and_graph(160)
            for is_local, row in ((True, local), (False, remote)):
                row["live"]["latestSample"]["pitstopActive"] = True
                row["live"]["models"]["reference"]["focusIsPlayer"] = is_local
                row["overlayModels"]["pit-service"] = {"model": {
                    "shouldRender": False,
                    "effectiveSettings": {"settings": [{"key": "overlayEnabled", "value": True}]},
                }}
            write_journal(journal, [local, remote])

            code, report = validate(journal)

        self.assertEqual(2, code)
        self.assertEqual(1, report["checks"]["active-pit-service"]["checked"])
        self.assertEqual("fail", report["checks"]["active-pit-service"]["status"])


def validate(evidence: Path, *options: str) -> tuple[int, dict]:
    process = subprocess.run([sys.executable, str(VALIDATOR), str(evidence), *options], capture_output=True, text=True)
    if not process.stdout:
        raise AssertionError(process.stderr)
    return process.returncode, json.loads(process.stdout)


def write_journal(path: Path, rows: list[dict]) -> None:
    path.write_text("".join(f"{json.dumps(row)}\n" for row in rows), encoding="utf-8")


def window_and_graph(tick: int, bad: bool = False) -> dict:
    clock = f"2026-12-13T20:00:{(tick - 100) // 60:02d}Z"
    return {
        "generatedAtUtc": clock,
        "live": {
            "sequence": tick, "sourceId": "capture-fixture",
            "latestSample": {"sessionTick": tick, "sessionInfoUpdate": 1},
            "lastUpdatedAtUtc": clock,
            "models": {
                "reference": {"focusCarIdx": 3, "referenceCarClass": 1, "classPosition": 3 if bad else 1},
                "scoring": {"rows": [{"carIdx": 3, "carClass": 1}, {"carIdx": 6, "carClass": 2}]},
                "raceProgress": {"referenceCarProgressLaps": 1.3, "classLeaderProgressLaps": 1.2 if bad else 1.3},
            },
        },
        "overlayModels": {
            "relative": {"model": {"shouldRender": True, "rows": [{"isReference": True}]}},
            "standings": {"model": {
                "shouldRender": True, "rows": [], "headerItems": [{"key": "timeRemaining"}],
                "effectiveSettings": {"rendered": {"browserSource": {"width": 600, "height": 40}}},
            }},
            "gap-to-leader": {"model": {"shouldRender": True, "graph": {"showGraph": True, "series": [
                {"carIdx": 3, "points": [{"gapSeconds": 0, "timestampUtc": clock}]},
                *([{"carIdx": 6, "points": [{"gapSeconds": 0, "timestampUtc": clock}]}] if bad else []),
            ]}}},
        },
        "diagnostics": {
            "windows": {"overlays": [{
                "overlayId": "relative", "actualVisible": True, "opacity": 0 if bad else 1,
                "enabled": True, "sessionAllowed": True, "contextAvailable": True, "desiredVisible": True,
                "capturedAtUtc": clock,
            }, {
                "overlayId": "standings", "actualVisible": True, "opacity": 1,
                "width": 600, "height": 313, "surfaceHeight": 313 if bad else 40,
                "inputTransparent": False, "modelShouldRender": True, "capturedAtUtc": clock,
                "modelTelemetrySequence": tick, "modelSourceId": "capture-fixture",
            }]},
            "performance": {
                "overlayUpdates": [{"id": "overlay.relative.lifecycle.hidden_or_faded", "last": 0}],
            },
        },
    }
