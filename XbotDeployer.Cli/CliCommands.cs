using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using XbotDeployer.Core;

namespace XbotDeployer.Cli;

internal sealed record ElementSummary(
    string? SelectorsDir,
    List<string> DiskGroups,
    List<string> DeclaredCodes,
    List<string> EffectiveCodes,
    int FileCount);

internal static class CliCommands
{
    private static readonly string[] CommonFlags = { "--json", "--help" };

    // ----------------------------------------------------------------- doctor
    public static async Task<int> DoctorAsync(string[] argv)
    {
        var args = CliArgs.Parse(argv, Array.Empty<string>(), CommonFlags);
        if (RequestedHelp(args, "doctor")) return 0;
        EnsureNoPositionals(args);
        var json = args.Has("--json");

        var installDirs = Scanner.DetectShadowBotInstallDirs();
        var userRoots = Scanner.GetCandidateUsersRoots();
        var users = Scanner.GetShadowBotUsers();
        var gateway = await ProbeGatewayAsync();

        var data = new Dictionary<string, object?>
        {
            ["ok"] = true,
            ["version"] = CliInfo.Version,
            ["shadowBotInstallDirs"] = installDirs,
            ["userRoots"] = userRoots,
            ["users"] = users.Select(UserMap).ToList(),
            ["ready"] = users.Count > 0,
            ["gateway"] = gateway
        };

        if (json)
        {
            CliJson.Write(data);
        }
        else
        {
            Console.WriteLine($"XbotDeployer agent CLI {CliInfo.Version}");
            Console.WriteLine("影刀安装目录: " + (installDirs.Count == 0 ? "未检测到" : string.Join("; ", installDirs)));
            Console.WriteLine($"用户 Profile: {users.Count} 个" + (users.Count == 0 ? "（请确认影刀已安装并登录过）" : ""));
            foreach (var user in users)
            {
                Console.WriteLine($"  - {user.DisplayName} | userId={user.UserId} | 应用 {user.AppCount} 个 | {user.UserDir}");
            }
            var gw = (Dictionary<string, object?>)gateway;
            var available = gw["available"] is true;
            Console.WriteLine(available ? $"本地影刀网关: 可用（端口 {gw["port"]}）" : "本地影刀网关: 不可用（publish 需影刀客户端正在运行）");
        }

        return 0;
    }

    private static async Task<object> ProbeGatewayAsync()
    {
        for (var port = 42500; port <= 42505; port++)
        {
            try
            {
                using var client = new HttpClient { Timeout = TimeSpan.FromMilliseconds(800) };
                using var resp = await client.GetAsync($"http://127.0.0.1:{port}/api/v1/health");
                if (resp.IsSuccessStatusCode)
                {
                    return new Dictionary<string, object?> { ["available"] = true, ["port"] = port };
                }
            }
            catch
            {
                // 探测下一个端口
            }
        }

        return new Dictionary<string, object?> { ["available"] = false, ["port"] = null };
    }

    // ------------------------------------------------------------------ users
    public static int Users(string[] argv)
    {
        var args = CliArgs.Parse(argv, Array.Empty<string>(), CommonFlags);
        if (RequestedHelp(args, "users")) return 0;
        EnsureNoPositionals(args);
        var json = args.Has("--json");

        var users = Scanner.GetShadowBotUsers();
        var maps = users.Select(UserMap).ToList();
        if (json)
        {
            CliJson.Write(new Dictionary<string, object?>
            {
                ["ok"] = true,
                ["count"] = users.Count,
                ["users"] = maps
            });
        }
        else
        {
            if (users.Count == 0)
            {
                Console.WriteLine("未检测到影刀用户 Profile。");
                return 0;
            }

            Console.WriteLine($"检测到 {users.Count} 个影刀用户 Profile：");
            foreach (var map in maps)
            {
                Console.WriteLine($"- {map["displayName"]} | userId={map["userId"]} | {map["appCount"]} 个应用 | {map["userDir"]}");
            }
        }

        return 0;
    }

