"""Completion actions for the *selected* Android instance. No process-name killing."""

from pathlib import Path
import re
import subprocess
import time


GAME_PACKAGE = "com.bilibili.umamusu"


def _command(executable, *args):
    return subprocess.run([str(executable), *args], stdin=subprocess.DEVNULL,
                          capture_output=True, text=True, encoding="utf-8", errors="replace",
                          timeout=15, creationflags=subprocess.CREATE_NO_WINDOW)


def _mumu_index(device):
    try:
        config = device.config["extras"]["mumu"]
        index = config["index"]
        if config.get("enable") is True and type(index) is int and index >= 0:
            return index
    except (KeyError, TypeError, AttributeError):
        pass
    return None


def resolve_mumu(adb, address, find_devices):
    """Do not guess the instance index from its port or use stale saved metadata."""
    matches = [device for device in find_devices() if device.address == address
               and Path(device.adb_path).resolve() == adb.resolve()]
    if len(matches) != 1:
        return None
    device = matches[0]
    index = _mumu_index(device)
    manager = Path(device.adb_path).parent / "MuMuManager.exe"
    if index is None or not manager.is_file():
        return None
    return manager, index


def shutdown_emulator(adb, address, find_devices, check_stop, log, command=_command):
    """Issue a supported, instance-specific console command or fail closed."""
    if re.fullmatch(r"emulator-\d{1,5}", address):
        check_stop()
        confirm = command(adb, "-s", address, "emu", "avd", "name")
        if confirm.returncode != 0 or not confirm.stdout.strip().endswith("OK"):
            raise RuntimeError("无法确认 Android Studio 模拟器实例，未执行关闭。")
        check_stop()
        result = command(adb, "-s", address, "emu", "kill")
        if result.returncode != 0 or "OK" not in result.stdout.splitlines():
            raise RuntimeError("Android Studio 模拟器未接受关闭命令。")
    else:
        target = resolve_mumu(adb, address, find_devices)
        if target is None:
            raise RuntimeError("当前模拟器无法安全确认关闭目标。仅支持可验证的 MuMu 或 Android Studio 实例，请手动退出。")
        manager, index = target
        check_stop()
        log(f"正在关闭 MuMu 实例 {index}（{address}）…")
        result = command(manager, "api", "-v", str(index), "shutdown_player")
        if result.returncode != 0:
            raise RuntimeError(f"MuMu 关闭命令失败（{result.returncode}）。请手动退出。")

    # A successful console exit alone does not prove the selected instance closed.
    deadline = time.monotonic() + 20
    while time.monotonic() < deadline:
        check_stop()
        state = command(adb, "-s", address, "get-state")
        # A device can be briefly offline while shutting down; wait until it is absent.
        if state.returncode != 0 and "not found" in (state.stdout + state.stderr).lower():
            return
        time.sleep(0.5)
    raise RuntimeError("未能确认本次连接的模拟器已退出，请检查模拟器状态。")


def execute_completion(actions, controller, adb, address, find_devices, check_stop, log,
                       shutdown=shutdown_emulator):
    """Called only after queue success and Agent cleanup, never from a finally block."""
    check_stop()
    if actions.get("return_home"):
        log("完成后：返回模拟器主屏幕…")
        if not controller.post_click_key(3).wait().succeeded:  # Android KEYCODE_HOME
            raise RuntimeError("返回模拟器主屏幕失败。")
        check_stop()
        log("已返回模拟器主屏幕。", "success")
    if actions.get("close_game"):
        log("完成后：退出赛马娘…")
        if not controller.post_stop_app(GAME_PACKAGE).wait().succeeded:
            raise RuntimeError("退出赛马娘失败。")
        check_stop()
        log("已退出赛马娘。", "success")
    if actions.get("close_emulator"):
        log("完成后：退出模拟器…")
        shutdown(adb, address, find_devices, check_stop, log)
        check_stop()
        log("已退出本次连接的模拟器。", "success")
    check_stop()
