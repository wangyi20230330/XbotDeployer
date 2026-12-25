# 关于本 fork（FORK-NOTES）

- **上游**：<https://github.com/tom613951/XbotDeployer>（作者 tom613951）
- **本 fork**：<https://github.com/wangyi20230330/XbotDeployer>
- **本分支基线**：上游 `v2.2.1`（`c2ff6c7`，2026-12-23）
- **版本号**：`2.2.1-elements.3`（基于上游 v2.2.1 + 元素库迁移修复移植 + 接收方本机用户/本地密码自动填充 + 去重与最近使用排序）
- **Agent 工具分支**：`feat/agent-tool` 在元素修复之上新增 `XbotDeployer.Cli` 与 `agent-skill/xbot-deployer/`，把 GUI 交互流程封装为可被 agent 调用的 CLI/Skill（详见 README「Agent 调用」与 [SKILL.md](agent-skill/xbot-deployer/SKILL.md)）。
- **回退基线**：`main` 分支的 `v1.1.5` 是旧的 Python / PyQt6 版；本分支是 C# / .NET 10 WPF 版，两者并存，未改写 `main`。

## 上游 v2.x 变化与升级结论

上游从 v2.0 起把项目从 Python 重写为 C# / WPF，并在 v2.1.0、v2.2.0、v2.2.1 增加了原生双通道发版、子流程完整性修复、非默认盘符支持、账号映射加固等能力。两边历史与语言不同，**不能 `git merge`/直接 cherry-pick**；正确做法是以上游 v2.2.1 为基线，把本 fork 的业务优化逐项移植。

截至上游 v2.2.1，`Core/Packager.cs` 仍只复制 `xbot_robot/`，`Core/ShadowBotDeployer.cs` 的注册载荷仍是 `elementLibraryCodes: []`、`elementLibraryStatus: 0`，**元素库丢失问题依然存在**。

## fork 优化逐项处置

| fork 原优化（Python 版） | 上游 v2.2.1 现状 | 本分支处置 |
|---|---|---|
| v1.1.4 `c9dcc84`：`xbot_selectors/` 打进 `package.bot` 根 | 未包含，仅复制 `xbot_robot/` | **已移植**到 `Packager.ApplyElementLibrary` |
| v1.1.4：`selectordependencies` = 磁盘 `element_*` ∪ 原声明并回填 | 未包含 | **已移植**，同时回填包内与随包 sidecar `package.json` |
| v1.1.4：注册登记 `elementLibraryCodes`、`elementLibraryStatus=1` | 写死空数组 / 0 | **已移植**到 `ShadowBotDeployer.BuildCreateDevelopPayload`（`appPackage` 与顶层均带状态） |
| v1.1.4：`XBOT_INCLUDE_ELEMENTS` / `XBOT_ELEMENT_STATUS` 回退开关 | 无 | **已移植**；关闭时真正恢复上游的「不打包、空登记、status 0」 |
| v1.1.4：`XBOT_ELEMENTS_LAYOUT=wrap` 实验布局 | 上游采用包根布局 | **不移植**：原文档标注未验证；本分支只用实测有效的 root 布局 |
| v1.1.4：元素目录查找（同级优先、回退嵌套） | 无 | **已移植并加固**：仅在目录名为 `xbot_robot` 时查同级，避免 `robotDir` 即应用根时误取父目录；同级与嵌套并存时以同级为准且不残留嵌套旧副本 |
| v1.1.5 `7e7cdcc`：中文 GBK 控制台打印 emoji 崩溃 | C# WPF 使用 UTF-16 / Unicode 日志，无此问题 | **不需要移植** |
| v1.1.0–v1.1.3：幽灵成功校验、激活、子流程显示、指令集迁移、暗色日志等 | 上游 v2.x 已重写并具备对应能力（云端列表校验、自动发版、子流程完整性、非默认盘符、日志控制台等） | 采用上游实现，不重复移植 |

详细根因、改动位置、验证证据与回退方式见 [docs/ELEMENTS-FIX.md](docs/ELEMENTS-FIX.md)。

## Agent 调用封装

- `XbotDeployer.Cli`（输出 `xbot-deployer.exe`）复用 GUI 同一套 Core：`Scanner`、`Packager`、`AuthService`、`ShadowBotDeployer`，不模拟鼠标点击 GUI。
- 命令覆盖：`doctor` / `users` / `apps` / `inspect` / `export` / `migrate` / `publish`；全部支持 `--json` 与分级退出码。
- 安全门禁：`migrate` / `publish` 需 `--yes` 或先 `--dry-run`；密码仅从 `--contact` / `--password-env` / `--password-stdin` 读取；不向 agent 开放删除与联系人写操作。
- `agent-skill/xbot-deployer/SKILL.md` 是可移植 Agent Skill（SOP + 安全规则），`references/cli-reference.md` 是命令/JSON 参考；`agent-skill/pack.ps1` 打包自包含 CLI 到 `dist/xbot-deployer-skill/xbot-deployer-skill-win-x64.zip`。

## 接收方本机账号优化

- 右侧「目标接收方账号」的「快速选择」下拉合并常用联系人与本机影刀用户：**常用联系人在上（按 `last_used_at` / `created_at` 倒序）、本机用户在下面**；本机用户选项只显示登录账号一行（`Account.xml` 的 Name 优先，如 `15120344700`）。同一账号按登录名或 `Account.xml` 的 `UserName` 别名匹配后**只保留联系人一条**，本机重复项不再出现。
- 选中联系人/本机用户自动填充「接收人账号」与「接收人密码」；密码控件始终为掩码显示，不输出明文、不写日志/CLI JSON。
- 密码读取：在独立 PowerShell 7 子进程中调用影刀安装目录的 `ShadowBot.Runtime.PasswordCrypto.Decode`（密文走匿名 stdin、明文 Base64 走匿名 stdout，仅内存）；子进程隔离避免影刀混淆程序集在 .NET 10 单文件进程内的稳定性问题；环境缺少 PowerShell 7 或解码失败时自动回退为手动输入。
- 手动输入路径不变：可直接在「接收人账号 / 密码」输入其它账号；「常用联系人」管理/新增/删除与存储格式未改。

## 开关（环境变量）

| 变量 | 默认 | 说明 |
|---|---|---|
| `XBOT_INCLUDE_ELEMENTS` | `1` | 设为 `0` 关闭元素库打包/回填/登记，恢复上游行为 |
| `XBOT_ELEMENT_STATUS` | 开启时 `1`，关闭时 `0` | 显式覆盖注册载荷中的 `elementLibraryStatus`（`appPackage` 与顶层同时生效） |

## 同步上游

```bash
git remote add upstream https://github.com/tom613951/XbotDeployer.git   # 若还没有
git fetch upstream
git switch -c upgrade/upstream-vX.Y.Z-elements upstream/main           # 新开分支，保留已验证分支
# 重新核对并移植 ElementMigration / Packager / ShadowBotDeployer 三处，跑测试与真实样本核验后再切换
```

## 许可证

上游**未声明 LICENSE**。本 fork 保留上游署名，不对上游代码作额外授权声明；若打算对外分发/商用，请先取得上游作者许可。
