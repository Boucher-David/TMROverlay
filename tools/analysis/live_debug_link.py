#!/usr/bin/env python3
"""Send live Windows overlay evidence to a developer machine on the LAN."""

import argparse
from base64 import b64decode
from datetime import datetime, timezone
from getpass import getpass
import hmac
from http.server import BaseHTTPRequestHandler, HTTPServer
import io
import json
import math
from pathlib import Path
import re
import struct
import sys
from threading import Thread
import time
from urllib.parse import urlsplit
from urllib.request import HTTPRedirectHandler, ProxyHandler, Request, build_opener
from zipfile import BadZipFile, ZipFile


SAMPLE_LIMIT = 4 * 1024 * 1024
CROP_LIMIT = 24 * 1024 * 1024
JOURNAL_LIMIT = 16 * 1024 * 1024
MANIFEST = "live-overlays/manifest.json"
CROP_NAME = re.compile(r"live-overlays/[a-zA-Z0-9_-]+\.png")
RAW_CHUNK = 1024 * 1024
RAW_HEADER = struct.Struct("<8siiiiq")
FRAME_HEADER = struct.Struct("<qiiidi")
CAPTURE_ID = r"capture-[0-9]{8}-[0-9]{6}-[0-9]{3}"
SESSION_FILE = r"session-[0-9]+\.yaml"
CAPTURE_MANIFEST = "capture-manifest.json"
CAPTURE_SCHEMA = "telemetry-schema.json"
RAW_SIDECARS = (CAPTURE_SCHEMA, "latest-session.yaml")
RAW_ROUTE = re.compile(
    rf"/raw/(?P<capture>{CAPTURE_ID})/"
    rf"(?:(?P<binary>telemetry\.bin)/(?P<offset>[0-9]{{1,18}})|"
    rf"(?P<sidecar>capture-manifest\.json|telemetry-schema\.json|latest-session\.yaml|session-info/{SESSION_FILE}))"
)
FIELD_FORMATS = {"char": "B", "bool": "?", "int": "i", "bitfield": "I", "float": "f", "double": "d"}
FIELD_REQUEST = re.compile(r"([a-zA-Z0-9_]+)(?:\[([0-9]+)\])?")


class NoRedirects(HTTPRedirectHandler):
    def redirect_request(self, req, fp, code, msg, headers, newurl):
        return None


def utc_now():
    return datetime.now(timezone.utc).isoformat(timespec="milliseconds")


def json_bytes(value):
    return json.dumps(value, ensure_ascii=False, separators=(",", ":"), allow_nan=False).encode("utf-8")


def request(opener, url, *, data=None, token=None, content_type="application/json", limit=SAMPLE_LIMIT):
    headers = {"Content-Type": content_type} if data is not None else {}
    if token is not None:
        headers["Authorization"] = f"Bearer {token}"
    with opener.open(Request(url, data=data, headers=headers), timeout=2) as response:
        result = response.read(limit + 1)
    if len(result) > limit:
        raise ValueError("HTTP response exceeds the debug link size limit")
    return result


def read_source(opener, port, route):
    try:
        value = json.loads(request(opener, f"http://localhost:{port}{route}"))
        if not isinstance(value, dict):
            raise ValueError("expected a JSON object")
        return value, None
    except (OSError, ValueError) as error:
        return None, str(error)


def send_samples(args, token, opener):
    while True:
        started = time.monotonic()
        sampled_at = utc_now()
        snapshot, source_error = read_source(opener, args.source_port, "/api/snapshot")
        models = {}
        if snapshot is not None:
            for overlay in args.overlay:
                model, error = read_source(opener, args.source_port, f"/api/overlay-model/{overlay}")
                models[overlay] = {"response": model, "error": error}

        sample = json_bytes({
            "sampledAtUtc": sampled_at,
            "snapshot": snapshot,
            "sourceError": source_error,
            "overlayModels": models,
        })
        try:
            if len(sample) > SAMPLE_LIMIT:
                raise ValueError("sample too large; select fewer overlay models")
            request(opener, f"{args.receiver}/sample", data=sample, token=token)
        except (OSError, ValueError) as error:
            if args.once:
                raise
            print(f"Mac receiver: {error}; retrying", file=sys.stderr, flush=True)
            time.sleep(2)
        if args.once:
            return
        time.sleep(max(0, 1 / args.hz - (time.monotonic() - started)))


