# xbot-deployer CLI 参考（v2.2.1-elements.3）

可执行文件：`scripts/xbot-deployer.exe`（Windows x64 自包含）。所有命令支持 `--json`：stdout 只输出最终 JSON，过程日志写 stderr。
`--help` 可加在任意命令后。应用选择器可为完整 UUID、完整应用名或唯一的名称/UUID 前缀（有歧义会报错并列出候选）。

## 命令总览

| 命令 | 作用 | 是否写外部 |
|---|---|---|
| `doctor` | 检查影刀安装、用户 Profile、本地网关 | 否 |
| `users` | 列出本机影刀用户 Profile | 否 |
| `apps --user U [--search T]` | 列出用户本地应用（含元素组/文件数） | 否 |
| `inspect APP --user U` | 查看应用、元素库、依赖、路径 | 否 |
| `export APP... --out DIR [--encrypt]` | 导出标准 `package.bot` zip | 仅写本地输出目录 |
| `migrate APP... --user U ... (--dry-run\|--yes)` | 跨账号打包、上传、注册、自动发版、校验 | `--yes` 时写接收方云端 |
| `publish APP... --user U (--dry-run\|--yes)` | 通过本影刀客户端本地网关发版 | `--yes` 时更新当前云端版本 |

## doctor

`xbot-deployer doctor [--json]`

JSON 字段：`ok`、`version`、`shadowBotInstallDirs[]`、`userRoots[]`、`users[]`、`ready`（检测到用户 Profile）、`gateway{available,port}`。

## users

`xbot-deployer users [--json]`

JSON：`{ok, count, users:[{userId, displayName, userDir, appCount}]}`。
用户选择器可用 `userId`、Profile 目录名、完整 `userDir` 或显示名；多个用户时必须显式 `--user`。

## apps

`xbot-deployer apps [--user U] [--search T] [--json]`

仅一个 Profile 时可省略 `--user`；多个时必须指定。`--search` 对应用名/ UUID 不区分大小写包含匹配。
JSON：`{ok, user{...}, count, apps:[...]}`，应用字段：

`uuid, name, version, robotType, activityCode, packageCode, flowCount, sizeBytes, sizeStr, mtime, mtimeStr, robotDir, appDir, elementGroups, elementFiles`

## inspect

`xbot-deployer inspect APP [--user U] [--json]`

JSON：`{ok, user, app, elements{selectorsDir, diskGroups[], declaredCodes[], effectiveCodes[], fileCount}, dependencies{internal[],external[],internalAuto[],ipaas[]}, package{...}}`。

- `selectorsDir`：按规则实际选用的 `xbot_selectors` 目录（同级优先，或嵌套/robotDir 即应用根回退）。
- `diskGroups`：磁盘 `element_*` 目录名（Ordinal 排序）。
- `declaredCodes`：`package.json.selectordependencies` 原声明。
- `effectiveCodes`：迁移时将写入清单并登记的集合 = 磁盘 ∪ 声明的 `element_*` 项。
- `fileCount`：`xbot_selectors` 递归文件总数（含 `requirements.txt`、icon、screenshot 等）。

## export

`xbot-deployer export APP... --out DIR [--user U] [--encrypt] [--json]`

- 与 GUI「导出 Zip」一致：调用 `Packager.BuildAppPackage`，含元素库随迁移走逻辑。
- 输出：`DIR/<清理后的应用名>_<UUID前8位>.zip`；同名覆盖；`DIR` 不存在会创建；zip 由临时目录移动而来。
- `--encrypt` 编译 Python 为 `.pyc`（默认关闭）。
- JSON：`{ok, user, outputDir, count, successCount, failedCount, encryptPython, results:[{uuid,name,success,outputPath,md5,sizeBytes,elementGroups,elementCodes[],message,logs[]}]}`。
- 部分失败时继续处理其余；`ok=false`、退出码 1。

## migrate

```
xbot-deployer migrate APP... --user U --target-user ACCOUNT
    (--contact USER | --password-env VAR | --password-stdin)
    [--name NEWNAME] [--suffix] [--encrypt] [--no-publish]
    (--dry-run | --yes) [--json]
```

