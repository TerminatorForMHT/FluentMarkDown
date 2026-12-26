<p align="center">
  <img src="src/FluentMarkdown.App/Resources/AppIcon.png" width="108" alt="Fluent Markdown 图标" />
</p>

<h1 align="center">Fluent Markdown</h1>

<p align="center"><strong>让写作回到内容本身</strong> —— 一个 WinUI 3 原生的本地 Markdown 编辑器</p>

Fluent Markdown 是一间只做一件事的房间：**打开即写，写完即走。**
它遵循 Windows 11 的 Fluent Design 语言（Mica 云母材质、圆角卡片、克制的动效），编辑时 Markdown 标记自动淡化为灰色、正文按语义即时呈现；配合实时预览、工作区检索、命令面板与专注模式，让注意力始终停留在内容上。

![Fluent Markdown 主界面（浅色分栏）](docs/images/main-light.png)

## 功能特性

### 沉浸写作

- **所见即所写的编辑区**：基于原生 `RichEditBox`，打字时 Markdown 标记淡化成灰色，标题、加粗、代码等按语义即时渲染
- **当前行提示**：光标所在行带淡色底纹与左侧强调竖条，输入位置一目了然
- **浮动格式工具条**：选中文字后在选区上方浮出工具条，随手加粗、斜体、删除线、行内代码、链接与引用
- **智能编辑**：列表 / 任务 / 引用按 `Enter` 自动续写；`Tab` / `Shift+Tab` 缩进；`Alt+↑/↓` 移动行；一键复制 / 删除当前行；文字大小写变换、插入标题与常用片段、表格格式化
- **专注模式**：隐藏侧栏、工具栏与标签条，只留下正文、格式条与光标；自动启用打字机模式，光标行始终停在视口 45% 高度
- **查找与替换**：编辑器内浮层查找，支持区分大小写、单处替换与全部替换（单步可撤销）

### 实时预览与导出

- **Markdown 渲染**：Markdig 高级扩展（表格、任务列表、脚注、自动链接等）与 GitHub 风格标题锚点，由 WebView2 呈现
- **提示块（Callout）**：`> [!NOTE]` 等 GitHub 风格提示块，随主题自动适配配色
- **代码块**：显示语言标签与一键复制按钮，等宽字体与统一底色
- **任务列表回写**：直接在预览中勾选复选框，改动同步写回 Markdown 源文
- **滚动同步与缩放**：编辑区与预览区滚动联动，`Ctrl + / - / 0` 调整预览缩放
- **导出**：导出为 HTML / PDF（复用预览模板，所见即所得），或复制为 HTML / 纯文本
- **图片管理**：粘贴、拖入或从命令面板插入图片，自动存入文档旁的 `assets/` 目录并插入链接

### 工作区与导航

- **多标签**：新建、关闭与 `Ctrl+Tab` 循环切换，未保存的标签带圆点标记
- **工作区侧栏**：扫描文件夹内的 Markdown 文件，支持目录折叠；「大纲」面板按标题快速跳转
- **快速打开**：`Ctrl+P` 模糊匹配已打开标签、最近文件与工作区文件
- **工作区搜索**：`Ctrl+Shift+F` 全文检索并跳转到命中位置
- **命令面板**：`Ctrl+K` 聚合所有文件、编辑与视图命令
- **快捷键速查**：`F1` 随时查看全部快捷键

### 外观与体验

- **五套主题**：Fluent 默认（云母灰）、暖纸、青林、海雾、樱霞，每套均含浅色 / 深色两套色板
- **明暗跟随系统**：浅色 / 深色 / 跟随系统三档切换，支持高对比度主题
- **原生材质**：Mica 背景、圆角卡片布局、面板滑入与切换柔和过渡，并尊重系统「减少动画」设置
- **无边框集成**：自绘标题栏与圆角窗口，贴合 Windows 11 窗口规范

### AI 助手（可选，默认关闭）

- 支持**本地演示模型**与任意 **OpenAI 兼容** 的 Chat Completions 服务
- AI 以可撤销的「建议」形式存在：回答流式输出，**先预览行级 Diff 再决定是否写回**，确认后作为单步撤销落入编辑器，绝不直接改写正文
- 未在设置中开启前不会出现在界面中

