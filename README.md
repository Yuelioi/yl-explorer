# 月离文件管理器

用 Windows 自带的文件视图，给文件夹加上浏览器式标签。无需先卸载 Clover，也不会自动改你的默认资源管理器。

## 开始使用

Windows x64。安装包只给当前用户安装，不用管理员权限；便携版是单个 EXE。两个版本都自带运行时。当前安装包未签名，只运行你能确认来源的副本。

- **标签**：点 ＋ 新建，拖动排序，中键关闭，右键固定、复制或恢复。固定的标签要先取消固定才能关。
- **快速访问**：左边可跳到桌面、下载、文档和图片。点地址旁的 ☆ 收藏，之后从「收藏」打开。
- **继续工作**：重开会恢复标签和收藏，只加载当前标签；可以在右上角「⋯」里关闭标签恢复。
- **文件夹接管**：「⋯ → 文件夹接管」可自行启用或恢复。接管后的文件夹、盘符打开请求会进入已有窗口。Win+E、任务栏图标、其他应用的「在资源管理器中显示」仍由 Windows 处理。

| 操作 | 快捷键 |
| --- | --- |
| 新建 / 关闭 / 恢复关闭的标签 | Ctrl+T / Ctrl+W / Ctrl+Shift+T |
| 切换标签 | Ctrl+Tab / Ctrl+Shift+Tab，或 Alt+1 至 Alt+9 |
| 编辑地址 / 收藏 | Ctrl+L / Ctrl+D |
| 后退 / 前进 / 上一级 | Alt+← / Alt+→ / Alt+↑ |

在程序内恢复文件夹接管后，再移动便携版。安装版卸载时会撤回指向该安装位置的设置，并保留收藏和标签。需要手动恢复时，在本项目可用 `scripts\folder-routing.ps1 -Action Disable`；也可以直接运行系统自带的 `%WINDIR%\explorer.exe`。

## 扩展命令

「⋯ → 扩展命令 → 打开配置目录」进入 `%LOCALAPPDATA%\YueliExplorer\commands`。放入一个 UTF-8 JSON 文件：

```json
{
  "version": 1,
  "name": "在编辑器里打开",
  "executable": "C:\\你的编辑器\\Editor.exe"
}
```

从菜单触发后会先显示程序路径，确认才执行。程序收到一个参数：当前文件夹的完整路径。扩展不会自动启动，不支持 Shell 命令串、第三方 DLL 注入或选中文件列表；扩展以你的 Windows 权限运行，不是沙箱。

## 从源码构建和测试

需要 .NET 10 SDK。打包还需要 NSIS。

```powershell
dotnet build .\src\YueliExplorer -c Release
.\scripts\smoke.ps1
.\scripts\folder-routing.ps1 -Action Test
pwsh -NoProfile -File .\scripts\test-windows-associations.ps1
.\scripts\test-shell-launch.ps1
.\scripts\build-release.ps1 -TestInstaller
.\scripts\test-installer.ps1
.\scripts\build-release.ps1
```

原生文件视图使用 [Microsoft IExplorerBrowser](https://learn.microsoft.com/en-us/windows/win32/api/shobjidl_core/nn-shobjidl_core-iexplorerbrowser)。测试在 Windows 10 x64 上执行。文件夹接管测试使用隔离注册表：验证 Windows 实际执行隔离默认命令、路径传参、启用、重复启用、撤回和保护后来改过的默认值。不会修改测试机器当前账户的系统默认入口。Windows 11、真实桌面双击切换和跨应用拖放尚未验收，不能当作已验证功能。
