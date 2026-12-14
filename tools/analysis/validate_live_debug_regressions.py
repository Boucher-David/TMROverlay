#!/usr/bin/env python3
"""Check captured SDK frames, overlay models, and Windows state for live regressions."""

from __future__ import annotations

import argparse
import json
import math
import sys
from collections import Counter, defaultdict
from dataclasses import dataclass, field
from datetime import datetime
from pathlib import Path
from typing import Any

from analyze_capture_assumptions import (
    CAPTURE_HEADER_BYTES,
    FRAME_HEADER_BYTES,
    parse_capture_header,
    parse_frame_header,
    unpack_value,
)


@dataclass
class Check:
    purpose: str
    observed: int = 0
    failures: int = 0
    examples: list[dict[str, Any]] = field(default_factory=list)

    def record(self, checkpoint: dict[str, Any], failure: dict[str, Any] | None = None) -> None:
        self.observed += 1
        if failure is not None:
            self.failures += 1
            if len(self.examples) < 3:
                self.examples.append(checkpoint | failure)

    def report(self) -> dict[str, Any]:
        status = "fail" if self.failures else "pass" if self.observed else "blocked"
        return {
            "purpose": self.purpose,
            "status": status,
            "checked": self.observed,
            "failures": self.failures,
            "examples": self.examples,
        }


def evidence_paths(inputs: list[Path]) -> tuple[list[Path], dict[str, Path], set[Path]]:
    journals: set[Path] = set()
    capture_dirs: set[Path] = set()
    session_text: set[Path] = set()
    for source in inputs:
        if source.is_file():
            if source.suffix in {".yaml", ".yml"}:
                session_text.add(source)
                continue
            journals.add(source)
            source = source.parent
        journals.update(source.glob("live.jsonl"))
        journals.update(source.glob("*/live.jsonl"))
        session_text.update(source.glob("latest-session.yaml"))
        session_text.update(source.glob("*/latest-session.yaml"))
        capture_dirs.update(path.parent for path in source.glob("telemetry.bin"))
        capture_dirs.update(path.parent for path in source.glob("captures/*/telemetry.bin"))
    for journal in journals:
        capture_dirs.update(path.parent for path in journal.parent.glob("captures/*/telemetry.bin"))
    captures: dict[str, Path] = {}
    for capture in sorted(capture_dirs, key=lambda path: (path / "telemetry.bin").stat().st_size):
        captures[capture.name] = capture
    session_text.update(path / "latest-session.yaml" for path in captures.values() if (path / "latest-session.yaml").is_file())
    return sorted(journals), captures, session_text


def model_of(row: dict[str, Any], overlay: str) -> dict[str, Any]:
    return (row.get("overlayModels", {}).get(overlay) or {}).get("model") or {}


def timestamp(value: Any) -> datetime | None:
    try:
        return datetime.fromisoformat(value.replace("Z", "+00:00")) if isinstance(value, str) else None
    except ValueError:
        return None


def window_checks(
    row: dict[str, Any], checkpoint: dict[str, Any], checks: dict[str, Check], previous_relative: tuple | None,
    notes: Counter,
) -> tuple | None:
    performance = row.get("diagnostics", {}).get("performance") or {}
    relative = model_of(row, "relative")
    capture = row.get("diagnostics", {}).get("windows") or {}
    native = next((window for window in capture.get("overlays", []) if window["overlayId"] == "relative"), {})
    reference = row["live"].get("models", {}).get("reference") or {}
    session = row["live"].get("models", {}).get("session") or {}
    relative_context = None
    observed_at, generated_at = timestamp(native.get("capturedAtUtc")), timestamp(row.get("generatedAtUtc"))
    eligible = all(native.get(flag) is True for flag in ("enabled", "sessionAllowed", "contextAvailable", "desiredVisible"))
    fresh = observed_at is not None and generated_at is not None and abs((generated_at - observed_at).total_seconds()) <= 3
    if (eligible and fresh and not native.get("settingsPreview") and relative.get("shouldRender")
            and relative.get("rows") and isinstance(native.get("actualVisible"), bool) and "opacity" in native):
        key = (row["live"].get("sourceId"), session.get("sessionType"), reference.get("focusCarIdx"))
        first_at = previous_relative[1] if previous_relative and previous_relative[0] == key else observed_at
        relative_context = (key, first_at, observed_at)
    if (relative_context and previous_relative and relative_context[2] != previous_relative[2]
            and (relative_context[2] - relative_context[1]).total_seconds() >= 0.5):
        opacity = native["opacity"]
        failure = None if native["actualVisible"] and opacity > 0.001 else {"nativeOpacity": opacity, "nativeVisible": native["actualVisible"]}
        checks["relative-visible-opacity"].record(checkpoint, failure)
        if opacity == 0:
            flag = next((metric.get("last") for metric in performance.get("overlayUpdates", [])
                         if metric.get("id") == "overlay.relative.lifecycle.hidden_or_faded"), None)
            if flag is not None:
                checks["relative-visibility-diagnostic"].record(
                    checkpoint, {"nativeOpacity": opacity, "hiddenOrFaded": flag} if flag == 0 else None)

    standings_clock_only_check(row, capture, checkpoint, checks["standings-clock-only-window"], notes)
    return relative_context


