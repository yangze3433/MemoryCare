# MemoryCare 架构

[首页](../README.md) · [构建与测试](development.md) · [安全报告](../SECURITY.md)

两个版本共用常态清理代码。完整版额外编译极限模式和恢复入口。各组代码使用 .NET Framework 编译器直接构建，具体的编译输入可在 [build.ps1](../build.ps1) 与 [build-preview.ps1](../scripts/build-preview.ps1) 中查看。

## 常态清理怎样选中进程

```mermaid
flowchart TD
    Home["首页清理"] --> Plan["选择清理项目"]
    Auto["定时 / 阈值"] --> Guard["空闲与负载检查"]
    Guard --> Plan
    Plan --> Targets["应用工作集"]
    Manual["手动选择 / 保守计划"] --> Targets
    Targets --> Protect["白名单、进程树与活动检查"]
    Protect --> Trim["重新核对进程身份并请求整理"]
    Plan --> Admin["系统项目与权限检查"]
    Admin --> Cache["共享缓存操作"]
    Trim --> Report["执行明细和前后快照"]
    Cache --> Report
```

| 入口 | 实现与职责 |
| --- | --- |
| 主窗口 | [MemoryCare.cs](../src/MemoryCare.cs) 保存个人设置、管理清理间隔与手动选择。[WorkspaceUI.cs](../src/WorkspaceUI.cs) 管理导航和提权入口。 |
| 仪表盘 | [Dashboard.cs](../src/Dashboard.cs) 展示物理内存、系统提交量与系统文件缓存。 |
| 首页 | [SimpleUI.cs](../src/SimpleUI.cs) 选择配置，[Simple.cs](../src/Simple.cs) 组合清理项目并应用进程树保护。 |
| 自动规则 | [Smart.cs](../src/Smart.cs) 管理阈值、计时和冷却，[SmartUI.cs](../src/SmartUI.cs) 负责调度、托盘与当前会话授权。 |
| 保护与执行 | [Safety.cs](../src/Safety.cs) 定义保守计划和设置，[Native.cs](../src/Native.cs) 核验身份、活动和权限并调用 Windows 接口。 |
| 效果观察 | [Effects.cs](../src/Effects.cs) 记录时间序列和中断原因，[EffectsUI.cs](../src/EffectsUI.cs) 显示前后变化。 |

**保护范围有两个层次。** 应用工作集可按进程过滤。系统缓存由多个应用共享，不能按进程排除。常态清理只请求整理内存。关闭普通应用属于完整版的极限模式。

## 极限模式怎样恢复

1. [ExtremePreferences.cs](../src/Extreme/ExtremePreferences.cs) 读取名单、解析包版本与目录联接。[ExtremePolicy.cs](../src/Extreme/ExtremePolicy.cs) 计算需要保护的进程树与服务依赖。
2. [ExtremePlan.cs](../src/Extreme/ExtremePlan.cs) 采集当前状态并生成只读计划。[ExtremeUI.cs](../src/Extreme/ExtremeUI.cs) 负责核对名单、确认计划以及入口状态。
3. [ExtremeRuntime.cs](../src/Extreme/ExtremeRuntime.cs) 与 [RecoverySetup.cs](../src/Extreme/RecoverySetup.cs) 准备恢复入口、会话与独立守护进程。未通过检查时不继续执行计划。
4. [ExtremeCore.cs](../src/Extreme/ExtremeCore.cs) 在修改系统前写入操作意图，区分已应用、跳过、已请求退出和待重试。[ExtremeWindows.cs](../src/Extreme/ExtremeWindows.cs) 负责实际窗口、服务和系统操作。
5. [ExtremeMaintenance.cs](../src/Extreme/ExtremeMaintenance.cs) 只持续管理计划中已经应用的服务与桌面变更。用户重开的普通应用不再次纳入。
6. [RecoveryProgram.cs](../src/Extreme/RecoveryProgram.cs) 提供独立恢复入口。恢复会话分开处理系统状态与交互式桌面，核验结果后才报告成功。恢复不会重新打开普通应用或找回未保存内容。

## 配置与权限边界

- 常态设置和极限白名单位于当前用户的 `%LOCALAPPDATA%\MemoryCare`。两个版本共用名单。程序配置和恢复会话承担不同职责，迁移用户设置时只复制[指南](usage.md#从旧版迁移)中的两个文件。
- 管理员入口检查安装目录、可执行文件及关联配置的访问权限。将运行文件放进仓库或解压目录无法代替安装。
- [核心模型测试](../tests/Extreme/ExtremeCoreTests.cs) 校验操作顺序、失败状态及重试。[受限进程测试](../tests/Sandbox/SandboxProbe.cs) 验证筛选与进程操作。[发行检查](../scripts/Test-Release.ps1) 分别读取两份程序，避免其中一个版本漏掉保护规则。
