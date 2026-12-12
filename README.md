# MemoryCare

Windows x64 内存整理工具，使用 C#、WinForms 与 .NET Framework。提供三个内存仪表盘、普通清理、一键安全清理、定时和阈值清理、程序保护名单、清理记录，以及独立的极限模式入口。

## 下载 2.0.1 Preview 2

[Windows x64 安装包](https://github.com/yangze3433/MemoryCare/releases/download/v2.0.1-preview.2/MemoryCare-x64.msi) · [两版程序和说明](https://github.com/yangze3433/MemoryCare/releases/download/v2.0.1-preview.2/MemoryCare-Windows-x64.zip) · [版本说明与校验值](https://github.com/yangze3433/MemoryCare/releases/tag/v2.0.1-preview.2)

安装包和程序尚未签名。下载后可用 `Get-FileHash .\MemoryCare-x64.msi -Algorithm SHA256` 核对版本页面的校验值。安装后从开始菜单打开 MemoryCare，默认使用普通权限。需要每次启动时请求管理员权限，可为安装目录中的 `MemoryCare.Extreme.exe` 创建桌面快捷方式，在“属性 → 快捷方式 → 高级”勾选“用管理员身份运行”。Windows 仍会按系统设置显示权限提示。

## 使用

解压 Windows x64 预览包，运行 `MemoryCare.exe` 使用常态模式，运行 `MemoryCare.Extreme.exe` 使用包含独立极限入口的完整版。普通权限可整理符合条件的应用工作集。需要系统缓存操作或执行极限模式时，请先从可信来源获取并核对安装包，运行 `MemoryCare-x64.msi` 安装到 `Program Files\MemoryCare`，再点击“提升权限”。程序会检查安装位置和文件权限。请勿直接以管理员身份运行解压目录中的程序。

上一轮清理结束满 **5 秒** 后可以再次清理。普通清理、一键安全清理、手动项目、选中工作集、保守计划和测试清理共用间隔。已整理的同一进程仍有 5 分钟冷却。自动清理默认关闭，独立的定时、阈值持续时间和冷却设置保持有效。若需要自动执行系统项目，每次在管理员模式打开后需重新保存规则并确认。

首页的三个仪表盘显示物理内存、系统提交量和系统文件缓存。“自动规则”直达定时与阈值设置。点击下列任一清理按钮后可展开执行详情，最近五次可在“清理记录”查看。

- **普通清理**按工作集从大到小检查符合条件的后台进程，随后请求整理系统文件缓存工作集、回收最低优先级待机页、将就绪的本地固定盘上的修改文件缓存写回磁盘、协调注册表缓存、合并相同内存页。这五项操作作用于全系统，需要管理员权限，可能带来短时磁盘读写或缓存重建。
- **一键安全清理**保留原有范围，每批最多检查 10 个合格后台进程，随后请求回收最低优先级待机页。两个入口都能在普通权限下整理合格应用，界面会列出因权限或运行条件跳过的项目。

两个入口都逐进程检查身份、前台活动、CPU、I/O 和冷却时间。可在“程序保护 → 程序列表”按名称保护应用，完整版还会在极限模式中保存按完整路径匹配的白名单。当前用户的两个版本共享这些设置，跳过受保护应用的工作集及进程树中仍能识别的子进程。勾选“仅处理允许名单”时，候选还必须匹配已保存的允许路径。全局缓存由所有应用共享，无法按应用排除。两个入口的执行记录分别显示可用物理内存和系统已提交量的前后值。

测试模式可逐项请求应用工作集、修改后的页面列表、最低优先级或全部待机列表、系统文件缓存工作集、修改后的文件缓存、注册表缓存和内存页面合并。全局缓存操作会影响所有应用，可能造成缓存重建和磁盘读写。

极限模式每次打开都显示风险提示，执行前另行确认。根据用户选择，它可能关闭普通应用、停止可选服务或隐藏桌面。退出时尝试恢复服务、系统设置与桌面，普通应用保持关闭。使用前保存工作，并先在可恢复的 Windows 虚拟机中验证。

极限模式会保留输入法及其可识别的子进程。自选白名单会解析已注册应用的版本变化与目录联接。失效路径需重新选择或移除，读取异常时先修复文件并点击重新加载。强制结束普通应用的选择不会跨启动保存。手动重新打开的普通应用不会在后续巡检中再次关闭。资源管理器按独立选项处理，确认空闲后仍可能被强制关闭。

可用内存增加包含系统和其他应用活动，请求完成不代表净释放量或性能提升。当前预览版未进行代码签名。

## 构建

需要 Windows x64 和 .NET Framework 4.8。使用 Windows PowerShell，在仓库根目录执行。

```powershell
./build.ps1
./Extreme/build-preview.ps1 -ForRelease
```

分别生成 `MemoryCare.exe` 和 `MemoryCare.Extreme.exe`。独立恢复组件在完整版构建时嵌入。应用使用 Windows 自带的 .NET Framework C# 编译器。生成 MSI 另需 .NET SDK 和 WiX 5.0.2。

## 验证与打包

```powershell
./scripts/Test.ps1
$env:DOTNET_ROLL_FORWARD = 'Major'
dotnet tool install wix --version 5.0.2 --tool-path ./artifacts/wix
./scripts/Package.ps1 -WixPath (Join-Path $PWD 'artifacts\wix\wix.exe')
```

CI 构建普通版和完整版，执行恢复核心模型测试及受限进程回归，对两个发行程序复测 5 秒边界、目录联接和输入法保护，输出包含 MSI 与 SHA256 清单的压缩包。CI 中的受限进程测试仅整理专用测试进程。真实系统缓存操作、交互界面以及极限恢复需要另行验证。

在交互式 Windows 桌面运行界面测试时，使用全新的结果目录。

```powershell
./SandboxTests/Run-AutomationUiTests.ps1 -OutputDirectory ./artifacts/automation-ui
./SandboxTests/Run-SimpleUiTests.ps1 -OutputDirectory ./artifacts/simple-ui
./Extreme/Tests/Run-EntryUiTests.ps1 -OutputDirectory ./artifacts/entry-ui
./Extreme/Tests/Run-WorkspaceUiTests.ps1 -OutputDirectory ./artifacts/workspace-ui
```

本地测试覆盖与限制见 [测试记录](TESTING.md)。后续 CI 构建产物的测试范围以对应 Actions 日志为准。

## 配置与贡献

用户配置位于 `%LOCALAPPDATA%\MemoryCare` 下的 `preferences.xml` 和 `extreme-whitelist.xml`。从旧版迁移时请关闭程序，备份并核对旧版目录下的两个文件，再将可信的副本放到该目录。启动后请在白名单与只读计划中确认保护内容。这些文件以及恢复会话、虚拟机凭据和测试日志均被 Git 忽略。

提交问题时请提供版本、系统版本、复现步骤及脱敏后的错误信息。修改代码后运行构建和测试，通过 Pull Request 提交。修改恢复流程时请说明真实虚拟机验证范围。

本仓库暂未授予开源许可证。公开可见不代表获得使用、修改或再分发的许可。
