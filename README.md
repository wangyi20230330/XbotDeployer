# XbotDeployer

> **使用建议：建议开通影刀创业版 / 企业版以获得完整的云端应用同步、协同开发及自定义指令集生态支持。**
>
> **本 fork 分支说明**：基于上游 `tom613951/XbotDeployer` **v2.2.1**（C# / .NET 10 WPF 重构版），并移植 fork v1.1.4 实测有效的**元素库随迁移走**修复，版本号 `2.2.1-elements.3`。详见 [FORK-NOTES.md](FORK-NOTES.md) 与 [docs/ELEMENTS-FIX.md](docs/ELEMENTS-FIX.md)。

XbotDeployer 是一款用于在不同账号间打包、迁移和部署影刀（ShadowBot）本地应用的桌面工具。支持读取本地应用与元数据，并将其打包同步至目标接收账号的云端空间。

本项目基于 C# 与 .NET 10 WPF UI 进行全新重构，采用原生 Windows 11 Fluent Design 风格与 Mica 材质，体积轻量，启动秒开。

## 功能特性

- **全自动多盘符本地应用检测**：全面扫描系统注册表（涵盖 HKLM 与 HKCU 64/32位全视图 InstallPath 及卸载项）、运行中进程与全盘常见路径，自动解析多格式用户 Profile（支持纯数字 UID 与 UUID 目录）及其本地应用元数据，无需任何手动路径配置。
- **回归原生应用契约与子流程完整性**：严格对齐影刀原生应用目录规范与云端同步协议，避免错误嵌套导致接收端扩展指令错位；流程文件与元数据 100% 原样无损传输，杜绝流程名污染与反序列化异常；依赖指令集（`internaldependencies`）纯透传云端由接收端官方管道无感自动安装，彻底根治非默认盘符安装环境下的子流程空白缺陷。
- **运行环境版本对齐与源码保护**：优先按应用 `venv\pyvenv.cfg` 声明版本匹配影刀内置解释器；无法确定匹配解释器时严格保留原始 Python 源码，杜绝魔数冲突。
- **应用右键快捷管理与双向同步**：
  - **重命名应用**：同步修改本地 `package.json` 与当前用户的 SQLite 数据库（`user.db3`），影刀客户端实时生效且不会被云端覆盖。
  - **双模式安全删除**：默认提供“仅清除本地缓存与文件”（安全防误删，保留云端空间及同步状态）与“彻底删除（本地与云端同步销毁）”（联动官方网关注销云端登记并彻底清理本地记录）。
  - **定位与详情**：支持一键在资源管理器中打开应用根目录及查看完整元数据。
- **应用打包与规范化导出**：将本地应用打包为标准的 Zip 备份格式，强制采用标准正斜杠路径分隔符，支持选择编译为 Python 字节码 (.pyc) 以保护源代码。
- **元素库随迁移走（本 fork 优化）**：打包时把应用 `xbot_selectors/` 写入 `package.bot` 根，回填 `package.json.selectordependencies`（磁盘 `element_*` 目录 ∪ 原声明），云端注册时登记 `elementLibraryCodes` 并将 `elementLibraryStatus` 设为 1；兼容 `xbot_selectors` 与 `xbot_robot` 同级、嵌套在 `xbot_robot` 内、`robotDir` 即应用根目录三种布局。默认开启，`XBOT_INCLUDE_ELEMENTS=0` 可一键回退到上游行为，`XBOT_ELEMENT_STATUS` 可覆盖登记状态。
- **跨账号云端部署**：通过 OAuth 认证与云存储接口，直接将本地应用同步推送至指定的接收方账号云端空间。
- **接收方账号快速填充（本 fork 优化）**：右侧「快速选择」下拉合并常用联系人（排在前面，按最近使用时间倒序）与本机影刀用户（排在后面，选项只显示登录账号一行）；同一账号自动去重（按登录名或 Account.xml UserName 匹配），只保留联系人一条。选中后自动填入接收方登录账号和密码（密码只以掩码显示，不出现明文），仍可在「接收人账号 / 密码」中手动输入任意账号。本地密码读取通过独立 PowerShell 7 子进程调用影刀自带解密，失败时自动回退手动输入。
- **常用联系人管理**：内置本地 SQLite 存储，支持持久化保存接收方账号密码，且数据独立存储在应用数据漫游目录（%APPDATA%），保持程序运行目录整洁。
- **界面与交互体验**：基于 WPF UI 构建现代化 Fluent 界面，支持系统深浅色主题自适应、克制动效（跟随系统“显示动画”设置）、无抖动流畅交互及实时高对比度终端日志输出（分级着色、计数、复制）。

## 构建与发布

环境要求：.NET 10 SDK（WPF-UI 4.3.0，Microsoft.Data.Sqlite 11.0.1）。

构建项目：

```powershell
dotnet build .\XbotDeployer\XbotDeployer.csproj -c Release
```

发布 Windows x64 依赖框架单文件版本：

```powershell
dotnet publish .\XbotDeployer\XbotDeployer.csproj -c Release -r win-x64 --self-contained false -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -o .\publish\dist
```

发布 Windows x64 独立自包含版本（无需预装 .NET 运行时）：

```powershell
dotnet publish .\XbotDeployer\XbotDeployer.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true -o .\publish\selfcontained
```

## 使用说明

1. 运行 `XbotDeployer.exe`。
2. 顶部工具栏确认当前选中的影刀用户，点击“刷新列表”可重新检测账号与应用。
3. 在左侧应用列表中勾选需要导出的备份或需要迁移的应用，亦可右键条目进行重命名、缓存清理或彻底删除。
4. 在右侧配置接收方账号与密码，可保存至常用联系人以备后续使用。
5. 点击“开始一键迁移选中应用”，在右侧终端中实时查看打包、上传与云端校验日志。

## Agent 调用（CLI + Skill）

本分支把 GUI 的交互流程封装为可被 agent 直接调用的命令行工具 `xbot-deployer`（`XbotDeployer.Cli`，与 GUI 共用同一套 Core）：

```powershell
xbot-deployer doctor --json
xbot-deployer users --json
xbot-deployer apps --user <userId> --json
xbot-deployer inspect <应用UUID> --user <userId> --json
xbot-deployer export <应用UUID...> --user <userId> --out <目录> --json
xbot-deployer migrate <应用UUID...> --user <userId> --target-user <接收方账号> --dry-run --json
xbot-deployer migrate <应用UUID...> --user <userId> --target-user <接收方账号> --contact <已保存联系人> --yes --json
xbot-deployer publish <应用UUID...> --user <userId> --log "发版说明" --yes --json
```

- 全部命令支持 `--json`（stdout 仅 JSON，过程日志走 stderr）；退出码 0/1/2。
- 实际 `migrate` / `publish` 必须 `--yes`；密码仅经 `--contact` / `--password-env` / `--password-stdin` 传入，永不进命令行与日志。
- Agent Skill 说明与 SOP：[agent-skill/xbot-deployer/SKILL.md](agent-skill/xbot-deployer/SKILL.md)；完整命令/JSON 字段：[cli-reference.md](agent-skill/xbot-deployer/references/cli-reference.md)。
- 打包成可分发的 Skill（含自包含 `xbot-deployer.exe` 与 zip）：`pwsh -File agent-skill/pack.ps1`，产物在 `dist/xbot-deployer-skill/`。
