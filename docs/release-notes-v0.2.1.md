# Fluent Markdown v0.2.1 发布说明

> 发布日期：2026-12-27 ｜ 适用平台：Windows 10 2004（内部版本 19041）及以上，推荐 Windows 11

本版本为问题修复版本：修复 v0.2.0 中刚启动应用时切换编辑样式或主题可能随机卡死 / 闪退的问题，不包含新功能与行为变化。

## 问题修复

- **刚启动切换编辑样式或主题时随机卡死 / 闪退**：整篇语法着色会创建上千个 TOM 区间 / 格式包装对象，托管包装被 GC 回收时底层 COM 引用在终结器线程上释放，与紧接着的下一遍着色并发访问文本引擎导致崩溃（表现为 `WinUIEdit.dll` / `coreclr.dll` 访问违例或 `0xC0000409`）。修复方式：
  - 所有一次性区间 / 格式包装对象统一交由新增的 `TomObjects` 登记保活，在界面线程不接触文本引擎时强制 GC 并等待终结器跑完，让全部释放发生在同一时刻；零散调用（移动光标行、取选区坐标、查找替换等）延后 800ms 集中释放，避免频繁 GC
  - `Document` / `Selection` 两个长生命周期包装在编辑区挂接期间缓存持有，不再每次访问都新建包装对象

## 升级说明

- 从 0.2.0 升级无需卸载，直接运行 0.2.1 安装包覆盖程序文件即可
- 升级不会修改你的文档与个人设置；会话状态（`%LOCALAPPDATA%\FluentMarkdown\session.json`）与 AI 配置（`%LOCALAPPDATA%\FluentMarkdown\ai.json`）保持原样

## 下载

| 文件 | 大小 | SHA-256 |
| --- | --- | --- |
| `FluentMarkdown-Setup-0.2.1-win-x64.exe` | 87.7 MB | `a8998688264cc75ba2ab5d3e11c428a50e6d6623b988379e91e1ddddbbb58fa3` |
| `FluentMarkdown-0.2.1-win-x64.zip` | 87.4 MB | `99c27e4eff5824d28ab1044e5bf90f03ee412926b8407f1ddf604a8c3b0933b1` |

- 安装包：双击运行，按向导完成安装；也可使用静默参数部署
- 便携包：解压后直接运行 `FluentMarkdown.App.exe`
- 上述两个文件同时提供对应的 `.sha256` 校验文件
- 本次发布提供 `win-x64` 包；ARM64 可通过 `scripts\build-release.ps1 -Runtime win-arm64` 自行构建

### 系统要求

- Windows 10 版本 2004（内部版本 19041）或更高版本，推荐 Windows 11
- Microsoft Edge WebView2 Runtime（Windows 11 已预装；Windows 10 如缺失请安装）