def standings_clock_only_check(
    row: dict[str, Any], capture: dict[str, Any], checkpoint: dict[str, Any], check: Check, notes: Counter,
) -> None:
    model = model_of(row, "standings")
    live = row["live"]
    headers = model.get("headerItems") or []
    browser = model.get("effectiveSettings", {}).get("rendered", {}).get("browserSource") or {}
    browser_clock_only = (model.get("shouldRender") and not model.get("rows") and not model.get("footerItems")
                          and len(headers) == 1 and headers[0].get("key") == "timeRemaining")
    native = next((item for item in capture.get("overlays", []) if item["overlayId"] == "standings"), {})
    expected_height = native.get("standingsHeaderOnlyHeight")
    if not positive_dimension(expected_height):
        if not browser_clock_only:
            return
        same_model_input = (isinstance(live.get("sequence"), int)
                            and native.get("modelTelemetrySequence") == live["sequence"]
                            and native.get("modelSourceId") == live.get("sourceId"))
        if not same_model_input:
            notes["standings-clock-only-unpaired-native-model"] += 1
            return
        if not all(positive_dimension(value) for value in (browser.get("width"), browser.get("height"), native.get("width"))):
            return
        expected_height = browser["height"] * native["width"] / browser["width"]

    if (native.get("settingsPreview") or native.get("modelShouldRender") is not True
            or native.get("actualVisible") is not True or not positive_dimension(native.get("opacity"))
            or native["opacity"] <= 0.001 or not isinstance(native.get("inputTransparent"), bool)):
        return

    surface_height = native.get("appliedRegionHeight") or native.get("surfaceHeight") or native.get("height")
    if not positive_dimension(surface_height):
        return
    failure = None
    if surface_height > expected_height + 8 and not native["inputTransparent"]:
        failure = {
            "nativeHeight": surface_height,
            "scaledClockHeight": round(expected_height, 2),
            "nativeModelTelemetrySequence": native.get("modelTelemetrySequence"),
            "nativeCapturedAtUtc": native.get("capturedAtUtc"),
            "inputTransparent": False,
        }
    check.record(checkpoint, failure)


def positive_dimension(value: Any) -> bool:
    return isinstance(value, (int, float)) and math.isfinite(value) and value > 0


