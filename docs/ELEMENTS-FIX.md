# 修复：元素库（`xbot_selectors/`）不随迁移走

> 本 fork 的核心修复。上游 `tom613951/XbotDeployer` 迁移后，收件方应用没有元素库
> （`xbot_selectors/` 为空或不存在），打开后所有元素引用失效。
>
> - 原始修复：fork `v1.1.4`（`c9dcc84`，Python / PyQt6 版，已实测）。
> - 本分支：基线升级到上游 `v2.2.1`（C# / .NET 10 WPF 版）后**等价移植**，当前版本 `2.2.1-elements.2`。

## 1. 现象与根因

| # | 上游行为 | 后果 |
|---|---|---|
| 1 | `Packager.BuildAppPackage(robotDir, ...)` 只把 `xbot_robot/` 复制进 `package.bot`（Python 版 `shutil.copytree(robot_dir)`；C# v2.2.1 `CopyDirectory(robotDir, stageDir)`） | 兄弟目录 `xbot_selectors/` 从不进入包，收件方 `package.json.selectordependencies` 被清空/缺失、`xbot_selectors/element_*` 全无 |
| 2 | `ShadowBotDeployer.CreateDevelopAppAsync` 注册载荷写死 `"elementLibraryCodes": []`、`"elementLibraryStatus": 0` | 云端认为该应用没有元素库，收件端不会去取 |

上游 v2.2.1 的 `CreateDevelopAppAsync`（已重构为 C#）仍写死这两项，源码核对时间 2026-12-25。

## 2. 本分支改动（C# v2.2.1）

| 文件 | 改动 |
|---|---|
| `XbotDeployer/Core/ElementMigration.cs`（新增） | 统一定义开关、目录定位、元素 code 收集、注册 code 构造 |
| `XbotDeployer/Core/Packager.cs` | `BuildAppPackage` 新增可选 `logCallback`；在所有流程/加密/子流程修复之后、写回 `package.json` 之前调用 `ApplyElementLibrary`：把选定 `xbot_selectors/` 精确复制到包根（`stageDir/xbot_selectors`），回填 `pkgData["selectordependencies"]`，失败直接抛错中止打包；随包 `package.json` 与 `package.bot` 内元数据同步更新，UTF-8 无 BOM |
| `XbotDeployer/Core/ShadowBotDeployer.cs` | 抽出可测试的 `BuildCreateDevelopPayload`；`appPackage.elementLibraryCodes` 来自回填后的 `selectordependencies`（排序去重），`appPackage.elementLibraryStatus` 与顶层 `elementLibraryStatus` 同步取配置值；`DeploySingleAppAsync` 把 `logCallback` 透传给打包器 |
| `XbotDeployer/AssemblyInfo.cs` | `InternalsVisibleTo("XbotDeployer.Tests")`，供断言注册载荷 |
| `tests/XbotDeployer.Tests/Program.cs` | 新增 24 项元素库断言（含三种目录布局、开关回退、payload 字段） |

### 目录布局与收集规则

- 元素组 code 集合 = **磁盘上 `xbot_selectors/element_*` 目录名 ∪ `package.json.selectordependencies` 中的 `element_*` 声明**，按 Ordinal 排序去重。磁盘存在但清单漏声明的组会被补上；清单声明但磁盘缺失的 code 也保留（与原 fork 一致）。这很重要：本机真实样本 `04a47775…` 的清单只声明了 7 组，磁盘实有 10 组。
- 查找顺序：`robotDir` 目录名为 `xbot_robot` 时优先取同级 `xbot_selectors/`；否则（或同级不存在时）回退 `robotDir/xbot_selectors/`。`robotDir` 本身是应用根目录时绝不误取父目录的同名文件夹。
- 同级与嵌套副本同时存在时，以同级目录为准：先移除 `CopyDirectory` 带入包暂存区的嵌套副本，再精确复制同级目录，避免 `xbot_selectors/xbot_selectors/` 重复。
- 整个 `xbot_selectors/` 原样复制（包括 `requirements.txt`、`icon/`、`screenshot/` 等全部文件）。

### 开关