    // ------------------------------------------------------------------- apps
    public static int Apps(string[] argv)
    {
        var args = CliArgs.Parse(argv, new[] { "--user", "--search" }, CommonFlags);
        if (RequestedHelp(args, "apps")) return 0;
        EnsureNoPositionals(args);
        var json = args.Has("--json");

        var user = ResolveUser(args.Get("--user"));
        var apps = Scanner.ScanLocalApps(user.UserDir);
        var search = args.Get("--search");
        if (!string.IsNullOrWhiteSpace(search))
        {
            apps = apps.Where(a =>
                a.Name.Contains(search, StringComparison.OrdinalIgnoreCase) ||
                a.Uuid.Contains(search, StringComparison.OrdinalIgnoreCase)).ToList();
        }

        var items = new List<Dictionary<string, object?>>();
        foreach (var app in apps)
        {
            var summary = ReadElementSummary(app, ReadPackage(app));
            items.Add(AppMap(app, summary));
        }

        if (json)
        {
            CliJson.Write(new Dictionary<string, object?>
            {
                ["ok"] = true,
                ["user"] = UserMap(user),
                ["count"] = apps.Count,
                ["apps"] = items
            });
        }
        else
        {
            Console.WriteLine($"用户: {user.DisplayName} (userId={user.UserId})，共 {apps.Count} 个应用：");
            foreach (var item in items)
            {
                Console.WriteLine($"- {item["name"]} | uuid={item["uuid"]} | 类型={item["robotType"]} | 流程 {item["flowCount"]} | 大小 {item["sizeStr"]} | 元素 {item["elementGroups"]} 组/{item["elementFiles"]} 文件 | 修改 {item["mtimeStr"]}");
            }
        }

        return 0;
    }

    // ---------------------------------------------------------------- inspect
    public static int Inspect(string[] argv)
    {
        var args = CliArgs.Parse(argv, new[] { "--user" }, CommonFlags);
        if (RequestedHelp(args, "inspect")) return 0;
        if (args.Positionals.Count != 1) throw new CliUsageException("inspect 需要且只需要一个 <应用> 选择器");
        var json = args.Has("--json");

        var user = ResolveUser(args.Get("--user"));
        var app = ResolveApps(user, args.Positionals)[0];
        var package = ReadPackage(app);
        var summary = ReadElementSummary(app, package);

        var data = new Dictionary<string, object?>
        {
            ["ok"] = true,
            ["user"] = UserMap(user),
            ["app"] = AppMap(app, summary),
            ["elements"] = summary,
            ["dependencies"] = new Dictionary<string, object?>
            {
                ["internal"] = ReadStringArray(package["internaldependencies"]),
                ["external"] = ReadStringArray(package["external_dependencies"]),
                ["internalAuto"] = ReadStringArray(package["internalautodependencies"]),
                ["ipaas"] = ReadStringArray(package["ipaasDependencies"])
            },
            ["package"] = new Dictionary<string, object?>
            {
                ["name"] = package["name"]?.ToString(),
                ["uuid"] = package["uuid"]?.ToString(),
                ["version"] = package["version"]?.ToString(),
                ["packageVersion"] = package["package_version"]?.ToString(),
                ["robotType"] = package["robot_type"]?.ToString(),
                ["activityCode"] = package["activity_code"]?.ToString(),
                ["packageCode"] = package["package_code"]?.ToString(),
                ["startup"] = package["startup"]?.ToString()
            }
        };

        if (json)
        {
            CliJson.Write(data);
        }
        else
        {
            Console.WriteLine($"应用: {app.Name}");
            Console.WriteLine($"  UUID: {app.Uuid}");
            Console.WriteLine($"  类型: {app.RobotType} | 流程: {app.FlowCount} | 大小: {app.SizeStr} | 修改: {app.MtimeStr}");
            Console.WriteLine($"  robotDir: {app.RobotDir}");
            Console.WriteLine($"  appDir: {app.AppDir}");
            Console.WriteLine($"  元素库目录: {summary.SelectorsDir ?? "(未发现 xbot_selectors)"}");
            Console.WriteLine($"  磁盘元素组 ({summary.DiskGroups.Count}): {string.Join(", ", summary.DiskGroups)}");
            Console.WriteLine($"  清单声明 ({summary.DeclaredCodes.Count}): {string.Join(", ", summary.DeclaredCodes)}");
            Console.WriteLine($"  迁移将登记 ({summary.EffectiveCodes.Count}): {string.Join(", ", summary.EffectiveCodes)}");
            Console.WriteLine($"  xbot_selectors 文件数: {summary.FileCount}");
            Console.WriteLine($"  内部指令集依赖: {string.Join(", ", ReadStringArray(package["internaldependencies"]))}");
            Console.WriteLine($"  外部依赖: {string.Join(", ", ReadStringArray(package["external_dependencies"]))}");
        }

        return 0;
    }