def gap_checks(row: dict[str, Any], checkpoint: dict[str, Any], checks: dict[str, Check], notes: Counter) -> None:
    live = row["live"].get("models") or {}
    ref = live.get("reference") or {}
    progress = live.get("raceProgress") or {}
    model = model_of(row, "gap-to-leader")
    graph = model.get("graph") or {}
    series = graph.get("series") or []
    class_id = ref.get("referenceCarClass")
    scoring = {car.get("carIdx"): car.get("carClass") for car in live.get("scoring", {}).get("rows", [])}
    outsiders = [trace["carIdx"] for trace in series if scoring.get(trace.get("carIdx")) not in (None, class_id)]
    if class_id is not None and series and model.get("shouldRender") and graph.get("showGraph"):
        unknown = sum(scoring.get(trace.get("carIdx")) is None for trace in series)
        notes["graph-traces-without-class-evidence"] += unknown
        if outsiders or not unknown:
            checks["gap-focused-class-only"].record(checkpoint, {"otherClassCarSlots": outsiders} if outsiders else None)

    focus_progress = progress.get("referenceCarProgressLaps")
    leader_progress = progress.get("classLeaderProgressLaps")
    rank = ref.get("classPosition")
    if (rank is not None and rank > 1 and focus_progress is not None and leader_progress is not None
            and focus_progress > leader_progress and "shouldRender" in model):
        focus_trace = next((trace for trace in series if trace.get("carIdx") == ref.get("focusCarIdx") and not trace.get("isStale")), {})
        points = focus_trace.get("points") or []
        live_stamp = row["live"].get("lastUpdatedAtUtc")
        zero_point = (points and live_stamp and points[-1].get("timestampUtc") == live_stamp
                      and points[-1].get("gapSeconds") == 0)
        failure = ({"scoredClassPosition": rank, "focusProgress": focus_progress, "leaderProgress": leader_progress, "recordedGapSeconds": 0}
                   if zero_point else None)
        checks["gap-conflict-is-not-zero"].record(checkpoint, failure)

    timing = live.get("timing", {}).get("classRows", [])
    if (rank == 1 and graph and not series
            and any((car.get("gapSecondsToClassLeader") or 0) > 0 for car in timing)
            and not any(car.get("deltaSecondsToFocus") for car in timing)):
        notes["leader-with-estimated-class-gaps-and-no-comparison-series"] += 1


def pit_service_check(row: dict[str, Any], checkpoint: dict[str, Any], check: Check) -> None:
    live = row["live"]
    ref = live.get("models", {}).get("reference") or {}
    if not live["latestSample"].get("pitstopActive") or ref.get("focusIsPlayer") is not True:
        return
    model = model_of(row, "pit-service")
    settings = {setting["key"]: setting["value"] for setting in (model.get("effectiveSettings") or {}).get("settings", [])}
    session_kind = (live.get("models", {}).get("session", {}).get("sessionType") or "").lower()
    if settings.get("overlayEnabled") is not True or settings.get(f"session.{session_kind}.allowed") is False:
        return
    failure = {"reason": "active local service had no visible Pit Service model"} if not model.get("shouldRender") else None
    check.record(checkpoint, failure)


def radar_paint(row: dict[str, Any]) -> dict[str, Any]:
    windows = (row.get("diagnostics") or {}).get("windows") or {}
    native = next((window for window in windows.get("overlays", []) if window.get("overlayId") == "car-radar"), {})
    paint = native.get("radarPaint") or {}
    return {} if paint.get("preview") or native.get("settingsPreview") else paint


def check_radar_paint(paint: dict[str, Any], checkpoint: dict[str, Any], check: Check) -> None:
    if paint.get("drawn") is not True:
        return
    source = paint["input"]
    warning_kinds = {car["kind"] for car in paint.get("cars") or [] if car.get("kind", "").startswith("side-")}
    interpreted_sides = {kind for kind, key in (("side-left", "hasCarLeft"), ("side-right", "hasCarRight"))
                         if paint.get(key) is True}
    sdk_side = source.get("sdkCarLeftRight")
    sdk_sides = {kind for kind, values in (("side-left", (2, 4, 5)), ("side-right", (3, 4, 6)))
                 if sdk_side in values}
    player, focus = source.get("playerCarIdx"), source.get("focusCarIdx")
    problems = []
    if isinstance(player, int) and isinstance(focus, int) and focus != player:
        problems.append("drawn for a different focused car")
    if warning_kinds != interpreted_sides:
        problems.append("painted warnings differ from the interpreted sides")
    if isinstance(sdk_side, int) and warning_kinds - sdk_sides:
        problems.append("painted side warning has no matching SDK signal")
    check.record(checkpoint, {
        "problems": problems, "sdkCarLeftRight": sdk_side, "warningKinds": sorted(warning_kinds),
        "interpretedSides": sorted(interpreted_sides), "playerCarIdx": player, "focusCarIdx": focus,
    } if problems else None)


