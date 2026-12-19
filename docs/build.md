# 在 Windows 上构建 YL-Explorer

[返回首页](../README.md) · [测试范围](../VERIFICATION.md)

## 本地运行

使用 Windows x64、PowerShell 7 和 .NET 10 x64 SDK。在仓库根目录打开 PowerShell。

```powershell
dotnet build .\src\YL-Explorer -c Release
dotnet run --project .\src\YL-Explorer -c Release --no-build
```

项目文件是 `src\YL-Explorer\YL-Explorer.csproj`，生成的程序为 `YL-Explorer.exe`。C# 命名空间使用 `YLExplorer`，仓库目录和软件站标识使用 `yl-explorer`。

普通启动会使用当前账户的工作区。需要与自己的窗口、书签和系统关联隔离时，可运行下列回归测试。原生文件视图需要交互式 Windows 桌面。

```powershell
.\scripts\smoke.ps1
.\scripts\test-quicker.ps1
.\scripts\folder-routing.ps1 -Action Test
pwsh -NoProfile -File .\scripts\test-windows-associations.ps1
.\scripts\test-shell-launch.ps1
```

`test-quicker.ps1` 用独立工作区和管道启动真实文件窗口，在普通权限的交互式 Windows 桌面上模拟 Quicker 客户端。测试构建的 `QUICKER_TEST` 仅用于隔离和延迟回执，不用于发行。手动验证时，在 Quicker 中选择实际发布的 EXE，分别检查连接、冷启动、双栏选择和文件定位。

## 构建轻量版

另外需要 NSIS 3、Visual Studio C++ x64 构建工具和 Windows SDK。请确保 `Get-Command makensis.exe` 能找到 NSIS 编译器。引导程序使用 .NET 10 SDK 的 `libnethost.lib` 和 `hostfxr.h`，安装和启动时都能提示缺少桌面运行时。

```powershell
.\scripts\build-release.ps1 -Lite -TestInstaller
.\scripts\test-installer.ps1 -Lite
.\scripts\build-release.ps1 -Lite
.\scripts\verify-release.ps1 -Lite
```

- 前两条命令使用独立的安装测试目录和注册表项。测试版文件名以 `-test.exe` 结尾，仅用于验收。要验证升级，可给 `test-installer.ps1` 传入 `-UpgradeFrom` 和上一版便携程序的完整路径，旧程序同目录需有对应的 `SHA256SUMS.txt`。
- 后两条命令在 `artifacts\releases\<版本>\lite` 生成便携程序、安装包和校验清单。核对两个文件的名称、产品标识、版本资源、Windows 清单和 SHA-256。校验历史版本时显式传入 `-ReleaseDir` 和 `-ExpectedVersion`。
- 若需自包含版，移除这四条命令中的 `-Lite`。该版本会包含运行时，输出在 `artifacts\releases\<版本>`。两种版本的构建缓存分开存放。
- 若要更换工作盘，给 `test-shell-launch.ps1`、两次 `build-release.ps1` 和 `test-installer.ps1` 传入相同的 `-ArtifactRoot` 绝对目录。给 `verify-release.ps1` 传入指向成品目录的 `-ReleaseDir`，轻量版保留 `-Lite`。

## 工具栏和设置图标

程序内嵌 [Microsoft Fluent System Icons](https://github.com/microsoft/fluentui-system-icons) 的小型子集，使用 [MIT 许可](../src/YL-Explorer/FluentIcons.LICENSE.txt)。常规构建直接使用仓库里的字体和字符表，不需要安装字体。

更新时，修改 `scripts/make-fluent-icons.py` 中的图标清单。使用脚本注明的上游版本、Python 3 和 fonttools 4.69.1，运行 `python scripts/make-fluent-icons.py <上游源码目录>`。将生成的字体、字符表和许可证一起更新。

## 更新应用图标

应用和安装程序共用 `src\YL-Explorer\app.ico`，常规构建无需重新生成。修改图稿时，编辑同目录的 `app.svg` 和针对 16–25 像素绘制的 `app-small.svg`。在 Windows 上用 PowerShell 7 运行 `.\scripts\make-icon.ps1` 重建 ICO。需要导出 PNG 时加 `-ExportDirectory` 并指定绝对路径。生成脚本用 WPF 读取两份图稿中的实色路径和一个线性渐变。打包和隔离安装测试会提取主程序、安装器、卸载器的图标，与 ICO 对应尺寸逐个比对。

原生文件视图使用 [IExplorerBrowser](https://learn.microsoft.com/en-us/windows/win32/api/shobjidl_core/nn-shobjidl_core-iexplorerbrowser)，搜索由 [ISearchFolderItemFactory](https://learn.microsoft.com/en-us/windows/win32/api/shobjidl_core/nn-shobjidl_core-isearchfolderitemfactory) 生成 Windows 搜索结果。文件夹接管测试使用隔离注册表。实测范围和未测项目见 [验收记录](../VERIFICATION.md)。