| 变量 | 默认 | 说明 |
|---|---|---|
| `XBOT_INCLUDE_ELEMENTS` | `1` | `0` 关闭：不打元素库、不回填清单、注册 `elementLibraryCodes=[]`，与上游行为一致 |
| `XBOT_ELEMENT_STATUS` | 开启 `1` / 关闭 `0` | 显式覆盖注册时 `elementLibraryStatus` 取值（`appPackage` 与顶层同时生效） |
| `XBOT_ELEMENTS_LAYOUT` | — | 原 Python 版的 `wrap` 布局标注为未验证，**本分支不提供**，只用实测有效的包根 `xbot_selectors/` 布局 |

与 v1.1.4 的两处有意差异（均为修正）：① 关闭 `XBOT_INCLUDE_ELEMENTS` 时注册载荷不再残留清单元数据（原版会仍带原声明的 codes + status 1，并非真正回退上游）；② 同级目录查找增加 `xbot_robot` 目录名判断。

## 3. 实测证据

### 3.1 原 Python 版实测（2026-09-21，影刀 6.3.22，来自 fork v1.1.4）

源应用 A 账号：49 个 `.pybx`、10 组元素、222 个元素文件；目标 B 账号（社区免费版）用 `deploy_single_app` 上传。

```
[elements] 元素组 10 个：element_03840be7, element_1348fdf3, ...（共 10 个）
[elements] 已写入 xbot_selectors/：222 个文件（layout=root）
✅ 打包完成 | 包大小: 8809501 字节
✅ 资源上传完成，正在接收方账号注册创建应用...
🔍 接收方云端应用列表校验通过：应用已成功注册就绪！
```

收件方客户端自动从 OSS 下载并安装 `package.bot`，`check-sigstore` 通过，Studio 正常打开。落地对照：

| 项目 | 源应用 | 收件方（迁移后） |
|---|---|---|
| 流程 `.pybx` | 49 | **49** |
| 元素组 | 10 | **10** |
| `xbot_selectors` 文件数 | 222 | **222** |
| `package.json.selectordependencies` | 10 | **10** |
| 市场扩展 `xbot_extensions` | 11 目录 | 1986 个文件（客户端自动下发） |
| Python 依赖 | — | 客户端自动 pip 安装 |

结论：元素库 + 流程 + 扩展 + 依赖全部由官方云链路自动完成，收件方双击即可用。

### 3.2 C# v2.2.1 移植版验证（2026-12-25，.NET SDK 10.0.405，Release）

- `dotnet build tests/XbotDeployer.Tests/XbotDeployer.Tests.csproj -c Release`：**0 警告 / 0 错误**。
- 断言测试：**ALL 54 CHECKS PASSED**（上游原 30 项 + 新增 24 项元素库断言全部通过）。
- 用本机真实影刀应用样本做只读打包核验（输出到临时目录，未修改源应用）：

| 真实样本 | 源目录情况 | 打包产物 | 清单/载荷 |
|---|---|---|---|
| 标准同级布局（`04a47775…`） | 同级 10 组，`xbot_selectors` 222 个文件；清单仅声明 7 组 | `xbot_selectors/` 222 文件、10 组；无重复嵌套条目 | `package.json`、`package.json` sidecar、注册载荷三处均为 **10 个排序 code**；`elementLibraryStatus=1/1` |
| 嵌套 + 同级并存（`15c3423e…`） | 同级 3 组、嵌套 3 组 | `xbot_selectors/` 67 文件、3 组；无 `xbot_selectors/xbot_selectors/` 重复 | 三处均为 **3 个 code**；`elementLibraryStatus=1/1` |

### 3.3 残余 / 待实测

- **本 C# 移植版尚未做一次真实的跨账号云端上传 + 收件端落地复验**（需接收方账号密码，且属对外写操作，本次只做到本地打包与注册载荷级验证）。上线前建议用一个测试应用跑一次迁移，核对收件方 `xbot_selectors` 组数/文件数。
- `elementLibraryStatus = 1` 的云端确切语义沿用 v1.1.4 实测值；若遇到异常，先设 `XBOT_ELEMENT_STATUS=0` 再试并反馈。
- 本工具是第三方云上传通道：需要接收方账号密码换取 token（与上游一致）。创业版/企业版更推荐影刀官方「发版 → 分享给个人」。
- 上游仓库未声明 LICENSE，本 fork 只作内部/自用维护；对外分发或商用前请先取得上游作者许可。

## 4. 回退

```powershell
# 关闭元素库迁移，恢复上游 v2.2.1 行为
$env:XBOT_INCLUDE_ELEMENTS = "0"
.\XbotDeployer.exe

# 或整体回到旧 Python 版 fork
git switch main   # tag v1.1.5
```
