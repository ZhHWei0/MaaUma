# MaaUma Avalonia 试用版

这是和 WPF / 原版 MFAAvalonia 并行的试用版。完整解压后双击 `Start MaaUma Avalonia.cmd`。包内包含 Windows x64 .NET 与 Python 运行时、MaaFramework、OCR 模型、任务资源以及 Python Agent，无需另外安装旧前端；模拟器和游戏仍须另备。不要让两个前端同时控制同一个模拟器。此版在自己的目录保存配置、日志及更新文件。

- **任务**：左栏勾选任务，按住拖动来排序；点击任务查看中栏选项。单选点开后在原位选择，选择立即保存；较长的列表可搜索。右栏只用于查看运行情况。
- **设置**：先连接 Android 模拟器。启动 / 结束设置里可以选择完成后关闭前端或关闭配置的模拟器程序；关闭模拟器前请先配置正确的启动目标。界面设置提供深浅主题及自定义主题色盘。
- **资源更新**：在设置的版本更新页点检查资源更新，沿用 MFAAvalonia 的 GitHub 资源更新流程。MaaUma 资源 ZIP 与界面程序是两件事：本试用版不使用原版 MFAAvalonia 的界面自更新覆盖自身。
- **诊断**：右栏「导出日志」会导出 ZIP，而不是右栏的文字。默认保留 MaaFramework 原始日志、MaaUma Agent 日志（如果已启动过）、前端运行日志和 `run-context.json`。需要时手动勾选失败截图。日志可能跨多轮，请按 `run-context.json` 中的起止时间查找。导出前先停止任务，分享前检查日志和截图中的个人信息。

前端对应源码、构建方法和许可证在 `frontend-source`、`licenses` 中。当前试用版基于固定的 MFAAvalonia v2.15.2；不作为原版的正式替换。
