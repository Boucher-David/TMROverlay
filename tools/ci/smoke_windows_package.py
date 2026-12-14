"""Verify that a packaged Windows app starts, serves replay data, and exits cleanly."""

import argparse
import ctypes
import json
import os
import socket
import struct
import subprocess
import tempfile
import time
import urllib.error
import urllib.request
import zipfile
from ctypes import wintypes
from pathlib import Path


def write_smoke_capture(directory: Path) -> None:
    # This is the documented TMRCAP01 format with a tiny synthetic weather schema.
    fields = [
        ("SessionTime", "irDouble", 5, "d"),
        ("SessionNum", "irInt", 2, "i"),
        ("SessionState", "irInt", 2, "i"),
        ("AirTemp", "irDouble", 5, "d"),
        ("TrackTempCrew", "irDouble", 5, "d"),
    ]
    schema = []
    offset = 0
    for name, type_name, type_code, format_code in fields:
        size = struct.calcsize("<" + format_code)
        schema.append(dict(name=name, typeName=type_name, typeCode=type_code, count=1,
                           offset=offset, byteSize=size, length=size, unit="", description=""))
        offset += size

    started_ms = 1780000000000
    tick_rate = 10
    frame_count = 900
    (directory / "session-info").mkdir(parents=True)
    (directory / "capture-manifest.json").write_text(json.dumps(dict(
        captureId="package-smoke", startedAtUtc="2026-05-28T20:26:40Z",
        telemetryFile="telemetry.bin", schemaFile="telemetry-schema.json",
        latestSessionInfoFile="latest-session.yaml", sessionInfoDirectory="session-info",
        sdkVersion=1, tickRate=tick_rate, bufferLength=offset, variableCount=len(schema),
        frameCount=frame_count, sessionInfoSnapshotCount=1,
    )), encoding="utf-8")
    (directory / "telemetry-schema.json").write_text(json.dumps(schema), encoding="utf-8")
    session = """WeekendInfo:
 TrackDisplayName: Package Smoke Circuit
SessionInfo:
 CurrentSessionNum: 0
 Sessions:
 - SessionNum: 0
   SessionName: Practice
   SessionType: Practice
"""
    (directory / "latest-session.yaml").write_text(session, encoding="utf-8")
    (directory / "session-info/session-0001.yaml").write_text(session, encoding="utf-8")

    with (directory / "telemetry.bin").open("wb") as stream:
        stream.write(struct.pack("<8siiiiq", b"TMRCAP01", 1, tick_rate, offset, len(schema), started_ms))
        for tick in range(frame_count):
            session_seconds = 10 + tick / tick_rate
            stream.write(struct.pack("<qiiidi", started_ms + tick * 100, tick, tick, 1,
                                     session_seconds, offset))
            stream.write(struct.pack("<diidd", session_seconds, 0, 4, 23, 31))


def ready_window_thread(pid: int) -> int | None:
    user32 = ctypes.WinDLL("user32", use_last_error=True)
    enum_callback = ctypes.WINFUNCTYPE(wintypes.BOOL, wintypes.HWND, wintypes.LPARAM)
    user32.EnumWindows.argtypes = [enum_callback, wintypes.LPARAM]
    user32.GetWindowThreadProcessId.argtypes = [wintypes.HWND, ctypes.POINTER(wintypes.DWORD)]
    user32.GetWindowThreadProcessId.restype = wintypes.DWORD
    user32.SendMessageTimeoutW.argtypes = [
        wintypes.HWND, wintypes.UINT, wintypes.WPARAM, wintypes.LPARAM, wintypes.UINT,
        wintypes.UINT, ctypes.POINTER(ctypes.c_size_t),
    ]
    user32.SendMessageTimeoutW.restype = wintypes.LPARAM
    thread = None

    @enum_callback
    def find_window(window, _):
        nonlocal thread
        owner = wintypes.DWORD()
        window_thread = user32.GetWindowThreadProcessId(window, ctypes.byref(owner))
        if owner.value == pid:
            # In browser mode the app's tray message window is hidden.
            if user32.SendMessageTimeoutW(window, 0, 0, 0, 0x2, 1000, None):
                thread = window_thread
                return False
        return True

    user32.EnumWindows(find_window, 0)
    return thread


