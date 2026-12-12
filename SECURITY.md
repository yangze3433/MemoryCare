# 安全报告

若发现权限边界、进程保护、恢复机制、安装包或个人数据方面的安全问题，请使用 GitHub 的 [私密漏洞报告](https://github.com/yangze3433/MemoryCare/security/advisories/new)。请勿在公开 Issue、讨论或 Pull Request 中附上敏感细节。

## 报告中可以提供什么

- 受影响的版本或提交、Windows 版本、安装方式和权限级别。
- 预期受到保护的对象，以及实际发生的行为和影响。
- 在隔离环境中观察到的最小复现场景、相关错误信息及是否可以恢复。
- 如果是安装包问题，请提供下载来源、文件名和 SHA256。

请移除用户名、完整本机路径、令牌、白名单、应用和服务清单等信息。不要上传原始配置、恢复会话或内存转储。无需在日常电脑上重现可能导致数据丢失的行为。

## 使用与验证

当前公开版本为 [Preview 2](https://github.com/yangze3433/MemoryCare/releases/tag/v2.0.1-preview.2)。二进制文件尚未签名，下载后请[核对校验值](docs/usage.md#下载与校验)。系统项目需要管理员权限，提升权限前请核对安装位置。极限模式可能关闭应用，请先保存工作并预览计划。

若正在处理未完成的恢复，先查看[极限模式与恢复](docs/usage.md#极限模式与恢复)。一般使用问题可通过[问题模板](https://github.com/yangze3433/MemoryCare/issues/new/choose)反馈。

## Reporting in English

Use [GitHub private vulnerability reporting](https://github.com/yangze3433/MemoryCare/security/advisories/new). Include the affected version, Windows build, privilege level, observed impact and a minimal description from an isolated environment. Remove credentials, user paths and personal data. Please keep sensitive details out of public issues.