    // ----------------------------------------------------------------- export
    public static int Export(string[] argv)
    {
        var args = CliArgs.Parse(argv, new[] { "--user", "--out" }, CommonFlags.Concat(new[] { "--encrypt" }).ToArray());
        if (RequestedHelp(args, "export")) return 0;
        if (args.Positionals.Count == 0) throw new CliUsageException("export 至少需要一个 <应用> 选择器");
        var outOption = args.Get("--out") ?? throw new CliUsageException("export 需要 --out <输出目录>");
        var json = args.Has("--json");
        var logger = new CliLogger(json);
        var encrypt = args.Has("--encrypt");

        var user = ResolveUser(args.Get("--user"));
        var apps = ResolveApps(user, args.Positionals);
        var outputDir = Path.GetFullPath(outOption);
        Directory.CreateDirectory(outputDir);

        var results = new List<Dictionary<string, object?>>();
        var success = 0;
        var failed = 0;
        var invalidChars = Path.GetInvalidFileNameChars();

        foreach (var app in apps)
        {
            var logs = new List<string>();
            string? tempDir = null;
            var item = new Dictionary<string, object?>
            {
                ["uuid"] = app.Uuid,
                ["name"] = app.Name,
                ["success"] = false,
                ["outputPath"] = null,
                ["md5"] = null,
                ["sizeBytes"] = null,
                ["elementGroups"] = null,
                ["elementCodes"] = null,
                ["message"] = "",
                ["logs"] = logs
            };

            try
            {
                logger.Info($"[INFO] 正在打包: {app.Name} ({app.Uuid})...");
                var (zipPath, md5, pkgData, _) = Packager.BuildAppPackage(
                    robotDir: app.RobotDir,
                    encryptPython: encrypt,
                    logCallback: message =>
                    {
                        logs.Add(message);
                        logger.Info($"[{app.Name}] {message}");
                    });
                tempDir = Path.GetDirectoryName(zipPath);

                var cleanName = new string(app.Name.Where(c => !invalidChars.Contains(c)).ToArray()).Trim();
                if (string.IsNullOrEmpty(cleanName)) cleanName = "xbot_app";
                var shortUuid = app.Uuid.Length >= 8 ? app.Uuid[..8] : app.Uuid;
                var outPath = Path.Combine(outputDir, $"{cleanName}_{shortUuid}.zip");
                File.Move(zipPath, outPath, true);

                logger.Info($"[SUCCESS] 成功导出: {Path.GetFileName(outPath)} (MD5: {md5})");
                item["success"] = true;
                item["outputPath"] = outPath;
                item["md5"] = md5;
                item["sizeBytes"] = new FileInfo(outPath).Length;
                item["elementGroups"] = (pkgData["selectordependencies"] as JsonArray)?.Count ?? 0;
                item["elementCodes"] = ReadStringArray(pkgData["selectordependencies"]);
                item["message"] = "导出成功";
                success++;
            }
            catch (Exception ex)
            {
                item["message"] = ex.Message;
                logger.Error($"[ERROR] 导出 [{app.Name}] 失败: {ex.Message}");
                failed++;
            }
            finally
            {
                try
                {
                    if (!string.IsNullOrEmpty(tempDir) && Directory.Exists(tempDir)) Directory.Delete(tempDir, true);
                }
                catch
                {
                    // 临时目录清理失败不影响导出结果
                }
            }

            results.Add(item);
        }

        var data = new Dictionary<string, object?>
        {
            ["ok"] = failed == 0,
            ["user"] = UserMap(user),
            ["outputDir"] = outputDir,
            ["count"] = apps.Count,
            ["successCount"] = success,
            ["failedCount"] = failed,
            ["encryptPython"] = encrypt,
            ["results"] = results
        };

        if (json)
        {
            CliJson.Write(data);
        }
        else
        {
            Console.WriteLine($"导出完成：共 {apps.Count} 个，成功 {success} 个，失败 {failed} 个。输出目录: {outputDir}");
            foreach (var item in results)
            {
                Console.WriteLine($"- [{(Equals(item["success"], true) ? "OK" : "FAIL")}] {item["name"]}: {item["outputPath"] ?? item["message"]}");
            }
        }

        return failed == 0 ? 0 : 1;
    }

