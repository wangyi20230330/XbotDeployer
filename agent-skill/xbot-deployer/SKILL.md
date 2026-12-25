---
name: xbot-deployer
description: 影刀（ShadowBot）应用迁移、导出与发版的 agent 工具。当用户要求查看/检查本机影刀应用、导出应用备份、把一个影刀应用跨账号迁移到另一个账号（保留元素库），或通过本机影刀客户端给应用发版时使用。
---

# xbot-deployer — 影刀应用迁移/导出/发版（Agent CLI）

本 Skill 把 XbotDeployer v2.2.1-elements.3（C# / .NET 10）的图形界面交互流程封装为**确定性命令行工具**。
GUI 与 CLI 共用同一套 Core：`Scanner`（检测用户/应用/本地网关）、`Packager`（打包 + 元素库随迁移走）、
`AuthService`（账号登录）与 `ShadowBotDeployer`（上传/注册/自动发版/校验）。**优先调用 CLI，不要用鼠标自动化点 GUI。**

## 可执行文件

- 可执行文件位于本 SKILL.md 同目录：`scripts/xbot-deployer.exe`（Windows x64 自包含单文件，无需预装 .NET）。
- 在 DSH 本机安装后的绝对路径：`C:\Users\admin\.agents\skills\xbot-deployer\scripts\xbot-deployer.exe`。
- 下文示例中的 `$skillDir` 指本 SKILL.md 所在目录；DSH 本机即 `C:\Users\admin\.agents\skills\xbot-deployer`。
- 所有命令都加 `--json`：**stdout 只有一份 JSON**，过程日志写 stderr；按 JSON 的 `ok` 判断结果。
- 退出码：`0` 成功；`1` 业务失败/部分失败；`2` 参数用法错误。

## 铁律

1. **写操作先预览**：`migrate` / `publish` 真正执行必须显式加 `--yes`；先跑 `--dry-run`。
2. **密码不进参数、不进日志、不进聊天**：只能通过 `--contact <GUI已保存的用户名>`、`--password-env <变量名>` 或 `--password-stdin` 提供；默认环境变量名 `XBOT_TARGET_PASSWORD`。不要让用户把密码发在聊天里，也不要 echo 密码。
3. **多用户必须显式 `--user <userId>`**，不要猜；应用选择优先完整 UUID，其次唯一前缀；有歧义时命令会列候选。
4. `migrate` 会向接收方账号**写入新应用并默认自动发版**（对外写操作）：只有用户明确授权目标账号、应用与选项后才可 `--yes`。先汇报 dry-run 的来源/目标/应用/元素组数。
5. 删除（本地或云端）与联系人写操作**不在本工具范围**，遇到请让用户在 GUI 手动操作。

## SOP

### 0. 环境检查

```powershell
& "$skillDir\scripts\xbot-deployer.exe" doctor --json
```

看 `ready`、`users`、`gateway.available`。`publish` 需要 `gateway.available=true`（影刀客户端正在运行）。

### 1. 选来源用户

```powershell
& "$skillDir\scripts\xbot-deployer.exe" users --json
```

记录 `userId`。多个 Profile 时后续每条命令都带 `--user <userId>`。

### 2. 查看应用候选

```powershell
& "$skillDir\scripts\xbot-deployer.exe" apps --user <userId> [--search <关键词>] --json
```

按名称搜词，选 `uuid`。关注 `robotType`（app/activity）、`elementGroups`、`elementFiles`、`flowCount`。

### 3. 检查待迁移/导出应用

```powershell
& "$skillDir\scripts\xbot-deployer.exe" inspect <应用UUID> --user <userId> --json
```

核对 `elements.diskGroups`、`elements.declaredCodes`、`elements.effectiveCodes`、`elements.fileCount`：

- 正常：`effectiveCodes` 等于磁盘组 ∪ 清单声明，`fileCount > 0`。
- 若 `effectiveCodes` 含清单有但磁盘没有的 code，先提醒用户确认元素库是否完整，不要静默继续。
- 正常应用可 `fileCount=0`（本来就没有元素库）；元素库必需的业务应用才要求 >0。

