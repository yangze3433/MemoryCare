<p align="center"><img src="images/memorycare.png" width="80" alt=""></p>
<h1 align="center">MemoryCare</h1>
<p align="center">A Windows desktop utility for trimming background working sets and tracking what changes.</p>
<p align="center">
  <a href="../README.md">简体中文</a> ·
  <a href="https://github.com/yangze3433/MemoryCare/releases/tag/v2.0.1-preview.2">Release notes</a> ·
  <a href="../CHANGELOG.md">Changelog</a> ·
  <a href="../SECURITY.md">Security</a>
</p>

## Download

**2.0.1 Preview 2** requires Windows x64 and .NET Framework 4.8. The desktop interface is in Simplified Chinese.

| Download | When to use it |
| --- | --- |
| [Windows installer](https://github.com/yangze3433/MemoryCare/releases/download/v2.0.1-preview.2/MemoryCare-x64.msi) | Install both editions under Program Files. The Start menu opens the full edition with ordinary user permissions. |
| [Portable ZIP](https://github.com/yangze3433/MemoryCare/releases/download/v2.0.1-preview.2/MemoryCare-Windows-x64.zip) | Extract the files and run `MemoryCare.exe` to trim eligible background working sets. `MemoryCare.Extreme.exe` also supports reviewing an Extreme Mode plan. |
| [SHA256 checksums](https://github.com/yangze3433/MemoryCare/releases/download/v2.0.1-preview.2/SHA256.txt) | Compare the checksum for the file you downloaded using `Get-FileHash` in PowerShell. |

The binaries are unsigned. System-wide operations require the installed version and an explicit Windows elevation prompt. Do not run the extracted executables as administrator.

![MemoryCare dashboard with physical memory, system commit and file cache gauges](images/home.png)

## First run

1. Under **程序保护** (Program protection), add the process names you want to keep and save the list.
2. On **首页** (Home), choose **一键安全清理** for a batch of up to ten eligible processes. **普通清理** considers all eligible background processes in descending working set order. Neither action closes applications.
3. Open **清理记录** (History) and compare available memory immediately after the action and after 60 seconds. The second gauge shows system commit. Trimming working sets may leave commit unchanged. Memory can return to use as applications access their data again.

Manual actions share a five-second interval. Each trimmed process retains its own five-minute cooldown. **自动规则** (Automation) is off by default. It can use a timer, a sustained memory threshold or either condition. It defers work during full-screen activity, user input or high CPU load. Application exclusions do not isolate a process from changes to shared system caches.

Settings live in `%LOCALAPPDATA%\MemoryCare`. When migrating from an older release, close the app, back up and review `preferences.xml` and `extreme-whitelist.xml`, then copy trusted settings into that directory. Review the plan again after updating protected applications.

> [!WARNING]
> **极限模式** (Extreme Mode) can close applications, stop selected services and exit Explorer. Save your work and review **扫描并生成只读计划** before confirming. **退出 / 重试恢复** attempts to restore the desktop, services and system settings. Closed apps stay closed. Unsaved work may be lost. Test this mode in a disposable Windows VM first.

## Build

Run Windows PowerShell from the repository root on the current main branch.

```powershell
.\build.ps1
.\scripts\Test.ps1
```

Both editions are written to `artifacts\bin`. MSI packaging also requires the .NET SDK and WiX 5.0.2. See [build instructions](development.md), [architecture](architecture.md) and [testing history](TESTING.md) in Chinese.

[Report a bug](https://github.com/yangze3433/MemoryCare/issues/new/choose) · [Report a vulnerability privately](https://github.com/yangze3433/MemoryCare/security/advisories/new) · [Contributing](../CONTRIBUTING.md)

The source is public. No open-source license has been granted.