| 选项 | 说明 |
|---|---|
| `--user U` | 来源用户 Profile（多用户必填） |
| `--target-user ACCOUNT` | 接收方影刀登录账号；用 `--contact` 时可由联系人补全 |
| `--contact USER` | 读取 GUI 保存在 `%APPDATA%\XbotDeployer\contacts.db` 的联系人密码（不输出密码） |
| `--password-env VAR` | 从环境变量 `VAR` 取密码；默认 `XBOT_TARGET_PASSWORD` |
| `--password-stdin` | 从 stdin 第一行读密码（优先级最高） |
| `--name NAME` | 仅单应用可用；最终名称基名（默认原名） |
| `--suffix` | 最终名称追加 `_云迁_接收于{yyyy年MM月dd日 HH时mm分ss秒}`（与 GUI 默认一致） |
| `--encrypt` | 编译 Python 为字节码（默认关，与 GUI 默认一致） |
| `--no-publish` | 取消迁移后自动发版（GUI 默认开启自动发版） |
| `--dry-run` | 只本地打包演练：不上传、不登录、不需要密码；验证元素库/清单/加密 |
| `--yes` | 确认真实云端写操作；与 `--dry-run` 互斥；二者必须选一个 |

流程（live）：来源解析 -> 登录 `AuthService.LoginShadowBotAsync` -> 逐应用 `ShadowBotDeployer.DeploySingleAppAsync`（打包 -> OSS 上传 `package.bot`/`package.json` -> 注册 -> 自动发版 -> 云端列表校验）。任一步失败按应用记入结果，其余继续。

JSON（dry-run / live 成功完成整个流程）：
```
{
  ok, mode: "dry-run"|"live", sourceUser:{...}, targetUser,
  appCount, successCount, failedCount, encryptPython, autoPublish, suffix,
  results:[{
    uuid, sourceName, migratedName, success, message,
    elementGroups, elementFiles, logs:[...],
    packageMd5, packageSizeBytes, elementCodes:[...]   // dry-run 专有
  }]
}
```
登录失败时：`{ok:false, mode:"live", stage:"login", error, sourceUser, targetUser, results:[]}`，退出码 1。
密码与 token 永不出现在 stdout/stderr/JSON/logs。

## publish

`xbot-deployer publish APP... --user U [--log TEXT] [--dry-run|--yes] [--json]`

- 与 GUI「发版 / 发版选中」一致：调用本地影刀客户端网关 `127.0.0.1:42500..42505/api/v1/operator/app/publish`；需影刀客户端正在运行。
- `--log TEXT` 发版更新说明，默认 `版本更新`；`--dry-run` 只列计划；`--yes` 执行；互斥且必须选一个。
- JSON：`{ok, mode, user, updateLog, count, successCount, failedCount, results:[{uuid,name,success,message}]}`，退出码全成功 0，否则 1。

## 元素库行为（内置于 export 与 migrate）

- 打包时在 `package.bot` **根**写入 `xbot_selectors/`（与流程文件同级）；同时把 `package.json.selectordependencies` 回填为磁盘 `element_*` 组 ∪ 原声明的排序并集。
- 注册载荷：`appPackage.elementLibraryCodes` = 回填后的 codes；`appPackage.elementLibraryStatus` 与顶层 `elementLibraryStatus` 同值，默认 1。
- 目录查找：`robotDir` 名为 `xbot_robot` 时优先 `<appDir>/xbot_selectors`，否则/不存在时回退 `robotDir/xbot_selectors`；两者并存以同级为准，嵌套旧副本不残留；`robotDir` 即应用根时不误取父目录。
- 环境开关（通常不动）：
  - `XBOT_INCLUDE_ELEMENTS=0`：关闭元素库打包/回填/登记，注册空 codes + status 0（上游行为）。
  - `XBOT_ELEMENT_STATUS=0|1`：显式覆盖登记状态（同时作用于 `appPackage` 与顶层）。

## 退出码与错误

| 退出码 | 含义 | 处理 |
|---|---|---|
| 0 | 全部成功 | 读 `ok`/计数 |
| 1 | 业务失败或部分失败 | JSON `error` 或 `results[].message/logs` |
| 2 | 参数/用法错误（含缺少 `--user`、`--yes`/`--dry-run`、缺少密码、选择器歧义） | 修参数或先做前置查询 |

不开放给 agent：删除应用（本地/云端）、联系人新增/修改/删除、重命名应用。需要时请人工使用 GUI。
