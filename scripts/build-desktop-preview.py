"""Build a separate, self-contained MaaUma desktop preview (Windows x64)."""

import argparse
from concurrent.futures import ThreadPoolExecutor
import importlib.util
import json
import os
from pathlib import Path
import re
import shutil
import subprocess
import tempfile
import zipfile


spec = importlib.util.spec_from_file_location("release", Path(__file__).with_name("build-release.py"))
release = importlib.util.module_from_spec(spec)
spec.loader.exec_module(release)
ROOT = release.ROOT
FRONTEND = ROOT / "frontend"


def assemble(package, dependencies, interface):
    env = {**os.environ, "MSBuildEnableWorkloadResolver": "false"}
    subprocess.run(["dotnet", "publish", str(FRONTEND / "MaaUma.Desktop"), "-c", "Release", "-r", "win-x64",
                    "--self-contained", "true", "-o", str(package)], check=True, timeout=300, env=env)
    release.assemble_runtime_resources(package, dependencies, extra_import_paths=("../engine",))
    interface["agent"] = {"child_exec": "./python/python.exe", "child_args": ["-B", "-u", "./agent/main.py"]}
    (package / "interface.json").write_text(json.dumps(interface, ensure_ascii=False, indent=2) + "\n", encoding="utf-8")
    engine = package / "engine"
    engine.mkdir()
    for script in ("catalog.py", "worker.py", "completion.py"):
        shutil.copy2(FRONTEND / script, engine / script)
    shutil.copy2(ROOT / "docs" / "desktop-preview.md", package / "预览版使用说明.md")
    shutil.copy2(ROOT / "LICENSE", package / "LICENSE")
    shutil.copy2(ROOT / "docs" / "third-party.md", package / "THIRD-PARTY.md")
    licenses = package / "licenses"
    licenses.mkdir(exist_ok=True)
    shutil.copy2(dependencies["MaaCommonAssets-LICENSE.txt"], licenses / "MaaCommonAssets-LICENSE.txt")
    copy_dotnet_notices(package, licenses)


def copy_dotnet_notices(package, licenses):
    deps = json.loads((package / "MaaUma.Desktop.deps.json").read_text(encoding="utf-8"))
    assets = json.loads((FRONTEND / "MaaUma.Desktop" / "obj" / "project.assets.json").read_text(encoding="utf-8"))
    for name, files in (
        ("microsoft.netcore.app.runtime.win-x64", ["LICENSE.TXT", "THIRD-PARTY-NOTICES.TXT"]),
        ("microsoft.windowsdesktop.app.runtime.win-x64", ["LICENSE"]),
    ):
        version = next(item.split("/", 1)[1] for item in deps["libraries"]
                       if item.lower().startswith(f"runtimepack.{name}/"))
        runtime = next((Path(folder) / name / version for folder in assets["packageFolders"]
                        if (Path(folder) / name / version).is_dir()), None)
        if runtime is None:
            raise RuntimeError(f"Cannot locate runtime notices for {name}/{version}")
        for filename in files:
            shutil.copy2(runtime / filename, licenses / f"{name}-{filename}")


def verify(package, screenshots):
    py = package / "python" / "python.exe"
    worker = package / "engine" / "worker.py"
    with subprocess.Popen([str(py), "-B", "-u", str(worker)], cwd=package, encoding="utf-8", errors="replace",
                          stdin=subprocess.PIPE, stdout=subprocess.PIPE, stderr=subprocess.PIPE) as process:
        # Keep stdin open during the probe; EOF is interpreted as a stop request.
        process.stdin.write('{"operation":"probe"}\n')
        process.stdin.flush()
        # The worker flushes each record and closes both streams on exit.
        with ThreadPoolExecutor(max_workers=2) as readers:
            stdout = readers.submit(process.stdout.read)
            stderr = readers.submit(process.stderr.read)
            try:
                process.wait(timeout=90)
            except subprocess.TimeoutExpired:
                subprocess.run(["taskkill", "/PID", str(process.pid), "/T", "/F"], capture_output=True, check=False)
                raise
            text, diagnostics = stdout.result(), stderr.result()
    records = [json.loads(line) for line in text.splitlines() if line.startswith("{")]
    result = next((record for record in records if record["kind"] == "result"), {})
    if process.returncode or result.get("status") != "ok":
        raise RuntimeError(f"Standalone engine probe failed: {records}\n{diagnostics[-2000:]}")
    print(f"Loaded {result['task_count']} task entries and connected Agent ({result['action_count']} actions).", flush=True)
    command = [str(package / "MaaUma.Desktop.exe"), "--check-ui", str(screenshots)]
    subprocess.run(command, cwd=package, check=True, timeout=45)
    if (package / "MFAAvalonia.exe").exists() or not (screenshots / "tasks-dark.png").is_file():
        raise RuntimeError("Unexpected frontend contents or missing UI snapshot.")
    print("Standalone UI and screenshots verified.", flush=True)