    // ---------------------------------------------------------------- migrate
    public static async Task<int> MigrateAsync(string[] argv)
    {
        var args = CliArgs.Parse(
            argv,
            new[] { "--user", "--target-user", "--contact", "--password-env", "--name" },
            CommonFlags.Concat(new[] { "--suffix", "--encrypt", "--no-publish", "--dry-run", "--yes", "--password-stdin" }).ToArray());
        if (RequestedHelp(args, "migrate")) return 0;
        if (args.Positionals.Count == 0) throw new CliUsageException("migrate 至少需要一个 <应用> 选择器");

        var json = args.Has("--json");
        var logger = new CliLogger(json);
        var dryRun = args.Has("--dry-run");
        var confirm = args.Has("--yes");
        if (dryRun && confirm) throw new CliUsageException("--dry-run 与 --yes 不能同时使用");
        if (!dryRun && !confirm)
        {
            throw new CliUsageException("实际迁移会写入接收方账号：请先用 --dry-run 预览打包，确认后加 --yes 执行");
        }

        var user = ResolveUser(args.Get("--user"));
        var apps = ResolveApps(user, args.Positionals);
        var explicitName = args.Get("--name");
        if (apps.Count > 1 && explicitName != null) throw new CliUsageException("--name 只能用于单个应用；多应用请用 --suffix 或保持原名");

        var encrypt = args.Has("--encrypt");
        var autoPublish = !args.Has("--no-publish");
        var addSuffix = args.Has("--suffix");
        var stamp = DateTime.Now;
        var migratedNames = apps.Select(app =>
        {
            var baseName = explicitName ?? app.Name;
            return addSuffix ? $"{baseName}_云迁_接收于{stamp:yyyy年MM月dd日 HH时mm分ss秒}" : baseName;
        }).ToList();

        var targetLogin = args.Get("--target-user")?.Trim();
        string? password = null;

        if (!dryRun)
        {
            var contactName = args.Get("--contact");
            if (!string.IsNullOrWhiteSpace(contactName))
            {
                ContactItem? contact;
                try
                {
                    contact = new ContactsDb().GetByUsername(contactName);
                }
                catch (Exception ex)
                {
                    throw new CliOperationException($"读取已保存联系人失败: {ex.Message}");
                }

                if (contact is null) throw new CliOperationException($"未找到已保存联系人: {contactName}");
                targetLogin ??= contact.Username;
                password = contact.Password;
            }

            if (args.Has("--password-stdin"))
            {
                password = await Console.In.ReadLineAsync();
            }

            if (string.IsNullOrEmpty(password))
            {
                var envName = args.GetOrDefault("--password-env", "XBOT_TARGET_PASSWORD");
                password = Environment.GetEnvironmentVariable(envName);
            }

            if (string.IsNullOrWhiteSpace(targetLogin)) throw new CliUsageException("缺少 --target-user <接收方登录账号>");
            if (string.IsNullOrEmpty(password))
            {
                throw new CliUsageException("缺少接收方密码：请设置环境变量 XBOT_TARGET_PASSWORD，或使用 --password-env / --password-stdin / --contact");
            }
        }

        var mode = dryRun ? "dry-run" : "live";
        var results = new List<Dictionary<string, object?>>();
        var success = 0;
        var failed = 0;
        string? token = null;

        if (!dryRun)
        {
            var (loginOk, loginMsg, tokenRes) = await AuthService.LoginShadowBotAsync(targetLogin!, password!);
            if (!loginOk || tokenRes is null)
            {
                var loginFailure = new Dictionary<string, object?>
                {
                    ["ok"] = false,
                    ["mode"] = mode,
                    ["stage"] = "login",
                    ["error"] = loginMsg,
                    ["sourceUser"] = UserMap(user),
                    ["targetUser"] = targetLogin,
                    ["results"] = results
                };
                if (json) CliJson.Write(loginFailure);
                else Console.Error.WriteLine($"错误: 接收方账号登录失败: {loginMsg}");
                return 1;
            }

            token = tokenRes.Value.TryGetProperty("access_token", out var tp) ? tp.GetString() : null;
            if (string.IsNullOrWhiteSpace(token))
            {
                throw new CliOperationException("登录响应中未包含 access_token");
            }

            var targetUuid = tokenRes.Value.TryGetProperty("userUuid", out var up) ? up.GetString() : "未知";
            logger.Info($"[INFO] 接收方账号登录成功 (UserUUID: {targetUuid})");
        }

        var deployer = dryRun ? null : new ShadowBotDeployer();

        for (var i = 0; i < apps.Count; i++)
        {
            var app = apps[i];
            var migratedName = migratedNames[i];
            var logs = new List<string>();
            var summary = ReadElementSummary(app, ReadPackage(app));
            var item = new Dictionary<string, object?>
            {
                ["uuid"] = app.Uuid,
                ["sourceName"] = app.Name,
                ["migratedName"] = migratedName,
                ["success"] = false,
                ["message"] = "",
                ["elementGroups"] = summary.DiskGroups.Count,
                ["elementFiles"] = summary.FileCount,
                ["logs"] = logs
            };

            logger.Info($"--- [{i + 1}/{apps.Count}] {app.Name} -> {migratedName} ---");
            Action<string> onLog = message =>
            {
                logs.Add(message);
                logger.Info(message);
            };

            if (dryRun)
            {
                string? tempDir = null;
                try
                {
                    var (zipPath, md5, pkgData, _) = Packager.BuildAppPackage(
                        robotDir: app.RobotDir,
                        newAppName: migratedName,
                        newUuid: Guid.NewGuid().ToString(),
                        encryptPython: encrypt,
                        logCallback: onLog);
                    tempDir = Path.GetDirectoryName(zipPath);
                    var codes = ReadStringArray(pkgData["selectordependencies"]);
                    item["success"] = true;
                    item["message"] = "dry-run 打包成功（未登录、未上传）";
                    item["packageMd5"] = md5;
                    item["packageSizeBytes"] = new FileInfo(zipPath).Length;
                    item["elementCodes"] = codes;
                    success++;
                }
                catch (Exception ex)
                {
                    item["message"] = "dry-run 打包失败: " + ex.Message;
                    failed++;
                }
                finally
                {
                    try
                    {
                        if (!string.IsNullOrEmpty(tempDir) && Directory.Exists(tempDir)) Directory.Delete(tempDir, true);
                    }
                    catch
                    {
                        // ignore cleanup failure
                    }
                }
            }
            else
            {
                try
                {
                    var (ok, message) = await deployer!.DeploySingleAppAsync(
                        targetToken: token!,
                        robotDir: app.RobotDir,
                        newAppName: migratedName,
                        encryptPython: encrypt,
                        autoPublish: autoPublish,
                        logCallback: onLog);
                    item["success"] = ok;
                    item["message"] = message;
                    if (ok) success++;
                    else failed++;
                }
                catch (Exception ex)
                {
                    item["message"] = "迁移异常: " + ex.Message;
                    failed++;
                }
            }

            results.Add(item);
        }

        var data = new Dictionary<string, object?>
        {
            ["ok"] = failed == 0,
            ["mode"] = mode,
            ["sourceUser"] = UserMap(user),
            ["targetUser"] = targetLogin,
            ["appCount"] = apps.Count,
            ["successCount"] = success,
            ["failedCount"] = failed,
            ["encryptPython"] = encrypt,
            ["autoPublish"] = autoPublish,
            ["suffix"] = addSuffix,
            ["results"] = results
        };

        if (json)
        {
            CliJson.Write(data);
        }
        else
        {
            Console.WriteLine($"{(dryRun ? "迁移演练(dry-run)" : "迁移完成")}：共 {apps.Count} 个，成功 {success} 个，失败 {failed} 个。");
            foreach (var item in results)
            {
                Console.WriteLine($"- [{(Equals(item["success"], true) ? "OK" : "FAIL")}] {item["sourceName"]} -> {item["migratedName"]}: {item["message"]}");
            }
        }

        return failed == 0 ? 0 : 1;
    }

