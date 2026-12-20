"""JSON-lines worker for the independent desktop UI. No UI or MFA dependencies."""

from contextlib import contextmanager
import json
import os
from pathlib import Path
import subprocess
import sys
import time
import traceback

from catalog import resolve_task
from completion import execute_completion


def require(condition, message):
    if not condition:
        raise RuntimeError(message)


class Cancelled(Exception):
    pass


# Only confirmed business outcomes belong in the task panel. Do not infer a
# milestone from a pipeline starting, an OCR attempt, or a click node name.
ARENA_EMPTY = "团队竞技场：竞技值不足，不再参赛。"
TASK_NOTICES = {
    "团队竞技场_首次进入竞技值不足": ARENA_EMPTY,
    "团队竞技场_竞技值不足": ARENA_EMPTY,
    "社团_上次请求未结束": "社团签到：上次捐赠请求尚未结束，本次不重复发起。",
    "日常赛事_入场券已用完": "日常赛事：入场券已用完，不再参加日常赛。",
    "日常传奇赛事_入场券已用完": "传奇赛事：入场券已用完，不再参加传奇赛。",
    "自动养成_领取待接入": "自动养成：领取流程尚未接入，已跳过领取。",
}


def report_pipeline_event(event, details, log, progress, seen):
    if event == "Node.PipelineNode.Starting":
        log(f"执行：{details.get('name', '')}")
    elif isinstance(details.get("focus"), dict):
        message = details["focus"].get(event)
        if isinstance(message, str) and message:
            log(message, "success" if event.endswith("Succeeded") else "info")

    # Action.Succeeded carries the actual matched node name. PipelineNode.Starting
    # describes the current node while it may still be looking for a next match.
    if event == "Node.Action.Succeeded" and (notice := TASK_NOTICES.get(details.get("name"))):
        key = (details.get("task_id"), notice)
        if key not in seen:
            seen.add(key)
            progress(notice)


def run(root, request, stop, emit):
    from maa.agent_client import AgentClient
    from maa.controller import AdbController
    from maa.context import ContextEventSink
    from maa.resource import Resource
    from maa.tasker import Tasker
    from maa.toolkit import Toolkit

    operation = request["operation"]
    data = json.loads((root / "interface.json").read_text(encoding="utf-8-sig"))
    debug = root / "debug"
    debug.mkdir(exist_ok=True)
    Tasker.set_log_dir(debug)

    def log(message, level="info"):
        emit("log", message=message, level=level, scope="detail")

    def progress(message, level="info"):
        emit("log", message=message, level=level, scope="task")

    shown_notices = set()

    class PipelineLog(ContextEventSink):
        def on_raw_notification(self, context, msg, details):
            report_pipeline_event(msg, details, log, progress, shown_notices)

    def check_stop():
        if stop.is_set():
            raise Cancelled

    def adb_executable(value):
        path = Path(value)
        require(path.is_absolute() and path.is_file() and path.suffix.lower() == ".exe",
                "请填写模拟器自带的 ADB 可执行文件（绝对路径）。")
        return path

    if operation == "detect":
        path = request.get("adb_path", "").strip()
        devices = Toolkit.find_adb_devices(adb_executable(path) if path else None)
        check_stop()
        return {"devices": [{
            "name": device.name, "adb_path": str(device.adb_path), "address": device.address,
            "screencap_methods": device.screencap_methods, "input_methods": device.input_methods,
            "config": device.config,
        } for device in devices]}

    require(operation in ("test", "run", "probe"), "未知的运行模式。")
    controller = None
    if operation != "probe":
        device = request["device"]
        path, address = adb_executable(device["adb_path"]), device["address"].strip()
        require(address and not address.startswith("-") and not any(c.isspace() for c in address),
                "请填写有效的 ADB 地址，例如 127.0.0.1:5555，或 emulator-5554。")
        flags = {key: device[key] for key in ("screencap_methods", "input_methods", "config")
                 if device.get(key) is not None}
        log(f"正在连接模拟器：{address}")
        controller = AdbController(path, address, **flags)
        require(controller.set_screenshot_target_short_side(data["controller"][0]["display_short_side"]),
                "无法设置截图尺寸。")
        connected = controller.post_connection().wait().succeeded
        check_stop()
        require(connected, "连接失败。请检查模拟器是否启动、ADB 是否开启，以及路径和端口是否正确。")
        capture = controller.post_screencap().wait()
        check_stop()
        require(capture.succeeded, "已连接，但无法截图。请检查模拟器的画面和截图兼容性。")
        height, width = capture.get().shape[:2]
        require(width < height and abs(width * 16 - height * 9) <= 16,
                f"模拟器画面为 {width}×{height}，请切换到 9:16 竖屏后再试。")
        log(f"连接成功 · 截图 {width}×{height}", "success")
        if operation == "test":
            return {"address": address}

    tasks = {item["name"]: item for item in data["task"]}
    selections = request.get("tasks", []) if operation == "run" else [{"name": name} for name in tasks]
    require(selections, "请先勾选至少一项任务。")
    queue = [(item["name"], *resolve_task(data, tasks[item["name"]], item.get("options", {})))
             for item in selections]
    check_stop()
    log("正在加载任务资源和 OCR…")
    resource = Resource()
    for bundle_path in data["resource"][0]["path"]:
        loaded = resource.post_bundle(root / bundle_path).wait().succeeded
        check_stop()
        require(loaded, f"资源加载失败：{bundle_path}")
    require(set(entry for _, entry, _ in queue).issubset(resource.node_list), "任务入口缺失，请检查资源版本。")
    check_stop()
    log("正在启动任务 Agent…")
    with start_agent(AgentClient, resource, root, data["agent"], check_stop) as client:
        if operation == "probe":
            actions = set(client.custom_action_list)
            require({"DailyLegendSelectCard", "RewardDerbySpin"}.issubset(actions), "Agent 自定义动作未注册。")
            return {"task_count": len(queue), "action_count": len(actions)}
        tasker = Tasker()
        require(tasker.bind(resource, controller), "无法初始化任务执行器。")
        sink = PipelineLog()
        tasker.add_context_sink(sink)
        try:
            execute_queue(tasker, queue, stop, check_stop, progress)
        finally:
            tasker.clear_context_sinks()
    # The Agent and queue have finished before any completion action runs.
    # A failed/aborted queue raises, so it cannot enter this branch.
    check_stop()
    actions = request.get("completion") or {}
    if any(actions.get(key) for key in ("return_home", "close_game", "close_emulator")):
        progress("全部任务成功，正在执行完成后动作。", "success")
        execute_completion(actions, controller, path, address, Toolkit.find_adb_devices, check_stop, log)
    return {}


