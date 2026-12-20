# MaaUma Avalonia 试用版 · 对应前端源码

此试用版是 MFAAvalonia v2.15.2 的派生版。`mfa-source-v2.15.2.zip` 是未修改的上游源码（提交 `6065fe33798b72906c5079fa6f210646801d9a5c`）；其中的 `LICENSE` 以及包内 `licenses/MFAAvalonia-LICENSE.txt` 为 GPL-3.0。`maauma.patch` 含本试用版的前端修改，同样按 GPL-3.0 分发。MaaUma 的独立 Python Agent 和任务资源另见 MaaUma MIT 许可及第三方声明。

用 .NET SDK 10、Git，在解压后的 `MFAAvalonia-2.15.2` 目录运行：

```powershell
git -c core.autocrlf=false apply --whitespace=nowarn ..\maauma.patch
dotnet restore MFAAvalonia.Desktop/MFAAvalonia.Desktop.csproj -r win-x64 --configfile MFAAvalonia/NuGet.Config
dotnet publish MFAAvalonia.Desktop/MFAAvalonia.Desktop.csproj -c Release -r win-x64 --no-restore -p:Version=2.15.2 -o ../publish
```

在 MaaUma 仓库内，可运行 `python scripts/build-avalonia-preview.py` 生成含运行时、任务资源、OCR、Agent 和前端对应源码的独立 ZIP。