def request_shutdown(thread: int) -> None:
    user32 = ctypes.WinDLL("user32", use_last_error=True)
    user32.PostThreadMessageW.argtypes = [wintypes.DWORD, wintypes.UINT, wintypes.WPARAM, wintypes.LPARAM]
    # WM_QUIT returns control to Program.Main for the normal host shutdown.
    if not user32.PostThreadMessageW(thread, 0x0012, 0, 0):
        raise ctypes.WinError(ctypes.get_last_error())


def weather_has_replayed_temperatures(model: dict, temperatures=("23 C", "31 C")) -> bool:
    if (model.get("overlayId"), model.get("bodyKind"), model.get("shouldRender")) != (
        "session-weather", "metrics", True
    ):
        return False
    metrics = json.dumps([model.get("metrics"), model.get("metricSections")])
    return all(temperature in metrics for temperature in temperatures)


def wait_until_ready(app: subprocess.Popen, port: int, temperatures: tuple[str, str]) -> int:
    http = urllib.request.build_opener(urllib.request.ProxyHandler({}))
    origin = f"http://localhost:{port}"
    endpoint = f"{origin}/api/overlay-model/pit-wall?pitWallPanels=session-weather"
    deadline = time.monotonic() + 60
    last_status = "No response"
    while time.monotonic() < deadline:
        if app.poll() is not None:
            raise RuntimeError(f"Packaged app exited during startup with code {app.returncode}")
        try:
            with http.open(endpoint, timeout=2) as response:
                workspace = json.load(response)
            model = workspace.get("panels", {}).get("session-weather", {})
            last_status = model.get("status", "Unknown model status")
            if workspace.get("model", {}).get("overlayId") == "pit-wall" and weather_has_replayed_temperatures(model, temperatures):
                with http.open(f"{origin}/overlays/pit-wall", timeout=2) as response:
                    if b"data-pit-wall-layout" not in response.read():
                        raise RuntimeError("Packaged Pit Wall page is missing the workspace layout")
                thread = ready_window_thread(app.pid)
                if thread is not None:
                    return thread
                last_status = "Replay data ready, Windows message loop not responsive"
        except (urllib.error.URLError, TimeoutError, json.JSONDecodeError) as exc:
            last_status = str(exc)
        time.sleep(0.25)
    raise RuntimeError(f"Packaged app did not become ready: {last_status}")


def seed_settings(storage: Path, unit: str, settings_version: int | None = None) -> None:
    settings = storage / "settings" / "settings.json"
    settings.parent.mkdir(parents=True, exist_ok=True)
    document = {
        "general": {"unitSystem": unit},
        "overlays": [{"id": "session-weather", "enabled": True, "width": 464, "height": 496}],
    }
    if settings_version is not None:
        document["settingsVersion"] = settings_version
    settings.write_text(json.dumps(document), encoding="utf-8")


