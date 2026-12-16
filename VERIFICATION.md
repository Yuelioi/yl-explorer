# 0.2.0 本机验收

测试机：Windows 10 22H2 x64（19045）。只用临时目录和隔离注册表做写入测试；没有在日常账户启用接管或安装发行包。

| 验收 | 脚本或证据 |
| --- | --- |
| 两个不同的 Windows 原生视图；前进、后退、上一级；无效路径不丢原视图 | `scripts/smoke.ps1` |
| 固定标签不能误关；移动标签保留激活项；关闭后恢复；启动按需加载；收藏持久化；损坏时从备份恢复 | `scripts/smoke.ps1` |
| 同一 Windows 用户内窗口转发；拒绝相对路径；扩展命令保留带空格、中文的参数，不经 Shell 解释 | `scripts/smoke.ps1` |
| 启用、重复启用、恢复、原默认值类型、已有插件操作与后来默认项保护 | `scripts/folder-routing.ps1 -Action Test`；原生 C# 路径也在冒烟测试中覆盖 |
| 隔离 Windows 类表中自动选择文件夹和盘符默认命令；实际 ShellExecuteEx 启动隔离命令并正确传入带中文和空格的路径 | `scripts/test-windows-associations.ps1`、`scripts/test-shell-launch.ps1` |
| 测试版安装到带空格的目录、运行、重新安装、卸载；保留同目录的非安装文件 | `scripts/test-installer.ps1` |
| 最终安装包和便携 EXE 的 SHA-256、Windows 清单 | `scripts/verify-release.ps1` |

没有验证：日常账户真实双击切换、Windows 11、拖到其他应用、带特殊 Shell 扩展的虚拟目录。Win+E 和系统 Explorer 不在接管范围内。发行文件未签名。