## 界面预览

| 深色模式 | 命令面板（Ctrl + K） |
| :---: | :---: |
| ![深色模式](docs/images/main-dark.png) | ![命令面板](docs/images/command-palette.png) |

![专注模式](docs/images/focus-mode.png)

## 下载与安装

前往 GitHub Releases 下载最新版本的安装包或便携包（文件名中的版本号以实际发布为准；若尚未提供，可按下方「打包发布」在本地生成）：

| 文件 | 说明 |
| --- | --- |
| `FluentMarkdown-Setup-0.2.0-win-x64.exe` | 自解压安装包（另有 `win-arm64`），按用户安装，无需管理员权限 |
| `FluentMarkdown-0.2.0-win-x64.zip` | 便携版目录压缩包，解压后运行 `FluentMarkdown.App.exe` |
| `*.sha256` | 对应文件的 SHA-256 校验值 |

安装包会把应用解压到 `%LOCALAPPDATA%\Programs\FluentMarkdown`，创建桌面与开始菜单快捷方式，并在「设置 → 应用」中注册卸载项；之后可在「设置 → 应用」中卸载，或运行安装目录下的 `Uninstall.exe`。

安装器支持以下命令行参数：

| 参数 | 说明 |
| --- | --- |
| `--silent` | 静默安装，不显示界面 |
| `--dir=<路径>` | 指定安装目录 |
| `--no-shortcuts` | 不创建快捷方式 |
| `--no-launch` | 安装完成后不自动启动 |
| `--uninstall` | 卸载已安装的版本 |

> 系统要求：Windows 10 版本 2004（内部版本 19041）或更高版本，推荐 Windows 11。预览依赖 Microsoft Edge WebView2 Runtime（Windows 11 已预装）。

## 从源码运行

