"""Build and verify a self-contained Windows x64 MaaUma distribution."""

import argparse
import concurrent.futures
import hashlib
import json
import os
from pathlib import Path, PurePosixPath
import re
import shutil
import subprocess
import tempfile
import urllib.request
import zipfile


ROOT = Path(__file__).resolve().parents[1]
ASSETS = ROOT / "assets"
LOCK = Path(__file__).with_name("release-dependencies.json")
SMOKE = Path(__file__).with_name("smoke-release.py")
UPDATE_ROOTS = ("interface.json", "resource", "agent")


def digest(path, algorithm="sha256"):
    with path.open("rb") as stream:
        return hashlib.file_digest(stream, algorithm).hexdigest()


def download(cache, name, entry):
    url, check = entry
    algorithm, expected = check.split(":", 1)
    target = cache / name
    if target.is_file() and digest(target, algorithm) == expected:
        return target
    request = urllib.request.Request(url, headers={"User-Agent": "MaaUma-release-builder"})
    for attempt in range(3):
        try:
            with tempfile.NamedTemporaryFile(dir=cache, delete=False) as stream:
                part = Path(stream.name)
                try:
                    with urllib.request.urlopen(request, timeout=60) as source:
                        shutil.copyfileobj(source, stream)
                finally:
                    stream.close()
            if digest(part, algorithm) != expected:
                raise ValueError(f"Checksum mismatch: {name}")
            part.replace(target)
            print(f"Verified {name}", flush=True)
            return target
        except OSError:
            if attempt == 2:
                raise
        finally:
            if 'part' in locals():
                part.unlink(missing_ok=True)


def unpack(archive, destination):
    with zipfile.ZipFile(archive) as src:
        for member in src.infolist():
            path = PurePosixPath(member.filename)
            if (path.is_absolute() or ".." in path.parts or ":" in member.filename
                    or "\\" in member.filename or member.external_attr >> 28 == 0xA):
                raise ValueError(f"Unsafe archive path: {member.filename}")
            if archive.suffix == ".whl" and path.parts[0].endswith(".data"):
                raise ValueError(f"Unexpected wheel installation layout: {member.filename}")
        src.extractall(destination)


def write_zip(source, target, folder_name="", *, roots=None):
    with zipfile.ZipFile(target, "w", compression=zipfile.ZIP_DEFLATED, compresslevel=3) as archive:
        for path in sorted(source.rglob("*")):
            relative = path.relative_to(source)
            if roots is not None and relative.parts[0] not in roots:
                continue
            name = (PurePosixPath(folder_name) / relative.as_posix()).as_posix()
            if path.is_file():
                archive.write(path, name)
            elif path.is_dir() and not any(path.iterdir()):
                archive.mkdir(name)


def assemble_runtime_resources(package, dependencies, *, extra_import_paths=()):
    for pattern, destination in (
        ("python-*-embed-amd64.zip", package / "python"),
        ("*.whl", package / "python" / "packages"),
    ):
        matches = sorted(path for path in dependencies.values() if path.match(pattern))
        if not matches:
            raise ValueError(f"No dependencies match {pattern}")
        for path in matches:
            unpack(path, destination)
    # ._pth gives embedded Python an isolated, relative import path (no installed Python or pip).
    (package / "python" / "python312._pth").write_text(
        "\n".join(("python312.zip", ".", "packages", "../agent", *extra_import_paths, "")), encoding="ascii"
    )
    shutil.copytree(
        ASSETS / "resource", package / "resource", dirs_exist_ok=True,
        ignore=shutil.ignore_patterns("*.onnx", "keys.txt", "_runtime", "__pycache__"),
    )
    for name in ("det.onnx", "rec.onnx", "keys.txt"):
        shutil.copy2(dependencies[name], package / "resource" / "model" / "ocr" / name)
    shutil.copytree(
        ASSETS / "agent", package / "agent",
        ignore=shutil.ignore_patterns(".venv", "__pycache__", "*.pyc"),
    )


def assemble(package, dependencies, interface, version):
    unpack(dependencies["mfa-win.zip"], package)
    # MaaFramework's plugin loader checks this directory even when no plugins are used.
    (package / "runtimes" / "win-x64" / "native" / "plugins").mkdir(exist_ok=True)
    unpack(dependencies["dotnet-runtime.zip"], package / "dotnet")
    assemble_runtime_resources(package, dependencies)
    # Filter by display name: test tasks may share an entry with a production task.
    interface["task"] = [
        task for task in interface["task"] if not task["name"].startswith("临时测试")
    ]
    interface["version"] = version.removeprefix("v")
    release_version = tuple(map(int, interface["version"].split("-", 1)[0].split(".")))
    if release_version > (0, 2, 0):
        interface["github"] = "https://github.com/ZhHWei0/MaaUma"
    interface["agent"]["child_exec"] = "./python/python.exe"
    interface["agent"]["child_args"] = ["-B", "-u", "./agent/main.py"]
    (package / "interface.json").write_text(
        json.dumps(interface, ensure_ascii=False, indent=2) + "\n", encoding="utf-8"
    )
    # The upstream MFA apphost is framework-dependent. Point only this process at our .NET.
    (package / "Start MaaUma.cmd").write_bytes(
        b'@echo off\r\nsetlocal\r\nset "DOTNET_ROOT_X64=%~dp0dotnet"\r\n'
        b'start "" /D "%~dp0." "%~dp0MFAAvalonia.exe"\r\n'
    )
    shutil.copy2(ROOT / "docs" / "quick-start.md", package / "使用说明.md")
    shutil.copy2(ROOT / "LICENSE", package / "LICENSE")
    shutil.copy2(ROOT / "docs" / "third-party.md", package / "THIRD-PARTY.md")
    notices = package / "licenses"
    notices.mkdir(exist_ok=True)
    for name in ("MFAAvalonia-LICENSE.txt", "MaaCommonAssets-LICENSE.txt"):
        shutil.copy2(dependencies[name], notices / name)