def raw_record_size(header):
    magic, _, _, payload_size, _, _ = RAW_HEADER.unpack(header)
    size = FRAME_HEADER.size + payload_size
    if magic != b"TMRCAP01" or not 0 < payload_size or size > RAW_CHUNK - RAW_HEADER.size:
        raise ValueError("invalid telemetry.bin header")
    return size


def is_frame_boundary(offset, record_size):
    return offset >= RAW_HEADER.size and (offset - RAW_HEADER.size) % record_size == 0


class CaptureMirror:
    def __init__(self, path, receiver, token, opener):
        self.path = path
        self.url = f"{receiver}/raw/{path.name}"
        self.token = token
        self.opener = opener
        self.offset = 0
        self.sent = {}

    def upload(self, relative, data):
        return request(
            self.opener, f"{self.url}/{relative}", data=data, token=self.token,
            content_type="application/octet-stream", limit=128,
        )

    def sidecar(self, relative, *, send_finished=False):
        path = self.path / relative
        try:
            before = path.stat()
            version = (before.st_mtime_ns, before.st_size)
            if relative in self.sent and self.sent[relative][0] == version:
                return self.sent[relative][1]
            with path.open("rb") as stream:
                data = stream.read(SAMPLE_LIMIT + 1)
            after = path.stat()
        except (FileNotFoundError, PermissionError):
            return None
        if len(data) != after.st_size or version != (after.st_mtime_ns, after.st_size) or not data:
            return None
        if len(data) > SAMPLE_LIMIT:
            raise ValueError(f"{relative} exceeds the raw metadata size limit")
        manifest = None
        if relative == CAPTURE_MANIFEST:
            try:
                manifest = json.loads(data)
            except ValueError:
                return None  # Windows may be replacing the manifest.
            if manifest.get("finishedAtUtc") and not send_finished:
                return manifest
        self.upload(relative, data)
        self.sent[relative] = (version, manifest)
        return manifest

    def step(self):
        manifest = self.sidecar(CAPTURE_MANIFEST)
        for relative in RAW_SIDECARS:
            self.sidecar(relative)
        for path in (self.path / "session-info").glob("session-*.yaml"):
            if re.fullmatch(SESSION_FILE, path.name):
                self.sidecar(f"session-info/{path.name}")

        try:
            stream = (self.path / "telemetry.bin").open("rb")
        except (FileNotFoundError, PermissionError):
            return False
        with stream:
            header = stream.read(RAW_HEADER.size)
            if len(header) < RAW_HEADER.size:
                return False
            record_size = raw_record_size(header)
            size = stream.seek(0, io.SEEK_END)
            end = size - (size - RAW_HEADER.size) % record_size
            if self.offset > end:
                raise ValueError("Windows capture is shorter than the received copy")
            if self.offset < end:
                prefix = RAW_HEADER.size if self.offset == 0 else 0
                capacity = RAW_CHUNK - prefix
                length = min(end - self.offset, prefix + capacity - capacity % record_size)
                stream.seek(self.offset)
                data = stream.read(length)
                if len(data) != length:
                    return False
                offset = json.loads(self.upload(f"telemetry.bin/{self.offset}", data))["offset"]
                if offset != 0 and (offset > end or not is_frame_boundary(offset, record_size)):
                    raise ValueError("Mac returned an invalid raw capture offset")
                self.offset = offset

        if manifest and manifest.get("finishedAtUtc") and self.offset == size:
            finished = self.sidecar(CAPTURE_MANIFEST, send_finished=True)
            return bool(finished and finished.get("finishedAtUtc"))
        return False


