# Xbox 兼容层启动器

Windows 上的桌面启动器，用于配置和运行 Xbox 兼容层 [LarpCity](https://github.com/larpcity/larp)。它提供画质预设、手柄和键鼠配置、存档备份恢复，以及运行组件的下载和更新。

## 使用

1. 从 [Releases](https://github.com/SuancaiyuPro/Launcher/releases) 下载 `Xbox-Compatibility-Launcher.exe`，放进一个可写目录。
2. 在 Windows 11 x64 上打开启动器，选择与 LarpCity 兼容的 Xbox 游戏目录。当前运行组件面向 NVIDIA RTX。
3. 点「准备并启动」。首次使用会下载并校验运行组件。缺少 WebView2 Runtime 时，启动器会询问是否用内置的微软引导程序联网安装。

启动器把配置、缓存、日志和存档备份保存在 EXE 旁的便携数据目录。可在「设置」打开它。组件更新后首次启动可能需要重新编译着色器。

启动器打开时会检查一次启动器和 Larp 的稳定版更新。Larp 可以在启动器内下载，启动器新版可以从 GitHub 发布页下载。也可以在「设置 → 运行组件 → 检测更新」手动检查。

DLSS 超分默认使用模型 L。你可以在「自定义画质」里选择超分档位和帧生成倍率。

在「设置 → 运行组件」可安装、检查或修复 DLSS 5 神经渲染实验组件。安装会校验神经渲染运行库、基础 DLSS、Uplift、ReShade 和 NVIDIA Streamline。缺少 Streamline 时会单独下载官方 SDK（约 263 MiB），提取需要的帧生成模块。

## 从源码构建

在 Windows 上使用 PowerShell 7、Node.js 24 和 pnpm 11.25.0。界面依赖由锁文件固定，WebView2 SDK 和微软引导程序从官方地址下载并校验。构建需要 .NET Framework 4.x 自带的 x64 C# 编译器。

```powershell
Set-Location react-launcher
pnpm install --frozen-lockfile
pnpm run check
pnpm run build
Set-Location ..
./react-launcher/restore-desktop.ps1 -BuildDirectory .build
./react-launcher/build-desktop.ps1 -BuildDirectory .build -Channel
```

成品位于 `.build/Xbox-Compatibility-Launcher.exe`。

## 发布与上游更新

GitHub Actions 每天检查 LarpCity 的稳定版。发现新版本后会核对 Windows NVIDIA 完整包的大小和 SHA-256，再提交运行组件版本及校验值的更新 PR。运行组件从上游发布页下载。神经渲染实验模式的运行组件版本单独管理。

合并后，主分支会在构建和安装测试通过时为该 Larp 版本发布单文件 EXE 与 SHA-256。只更新启动器代码时，可以推送 `v*` 版本标签触发发布。仓库设置里的 **Actions → General → Workflow permissions** 需要允许 GitHub Actions 创建拉取请求。

## 许可证

本项目的原创启动器代码使用 [MIT 许可证](LICENSE)。WebView2、Liquid Glass React 和其他依赖适用各自的许可证，通知随构建产物提供，可在运行后从「设置 → 打开数据目录 → webview2-sdk」查看。