需要 [.NET SDK 10](https://dotnet.microsoft.com/download)（应用目标 `net10.0-windows`，Core 与测试目标 `net9.0`，请同时准备 .NET 9 运行时）。

```powershell
# 调试运行（默认 Debug / x64）
.\run.ps1

# 指定配置与平台
.\run.ps1 -Configuration Release -Platform ARM64
```

`run.ps1` 会依次从 `DOTNET_EXE`、`DOTNET_ROOT`、`~/.dotnet`、`PATH` 解析 SDK，并通过 `dotnet run` 启动应用。

运行 Core 单元测试（xUnit）：

```powershell
dotnet test tests\FluentMarkdown.Core.Tests\FluentMarkdown.Core.Tests.csproj
```

## 打包发布

`scripts\build-release.ps1` 会依次运行测试、发布自包含应用（内置 .NET 运行时与 Windows App SDK），并在 `dist/` 下生成便携 zip、自解压安装包及各自的 `.sha256`：

```powershell
# 默认 Release / win-x64，完整流程（测试 → 发布 → 打包 → 编译安装器）
.\scripts\build-release.ps1

# 其他用法
.\scripts\build-release.ps1 -Runtime win-arm64 -OutputDirectory D:\out
.\scripts\build-release.ps1 -SkipTests -SkipInstaller
```

安装器由 `installer\Setup.cs` 通过 .NET Framework 自带的 `csc.exe` 编译为自解压 stub，无需安装 WiX / Inno Setup 等外部工具。应用图标（`Resources\AppIcon.ico` / `AppIcon.png`）可通过 `scripts\make-icons.ps1` 重新生成。

## 快捷键

| 分类 | 操作 | 快捷键 |
| --- | --- | --- |
| 文件 | 新建文档 / 打开文件 | `Ctrl+N` / `Ctrl+O` |
| 文件 | 保存 / 另存为 | `Ctrl+S` / `Ctrl+Shift+S` |
| 文件 | 快速打开文件 | `Ctrl+P` |
| 文件 | 关闭当前标签 / 切换标签 | `Ctrl+W` / `Ctrl+Tab`、`Ctrl+Shift+Tab` |
| 编辑 | 命令面板 | `Ctrl+K` |
| 编辑 | 查找 / 替换 | `Ctrl+F` / `Ctrl+H` |
| 编辑 | 搜索工作区 | `Ctrl+Shift+F` |
| 编辑 | 撤销 / 重做 | `Ctrl+Z` / `Ctrl+Y`（或 `Ctrl+Shift+Z`） |
| 编辑 | 加粗 / 斜体 | `Ctrl+B` / `Ctrl+I` |
| 编辑 | 列表 / 任务 / 引用续写 | `Enter` |
| 编辑 | 缩进 / 反缩进 | `Tab` / `Shift+Tab` |
| 编辑 | 上下移动行 | `Alt+↑` / `Alt+↓` |
| 编辑 | 复制当前行 / 删除当前行 | `Ctrl+Shift+D` / `Ctrl+Shift+K` |
| 视图 | 编辑 / 分栏 / 预览 | `Ctrl+1` / `Ctrl+2` / `Ctrl+3` |
| 视图 | 预览缩放 | `Ctrl++` / `Ctrl+-` / `Ctrl+0` |
| 视图 | 快捷键速查 | `F1` |
| 视图 | 关闭浮层 / 退出专注 | `Esc` |

## 技术栈

| 层次 | 选型 |
| --- | --- |
| 界面框架 | WinUI 3（Windows App SDK 2.3.1）+ [Microsoft.UI.Reactor](https://www.nuget.org/packages/Microsoft.UI.Reactor) 0.1.0-preview.16，纯 C# 声明式 UI，无 XAML |
| 运行时 | .NET 10（`net10.0-windows10.0.22621.0`），非打包模式、自包含 Windows App SDK |
| 编辑器 | 原生 `RichEditBox` + TOM 富文本着色（`MarkupStyler`） |
| 预览 | WebView2 + Markdig 1.6.0 生成的 HTML 模板 |
| 核心库 | `FluentMarkdown.Core`（`net9.0`）：Markdown 解析、编辑操作、模糊匹配、全文检索、Diff、TOC、表格、任务列表等纯逻辑 |
| 测试 | xUnit 2.9.2 + Microsoft.NET.Test.Sdk |
| 安装器 | `installer/Setup.cs`（C#，通过 .NET Framework `csc.exe` 编译为单文件自解压程序） |

## 项目结构

```text
FluentMarkDown/
├─ src/
│  ├─ FluentMarkdown.App/          # WinUI 3 桌面应用
│  │  ├─ Components/               # 界面组件：标题栏、工具栏、侧栏、编辑卡片、预览卡片、命令面板、查找条、设置/关于面板、AI 面板……
│  │  ├─ Hosting/                  # 宿主桥接：DocumentSession、EditorBridge、PreviewBridge、Exporter、SessionStore、FilePickers、Motion……
│  │  ├─ Theme/                    # 设计令牌、五套主题、基础控件原语
│  │  ├─ Resources/                # 应用图标（ico / png）
│  │  ├─ Shell.cs                  # 应用根组件：布局、状态、快捷键与浮层编排
│  │  └─ Program.cs                # 入口：Mica 窗口 + ReactorApp
│  └─ FluentMarkdown.Core/         # 与界面无关的核心逻辑与单元测试目标
├─ tests/FluentMarkdown.Core.Tests/  # Core 单元测试（xUnit）
├─ installer/Setup.cs              # 自解压安装 / 卸载程序
├─ scripts/
│  ├─ build-release.ps1            # 测试 → 发布 → 打包 → 安装器
│  └─ make-icons.ps1               # 生成应用图标
├─ docs/
│  ├─ design-spec.md               # 设计规范（视觉系统、布局、关键界面规格等）
│  └─ images/                      # README 截图
└─ run.ps1                         # 从源码启动
```

## 数据与隐私

- 应用完全离线运行，文档默认保存在本地，不收集任何遥测数据。
- 会话状态（标签、光标位置、视图模式、主题、工作区等）保存在 `%LOCALAPPDATA%\FluentMarkdown\session.json`，下次启动自动恢复。
- AI 配置保存在 `%LOCALAPPDATA%\FluentMarkdown\ai.json`，仅在本机使用；云端模式只在你主动发送请求时访问所配置的服务地址。

## 设计文档

视觉系统、布局规则、组件规格与交互细节见 [docs/design-spec.md](docs/design-spec.md)。
