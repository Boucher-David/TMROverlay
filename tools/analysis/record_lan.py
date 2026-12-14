"""Record an authorized TmrOverlay LAN link into an ignored local directory."""

import argparse
from datetime import datetime, timezone
from getpass import getpass
import json
import os
from pathlib import Path, PurePosixPath
import re
import struct
import subprocess
from threading import Event, Thread
from time import monotonic, sleep
from urllib.parse import quote, urlsplit


CAPTURE = re.compile(r"capture-[0-9]{8}-[0-9]{6}-[0-9]{3}")
CONTENT_RANGE = re.compile(r"bytes (\d+)-(\d+)/(\d+)")
FILE_HEADER = struct.Struct("<8siiiiq")
FRAME_HEADER = struct.Struct("<qiiidi")
CHUNK = 8 * 1024 * 1024
LIVE_SNAPSHOT_LIMIT = 64 * 1024 * 1024


class Link:
    def __init__(self):
        link = urlsplit(getpass("Paste the Windows LAN Telemetry Debugging URL: ").strip())
        if (link.scheme != "http" or not link.hostname or not link.port or link.username
                or link.path not in ("", "/") or link.query
                or not re.fullmatch(r"[A-Fa-f0-9]{48}", link.fragment)):
            raise ValueError("Use the full URL copied from Windows Settings.")
        self.origin = f"http://{link.netloc}"
        self.config = f'header = "Authorization: Bearer {link.fragment}"\n'.encode("ascii")

    def get(self, path, byte_range=None):
        limit = LIVE_SNAPSHOT_LIMIT if path == "/api/live" else CHUNK
        args = ["/usr/bin/curl", "--config", "-", "--noproxy", "*", "--silent",
                "--show-error", "--connect-timeout", "3", "--max-time", "10",
                "--max-filesize", str(limit), "--dump-header", "-", self.origin + path]
        if byte_range is not None:
            args.extend(("--range", byte_range))
        result = subprocess.run(args, input=self.config, capture_output=True, check=True)
        header, terminator, data = result.stdout.partition(b"\r\n\r\n")
        if not terminator:
            raise ValueError("Incomplete HTTP response.")
        lines = header.decode("ascii").splitlines()
        return int(lines[0].split()[1]), {
            key.lower(): value.strip() for key, _, value in (line.partition(":") for line in lines[1:])
        }, data


def save(path, data):
    path.parent.mkdir(parents=True, exist_ok=True)
    temporary = path.with_suffix(path.suffix + ".tmp")
    temporary.write_bytes(data)
    temporary.replace(path)


def matching(headers, capture_id):
    return headers.get("x-tmr-capture-id") == capture_id


def sidecar(link, capture, relative):
    status, headers, body = link.get("/api/raw/" + relative)
    if status == 200 and matching(headers, capture.name):
        save(capture / relative, body)
        return True
    return False


def mirror(link, capture, updates=None):
    capture.mkdir(parents=True, exist_ok=True)
    telemetry = capture / "telemetry.bin"
    if not telemetry.exists():
        status, headers, header = link.get("/api/raw/telemetry.bin", "0-31")
        if status != 206 or not matching(headers, capture.name) or len(header) != FILE_HEADER.size:
            return 0, 0
        magic, _, _, payload_bytes, _, _ = FILE_HEADER.unpack(header)
        if magic != b"TMRCAP01" or not 0 < payload_bytes <= 1024 * 1024:
            raise ValueError("Unexpected raw capture header.")
        save(telemetry, header)
    with telemetry.open("rb") as stream:
        _, _, _, payload_bytes, _, _ = FILE_HEADER.unpack(stream.read(FILE_HEADER.size))
    record_bytes = FRAME_HEADER.size + payload_bytes
    offset = telemetry.stat().st_size
    end = offset + CHUNK // record_bytes * record_bytes - 1
    status, headers, data = link.get("/api/raw/telemetry.bin", f"{offset}-{end}")
    if status == 416 and matching(headers, capture.name):
        return offset, offset
    if status != 206 or not matching(headers, capture.name):
        return offset, 0
    content_range = CONTENT_RANGE.fullmatch(headers.get("content-range", ""))
    if not content_range:
        raise ValueError("Expected a complete range response.")
    first, last, total = map(int, content_range.groups())
    if first != offset or last - first + 1 != len(data) or len(data) % record_bytes:
        raise ValueError("Raw response would break frame continuity.")
    with telemetry.open("ab") as stream:
        stream.write(data)
    if updates is not None:
        updates.update(FRAME_HEADER.unpack_from(data, index)[3] for index in range(0, len(data), record_bytes))
    return last + 1, total


