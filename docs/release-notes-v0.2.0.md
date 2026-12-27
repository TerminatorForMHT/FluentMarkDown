# Fluent Markdown v0.2.0 发布说明

> 发布日期：2026-12-26 ｜ 适用平台：Windows 10 2004（内部版本 19041）及以上，推荐 Windows 11

这次更新把 Fluent Markdown 从「能写的编辑器」推进为「顺手的工作台」：补齐查找替换、工作区搜索、快速打开与一整套智能编辑能力，增强预览、图片与导出体验，并首次提供自解压安装包和全新绘制的 Fluent 应用图标。

## 版本亮点

- **检索与导航补齐**：编辑器查找替换、工作区全文搜索、快速打开、扩展命令面板全部就位
- **智能编辑**：大小写变换、插入标题与片段、表格格式化、列表自动续写，以及行的缩进 / 移动 / 复制 / 删除
- **预览增强**：任务列表复选框回写、50%–200% 缩放、链接智能路由、导出与复制增强
- **图片与导出**：粘贴 / 拖入 / 选择图片自动存入 `assets/`；新增「复制为 HTML / 纯文本」，导出的 HTML 可带本地图片
- **自解压安装包**：按用户安装、无需管理员权限，支持静默安装与卸载程序
- **全新 Fluent 图标**：统一接入标题栏、任务栏、关于对话框与安装程序

## 新增功能

### 搜索与导航

- **查找与替换**（`Ctrl+F` / `Ctrl+H`）：编辑器内浮层查找，支持区分大小写、单处替换与全部替换，替换可单步撤销
- **工作区搜索**（`Ctrl+Shift+F`）：在整个工作区与当前文档中检索，点击命中即可定位并选中
- **快速打开**（`Ctrl+P`）：模糊匹配已打开标签、最近文件与工作区文件
- **命令面板扩展**（`Ctrl+K`）：聚合全部文件、编辑与视图命令，支持文本大小写变换、插入标题与常用片段、表格格式化、导出与复制等
- **快捷键速查**（`F1`）：分组查看全部快捷键

### 智能编辑

- 文本大小写变换（全大写 / 全小写 / 标题大小写）
- 插入各级标题与常用 Markdown 片段
- Markdown 表格格式化与对齐
- 列表、任务列表、引用块按 `Enter` 自动续写
- 行级操作：`Tab` / `Shift+Tab` 缩进与反缩进，`Alt+↑/↓` 上下移动行，`Ctrl+Shift+D` 复制当前行，`Ctrl+Shift+K` 删除当前行
- 智能粘贴：纯文本粘贴为选区内容；剪贴板为单个 URL 且存在选区时生成 Markdown 链接
- 新增图片：支持粘贴图片、拖入图片文件或从命令面板插入，自动保存到文档旁的 `assets/` 目录并生成链接

### 预览、导出与复制

- **任务列表回写**：直接在预览中勾选 / 取消复选框，改动同步写回 Markdown 源文
- **预览缩放**：`Ctrl++` / `Ctrl+-` / `Ctrl+0`，缩放范围 50%–200%
- **链接路由**：外部链接交给系统浏览器，本地 Markdown 文件在应用内打开，其它本地文件交给默认程序
- **导出 HTML 增强**：导出的页面使用文档标题，本地图片转为 `file://` 绝对地址
- **复制为 HTML / 纯文本**：将 Markdown 渲染结果作为富文本（带纯文本回退）复制，粘贴到 Word、邮件等可保留排版；或复制去除标记后的纯文本

### 安装与分发

- **自解压安装程序**：`FluentMarkdown-Setup-<版本>-<架构>.exe`，由 `installer/Setup.cs` 编译为单文件，无需额外安装包工具
  - 按用户安装到 `%LOCALAPPDATA%\Programs\FluentMarkdown`，无需管理员权限
  - 自动创建桌面与开始菜单快捷方式，可选是否创建桌面快捷方式
  - 在 Windows「设置 → 应用」中注册卸载项，并将卸载程序放入安装目录
  - 静默参数：`--silent`、`--dir=<路径>`、`--no-shortcuts`、`--no-launch`、`--uninstall`
- **运行时脚本**：用 `run.ps1` 替换 `run.cmd`，自动解析 .NET SDK 并支持 `-Configuration` / `-Platform` / 传递应用参数
- **图标工具**：新增 `scripts/make-icons.ps1`，统一生成多尺寸 `AppIcon.ico` 与 `AppIcon.png`

### 核心库与测试

- 新增 `FluentMarkdown.Core` 模块：`FuzzyMatcher`、`MarkdownEditing`、`MarkdownTable`、`MarkdownTasks`、`MarkdownToc`、`TextCase`、`TextSearch`、`WorkspaceSearch`
- 补齐对应 xUnit 单元测试，Core 测试套件共 **140 项全部通过**

