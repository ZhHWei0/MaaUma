"""Build the parallel Windows x64 MaaUma Avalonia preview, never the regular release."""
import argparse
import concurrent.futures
import importlib.util
import json
import os
from pathlib import Path
import shutil
import subprocess
import tempfile

spec = importlib.util.spec_from_file_location("release", Path(__file__).with_name("build-release.py"))
release = importlib.util.module_from_spec(spec)
spec.loader.exec_module(release)
ROOT = release.ROOT
PREVIEW = ROOT / "frontend" / "avalonia-preview"
TAG = "2.15.2"
SOURCE_NAME = f"mfa-source-v{TAG}.zip"
SOURCE = (
    f"https://codeload.github.com/MaaXYZ/MFAAvalonia/zip/refs/tags/v{TAG}",
    "sha256:76dd02afe4b1529b1d4f6416b3442e1bd7e64f13b72d8a3b428f955b5e26f67a",
)
LABEL = "MaaUma-Avalonia-Preview-1"
ENTRY = "Start MaaUma Avalonia.cmd"


def source_tree(source_archive, destination, patch=PREVIEW / "maauma.patch"):
    release.unpack(source_archive, destination)
    tree = destination / f"MFAAvalonia-{TAG}"
    subprocess.run(["git", "-c", "core.autocrlf=false", "apply", "--whitespace=nowarn", str(patch)],
                   cwd=tree, check=True)
    return tree


def publish(tree, output):
    project = "MFAAvalonia.Desktop/MFAAvalonia.Desktop.csproj"
    subprocess.run(["dotnet", "restore", project, "-r", "win-x64", "--configfile", "MFAAvalonia/NuGet.Config"],
                   cwd=tree, check=True)
    subprocess.run(["dotnet", "publish", project, "-c", "Release", "-r", "win-x64", "--no-restore",
                    f"-p:Version={TAG}", "-o", str(output.resolve())], cwd=tree, check=True)


def assemble(package, published, dependencies, include_source=True):
    shutil.copytree(published, package, dirs_exist_ok=True)
    (package / "runtimes/win-x64/native/plugins").mkdir(parents=True, exist_ok=True)
    release.unpack(dependencies["dotnet-runtime.zip"], package / "dotnet")
    release.assemble_runtime_resources(package, dependencies)
    interface = json.loads((release.ASSETS / "interface.json").read_text(encoding="utf-8-sig"))
    interface["github"] = "https://github.com/ZhHWei0/MaaUma"
    interface["agent"]["child_exec"] = "./python/python.exe"
    interface["agent"]["child_args"] = ["-B", "-u", "./agent/main.py"]
    (package / "interface.json").write_text(json.dumps(interface, indent=2, ensure_ascii=False) + "\n", encoding="utf-8")
    (package / ENTRY).write_bytes(
        b'@echo off\r\nsetlocal\r\nset "DOTNET_ROOT_X64=%~dp0dotnet"\r\n'
        b'start "" /D "%~dp0." "%~dp0MFAAvalonia.exe" %*\r\n'
    )
    # Do not ship the upstream installer for dependencies that are already included.
    (package / "DependencySetup_依赖库安装_win.bat").unlink(missing_ok=True)
    notices = package / "licenses"
    notices.mkdir(exist_ok=True)
    shutil.copy2(ROOT / "LICENSE", notices / "MaaUma-MIT.txt")
    for name in ("MFAAvalonia-LICENSE.txt", "MaaCommonAssets-LICENSE.txt"):
        shutil.copy2(dependencies[name], notices / name)
    shutil.copy2(ROOT / "docs" / "third-party.md", package / "THIRD-PARTY.md")
    shutil.copy2(ROOT / "docs" / "avalonia-preview.md", package / "使用说明.md")
    if include_source:
        source = package / "frontend-source"
        source.mkdir()
        shutil.copy2(dependencies[SOURCE_NAME], source / SOURCE_NAME)
        shutil.copy2(PREVIEW / "maauma.patch", source / "maauma.patch")
        shutil.copy2(PREVIEW / "BUILD.md", source / "BUILD.md")


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--cache", type=Path, default=ROOT / "build" / "release-cache")
    parser.add_argument("--upstream-source", type=Path, default=ROOT / "build" / SOURCE_NAME)
    parser.add_argument("--output", type=Path, default=ROOT / "dist" / "avalonia-preview")
    args = parser.parse_args()
    if os.name != "nt":
        parser.error("Build this Windows preview on Windows")
    cache, output = args.cache.resolve(), args.output.resolve()
    cache.mkdir(parents=True, exist_ok=True)
    output.mkdir(parents=True, exist_ok=True)
    archive = output / f"{LABEL}.zip"
    checksum = output / f"{LABEL}.zip.sha256"
    if archive.exists() or checksum.exists():
        parser.error(f"Refusing to replace an existing preview in {output}")
    lock = json.loads(release.LOCK.read_text(encoding="utf-8"))
    with concurrent.futures.ThreadPoolExecutor(max_workers=5) as pool:
        downloads = {name: pool.submit(release.download, cache, name, entry)
                     for name, entry in lock.items() if name != "mfa-win.zip"}
        dependencies = {name: future.result() for name, future in downloads.items()}
    if args.upstream_source.is_file():
        source = args.upstream_source.resolve()
        if release.digest(source) != SOURCE[1].split(":", 1)[1]:
            parser.error("MFAAvalonia source ZIP SHA256 does not match the pinned archive")
    else:
        source = release.download(cache, SOURCE_NAME, SOURCE)
    dependencies[SOURCE_NAME] = source
    with tempfile.TemporaryDirectory(prefix="uma-av-", dir=output) as workspace:
        work = Path(workspace)
        tree = source_tree(source, work / "src")
        publish(tree, work / "bin")
        package = work / LABEL
        assemble(package, work / "bin", dependencies)
        trial = work / archive.name
        release.write_zip(package, trial, LABEL)
        relocated = work / "解压 检查"
        release.unpack(trial, relocated)
        app = relocated / LABEL
        subprocess.run([str(app / "python/python.exe"), "-B", str(release.SMOKE), str(app), ENTRY],
                       cwd=app, check=True, timeout=90)
        temporary_checksum = work / checksum.name
        temporary_checksum.write_text(f"{release.digest(trial)}  {archive.name}\n", encoding="ascii")
        trial.rename(archive)
        temporary_checksum.rename(checksum)
    print(f"Built {archive}", flush=True)


if __name__ == "__main__":
    main()
