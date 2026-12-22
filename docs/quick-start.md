# MaaUma 快速开始

1. 从 [GitHub Releases](https://github.com/ZhHWei0/MaaUma/releases) 下载 `MaaUma-v…-portable.zip`，完整解压到自己的目录。v0.2.0 的便携包文件名为 `MaaUma-v0.2.0-win-x64.zip`。），下载 **`MaaUma-v…-setup.exe`**，选择当前用户可写的安装目录，可勾选创建桌面快捷方式。需要免安装或旧版没有安装包时，下载 **`portable.zip`** 结尾的文件并完整解压。
2. 启动安装有简体中文版赛马娘（包名 `com.bilibili.umamusu`）的 Android 模拟器。游戏画面使用 9:16 竖屏，首次登录可先手动完成。
3. 从桌面或开始菜单打开 **MaaUma**。便携版在解压目录双击 **Start MaaUma.cmd**。它会为前端使用包内的 .NET；Python、OCR 模型和项目资源也已随包提供。
4. 在 MFAAvalonia 的连接设置中检测并选择模拟器。未检测到时，使用模拟器自带的 `adb.exe`，填写该实例的 ADB 地址和端口。不同模拟器与多开实例的端口可能不同。
5. 先运行“进入主界面”，然后添加所需任务。任务设置可选择跑鞋或优胜锦旗、竞技场对手、日常赛事奖励类别和传奇赛事角色；奖励箱、任务奖励和自动转动轮盘德比默认开启，可分别关闭。

程序打开失败并提示缺少 `VCRUNTIME`、`MSVCP` 等系统库时，安装 Microsoft 的 [Visual C++ x64 Redistributable](https://aka.ms/vs/17/release/vc_redist.x64.exe)，再运行启动脚本。已安装该系统组件的电脑无需重复安装。

升级 MaaUma 时：

- v0.2.0 及更早的便携版需要手动换装一次 v0.3.0 或更新的便携版。建议解压到新目录，退出新旧程序后可把旧目录里的 `config` 复制过去，保留任务和连接设置。
- 已使用带更新配置的安装版或便携版时，在 MFA 设置的更新页，把「下载源」选为 **GitHub**，再点「检查资源」或「资源更新」。也可开启「自动更新资源」。更新包只替换 MaaUma 的任务、识别资源和 Agent，原有配置及运行时保留。
- 不能在线下载时，可手动从 Releases 下载 `resource-win-x64.zip`，在 MFA 使用「本地更新包更新」。若发行说明要求更换 MFA、.NET 或 Python 运行时，下载新版安装包或完整便携包升级。

遇到任务识别问题时，请提供任务名、失败截图及 MFA 导出的日志；如有关 Agent，另请附上 `debug/maauma-agent.log`。