def mirror_session_snapshots(link, capture, updates, attempts, now):
    eligible = (update for update in sorted(updates, reverse=True)
                if update >= 0 and now - attempts.get(update, -float("inf")) >= 5)
    for index, update in enumerate(eligible):
        if index >= 4:
            break
        relative = f"session-info/session-{update:04d}.yaml"
        if (capture / relative).exists() or sidecar(link, capture, relative):
            updates.discard(update)
            attempts.pop(update, None)
        else:
            attempts[update] = now


def snapshot_files(link, capture):
    telemetry = capture / "telemetry.bin"
    if not telemetry.exists():
        return
    for relative in ("capture-manifest.json", "telemetry-schema.json", "latest-session.yaml"):
        sidecar(link, capture, relative)
    with telemetry.open("rb") as stream:
        _, _, _, payload_bytes, _, _ = FILE_HEADER.unpack(stream.read(FILE_HEADER.size))
        updates = set()
        while frame := stream.read(FRAME_HEADER.size):
            if len(frame) != FRAME_HEADER.size:
                raise ValueError("An incomplete frame reached the mirror.")
            _, _, _, update, _, size = FRAME_HEADER.unpack(frame)
            if size != payload_bytes:
                raise ValueError("A downloaded frame differs from the declared payload size.")
            updates.add(update)
            stream.seek(size, os.SEEK_CUR)
    for update in sorted(updates):
        if update >= 0:
            sidecar(link, capture, f"session-info/session-{update:04d}.yaml")


def mirror_results(link, output, capture_ids, revisions):
    status, _, payload = link.get("/api/results")
    if status == 404:
        return
    if status != 200:
        raise ValueError("The results index is unavailable.")
    index = json.loads(payload)
    if index["schemaVersion"] != 1:
        raise ValueError("Unsupported results index.")
    for capture in index["captures"]:
        capture_id = capture["captureId"]
        if not CAPTURE.fullmatch(capture_id) or (capture_ids is not None and capture_id not in capture_ids):
            continue
        for item in capture["artifacts"]:
            artifact_id = item["id"]
            relative = PurePosixPath(item["relativePath"])
            if relative.is_absolute() or ".." in relative.parts or "\\" in str(relative):
                raise ValueError("Results index contains an invalid artifact path.")
            revision = item["lastModifiedUtc"], item["bytes"]
            key = capture_id, artifact_id
            if revisions.get(key) == revision:
                continue
            endpoint = f"/api/results/{capture_id}/{quote(artifact_id, safe='')}"
            path = output / "captures" / capture_id / relative
            if download_result(link, path, endpoint, capture_id, item["bytes"]):
                revisions[key] = revision