def build_setup(package, cache, target, version):
    icon = "MFAAvalonia.exe"
    print(f"Building {target.name}...", flush=True)
    compiler = download(cache, "innosetup-7.1.1-x64.exe", (
        "https://github.com/jrsoftware/issrc/releases/download/is-7_1_1/innosetup-7.1.1-x64.exe",
        "sha256:8a5a6711c3766a6e5fb74f280ba0e3551e719ce94538d901fdbd1f8f9920b3f0",
    ))
    custom = ROOT / "assets" / "MaaUma.ico"
    options = []
    if custom.is_file():
        icon = custom.name
        shutil.copy2(custom, package / icon)
        options.append(f"/DCustomIcon={custom}")
    with tempfile.TemporaryDirectory(dir=target.parent) as temp:
        subprocess.run([compiler, "/CURRENTUSER", "/PORTABLE=1", "/VERYSILENT",
                        "/SUPPRESSMSGBOXES", "/NORESTART", "/DIR=" + temp], check=True)
        subprocess.run([Path(temp) / "ISCC.exe", "/Q", f"/O{target.parent}", f"/F{target.stem}",
                        f"/DSourceDir={package}", f"/DRelease={version}",
                        f"/DIconFile={icon}", *options, ROOT / "scripts" / "setup.iss"],
                       check=True)


def verify(app):
    subprocess.run([str(app / "python" / "python.exe"), "-B", str(SMOKE), str(app)],
                   cwd=app, check=True, timeout=90)


def verify_update(archive, app, workspace):
    # MFA's GitHub updater replaces these trees before installing a full resource ZIP.
    for directory in ("agent", "resource"):
        target = (app / directory).resolve()
        if target.parent != app.resolve() or not target.is_relative_to(workspace.resolve()):
            raise ValueError(f"Unexpected verification directory: {target}")
        shutil.rmtree(target)
    unpack(archive, app)
    verify(app)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--version", help="e.g. v0.1.0 (defaults to interface.json version)")
    parser.add_argument("--cache", type=Path, default=ROOT / "build" / "release-cache")
    parser.add_argument("--output", type=Path, default=ROOT / "dist")
    args = parser.parse_args()
    if os.name != "nt":
        parser.error("Run on Windows x64 to validate the packaged Windows runtime")
    interface = json.loads((ASSETS / "interface.json").read_text(encoding="utf-8-sig"))
    version = args.version or ("v" + interface["version"].removeprefix("v"))
    if not re.fullmatch(r"v\d+\.\d+\.\d+(?:-[0-9A-Za-z]+(?:[.-][0-9A-Za-z]+)*)?", version):
        parser.error("Version must look like v0.1.0 or v0.1.0-beta.1")
    cache, output = args.cache.resolve(), args.output.resolve()
    cache.mkdir(parents=True, exist_ok=True)
    output.mkdir(parents=True, exist_ok=True)
    manifest = json.loads(LOCK.read_text(encoding="utf-8"))
    with concurrent.futures.ThreadPoolExecutor(max_workers=5) as pool:
        futures = {name: pool.submit(download, cache, name, entry) for name, entry in manifest.items()}
        dependencies = {name: future.result() for name, future in futures.items()}

    # Work in a fresh directory; never package the maintainer's MFA installation.
    # MFA v2.15.2 ranks GitHub assets by filename and does not filter checksums.
    # Give only the resource ZIP the win-x64 suffix so MFA selects it reliably.
    label = f"MaaUma-{version}-portable"
    update_name = f"MaaUma-{version}-resource-win-x64.zip"
    with tempfile.TemporaryDirectory(prefix="maauma-", dir=output) as workspace:
        work = Path(workspace)
        package = work / "stage" / label
        package.mkdir(parents=True)
        print("Assembling portable package...", flush=True)
        assemble(package, dependencies, interface, version)
        archive = work / (label + ".zip")
        update = work / update_name
        print("Writing portable and resource update ZIPs...", flush=True)
        write_zip(package, update, roots=UPDATE_ROOTS)
        # MFA reapplies changed layouts, so only ship the default with fresh installs.
        shutil.copy2(ASSETS / "mfa_layout.json", package / "resource" / "mfa_layout.json")
        write_zip(package, archive, label)
        # Verify an actual fresh extraction at a different, non-ASCII path.
        relocated = work / "解压 检查"
        print("Verifying fresh extraction...", flush=True)
        unpack(archive, relocated)
        app = relocated / label
        verify(app)
        print("Verifying resource replacement with the existing runtimes...", flush=True)
        verify_update(update, app, work)
        setup = work / f"MaaUma-{version}-setup.exe"
        build_setup(package, cache, setup, version)
        setup.replace(output / setup.name)
        archive.replace(output / archive.name)
        update.replace(output / update.name)

    artifact = output / (label + ".zip")
    for file in (artifact, output / setup.name):
        (output / (file.name + ".sha256")).write_text(
            f"{digest(file)}  {file.name}\n", encoding="ascii"
        )
    for archive_path in (artifact, output / update_name, output / setup.name):
        print(f"Built {archive_path} ({archive_path.stat().st_size / 1024**2:.1f} MiB)")


if __name__ == "__main__":
    main()