    // ---------------------------------------------------------------- publish
    public static int Publish(string[] argv)
    {
        var args = CliArgs.Parse(argv, new[] { "--user", "--log" }, CommonFlags.Concat(new[] { "--dry-run", "--yes" }).ToArray());
        if (RequestedHelp(args, "publish")) return 0;
        if (args.Positionals.Count == 0) throw new CliUsageException("publish 至少需要一个 <应用> 选择器");

        var json = args.Has("--json");
        var dryRun = args.Has("--dry-run");
        var confirm = args.Has("--yes");
        if (dryRun && confirm) throw new CliUsageException("--dry-run 与 --yes 不能同时使用");
        if (!dryRun && !confirm)
        {
            throw new CliUsageException("发版会更新当前账号的云端版本：请先用 --dry-run 预览，确认后加 --yes 执行");
        }

        var user = ResolveUser(args.Get("--user"));
        var apps = ResolveApps(user, args.Positionals);
        var updateLog = args.Get("--log")?.Trim();
        if (string.IsNullOrWhiteSpace(updateLog)) updateLog = "版本更新";

        var results = new List<Dictionary<string, object?>>();
        var success = 0;
        var failed = 0;

        foreach (var app in apps)
        {
            var item = new Dictionary<string, object?>
            {
                ["uuid"] = app.Uuid,
                ["name"] = app.Name,
                ["success"] = false,
                ["message"] = ""
            };

            if (dryRun)
            {
                item["success"] = true;
                item["message"] = "dry-run：未调用影刀本地网关";
                success++;
            }
            else
            {
                var (ok, message) = Scanner.PublishAppGateway(app.Uuid, updateLog);
                item["success"] = ok;
                item["message"] = message;
                if (ok) success++;
                else failed++;
            }

            results.Add(item);
        }

        var data = new Dictionary<string, object?>
        {
            ["ok"] = failed == 0,
            ["mode"] = dryRun ? "dry-run" : "live",
            ["user"] = UserMap(user),
            ["updateLog"] = updateLog,
            ["count"] = apps.Count,
            ["successCount"] = success,
            ["failedCount"] = failed,
            ["results"] = results
        };

        if (json)
        {
            CliJson.Write(data);
        }
        else
        {
            Console.WriteLine($"{(dryRun ? "发版演练(dry-run)" : "发版完成")}：共 {apps.Count} 个，成功 {success} 个，失败 {failed} 个。");
            foreach (var item in results)
            {
                Console.WriteLine($"- [{(Equals(item["success"], true) ? "OK" : "FAIL")}] {item["name"]} ({item["uuid"]}): {item["message"]}");
            }
        }

        return failed == 0 ? 0 : 1;
    }

