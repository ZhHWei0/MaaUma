# Windows 安装包与便携包发布

打包参照 [M9A 的发行流程](https://github.com/MAA1999/M9A/blob/main/.github/workflows/release.yml)：把前端、任务资源和运行时打成安装程序和免安装 ZIP。当前仅构建 Windows x64。

## 本地打包

在 Windows x64 上使用 Python 3.12，在仓库根目录运行：

```powershell
python -X utf8 scripts/build-release.py --version v1.0.0
```

省略 `--version` 会读取 `assets/interface.json` 中的版本。脚本自动下载锁定的官方 MFA、.NET、嵌入式 Python、Agent wheels、中文 OCR 模型，按 `scripts/release-dependencies.json` 校验后缓存到 `build/release-cache/`。不需要事先安装 MFA、准备模型或安装 Python 依赖。可通过 `--cache` 和 `--output` 更改目录。

以 v1.0.0 为例，脚本在 `dist/` 生成五个文件：

- `MaaUma-v1.0.0-setup.exe` 和 `.exe.sha256`：中文安装程序及校验文件。构建脚本校验并缓存 Inno Setup 7.1.1，在临时目录使用便携模式编译。放入 `assets/MaaUma.ico` 后会自动用于安装程序和快捷方式。
- `MaaUma-v1.0.0-portable.zip`：Windows x64 便携包，包含运行时、[快速开始](quick-start.md) 和 [第三方声明](third-party.md)。打包时将 [默认布局](../assets/mfa_layout.json) 放入便携包的 `resource/mfa_layout.json`，资源更新包不包含该文件，以保留用户调整过的布局。
- `MaaUma-v1.0.0-portable.zip.sha256`：供用户校验便携包。
- `MaaUma-v1.0.0-resource-win-x64.zip`：MFA 资源更新包，包含根目录的 `interface.json`、`resource/`（含 OCR）和 `agent/`，复用便携版已有的运行时。GitHub 为附件提供 SHA256；不上传带 `win-x64` 的额外校验附件，避免与更新包同优先级。

开发时将测试任务的名称（`name`）以「临时测试」开头。打包脚本会从安装包、便携包和资源更新包的任务列表中排除这些任务，保留其余任务的顺序，不修改源码中的 `assets/interface.json`。

脚本分别验证便携包全新解压和替换资源后的运行环境，检查 MaaFramework 加载项目资源并连接 Agent；不启动游戏或模拟器。

## GitHub 发布

1. 提交并推送项目变更到 GitHub（包括 `.github/workflows/release.yml`）。
2. 可在 **Actions → Build Windows package → Run workflow** 手动打包预览，从本次运行的 Artifacts 下载。也可把本地生成的五个文件直接上传到 Release 草稿。
3. 正式发版时在所需提交上创建并推送版本标签，例如：

   ```powershell
   git tag v1.0.0
   git push origin v1.0.0
   ```

4. 工作流会构建 EXE 和 ZIP 并创建 **Draft Release**。核对版本、压缩包和说明后，在 Releases 中点击 **Publish release**。用户首次安装推荐下载 `setup.exe`；已接入更新的便携版可直接在 MFA 更新资源。

MFA v2.15.2 使用 `interface.json` 的 `github` 字段检查 GitHub Releases。打包脚本仅在高于 v0.2.0 的便携版中写入该地址，源码调试配置不启用它。MFA 优先选取符合 `win-x64` 的附件。发布时仅给资源 ZIP 使用这个后缀，并保留便携包及其校验文件的 `portable` 命名。更新包不含用户 `config/`。若更换前端或包内运行时，请在 Release 说明中提醒用户下载新版安装包或便携包，不能仅靠资源更新安装新运行时。

独立前端的「设置 → 资源更新」也使用同一个正式版 `resource-win-x64.zip` 和 GitHub 提供的 SHA-256，不需要另发资源包。独立版在安装后会验证资源能否由内置运行时加载；若新资源依赖新版前端或运行时，请同时提供完整独立版 ZIP，并在发行说明中注明。

## 日常开发

如果使用已有的 MFA 环境调试，可将 `assets/interface.json`、`assets/resource/` 与 `assets/agent/` 的源码复制到 MFA 程序目录，先按 [OCR 模型说明](../assets/resource/model/ocr/README.md) 准备模型，再在目标目录安装 Agent 环境。不要跨目录复制 `.venv`。源码调试目录不要使用面向便携版的资源更新包：MFA 会替换 `agent/`，包内配置会切换到便携版自带的 Python。

```powershell
.\scripts\install-agent.ps1 -ProjectDirectory 'D:\MFAAvalonia' -PythonExecutable 'C:\Python312\python.exe'
```

改动流程后同步对应资源到调试目录并重启前端。仅需参考 MaaFramework 源码时才运行 `scripts/sync-framework.ps1`；它不更新前端或业务资源。打包时从官方 ZIP 重新生成，独立于日常调试目录。