def frame_checks(
    capture: Path, expected: dict[tuple[int, int], dict[str, Any]],
    radar_expected: dict[tuple[int, int], dict[str, Any]], checks: dict[str, Check], notes: Counter,
) -> None:
    telemetry = capture / "telemetry.bin"
    schema = {field["name"]: field for field in json.loads((capture / "telemetry-schema.json").read_text(encoding="utf-8"))}
    manifest_path = capture / "capture-manifest.json"
    manifest = json.loads(manifest_path.read_text(encoding="utf-8")) if manifest_path.is_file() else {}
    matched: set[tuple[int, int]] = set()
    with telemetry.open("rb") as source:
        header_bytes = source.read(CAPTURE_HEADER_BYTES)
        if len(header_bytes) != CAPTURE_HEADER_BYTES:
            checks["raw-complete-frames"].record({"capture": capture.name}, {"reason": "missing file header"})
            return
        header = parse_capture_header(header_bytes)
        size = header["bufferLength"]
        if header["magic"] != "TMRCAP01" or size <= 0:
            checks["raw-complete-frames"].record({"capture": capture.name}, {"reason": "invalid file header"})
            return
        frames, remainder = divmod(telemetry.stat().st_size - CAPTURE_HEADER_BYTES, FRAME_HEADER_BYTES + size)
        failure = {"incompleteBytes": remainder} if remainder else None
        if not frames:
            failure = {"reason": "no complete frames"}
        for _ in range(frames):
            frame = parse_frame_header(source.read(FRAME_HEADER_BYTES))
            if frame["payloadLength"] != size:
                failure = {"frameIndex": frame["frameIndex"], "payloadBytes": frame["payloadLength"], "expectedBytes": size}
                break
            key = (frame["sessionTick"], frame["sessionInfoUpdate"])
            if key not in expected and key not in radar_expected:
                source.seek(size, 1)
                continue
            matched.add(key)
            payload = source.read(size)
            if key in expected:
                entry = expected[key]
                compared, mismatches = compare_frame_values(payload, schema, entry)
                notes["raw-fields-compared"] += compared
                if compared:
                    checks["exact-raw-to-normalized"].record(entry["checkpoint"], {"fieldMismatches": mismatches} if mismatches else None)
                else:
                    notes["joined-frames-without-comparable-fields"] += 1
            if key in radar_expected and "CarLeftRight" in schema:
                entry = radar_expected[key]
                raw_side = unpack_value(payload, schema["CarLeftRight"], 0)
                if raw_side is not None:
                    sdk_side = entry["sdkCarLeftRight"]
                    checks["native-radar-raw-signal"].record(entry["checkpoint"], {
                        "rawCarLeftRight": raw_side, "paintSdkCarLeftRight": sdk_side,
                    } if raw_side != sdk_side else None)
        checks["raw-complete-frames"].record({"capture": capture.name, "frames": frames}, failure)
    if manifest.get("frameCount") == 0 and frames > 0:
        notes["provisional-manifest-count"] += 1
    notes["interpreted-without-mirrored-frame"] += len(expected.keys() - matched)
    notes["native-radar-without-mirrored-frame"] += len(radar_expected.keys() - matched)


def compare_frame_values(payload: bytes, schema: dict[str, Any], entry: dict[str, Any]) -> tuple[int, list[str]]:
    focus = entry.get("focusCarIdx")
    comparisons = [
        ("PlayerCarIdx", 0, entry.get("playerCarIdx")),
        ("FuelLevel", 0, entry.get("fuelLevelLiters")),
        ("Speed", 0, entry.get("speedMetersPerSecond")),
    ]
    if isinstance(focus, int) and focus >= 0 and not entry.get("focusUsesPlayerLocalFallback"):
        comparisons.extend([
            ("CamCarIdx", 0, focus),
            ("CarIdxLapDistPct", focus, entry.get("lapDistPct")),
            ("CarIdxLapCompleted", focus, entry.get("lapCompleted")),
        ])
    compared, mismatches = 0, []
    for name, index, expected in comparisons:
        field = schema.get(name)
        if field is None or index >= field.get("count", 1) or not isinstance(expected, (int, float)):
            continue
        raw = unpack_value(payload, field, index)
        if raw is not None and math.isfinite(raw) and math.isfinite(expected):
            compared += 1
            if not math.isclose(raw, expected, rel_tol=1e-6, abs_tol=1e-6):
                mismatches.append(name)
    return compared, mismatches