def verify_resource_update(package, work, screenshots, interface):
    # Use the same root ZIP layout as the published MFA resource asset, but a higher test version.
    major, minor, patch = map(int, interface["version"].removeprefix("v").split("-", 1)[0].split("."))
    version = f"{major}.{minor}.{patch + 1}"
    good = work / "test-resource.zip"
    broken = work / "test-resource-incompatible.zip"
    unsafe = work / "test-resource-unsafe.zip"
    for target, incompatible in ((good, False), (broken, True)):
        with zipfile.ZipFile(target, "w", compression=zipfile.ZIP_DEFLATED, compresslevel=1) as archive:
            data = json.loads((package / "interface.json").read_text(encoding="utf-8"))
            data["version"] = version
            # Exercise the additional metadata in the existing MFA package as well.
            data["github"] = "https://github.com/ZhHWei0/MaaUma"
            if incompatible:
                data["task"][0]["entry"] = "__not_a_real_pipeline_entry__"
            archive.writestr("interface.json", json.dumps(data, ensure_ascii=False))
            for folder in ("agent", "resource"):
                for item in (package / folder).rglob("*"):
                    if item.is_file():
                        archive.write(item, item.relative_to(package).as_posix())
    with zipfile.ZipFile(unsafe, "w") as archive:
        archive.writestr("resource/../../escaped.txt", "must not be extracted")
    settings = package / "config" / "maauma-preview.json"
    settings.parent.mkdir(exist_ok=True)
    settings.write_text('{"mode":"dark","order":["领取奖励","进入主界面"],"enabled":["领取奖励"]}', encoding="utf-8")
    debug = package / "debug"
    debug.mkdir(exist_ok=True)
    (debug / "update-check.txt").write_text("keep log", encoding="utf-8")
    subprocess.run([str(package / "MaaUma.Desktop.exe"), "--check-update", str(screenshots),
                    str(good), str(broken), str(unsafe)], cwd=package, check=True, timeout=210)
    print("Resource update, rollback, path rejection, and settings preservation verified.", flush=True)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--cache", type=Path, default=ROOT / "build" / "release-cache")
    parser.add_argument("--output", type=Path, default=ROOT / "dist" / "preview")
    parser.add_argument("--screenshots", type=Path, default=ROOT / "build" / "desktop-preview-screenshots")
    args = parser.parse_args()
    if os.name != "nt":
        parser.error("Windows x64 is required to verify this desktop package")
    cache, output, screenshots = [path.resolve() for path in (args.cache, args.output, args.screenshots)]
    cache.mkdir(parents=True, exist_ok=True)
    output.mkdir(parents=True, exist_ok=True)
    interface = json.loads((release.ASSETS / "interface.json").read_text(encoding="utf-8-sig"))
    version = interface["version"].removeprefix("v")
    if not re.fullmatch(r"\d+\.\d+\.\d+(?:-[0-9A-Za-z]+(?:[.-][0-9A-Za-z]+)*)?", version):
        parser.error("Invalid version in interface.json")
    locks = json.loads(release.LOCK.read_text(encoding="utf-8"))
    names = [name for name in locks if name not in {"dotnet-runtime.zip", "mfa-win.zip", "MFAAvalonia-LICENSE.txt"}]
    with ThreadPoolExecutor(max_workers=5) as pool:
        downloads = {name: pool.submit(release.download, cache, name, locks[name]) for name in names}
        dependencies = {name: future.result() for name, future in downloads.items()}
    label = f"MaaUma-v{version}-desktop-preview"
    with tempfile.TemporaryDirectory(prefix="maauma-preview-", dir=output) as work:
        workspace = Path(work)
        package = workspace / label
        package.mkdir()
        assemble(package, dependencies, interface)
        archive = workspace / (label + ".zip")
        release.write_zip(package, archive, label)
        relocated = workspace / "解压 检查"
        release.unpack(archive, relocated)
        verify(relocated / label, screenshots)
        if "-" not in version:
            verify_resource_update(relocated / label, workspace, screenshots, interface)
        archive.replace(output / archive.name)
    path = output / (label + ".zip")
    print(f"Built {path} ({path.stat().st_size / 1024**2:.1f} MiB)")


if __name__ == "__main__":
    main()