    // ---------------------------------------------------------------- helpers
    private static bool RequestedHelp(CliArgs args, string command)
    {
        if (!args.Has("--help")) return false;
        CliHelp.Print(command);
        return true;
    }

    private static void EnsureNoPositionals(CliArgs args)
    {
        if (args.Positionals.Count > 0) throw new CliUsageException($"该命令不接受位置参数: {string.Join(" ", args.Positionals)}");
    }

    private static bool Eq(string? a, string? b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

    private static Dictionary<string, object?> UserMap(ShadowBotUser user) => new()
    {
        ["userId"] = user.UserId,
        ["displayName"] = user.DisplayName,
        ["userDir"] = user.UserDir,
        ["appCount"] = user.AppCount
    };

    private static ShadowBotUser ResolveUser(string? selector)
    {
        var users = Scanner.GetShadowBotUsers();
        if (users.Count == 0)
        {
            throw new CliOperationException("未检测到任何影刀用户 Profile；请确认本机已安装影刀并登录过。");
        }

        if (string.IsNullOrWhiteSpace(selector))
        {
            if (users.Count == 1) return users[0];
            throw new CliUsageException("检测到多个影刀用户，请先运行 `xbot-deployer users` 并用 --user 指定（可用 userId）：" +
                                        string.Join(", ", users.Select(u => u.UserId)));
        }

        var s = selector.Trim();
        var matches = users.Where(u =>
            Eq(u.UserId, s) || Eq(Path.GetFileName(u.UserDir), s) || Eq(u.UserDir, s) || Eq(u.DisplayName, s)).ToList();

        if (matches.Count == 0)
        {
            matches = users.Where(u =>
                u.DisplayName.Contains(s, StringComparison.OrdinalIgnoreCase) ||
                u.UserId.Contains(s, StringComparison.OrdinalIgnoreCase)).ToList();
        }

        if (matches.Count == 1) return matches[0];
        if (matches.Count == 0)
        {
            throw new CliOperationException($"未找到影刀用户: {selector}。可用 userId: " + string.Join(", ", users.Select(u => u.UserId)));
        }

        throw new CliUsageException($"--user '{selector}' 匹配多个用户，请改用 userId 精确指定: " +
                                    string.Join(", ", matches.Select(u => $"{u.UserId}({u.DisplayName})")));
    }

    private static List<ShadowBotApp> ResolveApps(ShadowBotUser user, List<string> selectors)
    {
        if (selectors.Count == 0) throw new CliUsageException("至少需要一个 <应用> 选择器");
        var apps = Scanner.ScanLocalApps(user.UserDir);
        if (apps.Count == 0) throw new CliOperationException($"用户 {user.DisplayName} ({user.UserId}) 没有本地应用。");

        var result = new List<ShadowBotApp>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var selector in selectors)
        {
            var app = ResolveApp(apps, selector);
            if (seen.Add(app.Uuid)) result.Add(app);
        }

        return result;
    }