### 4. 导出备份（只读本地应用，写 zip 到输出目录）

```powershell
& "$skillDir\scripts\xbot-deployer.exe" export <应用UUID...> --user <userId> --out <输出目录> [--encrypt] --json
```

汇报 `results[].outputPath`、`md5`、`sizeBytes`、`elementGroups`。同名 zip 会被覆盖，优先给新目录。

### 5. 跨账号迁移

#### 5.1 演练（无需密码、不登录、不上传）

```powershell
& "$skillDir\scripts\xbot-deployer.exe" migrate <应用UUID...> --user <userId> --target-user <接收方登录账号> --dry-run [--encrypt] [--no-publish] [--name "<新名>"] [--suffix] --json
```

检查 `ok`、`failedCount`、`results[].elementGroups/elementCodes/packageSizeBytes`，把计划简短汇报给用户并取得确认。

#### 5.2 实际迁移（仅在用户明确授权后）

密码来源三选一：
- GUI 已保存联系人：`--contact <用户名>`（自动取其账号与加密保存的密码，无需环境变量）。
- 默认环境变量：用户在本机设置 `XBOT_TARGET_PASSWORD` 后，加 `--yes`；或加 `--password-env <变量名>` 指定变量。
- 管道：加 `--password-stdin`，从 stdin 读一行密码（不要回显）。

```powershell
& "$skillDir\scripts\xbot-deployer.exe" migrate <应用UUID...> --user <userId> --target-user <接收方账号> --contact "<已保存用户名>" --yes [--encrypt] [--no-publish] [--name "<新名>"] [--suffix] --json
```

选项与 GUI 对应：`--suffix` 对应“追加接收时间戳后缀”；`--encrypt` 对应编译 `.pyc`（默认关）；`--no-publish` 对应取消“迁移后自动发版”（默认自动发版）。

汇报：`mode=live`、`successCount/failedCount`、每个 `results[]` 的 `sourceName/migratedName/success/message/elementGroups`。失败项查看 `results[].logs`；**不要自动重试 `--yes`**（可能在接收方重复创建应用），先向用户确认。

### 6. 发版（当前本地用户自己的应用；影刀客户端需在运行）

```powershell
& "$skillDir\scripts\xbot-deployer.exe" publish <应用UUID...> --user <userId> --log "<发版说明>" --dry-run --json
# 用户确认后把 --dry-run 换成 --yes
```

网关不可用（`gateway.available=false`）时提示用户先启动影刀客户端再重试。

### 7. 元素库修复开关（默认不要动）

- 默认开启“元素库随迁移走”：`xbot_selectors/` 写入 `package.bot` 根，回填 `selectordependencies`，注册登记 `elementLibraryCodes` 且 `elementLibraryStatus=1`。
- 仅当用户明确要求对照上游原始行为时，给该次进程设 `XBOT_INCLUDE_ELEMENTS=0`（不打包、不登记元素库）。
- `XBOT_ELEMENT_STATUS` 可显式覆盖登记状态（默认开启=1，关闭=0）。

## 常见错误

| 现象 | 处理 |
|---|---|
| exit 2，提示多个影刀用户 | 先 `users --json`，补 `--user <userId>` |
| 提示先 `--dry-run` / 需要 `--yes` | 按铁律先演练；用户确认后才 `--yes` |
| 缺少接收方密码 | 让用户本机设 `XBOT_TARGET_PASSWORD`、用 `--contact` 或 `--password-stdin`；不要索取明文聊天 |
| `未检测到任何影刀用户 Profile` | 确认本机安装了影刀并登录过；`doctor --json` 看诊断 |
| `publish` 报未检测到网关 | 启动影刀客户端后重试；或先 `doctor --json` 确认 |
| `migrate` 某应用失败 | 看 `results[].logs` 与 `message`；保留其他成功项，不自动重跑 |

详细命令字段与 JSON 输出结构见 [references/cli-reference.md](references/cli-reference.md)。