def capture_paths(root):
    return {path for path in root.glob("capture-*") if re.fullmatch(CAPTURE_ID, path.name) and path.is_dir()}


def send_raw(args, token, opener):
    root = args.raw_root.expanduser()
    seen = capture_paths(root)
    mirrors = {}
    if seen:
        newest = max(seen)
        try:
            finished = json.loads((newest / CAPTURE_MANIFEST).read_bytes()).get("finishedAtUtc")
        except (OSError, ValueError):
            finished = None
        if not finished:
            mirrors[newest] = CaptureMirror(newest, args.receiver, token, opener)

    while True:
        current = capture_paths(root)
        for path in sorted(current - seen):
            mirrors[path] = CaptureMirror(path, args.receiver, token, opener)
        seen = current
        for path, mirror in list(mirrors.items()):
            if path not in current:
                del mirrors[path]
                continue
            try:
                if mirror.step():
                    del mirrors[path]
            except (OSError, ValueError, KeyError) as error:
                if args.once:
                    raise
                print(f"Raw capture {path.name}: {error}; retrying", file=sys.stderr, flush=True)
        if args.once:
            return
        time.sleep(0.25)


def package_crops(bundle_path):
    result = io.BytesIO()
    with ZipFile(bundle_path) as source, ZipFile(result, "w") as output:
        members = [member for member in source.infolist() if CROP_NAME.fullmatch(member.filename)]
        if not members:
            raise ValueError("bundle has no live overlay PNGs; enable live screenshot diagnostics first")
        members.insert(0, source.getinfo(MANIFEST))
        if sum(member.file_size for member in members) > CROP_LIMIT - 65536:
            raise ValueError("live overlay evidence exceeds the debug link size limit")
        for member in members:
            output.writestr(member.filename, source.read(member))
    return result.getvalue()


def replace_file(path, data):
    pending = path.with_suffix(".pending")
    pending.write_bytes(data)
    pending.replace(path)


def save_sample(output, data):
    sample = json.loads(data)
    if not isinstance(sample, dict) or not isinstance(sample.get("sampledAtUtc"), str):
        raise ValueError("invalid telemetry sample")
    sample["receivedAtUtc"] = utc_now()
    line = json_bytes(sample) + b"\n"
    journal = output / "recent.jsonl"
    if journal.exists() and journal.stat().st_size + len(line) > JOURNAL_LIMIT:
        journal.replace(output / "previous.jsonl")
    with journal.open("ab") as log:
        log.write(line)
    replace_file(output / "latest.json", line)


def save_raw(output, route, data):
    directory = output / "captures" / route["capture"]
    if route["sidecar"]:
        path = directory / route["sidecar"]
        path.parent.mkdir(parents=True, exist_ok=True)
        replace_file(path, data)
        return None

    directory.mkdir(parents=True, exist_ok=True)
    path = directory / "telemetry.bin"
    offset = int(route["offset"])
    with path.open("a+b", buffering=0) as stream:
        end = stream.seek(0, io.SEEK_END)
        if end != offset:
            return end
        if end:
            stream.seek(0)
            header = stream.read(RAW_HEADER.size)
        else:
            header = data[:RAW_HEADER.size]
        if len(header) != RAW_HEADER.size:
            raise ValueError("missing raw capture header")
        record_size = raw_record_size(header)
        if not is_frame_boundary(end + len(data), record_size) or (end and not is_frame_boundary(end, record_size)):
            raise ValueError("raw upload ends inside a frame")
        try:
            if stream.write(data) != len(data):
                raise OSError("short raw capture write")
        except OSError:
            stream.truncate(end)
            raise
    return end + len(data)