### 文档

- 新增中文 `README.md`（功能特性、安装、源码运行、打包发布、快捷键、技术栈、项目结构）与真实运行截图（`docs/images/`）
- 同步更新 `docs/design-spec.md` 设计规范

## 改进

- 滚动体验优化：编辑区滚轮改为按行累积的临界阻尼弹簧平滑滚动，连续滚轮时目标累加、速度连续，不再按档位跳变；光标行竖条改为直接变换定位、切换光标行仅更新新旧两行底色，消除滚动与移动光标时的界面卡顿；编辑 → 预览的滚动同步改为预览侧 rAF 缓动跟随；打字机 / 专注模式的光标居中与大纲、搜索跳转均使用平滑缓动，拖动滚动条时自动中止动画并交还控制权；会话滚动比例的写盘节流修正为每 400ms 最多一次
- 重绘符合 Fluent 指南的应用图标，统一用于标题栏、任务栏、关于对话框与安装程序
- 打包发布脚本升级：`scripts\build-release.ps1` 自动运行测试、发布自包含应用，并生成便携 zip、自解压安装包与各自的 `.sha256` 校验文件

## 问题修复

- **深色模式编辑区小黑块**：`RichEditBox` 底边距会收缩滚动视口，改为通过末段段后距提供底部滚动余量；行内代码不再铺满整行行框背景
- **光标行蓝色侧边竖条错位**：TOM `GetRect` 内容坐标统一按 Padding 与 ScrollViewer 偏移换算，滚动时保持与文字对齐
- **未打包应用启动抛 `COMException`**：移除对 `AccessibilitySettings.HighContrastChanged` 的事件订阅
- **安装 / 卸载程序高 DPI 布局异常**：将 `AutoScaleMode.Dpi` 移至窗体 `ClientSize` 与全部控件初始化完成后启用，修复标题副标题被裁切、路径框与说明文字显示不全的问题
- **刚启动切换编辑样式或主题时随机卡死 / 闪退**：整篇语法着色会创建上千个 TOM 区间 / 格式包装对象，托管包装被 GC 回收时底层 COM 引用在终结器线程上释放，与紧接着的下一遍着色并发访问文本引擎导致崩溃（表现为 `WinUIEdit.dll` / `coreclr.dll` 访问违例或 `0xC0000409`）；现在所有一次性包装对象由 `TomObjects` 统一登记保活，在界面线程空闲时强制 GC 并等待终结器跑完，`Document` / `Selection` 包装改为挂接期间长期持有不再反复创建

## 下载

| 文件 | 大小 | SHA-256 |
| --- | --- | --- |
| `FluentMarkdown-Setup-0.2.0-win-x64.exe` | 87.7 MB | `8ab5fac137e4386d892b4ba898faf7db362dc866de4fc0b4c49d0ca9cb7f75e2` |
| `FluentMarkdown-0.2.0-win-x64.zip` | 87.4 MB | `e0b5c6078c4843358fe340e3e9b82bc0304788025973b9ca54a8d2e7aa67238d` |

- 安装包：双击运行，按向导完成安装；也可使用上文的静默参数部署
- 便携包：解压后直接运行 `FluentMarkdown.App.exe`
- 上述两个文件同时提供对应的 `.sha256` 校验文件
- 本次发布提供 `win-x64` 包；ARM64 可通过 `scripts\build-release.ps1 -Runtime win-arm64` 自行构建

### 系统要求

- Windows 10 版本 2004（内部版本 19041）或更高版本，推荐 Windows 11
- Microsoft Edge WebView2 Runtime（Windows 11 已预装；Windows 10 如缺失请安装）

## 升级说明

- 从 0.1.0 升级无需卸载，直接运行 0.2.0 安装包即可覆盖程序文件
- 升级不会修改你的文档与个人设置；会话状态（`%LOCALAPPDATA%\FluentMarkdown\session.json`）与 AI 配置（`%LOCALAPPDATA%\FluentMarkdown\ai.json`）保持原样

## 说明

- AI 助手默认关闭，需在「设置」中开启并配置本地演示模型或 OpenAI 兼容服务；云端模式仅在你主动发送请求时访问所配置的服务地址
- 应用完全离线运行，不收集遥测数据

**完整变更对比**：https://github.com/TerminatorForMHT/FluentMarkDown/compare/6f10b1a...2be0847

**Fluent Markdown 0.2.0 校验文件与安装包均由 `scripts\build-release.ps1` 在 Release 配置下生成，140 项 Core 单元测试全部通过。**