def input_trace_check(trace: Path | None, check: Check, notes: Counter) -> None:
    if trace is None:
        return
    attempts: dict[str, bool] = {}
    with trace.open(encoding="utf-8") as source:
        for line in source:
            event = json.loads(line)
            attempt, action = event["attemptId"], event["event"]
            if action == "car-radar-tab-click-requested":
                attempts[attempt] = False
            elif attempt not in attempts:
                continue
            elif action == "car-radar-tab-activated":
                attempts[attempt] = True
            elif action == "car-radar-tab-activation-timeout" or (
                attempts[attempt] and action in {"next-control-invoked", "next-control-timeout"}
            ):
                failure = {"event": action} if action.endswith("timeout") else None
                check.record({"trace": str(trace), "attemptId": attempt}, failure)
                del attempts[attempt]
    notes["settings-attempts-without-outcome"] += len(attempts)


def run(journals: list[Path], captures: dict[str, Path], session_text: set[Path], input_trace: Path | None) -> dict[str, Any]:
    checks = {
        "raw-complete-frames": Check("The mirrored binary contains complete frames with the declared payload size."),
        "exact-raw-to-normalized": Check("Exact SDK tick and session-info joins preserve raw position, fuel, and speed values."),
        "relative-visible-opacity": Check("An eligible native Relative window with timing rows reaches visible opacity."),
        "relative-visibility-diagnostic": Check("The fully transparent Relative window is described accurately by the diagnostic."),
        "standings-clock-only-window": Check("Clock-only native Standings does not retain an opaque, input-accepting table footprint."),
        "gap-focused-class-only": Check("Gap To Leader traces belong to the focused class."),
        "gap-conflict-is-not-zero": Check("Conflicting progress and scoring do not become a valid zero leader gap."),
        "settings-click-recovery": Check("A Windows input trace proves the next control responds after selecting Car Radar."),
        "native-radar-painted-sides": Check("Native Radar drew the interpreted side warnings for the local focused car."),
        "native-radar-raw-signal": Check("The Radar paint's SDK proximity signal matches its exact raw frame."),
        "live-pixel-parity": Check("Paired native and browser pixels prove what the running overlay displayed."),
        "active-pit-service": Check("An enabled Pit Service model is visible during active local service."),
        "performance-baseline": Check("A matching replay with overlays and observer toggled isolates resource cost."),
    }
    notes: Counter = Counter()
    expected: dict[str, dict[tuple[int, int], dict[str, Any]]] = defaultdict(dict)
    radar_expected: dict[str, dict[tuple[int, int], dict[str, Any]]] = defaultdict(dict)
    for journal in journals:
        previous_relative = None
        previous_radar_paint = None
        with journal.open(encoding="utf-8") as source:
            for line in source:
                if not line.strip():
                    continue
                try:
                    row = json.loads(line)
                except json.JSONDecodeError:
                    if line.endswith("\n"):
                        raise
                    notes["incomplete-final-journal-line"] += 1
                    continue
                live = row.get("live") or {}
                sample = live.get("latestSample") or {}
                raw = row.get("raw") or {}
                paint = radar_paint(row)
                if paint.get("paintedAtUtc") and paint != previous_radar_paint:
                    previous_radar_paint = paint
                    input_frame = paint.get("input") or {}
                    paint_tick, paint_update = input_frame.get("sessionTick"), input_frame.get("sessionInfoUpdate")
                    if isinstance(paint_tick, int) and isinstance(paint_update, int):
                        paint_checkpoint = {"journal": str(journal), "sdkTick": paint_tick, "sessionInfoUpdate": paint_update}
                        check_radar_paint(paint, paint_checkpoint, checks["native-radar-painted-sides"])
                        capture_id = raw.get("captureId")
                        source_id = input_frame.get("sourceId") or ""
                        sdk_side = input_frame.get("sdkCarLeftRight")
                        if (capture_id and (source_id == capture_id or source_id.startswith(capture_id + "-g"))
                                and isinstance(sdk_side, int) and paint.get("drawn") is True):
                            radar_expected[capture_id][(paint_tick, paint_update)] = {
                                "checkpoint": paint_checkpoint, "sdkCarLeftRight": sdk_side,
                            }
                if not sample or str(live.get("sourceId") or "").startswith("session-preview"):
                    previous_relative = None
                    continue
                tick, update = sample.get("sessionTick"), sample.get("sessionInfoUpdate")
                checkpoint = {"journal": str(journal), "sdkTick": tick, "sessionInfoUpdate": update}
                previous_relative = window_checks(row, checkpoint, checks, previous_relative, notes)
                gap_checks(row, checkpoint, checks, notes)
                pit_service_check(row, checkpoint, checks["active-pit-service"])
                if raw.get("captureId") and isinstance(tick, int) and isinstance(update, int):
                    reference = live.get("models", {}).get("reference") or {}
                    expected[raw["captureId"]][(tick, update)] = {
                        "checkpoint": checkpoint,
                        "playerCarIdx": sample.get("playerCarIdx"),
                        "fuelLevelLiters": sample.get("fuelLevelLiters"),
                        "speedMetersPerSecond": sample.get("speedMetersPerSecond"),
                        "focusCarIdx": reference.get("focusCarIdx"),
                        "focusUsesPlayerLocalFallback": reference.get("focusUsesPlayerLocalFallback"),
                        "lapDistPct": reference.get("lapDistPct"),
                        "lapCompleted": reference.get("lapCompleted"),
                    }
                    frame = raw.get("frame") or {}
                    if frame.get("sessionTick") is not None and frame["sessionTick"] != tick:
                        notes["bridge-latest-raw-and-interpreted-on-different-ticks"] += 1
    for capture_id, capture in captures.items():
        frame_checks(capture, expected.get(capture_id, {}), radar_expected.get(capture_id, {}), checks, notes)
    notes["interpreted-without-mirrored-frame"] += sum(len(samples) for cid, samples in expected.items() if cid not in captures)
    notes["native-radar-without-mirrored-frame"] += sum(len(samples) for cid, samples in radar_expected.items() if cid not in captures)
    for path in session_text:
        text = path.read_text(encoding="utf-8")
        notes["session-yaml-c1-code-points"] += sum(0x80 <= ord(value) <= 0x9F for value in text)
    input_trace_check(input_trace, checks["settings-click-recovery"], notes)
    report = {name: check.report() for name, check in checks.items()}
    return {
        "schemaVersion": 1,
        "statusCounts": dict(Counter(check["status"] for check in report.values())),
        "checks": report,
        "observations": dict(sorted(notes.items())),
    }


