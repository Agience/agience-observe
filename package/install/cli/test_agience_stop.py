"""`agience.py stop` frees every service port, even when the `start` that ran them was killed.

A fake `start` stands in for the real one: a Python process that launches one loopback listener per
service (on ports picked here), records them in the home's run file the way `start` does, and
sleeps. Killing that process outright leaves its listeners running, which is the case `stop` is for.
No service is installed or started.
"""

from __future__ import annotations

import json
import pathlib
import socket
import subprocess
import sys
import time

sys.path.insert(0, str(pathlib.Path(__file__).resolve().parent))
import agience  # noqa: E402

LISTENER = (
    "import socket, sys, time\n"
    "s = socket.socket(); s.bind(('127.0.0.1', int(sys.argv[1]))); s.listen()\n"
    "while True: time.sleep(1)\n"
)

FAKE_START = (
    "import json, os, subprocess, sys, time\n"
    "run_file, listener, *ports = sys.argv[1:]\n"
    "kids = [subprocess.Popen([sys.executable, '-c', listener, p]) for p in ports]\n"
    "os.makedirs(os.path.dirname(run_file), exist_ok=True)\n"
    "open(run_file, 'w').write(json.dumps({'start': os.getpid(),\n"
    "    'services': {'s' + str(i): k.pid for i, k in enumerate(kids)}}))\n"
    "while True: time.sleep(1)\n"
)


def _free_port() -> int:
    with socket.socket() as s:
        s.bind(("127.0.0.1", 0))
        return s.getsockname()[1]


def _wait(cond, timeout=20.0) -> bool:
    deadline = time.monotonic() + timeout
    while time.monotonic() < deadline:
        if cond():
            return True
        time.sleep(0.2)
    return False


def test_stop_frees_every_port_a_killed_start_left_listening(tmp_path, monkeypatch, capsys):
    ports = [_free_port(), _free_port()]
    services = tuple(agience.Service(f"s{i}", p, None, "info", app="x:app")
                     for i, p in enumerate(ports))
    monkeypatch.setattr(agience, "SERVICES", services)
    layout = agience.Layout(tmp_path)

    start = subprocess.Popen([sys.executable, "-c", FAKE_START, str(layout.run_file), LISTENER,
                              *map(str, ports)])
    try:
        assert _wait(lambda: all(agience.port_is_bound(p, 0.5) for p in ports))
        assert _wait(layout.run_file.is_file)
        start.kill()                                   # ended without its cleanup
        start.wait(timeout=10)
        assert all(agience.port_is_bound(p, 0.5) for p in ports), "the listeners outlive start"

        assert agience.main(["--home", str(tmp_path), "stop"]) == 0
        assert not any(agience.port_is_bound(p, 0.5) for p in ports)
        assert not layout.run_file.exists()
        assert "port %d is free" % ports[0] in capsys.readouterr().out
    finally:
        if start.poll() is None:
            start.kill()
        try:
            for pid in json.loads(layout.run_file.read_text())["services"].values():
                agience.end_process(int(pid), force=True)
        except (OSError, ValueError):
            pass


def test_stop_without_a_recorded_start_kills_nothing_and_reports_a_bound_port(
        tmp_path, monkeypatch, capsys):
    port = _free_port()
    monkeypatch.setattr(agience, "SERVICES",
                        (agience.Service("s0", port, None, "info", app="x:app"),))
    other = subprocess.Popen([sys.executable, "-c", LISTENER, str(port)])
    try:
        assert _wait(lambda: agience.port_is_bound(port, 0.5))
        assert agience.main(["--home", str(tmp_path), "stop"]) == 1
        assert other.poll() is None, "a listener this home did not start is never killed"
        assert "something still listens on port %d" % port in capsys.readouterr().out
    finally:
        other.kill()
        other.wait(timeout=10)


def test_record_run_names_this_process_and_each_service(tmp_path):
    layout = agience.Layout(tmp_path)

    class P:
        pid = 4242

    agience.record_run(layout, [(agience.ORIGIN, P())])
    recorded = json.loads(layout.run_file.read_text(encoding="utf-8"))
    assert recorded["services"] == {"origin": 4242}
    assert isinstance(recorded["start"], int)
