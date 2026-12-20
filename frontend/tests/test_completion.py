from pathlib import Path
from tempfile import TemporaryDirectory
from types import SimpleNamespace
import sys
import unittest

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))
from completion import GAME_PACKAGE, execute_completion, resolve_mumu, shutdown_emulator
from worker import Cancelled


class Controller:
    def __init__(self, calls, success=True): self.calls, self.success = calls, success
    def post_click_key(self, key): self.calls.append(("home", key)); return self
    def post_stop_app(self, app): self.calls.append(("game", app)); return self
    def wait(self): return self
    @property
    def succeeded(self): return self.success


class CompletionTests(unittest.TestCase):
    def test_actions_execute_in_order(self):
        calls = []
        execute_completion(dict(return_home=True, close_game=True, close_emulator=True), Controller(calls),
                           Path("adb.exe"), "device", lambda: [], lambda: None, lambda *_: None,
                           shutdown=lambda *_: calls.append(("emulator",)))
        self.assertEqual(calls, [("home", 3), ("game", GAME_PACKAGE), ("emulator",)])

    def test_default_no_action(self):
        calls = []
        execute_completion({}, Controller(calls), Path("adb.exe"), "device", lambda: [], lambda: None, lambda *_: None)
        self.assertEqual(calls, [])

    def test_failure_and_stop_do_not_trigger_other_actions(self):
        actions = dict(return_home=True, close_game=True, close_emulator=True)
        calls = []
        with self.assertRaises(RuntimeError):
            execute_completion(actions, Controller(calls, False), Path("adb.exe"), "device", lambda: [], lambda: None, lambda *_: None)
        self.assertEqual(calls, [("home", 3)])
        calls.clear()
        def stop(): raise Cancelled
        with self.assertRaises(Cancelled):
            execute_completion(actions, Controller(calls), Path("adb.exe"), "device", lambda: [], stop, lambda *_: None)
        self.assertEqual(calls, [])

    def test_mumu_requires_exact_unique_device_and_fresh_index(self):
        with TemporaryDirectory() as location:
            adb = Path(location) / "adb.exe"
            manager = adb.with_name("MuMuManager.exe")
            manager.touch()
            def device(index, address):
                return SimpleNamespace(adb_path=adb, address=address, config={"extras": {"mumu": {"enable": True, "index": index}}})
            a, b = device(2, "127.0.0.1:1234"), device(7, "127.0.0.1:1235")
            self.assertEqual(resolve_mumu(adb, a.address, lambda: [a, b]), (manager, 2))
            self.assertIsNone(resolve_mumu(adb, a.address, lambda: [a, a]))
            self.assertIsNone(resolve_mumu(adb, "127.0.0.1:9999", lambda: [a, b]))
            self.assertIsNone(resolve_mumu(adb, a.address, lambda: [device(-1, a.address)]))
            calls = []
            def command(*args):
                calls.append(args)
                return SimpleNamespace(returncode=1, stdout="", stderr="device not found") if args[-1] == "get-state" else SimpleNamespace(returncode=0, stdout="", stderr="")
            shutdown_emulator(adb, a.address, lambda: [a, b], lambda: None, lambda *_: None, command)
            self.assertEqual(calls[0], (manager, "api", "-v", "2", "shutdown_player"))
            self.assertEqual(calls[1], (adb, "-s", a.address, "get-state"))

    def test_unsupported_device_never_issues_shutdown(self):
        with self.assertRaises(RuntimeError):
            shutdown_emulator(Path("adb.exe"), "127.0.0.1:5555", lambda: [], lambda: None, lambda *_: None,
                              lambda *_: self.fail("Must not issue any command"))


if __name__ == "__main__": unittest.main()
