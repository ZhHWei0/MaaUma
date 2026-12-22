<!-- markdownlint-disable MD033 MD041 -->
<div align="center">

# MaaUma

**赛马娘日常小助手**

图像识别与模拟操作，帮助完成每天的赛事、社团请求和奖励领取。<br>
由 [MaaFramework](https://github.com/MaaXYZ/MaaFramework) 驱动，使用 [MFAAvalonia](https://github.com/MaaXYZ/MFAAvalonia) 作为操作界面。

[下载 Windows 版](https://github.com/ZhHWei0/MaaUma/releases) · [新手上路](docs/quick-start.md) · [功能介绍](docs/introduction.md) · [问题反馈](https://github.com/ZhHWei0/wuma/issues)

<img alt="平台 Windows x64" src="https://img.shields.io/badge/Platform-Windows%20x64-0078D4?logo=windows&logoColor=white">
<img alt="框架 MaaFramework" src="https://img.shields.io/badge/Framework-MaaFramework-00A98F">
<a href="LICENSE"><img alt="许可 MIT" src="https://img.shields.io/badge/License-MIT-blue"></a>

</div>

## 功能列表

- **进入主界面**：启动游戏，处理跳过动画、公告等进入流程。
- **领取养成**：检查养成状态，完成后选择技能、处理技能进化和因子确认，返回主页。
- **开启自动养成**：设置马娘、剧本、继承借用、卡组、训练方针、参赛计划和活动加速。已有养成时不会开启新一轮。
- **社团签到**：处理上次捐赠奖励，按设置发起跑鞋或优胜锦旗请求；已有进行中的请求时自动结束本次任务。
- **团队竞技场**：按所选对手循环参赛，自动处理比赛结果，竞技值不足时结束。
- **日常赛事安排**：日常赛事可选金币或协助积分；日常传奇赛事支持 46 个角色选项，自动查找卡片、筛选选人并参赛，无入场券时跳过对应部分。
- **限时售卖购买**：进入限时特卖，全部选择并确认。
- **领取奖励**：领取奖励箱、普通及活动限定任务奖励；默认自动转动轮盘德比，轮盘币不足 10 时结束，可单独关闭。

赛事流程会检查并取消限时特卖弹窗，购买操作由独立任务执行。各任务的配置和适用情况见 [功能介绍](docs/introduction.md)。

## 下载与使用

1. 前往 [Releases](https://github.com/ZhHWei0/MaaUma/releases），下载 **`MaaUma-v…-setup.exe`**，选择当前用户可写的安装目录，可勾选创建桌面快捷方式。需要免安装或旧版没有安装包时，下载 **`portable.zip`** 结尾的文件并完整解压。
2. 打开 Android 模拟器，从桌面或开始菜单打开 **MaaUma**。便携版双击解压目录中的 **`Start MaaUma.cmd`**。
3. 在前端连接模拟器，选择任务并配置，首次使用先运行“进入主界面”。

安装版和便携版均包含前端、.NET、Python Agent、OCR 模型和任务资源。接入更新的安装版和便携版可在 MFA 设置中选择 GitHub 下载源并执行「资源更新」，保留任务和连接设置。`resource-win-x64.zip` 用于资源更新，**Source code** 是源码。

目前适配 **Windows x64、简体中文游戏界面、9:16 竖屏模拟器**，识别坐标按 720×1280 归一化。其他画面比例或语言需要适配。

## 独立前端预览

MaaUma 正在试用自己的 Windows 前端：顶部切换任务与设置，任务页采用「任务列表／任务设置／运行日志」三栏布局。独立版可在「设置 → 资源更新」检查 GitHub 发行版或导入官方资源 ZIP；它与原 MFA 便携版并行，不影响原版的启动和更新方式。试用与本地构建见 [独立前端预览](docs/desktop-preview.md)。

## 使用说明

- [新手上路](docs/quick-start.md)：下载、启动和连接模拟器。
- [功能介绍](docs/introduction.md)：任务设置、运行环境和赛事流程。
- [常见问题](docs/faq.md)：更新、资源加载和识别问题。
- [团队竞技场](docs/team-arena.md) · [日常传奇赛事与角色清单](docs/daily-legend-characters.md)
- [限时售卖](docs/limited-shop.md) · [领取奖励](docs/rewards.md)

遇到问题时，可在 [Issues](https://github.com/ZhHWei0/wuma/issues) 中附上任务名称、失败截图和 MFA 导出的日志。Agent 相关问题请同时附上 `debug/maauma-agent.log`。

## 开发相关

- [本地打包、GitHub 发布与源码调试](docs/release.md)
- [资源与识别规则适配记录](docs/resource-placeholders.md)
- [MFA v2.15.2 下拉框搜索修复](docs/mfa-dropdown-search-fix.md)
- [第三方组件与许可](docs/third-party.md)

任务流程位于 `assets/resource/pipeline/`，前端配置位于 `assets/interface.json`，选卡与数字判断等辅助逻辑位于 `assets/agent/`。打包脚本会生成 Windows ZIP，并验证包内运行时、资源加载和 Agent 连接。

## 鸣谢

- [MaaFramework](https://github.com/MaaXYZ/MaaFramework)：自动化框架。
- [MFAAvalonia](https://github.com/MaaXYZ/MFAAvalonia)：通用图形前端。
- [MaaCommonAssets](https://github.com/MaaXYZ/MaaCommonAssets) 与 [PaddleOCR](https://github.com/PaddlePaddle/PaddleOCR)：OCR 模型与识别能力。
- [M9A](https://github.com/MAA1999/M9A)：发布打包与项目文档的参考。

项目代码采用 [MIT License](LICENSE)。第三方组件遵循各自许可，游戏相关图像素材的权利归其原权利方所有。
