# 更新日志

已发布版本按时间倒序排列。安装包、源码和校验文件见 [GitHub Releases](https://github.com/yangze3433/MemoryCare/releases)。

## 未发布

- 整理源码、测试、构建脚本与文档。运行 `.\build.ps1` 可同时构建两个版本，输出到 `artifacts\bin`。
- 增加中英文首页、使用指南、架构说明、贡献流程与私密安全报告入口。
- 调整测试程序的文件路径和窗口测试的就绪通知，后续便携包附带独立的使用说明。

## [2.0.1 Preview 2](https://github.com/yangze3433/MemoryCare/releases/tag/v2.0.1-preview.2) · 2026-12-12

### 使用体验

- 提供 Windows x64 安装包，在安装目录中核验管理员入口。普通版和完整版共享个人设置。
- 首页区分普通清理与一键安全清理，提供三个仪表盘、执行详情和清理后观察。
- 手动清理间隔缩短到 5 秒，保留同一进程 5 分钟冷却和独立的自动规则。

### 保护与恢复

- 统一工作集保护，覆盖输入法子进程、商店应用升级路径与目录联接。名单读取失败会阻止依赖该名单的操作。
- 极限模式核对可见窗口和系统资源管理器身份，保留用户手动重开的应用，区分已请求退出与已确认退出。
- 未建立当前会话时检查待恢复记录，避免误报恢复成功。

[查看该版源码](https://github.com/yangze3433/MemoryCare/tree/v2.0.1-preview.2) · [与 Preview 1 比较](https://github.com/yangze3433/MemoryCare/compare/v2.0.1-preview.1...v2.0.1-preview.2)

## [2.0.1 Preview 1](https://github.com/yangze3433/MemoryCare/releases/tag/v2.0.1-preview.1) · 2026-11-10

- 首次公开预览版，提供常态版和带独立极限模式入口的完整版。
- 允许名单仅在保存成功后生效。若提升权限前保存失败，原窗口保持打开。

[查看该版源码](https://github.com/yangze3433/MemoryCare/tree/v2.0.1-preview.1)
