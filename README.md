# MemoryCare

Windows x64 内存整理工具，使用 C#、WinForms 与 .NET Framework。提供三个内存仪表盘、一键安全清理、定时和阈值清理、程序保护名单、清理记录，以及独立的极限模式入口。

## 使用

从 Releases 下载 Windows x64 预览包并解压。运行 `MemoryCare.exe` 使用常态模式，运行 `MemoryCare.Extreme.exe` 使用包含独立极限入口的完整版。系统级接口需要管理员权限。自动清理默认关闭，保存规则后生效。

常态清理会检查进程身份、前台活动、忙碌状态及冷却时间。允许名单保存成功后才应用，失败会保留原名单。额外保护输入框的编辑即时作用于当前运行。

测试模式可逐项请求应用工作集、修改后的页面列表、最低优先级或全部待机列表、系统文件缓存工作集、修改后的文件缓存、注册表缓存和内存页面合并。全局缓存操作会影响所有应用，可能造成缓存重建和磁盘读写。

极限模式每次打开都显示风险提示，执行前另行确认。根据用户选择，它可能关闭普通应用、停止可选服务或隐藏桌面。退出时尝试恢复服务、系统设置与桌面，普通应用保持关闭。使用前保存工作，并先在可恢复的 Windows 虚拟机中验证。

可用内存增加包含系统和其他应用活动，请求完成不代表净释放量或性能提升。当前预览版未进行代码签名。

## 构建

需要 Windows x64 和 .NET Framework 4.8。使用 Windows PowerShell，在仓库根目录执行。

```powershell
./build.ps1
./Extreme/build-preview.ps1 -ForRelease
```

分别生成 `MemoryCare.exe` 和 `MemoryCare.Extreme.exe`。独立恢复组件在完整版构建时嵌入。项目使用 Windows 自带的 .NET Framework C# 编译器，无 NuGet 依赖。

## 验证与打包

```powershell
./scripts/Test.ps1
./scripts/Package.ps1
```

CI 构建普通版和完整版，执行恢复核心模型测试及受限进程回归，输出带 SHA256 清单的压缩包。CI 中的受限进程测试仅整理专用测试进程。真实系统缓存操作、交互界面以及极限恢复需要另行验证。

在交互式 Windows 桌面运行界面测试时，使用全新的结果目录。

```powershell
./SandboxTests/Run-AutomationUiTests.ps1 -OutputDirectory ./artifacts/automation-ui
./SandboxTests/Run-SimpleUiTests.ps1 -OutputDirectory ./artifacts/simple-ui
./Extreme/Tests/Run-WorkspaceUiTests.ps1 -OutputDirectory ./artifacts/workspace-ui
```

2026-11-10 的测试覆盖与限制见 [测试记录](TESTING.md)。后续 CI 构建产物的测试范围以对应 Actions 日志为准。

## 配置与贡献

个人配置保存在程序旁的 `preferences.xml`，极限白名单保存在 `extreme-whitelist.xml`。这些文件以及恢复会话、虚拟机凭据和测试日志均被 Git 忽略。

提交问题时请提供版本、系统版本、复现步骤及脱敏后的错误信息。修改代码后运行构建和测试，通过 Pull Request 提交。修改恢复流程时请说明真实虚拟机验证范围。

本仓库暂未授予开源许可证。公开可见不代表获得使用、修改或再分发的许可。