def read_raw_fields(payload, schema, fields):
    declared = {field["name"]: field for field in schema}
    values = {}
    for label in fields:
        name, index = FIELD_REQUEST.fullmatch(label).groups()
        field = declared.get(name)
        value = None
        if field and (field["count"] == 1 or index is not None):
            element = int(index or 0)
            layout = FIELD_FORMATS.get(field["typeName"].lower().removeprefix("ir"))
            if layout and 0 <= element < field["count"]:
                size = struct.calcsize(layout)
                offset = field["offset"] + element * size
                if 0 <= offset <= len(payload) - size:
                    value = struct.unpack_from("<" + layout, payload, offset)[0]
                    if isinstance(value, float) and not math.isfinite(value):
                        value = None
        values[label] = value
    return values


def latest_raw(output, fields):
    captures = sorted(capture_paths(output / "captures"), reverse=True)
    for path in captures:
        try:
            with (path / "telemetry.bin").open("rb") as stream:
                header = stream.read(RAW_HEADER.size)
                if len(header) != RAW_HEADER.size:
                    continue
                record_size = raw_record_size(header)
                available = stream.seek(0, io.SEEK_END) - RAW_HEADER.size
                if available < record_size:
                    continue
                stream.seek(RAW_HEADER.size + (available // record_size - 1) * record_size)
                record = stream.read(record_size)
            schema = json.loads((path / CAPTURE_SCHEMA).read_bytes())
        except FileNotFoundError:
            continue
        captured_ms, frame, tick, update, session_time, length = FRAME_HEADER.unpack_from(record)
        if length != len(record) - FRAME_HEADER.size:
            raise ValueError("latest raw frame has an unexpected payload length")
        return {
            "capture": path.name,
            "capturedAtUtc": datetime.fromtimestamp(captured_ms / 1000, timezone.utc).isoformat(),
            "frameIndex": frame,
            "sessionTick": tick,
            "sessionInfoUpdate": update,
            "sessionTime": session_time if math.isfinite(session_time) else None,
            "fields": read_raw_fields(record[FRAME_HEADER.size:], schema, fields),
        }
    return None


def watch(args):
    output = args.output.expanduser()
    fields = args.field or ["Speed", "FuelLevel", "Throttle", "Brake", "Gear", "SessionState"]
    if args.lan:
        watch_lan(args, fields)
        return
    while True:
        try:
            received = json.loads((output / "latest.json").read_bytes())
        except FileNotFoundError:
            received = {}
        received_at = received.get("receivedAtUtc")
        age = (datetime.now(timezone.utc) - datetime.fromisoformat(received_at)).total_seconds() if received_at else None
        live = (received.get("snapshot") or {}).get("live", {})
        sample = live.get("latestSample") or {}
        model_status = {}
        for overlay, result in received.get("overlayModels", {}).items():
            model = (result.get("response") or {}).get("model", {})
            model_status[overlay] = {key: model.get(key) for key in ("status", "source", "shouldRender")}
            if result.get("error"):
                model_status[overlay]["error"] = result["error"]
        print(json_bytes({
            "receivedAtUtc": received_at,
            "sampleAgeSeconds": round(age, 2) if age is not None else None,
            "sourceError": received.get("sourceError"),
            "raw": latest_raw(output, fields),
            "interpreted": {
                "sequence": live.get("sequence"),
                "isConnected": live.get("isConnected"),
                **{key: sample.get(key) for key in (
                    "capturedAtUtc", "sessionTick", "sessionTime", "speedMetersPerSecond",
                    "fuelLevelLiters", "throttle", "brake", "gear",
                )},
            },
            "overlayModels": model_status,
        }).decode("utf-8"), flush=True)
        if args.once:
            return
        time.sleep(1)


def watch_lan(args, fields):
    link = urlsplit(getpass("Paste the full Windows LAN Telemetry Debugging URL: ").strip())
    if not re.fullmatch(r"[a-fA-F0-9]{48}", link.fragment):
        raise ValueError("use the full URL copied from Windows Settings")
    endpoint = receiver_url(link._replace(fragment="").geturl()) + "/api/live"
    opener = build_opener(ProxyHandler({}), NoRedirects())
    while True:
        try:
            snapshot = json.loads(request(opener, endpoint, token=link.fragment))
        except OSError as error:
            if args.once or getattr(error, "code", None) == 401:
                raise
            print(f"Debug link: {error}. Retrying…", file=sys.stderr, flush=True)
        else:
            print(json_bytes(lan_watch_snapshot(snapshot, fields)).decode("utf-8"), flush=True)
        if args.once:
            return
        time.sleep(1)


def lan_watch_snapshot(snapshot, fields):
    raw = snapshot.get("raw") or {}
    frame = raw.get("frame")
    raw_summary = None
    if frame:
        raw_summary = {key: value for key, value in frame.items() if key != "payload"}
        raw_summary["captureId"] = raw["captureId"]
        raw_summary["fields"] = read_raw_fields(b64decode(frame["payload"]), raw["schema"], fields)
    live = snapshot["live"]
    sample = live.get("latestSample") or {}
    diagnostics = snapshot["diagnostics"]
    failures = diagnostics.get("recentOverlayFailures", [])
    return {
        "generatedAtUtc": snapshot["generatedAtUtc"],
        "raw": raw_summary,
        "interpreted": {
            "sourceId": live.get("sourceId"),
            "isConnected": live["isConnected"],
            **{key: sample.get(key) for key in (
                "capturedAtUtc", "sessionTick", "sessionTime", "speedMetersPerSecond",
                "fuelLevelLiters", "throttle", "brake", "gear",
            )},
        },
        "overlayModels": {
            overlay: {key: result["model"].get(key) for key in ("status", "source", "shouldRender")}
            for overlay, result in snapshot["overlayModels"].items()
        },
        "cpu": (diagnostics.get("performance") or {}).get("process", {}).get("cpu"),
        "overlayErrors": diagnostics.get("overlayErrors", {}),
        "latestOverlayFailure": failures[-1] if failures else None,
    }


def receive(args, token):
    output = args.output.expanduser()
    output.mkdir(parents=True, exist_ok=True, mode=0o700)
    expected_auth = f"Bearer {token}".encode("ascii")

    class Receiver(BaseHTTPRequestHandler):
        def setup(self):
            self.request.settimeout(3)
            super().setup()

        def log_request(self, code="-", size="-"):
            pass

        def do_POST(self):
            if not hmac.compare_digest(self.headers.get("Authorization", "").encode("utf-8"), expected_auth):
                self.send_error(401)
                return
            raw_route = RAW_ROUTE.fullmatch(self.path)
            if self.path not in ("/sample", "/windows-crops") and raw_route is None:
                self.send_error(404)
                return
            try:
                length = int(self.headers.get("Content-Length", "0"))
                if raw_route and raw_route["binary"]:
                    limit = RAW_CHUNK
                else:
                    limit = CROP_LIMIT if self.path == "/windows-crops" else SAMPLE_LIMIT
                if not 0 < length <= limit:
                    self.send_error(413)
                    return
                data = self.rfile.read(length)
                if len(data) != length:
                    raise ValueError("incomplete request")
                offset = None
                if raw_route:
                    offset = save_raw(output, raw_route, data)
                elif self.path == "/sample":
                    save_sample(output, data)
                else:
                    replace_file(output / "windows-crops.zip", data)
            except ValueError:
                self.send_error(400)
                return
            except TimeoutError:
                self.send_error(408)
                return
            except OSError as error:
                print(f"Could not store evidence: {error}", file=sys.stderr, flush=True)
                self.send_error(500)
                return
            if offset is None:
                self.send_response(204)
                self.end_headers()
            else:
                payload = json_bytes({"offset": offset})
                self.send_response(200)
                self.send_header("Content-Type", "application/json")
                self.send_header("Content-Length", str(len(payload)))
                self.end_headers()
                self.wfile.write(payload)

    with HTTPServer((args.bind, args.port), Receiver) as server:
        print(f"Listening on {args.bind}:{server.server_port}. Evidence: {output.resolve()}", flush=True)
        server.serve_forever()


def receiver_url(value):
    parsed = urlsplit(value)
    if (
        parsed.scheme != "http"
        or not parsed.hostname
        or parsed.username is not None
        or parsed.path not in ("", "/")
        or parsed.query
        or parsed.fragment
    ):
        raise argparse.ArgumentTypeError("use http://MAC-LAN-IP:PORT")
    return value.rstrip("/")


def overlay_id(value):
    if not re.fullmatch(r"[a-z][a-z0-9-]*", value) or value == "stream-chat":
        raise argparse.ArgumentTypeError("choose a telemetry overlay ID such as standings or relative")
    return value


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    modes = parser.add_subparsers(dest="mode", required=True)
    listener = modes.add_parser("receive", help="run on the Mac")
    listener.add_argument("--bind", default="127.0.0.1")
    listener.add_argument("--port", type=int, default=8766)
    listener.add_argument("--output", type=Path, default=Path("~/tmr-live-debug"))
    sender = modes.add_parser("send", help="stream from the Windows app")
    sender.add_argument("--receiver", required=True, type=receiver_url)
    sender.add_argument("--source-port", type=int, default=8765)
    sender.add_argument("--overlay", action="append", type=overlay_id, default=[])
    sender.add_argument("--hz", type=float, default=2)
    sender.add_argument("--once", action="store_true")
    sender.add_argument("--raw-root", type=Path, help="also mirror live raw captures from this Windows directory")
    crops = modes.add_parser("send-crops", help="send Windows PNGs from an exported diagnostics ZIP")
    crops.add_argument("--receiver", required=True, type=receiver_url)
    crops.add_argument("bundle", type=Path)
    monitor = modes.add_parser("watch", help="show recent raw and interpreted telemetry on the Mac")
    monitor.add_argument("--lan", action="store_true", help="watch the Windows Settings URL directly")
    monitor.add_argument("--output", type=Path, default=Path("~/tmr-live-debug"))
    monitor.add_argument("--field", action="append", default=[], help="raw field, optionally indexed as Name[0]")
    monitor.add_argument("--once", action="store_true")
    for mode in (listener, sender, crops):
        mode.add_argument("--token-file", type=Path, help="read the shared token from a file instead of prompting")
    args = parser.parse_args()
    if args.mode == "send" and not 0.2 <= args.hz <= 5:
        parser.error("--hz must be between 0.2 and 5")
    if args.mode == "watch" and any(not FIELD_REQUEST.fullmatch(field) for field in args.field):
        parser.error("--field must be an SDK field name or Name[0]")
    try:
        if args.mode == "watch":
            watch(args)
            return 0
        if args.token_file:
            token = args.token_file.expanduser().read_text(encoding="utf-8-sig").strip()
        else:
            token = getpass("Debug link token: ")
        if not re.fullmatch(r"[a-zA-Z0-9_-]{24,128}", token):
            parser.error("token must contain 24-128 letters, digits, underscores or hyphens")
        opener = build_opener(ProxyHandler({}), NoRedirects())
        if args.mode == "receive":
            receive(args, token)
        elif args.mode == "send":
            print(f"Sampling Windows localhost:{args.source_port} and sending to {args.receiver}", flush=True)
            if args.raw_root:
                print(f"Mirroring live raw captures from {args.raw_root}", flush=True)
                if args.once:
                    send_raw(args, token, opener)
                else:
                    raw_opener = build_opener(ProxyHandler({}), NoRedirects())
                    Thread(target=send_raw, args=(args, token, raw_opener), daemon=True).start()
            send_samples(args, token, opener)
        else:
            request(
                opener,
                f"{args.receiver}/windows-crops",
                data=package_crops(args.bundle),
                token=token,
                content_type="application/zip",
            )
            print("Sent live Windows overlay crops and manifest.")
    except KeyboardInterrupt:
        return 0
    except (OSError, EOFError, ValueError, KeyError, BadZipFile) as error:
        print(f"Debug link: {error}", file=sys.stderr)
        return 1
    return 0


if __name__ == "__main__":
    sys.exit(main())