def execute_queue(tasker, queue, stop, check_stop, progress):
    for name, entry, overrides in queue:
        check_stop()
        progress(f"开始任务：{name}")
        job = tasker.post_task(entry, overrides or {})
        # Only the worker thread calls the native APIs. A stopped queue never starts its next item.
        while job.pending or job.running:
            if stop.wait(0.1):
                tasker.post_stop().wait()
                break
        finished = job.wait().succeeded
        check_stop()
        require(finished, f"任务失败：{name}。为避免在错误画面继续操作，已停止队列。")
        progress(f"完成任务：{name}", "success")


@contextmanager
def start_agent(client_class, resource, root, agent, check_stop):
    client = client_class.create_tcp()
    require(client.identifier and client.set_timeout(15000), "无法初始化 Agent 连接。")
    require(client.bind(resource), "无法绑定 Agent 资源。")
    command = [sys.executable, *agent["child_args"], client.identifier]
    with subprocess.Popen(command, cwd=root, stdin=subprocess.DEVNULL,
                          stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL,
                          creationflags=subprocess.CREATE_NO_WINDOW) as child:
        try:
            connected = client.connect()
            check_stop()
            require(connected and child.poll() is None, "Agent 未能连接，请检查 debug/maauma-agent.log。")
            yield client
        finally:
            try:
                if client.connected:
                    client.disconnect()
            finally:
                if child.poll() is None:
                    child.terminate()
                child.wait(timeout=10)


class StopSignal:
    """Check the Windows stdin pipe without a blocking reader on another thread."""

    def __init__(self, fd):
        import ctypes
        from ctypes import wintypes
        import msvcrt

        self._ctypes = ctypes
        self._available = wintypes.DWORD()
        self._pipe = wintypes.HANDLE(msvcrt.get_osfhandle(fd))
        self._peek = ctypes.WinDLL("kernel32", use_last_error=True).PeekNamedPipe
        self._peek.argtypes = [wintypes.HANDLE, wintypes.LPVOID, wintypes.DWORD, wintypes.LPDWORD,
                              wintypes.LPDWORD, wintypes.LPDWORD]
        self._peek.restype = wintypes.BOOL

    def is_set(self):
        # The UI sends only one request, then either sends stop or closes the pipe.
        # Peek avoids locking the CRT input stream during native DLL initialization.
        ok = self._peek(self._pipe, None, 0, None, self._ctypes.byref(self._available), None)
        return not ok or self._available.value > 0

    def wait(self, seconds):
        time.sleep(seconds)
        return self.is_set()


def main():
    # Reserve a pipe for protocol records. Native libraries writing to stdout go to stderr instead.
    with os.fdopen(os.dup(sys.stdout.fileno()), "w", encoding="utf-8", buffering=1) as protocol:
        os.dup2(sys.stderr.fileno(), sys.stdout.fileno())
        os.environ.pop("MAAFW_BINARY_PATH", None)

        def emit(kind, **fields):
            print(json.dumps({"kind": kind, **fields}, ensure_ascii=False), file=protocol, flush=True)

        try:
            # Unbuffered so a stop arriving in the same pipe write is not consumed with the request.
            with os.fdopen(os.dup(sys.stdin.fileno()), "rb", buffering=0) as source:
                request = json.loads(source.readline().decode("utf-8"))
                emit("log", message="正在准备 MaaFramework…", level="info", scope="detail")
                result = run(Path.cwd(), request, StopSignal(source.fileno()), emit)
            emit("result", status="ok", **result)
        except Cancelled:
            emit("result", status="stopped")
        except Exception as error:
            traceback.print_exc(file=sys.stderr)
            emit("result", status="error", message=str(error))


if __name__ == "__main__":
    main()