def download_result(link, path, endpoint, capture_id, size):
    if size <= 0:
        return False
    path.parent.mkdir(parents=True, exist_ok=True)
    temporary = path.with_suffix(path.suffix + ".download")
    try:
        with temporary.open("wb") as stream:
            for offset in range(0, size, CHUNK):
                last = min(offset + CHUNK, size) - 1
                status, headers, data = link.get(endpoint, f"{offset}-{last}")
                expected = f"bytes {offset}-{last}/{size}"
                if (status != 206 or not matching(headers, capture_id)
                        or headers.get("content-range") != expected or len(data) != last - offset + 1):
                    return False
                stream.write(data)
        # A writer may still be finishing an existing sidecar. Retry it on the next poll.
        with temporary.open("rb") as stream:
            json.load(stream)
        temporary.replace(path)
        return True
    finally:
        temporary.unlink(missing_ok=True)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--seconds", type=int, default=90)
    parser.add_argument("--output-root", type=Path,
                        default=Path(__file__).resolve().parents[2] / "artifacts" / "live-debug")
    parser.add_argument("--results-only", action="store_true",
                        help="Collect available post-session results without recording a new live stream.")
    parser.add_argument("--capture-id", help="Limit post-session results to a single capture ID.")
    args = parser.parse_args()
    if args.seconds <= 0 or (args.capture_id and not CAPTURE.fullmatch(args.capture_id)):
        parser.error("Use a positive duration and, if supplied, a full capture ID.")
    os.umask(0o077)
    link = Link()
    started = datetime.now(timezone.utc)
    output = args.output_root / started.strftime("%Y%m%dT%H%M%S.%fZ")
    output.mkdir(parents=True)
    print(f"Recording into {output}", flush=True)
    revisions = {}
    selected = {args.capture_id} if args.capture_id else None
    if args.results_only:
        mirror_results(link, output, selected, revisions)
        print(f"Saved {len(revisions)} post-session artifacts", flush=True)
        return
    done = Event()
    active = [None]
    seen = set()
    stats = {}

    def mirror_capture():
        announced = None
        updates = set()
        attempts = {}
        next_metadata_poll = 0
        while not done.is_set():
            capture_id = active[0]
            if capture_id:
                capture = output / "captures" / capture_id
                try:
                    if capture_id != announced:
                        updates.clear()
                        attempts.clear()
                        next_metadata_poll = 0
                    size, complete = mirror(link, capture, updates)
                    stats[capture_id] = {"savedBytes": size, "availableBytes": complete}
                    if size:
                        now = monotonic()
                        if now >= next_metadata_poll:
                            for name in ("capture-manifest.json", "telemetry-schema.json", "latest-session.yaml"):
                                sidecar(link, capture, name)
                            next_metadata_poll = now + 10
                        mirror_session_snapshots(link, capture, updates, attempts, now)
                        if capture_id != announced:
                            announced = capture_id
                            print(f"Mirroring {capture_id}", flush=True)
                    if complete > size:
                        continue
                except (OSError, ValueError, subprocess.SubprocessError) as error:
                    print(f"Raw mirror waiting ({type(error).__name__})", flush=True)
            done.wait(1)

    def collect_results():
        try:
            mirror_results(link, output, selected if selected is not None else seen.copy(), revisions)
        except (OSError, ValueError, subprocess.SubprocessError) as error:
            print(f"Results waiting ({type(error).__name__})", flush=True)

    def poll_results():
        while not done.wait(5):
            collect_results()

    def poll_settings_input():
        while not done.is_set():
            try:
                status, _, body = link.get("/api/settings-input")
                if status in (401, 404):
                    return
                if status == 200:
                    with (output / "settings-input.jsonl").open("ab") as journal:
                        journal.write(body + b"\n")
            except (OSError, ValueError, subprocess.SubprocessError) as error:
                print(f"Settings input trace waiting ({type(error).__name__})", flush=True)
            done.wait(1)

    worker = Thread(target=mirror_capture)
    results_worker = Thread(target=poll_results)
    input_worker = Thread(target=poll_settings_input)
    worker.start()
    results_worker.start()
    input_worker.start()
    samples = 0
    deadline = monotonic() + args.seconds
    try:
        with (output / "live.jsonl").open("wb") as journal:
            while monotonic() < deadline:
                try:
                    status, _, body = link.get("/api/live")
                    if status == 401:
                        print("The Windows LAN link expired.", flush=True)
                        break
                    if status != 200:
                        raise ValueError("Live diagnostics returned an unexpected status.")
                    sample = json.loads(body)
                    journal.write(body + b"\n")
                    journal.flush()
                    save(output / "latest.json", body)
                    capture_id = (sample.get("raw") or {}).get("captureId")
                    if isinstance(capture_id, str) and CAPTURE.fullmatch(capture_id):
                        seen.add(capture_id)
                        active[0] = capture_id
                    samples += 1
                    if samples == 1 or samples % 15 == 0:
                        print(f"Saved {samples} snapshots", flush=True)
                except (OSError, ValueError, subprocess.SubprocessError) as error:
                    print(f"Live snapshot waiting ({type(error).__name__})", flush=True)
                sleep(1)
    except KeyboardInterrupt:
        pass
    finally:
        done.set()
        worker.join()
        results_worker.join()
        input_worker.join()
    for capture_id, stat in stats.items():
        if stat["savedBytes"] > FILE_HEADER.size:
            try:
                snapshot_files(link, output / "captures" / capture_id)
            except (OSError, ValueError, subprocess.SubprocessError) as error:
                print(f"Sidecar refresh ended ({type(error).__name__})", flush=True)
    collect_results()
    save(output / "recording.json", json.dumps({
        "startedAtUtc": started.isoformat(), "completedAtUtc": datetime.now(timezone.utc).isoformat(),
        "samples": samples, "captures": stats, "postSessionArtifactCount": len(revisions),
    }, indent=2).encode("utf-8"))
    print(f"Finished with {samples} snapshots and {len(stats)} raw captures", flush=True)


if __name__ == "__main__":
    main()
