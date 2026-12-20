# MaaUma 独立前端预览（Windows x64）

预览版直接使用 MaaFramework、MaaUma 任务资源和 Python Agent，不包含 MFAAvalonia。原 MFA 便携版的打包与启动入口保持不变，两个版本可分别解压、按需切换；**不要让它们同时操作同一模拟器**。

1. 完整解压 `MaaUma-v…-desktop-preview.zip`，双击 **`MaaUma.Desktop.exe`**。压缩包已包含 MaaFramework、任务流程、识图素材、OCR 模型、Python Agent、Python 和 .NET 运行时，无需另装 Python 或 .NET。模拟器及游戏需自行准备。
2. 在顶部「设置」自动检测模拟器，或选模拟器自带的 ADB 可执行文件并填写设备地址。建议先用「测试连接」检查 9:16 截图；测试不会点击游戏。
3. 回到「任务」：左侧勾选要执行的任务，按住任务名称或拖动把手调整执行顺序，点击齿轮在中间改选项；单选项在当前位置展开列表，点选即保存，较长的列表可用关键词筛选。右侧显示本轮任务的开始、完成、失败、停止，以及竞技值不足、入场券用完等影响执行的提示，开始新一轮时自动清空。连接、识图和点击等详细步骤不会刷屏，但仍写入 `debug/maauma-frontend.log`；「导出日志」会保存含这些步骤的本轮完整日志。临时测试任务不显示；初次使用时按任务目录提供的默认顺序显示，拖动后会记住你的顺序。任务失败会停下队列，不在未知画面继续执行。
4. 左下「完成后」齿轮可组合选择返回模拟器主屏幕、退出赛马娘、退出模拟器、退出 MaaUma。默认无动作，勾选「仅当次」只影响下一次开始的任务，不保存临时选项；清空可恢复无动作。所有任务成功且 Agent 清理后才执行，手动停止或失败时不执行。当前退出模拟器仅支持可通过 ADB 和实例信息确认的 MuMu 和 Android Studio 模拟器；关闭失败保留前端，不批量结束进程。
5. 「设置 → 外观」提供跟随系统、浅色和深色，以及预设或自选强调色。展开「色盘选色」，用色相滑条和色盘选色，也可直接填入 `#RRGGBB`，再点「应用自选色」。自选色会为可读性自动调整。

## 更新任务资源

在 **设置 → 资源更新** 点击「检查更新」。独立版检查 MaaUma 的 GitHub 正式发行版；有更新时会显示版本和大小，经确认才下载。在线安装会对照 GitHub 提供的 SHA-256 校验附件；网络不通时，可使用「从本地 ZIP 更新」选取从官方发布页下载的 `MaaUma-v…-resource-win-x64.zip`。不要导入完整便携 ZIP 或来路不明的资源包。

更新仅替换 `interface.json`、`resource/` 和 `agent/`，会验证 MaaFramework 和 Agent 能否加载新资源，不连接模拟器；验证失败会恢复旧资源。更新成功后任务列表会立即刷新。更新不覆盖配置和历史日志，任务运行期间不能更新。只安装比当前版本更高的正式版本。原 MFA 版仍可用它自带的资源更新。

独立版把设置保存到 `config/maauma-preview.json`，不读写 MFA 设置。更新前端程序、Python 或 MaaFramework 运行时仍需解压完整新版预览包，可将该配置文件复制到新目录的 `config/`。若缺少 `VCRUNTIME` 或 `MSVCP`，参照 [快速开始](quick-start.md) 安装 VC++ x64 运行库。

## 本地构建与验证

在 Windows x64 上安装 .NET 10 SDK 与 Python 3.12 或更新版本，然后运行：

```powershell
python -X utf8 scripts/build-desktop-preview.py
```

脚本把 WPF 前端发布为自包含程序，使用与现有便携包相同的 Python、MaaFramework 和 OCR 锁定依赖，在 `dist/preview/` 生成独立 ZIP。它会实际解压验证任务入口、OCR 资源、Agent 注册，并检查三栏界面的基本交互、资源更新和失败回退；截图保存在 `build/desktop-preview-screenshots/`。这些检查不运行游戏，不能替代用真实模拟器验证 ADB 和各任务的端到端行为。旧版仍用 `scripts/build-release.py` 打包。

前端源码位于 `frontend/MaaUma.Desktop/`；`frontend/worker.py` 通过内置 Python 调用 MaaFramework 的 Toolkit、ADB 控制器、Tasker 与 AgentClient；`frontend/catalog.py` 解析 MaaUma 提供的任务和开关、单选及其嵌套选项。连接行为参考 MFAAvalonia，独立前端没有链接或复制 MFAAvalonia 的代码。