def smoke(
    executable: Path,
    work: Path,
    storage: Path,
    temperatures: tuple[str, str] = ("23 C", "31 C"),
    expected_version: str | None = None,
) -> None:
    capture = work / "capture"
    write_smoke_capture(capture)
    with socket.socket() as listener:
        listener.bind(("127.0.0.1", 0))
        port = listener.getsockname()[1]
    env = os.environ | {
        "TMR_Storage__AppDataRoot": str(storage),
        "TMR_Replay__Enabled": "true",
        "TMR_Replay__CaptureDirectory": str(capture),
        "TMR_LocalhostOverlays__Enabled": "true",
        "TMR_LocalhostOverlays__Port": str(port),
        "TMR_IbtAnalysis__Enabled": "false",
        "TMR_Updates__Enabled": "false",
    }
    with (work / "process.log").open("w+b") as log:
        app = subprocess.Popen([str(executable)], cwd=executable.parent, env=env,
                               stdout=log, stderr=subprocess.STDOUT)
        try:
            thread = wait_until_ready(app, port, temperatures)
            print(f"Packaged Windows tray responded and Pit Wall served {', '.join(temperatures)}.")
            request_shutdown(thread)
            if app.wait(timeout=30) != 0:
                raise RuntimeError(f"Packaged app exited with code {app.returncode}")
            runtime = json.loads((storage / "runtime-state.json").read_text(encoding="utf-8"))
            version = runtime.get("appVersion", {}).get("informationalVersion")
            if expected_version and version != expected_version:
                raise RuntimeError(f"Expected installed version {expected_version}, got {version}")
            if not runtime.get("stoppedCleanly") or runtime.get("shutdownPhase") != "host_stop_completed":
                raise RuntimeError(f"Packaged app did not complete host shutdown: {runtime}")
            events = {
                json.loads(line)["name"]
                for path in (storage / "logs" / "events").glob("events-*.jsonl")
                for line in path.read_text(encoding="utf-8").splitlines()
            }
            if not {"replay_started", "replay_stopped", "host_stop_completed"} <= events:
                raise RuntimeError(f"Missing replay or shutdown events: {sorted(events)}")
            print("Packaged Windows app completed host shutdown.")
        except Exception:
            log.seek(0)
            print(log.read().decode(errors="replace"))
            for path in sorted((storage / "logs").rglob("*.log")):
                print(path.read_text(encoding="utf-8", errors="replace")[-6000:])
            raise
        finally:
            if app.poll() is None:
                app.kill()
                app.wait(timeout=10)


def install_msi(package: Path, destination: Path, log: Path) -> Path:
    # The pinned Velopack version uses the WiX directory property in quiet mode.
    result = subprocess.run(
        ["msiexec.exe", "/i", str(package.resolve(strict=True)), "/qn", "/norestart",
         "ALLUSERS=2", "MSIINSTALLPERUSER=1", f"INSTALLFOLDER={destination}",
         "/l*v", str(log)],
        timeout=120,
        check=False,
    )
    executable = destination / "current" / "TMROverlay.exe"
    if result.returncode != 0 or not executable.is_file():
        if log.exists():
            contents = log.read_bytes()
            encoding = "utf-16" if contents.startswith((b"\xff\xfe", b"\xfe\xff")) else "utf-8"
            print(contents.decode(encoding, errors="replace")[-10000:])
        raise RuntimeError(f"MSI install returned {result.returncode}, executable expected at {executable}")
    return executable


def main() -> None:
    parser = argparse.ArgumentParser(description=__doc__)
    inputs = parser.add_mutually_exclusive_group(required=True)
    inputs.add_argument("--publish-directory", type=Path)
    inputs.add_argument("--package-zip", type=Path)
    inputs.add_argument("--package-msi", type=Path)
    parser.add_argument("--prior-msi", type=Path)
    parser.add_argument("--expected-version")
    args = parser.parse_args()
    with tempfile.TemporaryDirectory(prefix="tmr-package-smoke-") as temp:
        work = Path(temp)
        storage = work / "data"
        if args.package_msi:
            if not args.prior_msi or not args.expected_version:
                parser.error("--package-msi requires --prior-msi and --expected-version")
            if os.environ.get("RUNNER_ENVIRONMENT") != "github-hosted":
                parser.error("The MSI upgrade test installs both versions on a disposable GitHub-hosted runner")
            directory = work / "install"
            install_msi(args.prior_msi, directory, work / "prior-install.log")
            seed_settings(storage, "Imperial", settings_version=11)
            executable = install_msi(args.package_msi, directory, work / "upgrade-install.log")
            smoke(executable, work, storage, ("73 F", "88 F"), args.expected_version)
            return

        directory = args.publish_directory or work / "package"
        if args.package_zip:
            with zipfile.ZipFile(args.package_zip) as package:
                package.extractall(directory)
        seed_settings(storage, "Metric")
        smoke((directory / "TMROverlay.exe").resolve(strict=True), work, storage)


if __name__ == "__main__":
    main()