    private static ShadowBotApp ResolveApp(List<ShadowBotApp> apps, string selector)
    {
        var s = selector.Trim();
        if (string.IsNullOrEmpty(s)) throw new CliUsageException("应用选择器不能为空");

        var exact = apps.Where(a => Eq(a.Uuid, s) || Eq(a.Name, s)).ToList();
        if (exact.Count == 1) return exact[0];
        if (exact.Count > 1)
        {
            throw new CliUsageException($"应用选择器 '{selector}' 匹配多个同名应用，请改用 UUID: " +
                                        string.Join(", ", exact.Select(a => $"{a.Uuid}({a.Name})")));
        }

        var partial = apps.Where(a =>
            a.Uuid.StartsWith(s, StringComparison.OrdinalIgnoreCase) ||
            a.Name.Contains(s, StringComparison.OrdinalIgnoreCase)).ToList();
        if (partial.Count == 1) return partial[0];
        if (partial.Count == 0)
        {
            throw new CliOperationException($"未找到应用: {selector}");
        }

        throw new CliUsageException($"应用选择器 '{selector}' 匹配多个应用，请改用 UUID: " +
                                    string.Join(", ", partial.Select(a => $"{a.Uuid}({a.Name})")));
    }

    private static JsonObject ReadPackage(ShadowBotApp app)
    {
        try
        {
            var pkgFile = Path.Combine(app.RobotDir, "package.json");
            if (!File.Exists(pkgFile)) return new JsonObject();
            return JsonNode.Parse(File.ReadAllText(pkgFile)) as JsonObject ?? new JsonObject();
        }
        catch
        {
            return new JsonObject();
        }
    }

