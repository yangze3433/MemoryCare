# 构建与测试

[首页](../README.md) · [架构](architecture.md) · [测试记录](TESTING.md) · [贡献指南](../CONTRIBUTING.md)

## 最短构建路径

在 Windows x64 上安装 .NET Framework 4.8，使用 64 位 Windows PowerShell。在仓库根目录运行，普通用户权限即可。

```powershell
.\build.ps1
.\scripts\Test.ps1
```

构建使用 `%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe`。程序本身不需要 Visual Studio 或 NuGet 还原。若 Windows 报告脚本执行策略限制，请遵守所在设备的脚本执行策略。

| 产物 | 用途 |
| --- | --- |
| `artifacts\bin\MemoryCare.exe` | 常态版 |
| `artifacts\bin\MemoryCare.Extreme.exe` | 含独立极限模式入口的完整版 |
| `artifacts\bin\MemoryCare.Recovery.exe` | 编译时嵌入完整版的恢复组件，无需单独分发 |
| `artifacts\tests-*\restricted-process.json` | 专用进程测试结果及被测普通版的哈希 |

如果只想查看极限模式窗口，执行 `.\scripts\build-preview.ps1`，运行 `artifacts\bin\MemoryCare.ExtremePreview.exe`。该构建不启用实际执行。发布构建的管理员功能需要先通过 MSI 安装。

## 测试如何选择

| 修改内容 | 建议检查 |
| --- | --- |
| 清理规则、进程筛选、权限或恢复状态 | 根目录构建和 `scripts\Test.ps1` |
| 普通清理、计时、按钮或白名单 | 首页、自动规则、极限入口和工作区四组 UI 测试 |
| 窗口识别或退出逻辑 | 应用关闭与资源管理器窗口两组专用测试 |
| 打包或图标 | 两版可执行文件、发行检查和 MSI 打包 |
| 实际停止服务、恢复桌面或注册恢复任务 | 除上述检查外，在可回滚的独立 Windows 虚拟机中验证变更与恢复 |

### 受限回归

`scripts\Test.ps1` 先运行恢复核心模型，再以 `--safe-tests` 运行专用进程测试。它只对自己创建的测试进程执行工作集操作。请查看报告里的 `Failures` 和 `SystemWideOperationsExecuted`。自动构建的范围见 [Windows 工作流](../.github/workflows/build.yml)。

### 交互式桌面

使用普通权限的交互式 Windows 会话。以下命令需要先完成构建。每次使用全新目录，避免混用之前的设置和结果。自动规则测试需要等待实际计时。

```powershell
$run = Join-Path $PWD ('artifacts\ui-' + [guid]::NewGuid().ToString('N').Substring(0, 8))
.\tests\Sandbox\Run-SimpleUiTests.ps1 -OutputDirectory "$run\home"
.\tests\Sandbox\Run-AutomationUiTests.ps1 -OutputDirectory "$run\automation"
.\tests\Extreme\Run-EntryUiTests.ps1 -OutputDirectory "$run\entry"
.\tests\Extreme\Run-WorkspaceUiTests.ps1 -OutputDirectory "$run\workspace"
.\tests\Extreme\Run-ApplicationCloseTests.ps1 -OutputDirectory "$run\apps"
.\tests\Extreme\Run-ExplorerWindowTests.ps1 -OutputDirectory "$run\explorer"
```

窗口测试使用专用窗口和测试进程。它们不会证明真实桌面退出或重启恢复可用。UI 输出可能包含本机信息，公开前逐项检查。

### 虚拟机验收

`scripts\build-preview.ps1 -ForIsolatedVmTest` 生成隔离测试构建。虚拟机和沙盒检查仍由测试程序控制。请使用可恢复快照，保存测试前的桌面、网络、声音和服务状态，核对退出后恢复情况，再记录未覆盖的情形。不要在日常工作的主机上执行这些测试。

## Windows 安装包

打包还需要 .NET SDK 和 WiX 5.0.2。首次在当前仓库安装工具时执行以下命令。之后可跳过 `dotnet tool install`。

```powershell
$env:DOTNET_ROLL_FORWARD = 'Major'
dotnet tool install wix --version 5.0.2 --tool-path .\artifacts\wix
.\scripts\Package.ps1 -WixPath (Join-Path $PWD 'artifacts\wix\wix.exe')
```

打包前检查两版程序是否比输入文件旧，并直接加载发行文件验证目录联接、清理间隔与输入法保护。若检查提示源码较新，重新运行 `.\build.ps1` 和回归测试。工具只复制明确列出的发布文件。压缩包内的 `README.md` 来自[使用指南](usage.md)，可离线打开。

- `artifacts\MemoryCare-x64.msi` 安装两个版本到 Program Files，创建完整版的开始菜单快捷方式。
- `artifacts\MemoryCare-Windows-x64.zip` 收录两个程序、安装包、使用指南、测试记录和内部文件的 `SHA256.json`。

## 发布前复核

1. 检查对应提交的 [Windows 构建结果](https://github.com/yangze3433/MemoryCare/actions/workflows/build.yml)，记录本轮实际覆盖的范围。
2. 使用同一份测试过的构建生成附件。核对 MSI 解包所得的两个程序与 ZIP 中的程序。配置、恢复会话、测试输出和凭据不应出现在附件中。
3. 用 `Get-FileHash -Algorithm SHA256` 生成各下载文件的校验值。未签名的文件要在说明里明确标注。
4. 同步中英文首页、使用指南和更新日志的版本号与链接。发布后重新下载并比较哈希。
