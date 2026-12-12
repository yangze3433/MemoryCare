<p align="center">
  <img src="docs/images/memorycare.png" width="88" height="88" alt="">
</p>
<h1 align="center">MemoryCare</h1>
<p align="center">Windows 内存整理工具 · 先保护正在用的程序，再观察清理后的变化</p>
<p align="center">
  <a href="https://github.com/yangze3433/MemoryCare/actions/workflows/build.yml"><img src="https://github.com/yangze3433/MemoryCare/actions/workflows/build.yml/badge.svg?branch=main" alt="Windows 构建与测试"></a>
  <a href="https://github.com/yangze3433/MemoryCare/releases/tag/v2.0.1-preview.2"><img src="https://img.shields.io/badge/release-2.0.1%20Preview%202-00766b" alt="2.0.1 Preview 2"></a>
  <img src="https://img.shields.io/badge/Windows-x64-2463a6" alt="Windows x64">
  <img src="https://img.shields.io/badge/.NET%20Framework-4.8-6150a5" alt=".NET Framework 4.8">
</p>
<p align="center">
  <a href="https://github.com/yangze3433/MemoryCare/releases/download/v2.0.1-preview.2/MemoryCare-x64.msi"><strong>下载安装包</strong></a> ·
  <a href="https://github.com/yangze3433/MemoryCare/releases/download/v2.0.1-preview.2/MemoryCare-Windows-x64.zip">下载便携包</a> ·
  <a href="docs/usage.md">使用指南</a> ·
  <a href="CHANGELOG.md">更新日志</a> ·
  <a href="docs/README.en.md">English</a>
</p>

MemoryCare 可以按需、定时或在内存占用持续偏高时整理后台应用的工作集。你可以指定要保留的程序，在清理记录里看哪些操作被跳过，以及 **60 秒后还有多少可用内存**。

<p align="center">
  <img src="docs/images/home.png" width="880" alt="MemoryCare 首页，显示物理内存、提交量、系统文件缓存及两个清理入口">
</p>

## 第一次使用

| 你想做什么 | 下载与启动 |
| --- | --- |
| 先试用，整理后台应用的工作集 | 解压 [便携包 ZIP](https://github.com/yangze3433/MemoryCare/releases/download/v2.0.1-preview.2/MemoryCare-Windows-x64.zip)，直接运行 `MemoryCare.exe`。 |
| 整理系统缓存或使用极限模式 | 安装 [Windows x64 版 MSI](https://github.com/yangze3433/MemoryCare/releases/download/v2.0.1-preview.2/MemoryCare-x64.msi)，从开始菜单打开完整版。需要时点击 **提升权限**。 |

当前发布的是 [2.0.1 Preview 2](https://github.com/yangze3433/MemoryCare/releases/tag/v2.0.1-preview.2)，需要 Windows x64 和 .NET Framework 4.8。安装包及程序尚未签名，请先[核对 SHA256](docs/usage.md#下载与校验)。旧版用户请先[迁移白名单](docs/usage.md#从旧版迁移)。

1. 进入 **程序保护 → 程序列表**，把需要一直保留的应用加入保护名单并保存。
2. 回到 **首页**，先运行 **一键安全清理**。展开详情查看实际执行和跳过的项目。
3. 打开 **清理记录**，等观察结束后比较即时结果与一分钟后的变化。期间启动下一轮会提前结束上一次观察。

## 怎样选择清理方式

| 入口 | 对应用的影响 | 管理员权限下的额外操作 |
| --- | --- | --- |
| 一键安全清理 | 每批最多选取 10 个合格后台进程，不关闭应用 | 请求回收最低优先级待机页 |
| 普通清理 | 按工作集从大到小检查合格后台进程，不关闭应用 | 整理系统文件缓存工作集、最低优先级待机页、修改后的文件缓存、注册表缓存，合并相同内存页 |
| 自动规则 | 默认关闭。可按时间、阈值或任一条件触发，空闲后执行 | 自动系统项目需在当前管理员会话中确认 |
| 极限模式 | 独立入口，可先生成只读计划，执行时可能关闭应用 | 按计划临时停止可选服务、关闭资源管理器，退出时尝试恢复 |

两轮清理至少间隔 **5 秒**，同一进程仍有 **5 分钟**冷却。白名单保护逐进程操作，系统共享缓存无法按应用排除。工作集缩小后，应用再次访问数据时可能重新占用内存。

> [!WARNING]
> 开启极限模式前请保存工作并检查只读计划。退出时会尝试恢复桌面、服务与系统设置，已关闭的普通应用不会自动重开。强制结束可能造成未保存内容丢失。请先阅读[极限模式与恢复](docs/usage.md#极限模式与恢复)。

<details>
<summary>查看自动规则和极限模式界面</summary>

### 自动规则

![自动规则界面，可设置阈值、持续时间、间隔和冷却](docs/images/automation.png)

### 极限模式

![极限模式的默认白名单和扫描入口](docs/images/extreme.png)

</details>

## 常见问题

**物理内存降了，为什么虚拟内存没跟着降？**

第二个仪表盘显示系统提交量。应用可以减少驻留在物理内存中的页面，同时保留原来的内存分配。两项不能相加计算释放量。[读懂三个仪表盘](docs/usage.md#读懂三个仪表盘)

**自动规则到了时间却没有执行？**

检查键鼠空闲时间、全屏状态、CPU 占用和冷却时间。勾选“仅在达到阈值时清理”后，定时触发也要满足内存阈值。[查看触发示例](docs/usage.md#自动清理)

**能默认用管理员身份启动吗？**

可以。安装后为完整版创建快捷方式，在快捷方式的高级属性中设置。Windows 仍会按系统设置请求确认。[启动与权限](docs/usage.md#启动与权限)

## 从源码构建

在仓库根目录打开 Windows PowerShell，执行下列命令。两个版本会输出到 `artifacts\bin`。

```powershell
.\build.ps1
.\scripts\Test.ps1
```

| 目录 | 内容 |
| --- | --- |
| [src](src) · [src/Extreme](src/Extreme) | WinForms 界面、内存操作、保护策略、极限模式与恢复 |
| [tests](tests) | 受限进程、恢复模型、窗口与虚拟机测试 |
| [scripts](scripts) | 构建、回归、WiX 安装包和发行检查 |
| [docs](docs) | [使用指南](docs/usage.md) · [架构](docs/architecture.md) · [构建与测试](docs/development.md) · [测试记录](docs/TESTING.md) |

[贡献指南](CONTRIBUTING.md) · [报告问题](https://github.com/yangze3433/MemoryCare/issues/new/choose) · [私密报告安全问题](SECURITY.md) · [全部版本](https://github.com/yangze3433/MemoryCare/releases)

## 许可

本仓库公开源码，尚未授予开源许可证。如需修改或再分发，请先取得作者许可。
