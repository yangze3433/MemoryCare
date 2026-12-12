# 参与 MemoryCare

[使用指南](docs/usage.md) · [项目架构](docs/architecture.md) · [构建与测试](docs/development.md) · [安全报告](SECURITY.md)

## 反馈问题

先在 [Issues](https://github.com/yangze3433/MemoryCare/issues) 搜索相似现象。普通问题可填写[故障报告或功能建议](https://github.com/yangze3433/MemoryCare/issues/new/choose)。可能影响权限、恢复机制或私人数据的安全问题请走[私密报告](SECURITY.md)。

例如，反馈“清理后很快又涨回来”时，请说明使用了哪个入口、是否已提权、各项目显示的状态，以及清理前、结束时和一分钟后的可用内存。注明这段时间是否切回了原来的应用。只需提供相关数据，不必公开完整进程列表。

## 修改代码或文档

1. 从当前 `main` 建立分支，尽量让一次修改只解决一个问题。没有直接写权限时可从自己的派生仓库提交 Pull Request。
2. 更新与行为相关的说明。首页负责导航与下载，操作步骤写在 `docs/usage.md`，开发流程写在 `docs/development.md`。修改界面时只使用已检查过的截图，避免用户名、窗口标题和本地文件路径。
3. 在 Windows PowerShell 运行 `.\build.ps1` 和 `.\scripts\Test.ps1`。按修改范围补充[相关测试](docs/development.md#测试如何选择)。单纯修改文档时，请检查链接、图片和命令。
4. 提交前用 `git diff --cached --check` 检查格式，检查暂存内容是否包含个人配置、二进制产物或测试输出。可执行文件和 MSI 放在发行页。
5. 在 Pull Request 里说明用户可以观察到的变化、复现步骤、已验证范围与尚未验证的风险。合并到 `main` 前，仓库要求 **Windows build and tests** 通过。

## 项目约定

- 使用仓库的 [EditorConfig](.editorconfig)。C# 和 PowerShell 使用带 BOM 的 UTF-8 与 CRLF，Markdown 和 YAML 使用 UTF-8 与 LF。
- 保持常态清理、自动规则、极限模式的权限边界。涉及进程选择时同时检查受保护目标和普通对照目标。
- 变更桌面、服务或恢复流程时，说明专用测试进程、模拟状态和真实虚拟机各自覆盖了什么。没有执行的场景请列明。
- 仓库暂未授予开源许可证。涉及第三方代码、图标或其他素材时，请先说明来源与授权情况。