    private static List<string> ReadStringArray(JsonNode? node)
    {
        var result = new List<string>();
        if (node is not JsonArray array) return result;
        foreach (var item in array)
        {
            if (item is JsonValue value && value.TryGetValue<string>(out var text) && !string.IsNullOrWhiteSpace(text))
            {
                result.Add(text);
            }
        }

        return result;
    }

    private static ElementSummary ReadElementSummary(ShadowBotApp app, JsonObject package)
    {
        var selectorsDir = ElementMigration.ResolveSelectorsDir(app.RobotDir);
        var diskGroups = new List<string>();
        var fileCount = 0;
        if (!string.IsNullOrEmpty(selectorsDir) && Directory.Exists(selectorsDir))
        {
            try
            {
                diskGroups = Directory.GetDirectories(selectorsDir)
                    .Select(Path.GetFileName)
                    .Where(name => !string.IsNullOrEmpty(name) && name.StartsWith("element_", StringComparison.OrdinalIgnoreCase))
                    .Select(name => name!)
                    .OrderBy(name => name, StringComparer.Ordinal)
                    .ToList();
            }
            catch
            {
                // 统计失败时保留空列表，不影响应用选择
            }

            try
            {
                fileCount = Directory.EnumerateFiles(selectorsDir, "*", SearchOption.AllDirectories).Count();
            }
            catch
            {
                // ignore count failure
            }
        }

        var declared = ReadStringArray(package["selectordependencies"]);
        var effective = ElementMigration.CollectCodes(selectorsDir, package).ToList();
        return new ElementSummary(selectorsDir, diskGroups, declared, effective, fileCount);
    }

    private static Dictionary<string, object?> AppMap(ShadowBotApp app, ElementSummary summary) => new()
    {
        ["uuid"] = app.Uuid,
        ["name"] = app.Name,
        ["version"] = app.Version,
        ["robotType"] = app.RobotType,
        ["activityCode"] = app.ActivityCode,
        ["packageCode"] = app.PackageCode,
        ["flowCount"] = app.FlowCount,
        ["sizeBytes"] = app.SizeBytes,
        ["sizeStr"] = app.SizeStr,
        ["mtime"] = app.Mtime.ToString("o"),
        ["mtimeStr"] = app.MtimeStr,
        ["robotDir"] = app.RobotDir,
        ["appDir"] = app.AppDir,
        ["elementGroups"] = summary.DiskGroups.Count,
        ["elementFiles"] = summary.FileCount
    };
}