def main() -> int:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("evidence", nargs="+", type=Path, help="Capture directory, bridge journal, session YAML, or parent of recording directories.")
    parser.add_argument("--report", type=Path, help="Write a JSON report to this file instead of standard output.")
    parser.add_argument("--input-trace", type=Path, help="Optional Windows interaction test events (JSONL).")
    parser.add_argument("--require", action="append", default=[], metavar="CHECK", help="Fail if the named check has insufficient evidence.")
    args = parser.parse_args()
    try:
        journals, captures, session_text = evidence_paths(args.evidence)
        if not journals and not captures:
            parser.error("Provide at least one bridge journal or mirrored raw capture.")
        report = run(journals, captures, session_text, args.input_trace)
        if invalid := sorted(set(args.require) - report["checks"].keys()):
            parser.error(f"Unknown required checks: {', '.join(invalid)}")
        incomplete = {
            "exact-raw-to-normalized": ("interpreted-without-mirrored-frame", "joined-frames-without-comparable-fields"),
            "gap-focused-class-only": ("graph-traces-without-class-evidence",),
            "settings-click-recovery": ("settings-attempts-without-outcome",),
            "native-radar-raw-signal": ("native-radar-without-mirrored-frame",),
        }
        missing = [name for name in args.require if report["checks"][name]["status"] == "blocked"
                   or any(report["observations"].get(note) for note in incomplete.get(name, ()))]
        report["requiredButBlocked"] = missing
        output = json.dumps(report, indent=2) + "\n"
        if args.report:
            args.report.parent.mkdir(parents=True, exist_ok=True)
            args.report.write_text(output, encoding="utf-8")
        else:
            print(output, end="")
    except (OSError, ValueError) as error:
        print(f"Unable to validate capture evidence: {error}", file=sys.stderr)
        return 1
    return 2 if report["statusCounts"].get("fail") or missing else 0


if __name__ == "__main__":
    raise SystemExit(main())
