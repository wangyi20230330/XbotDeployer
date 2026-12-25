using System;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Threading.Tasks;

namespace XbotDeployer.Cli;

internal static class Program
{
    private static async Task<int> Main(string[] args)
    {
        Console.OutputEncoding = new UTF8Encoding(false);
        try
        {
            Console.InputEncoding = new UTF8Encoding(false);
        }
        catch
        {
            // stdin may be redirected; encoding is optional.
        }

        if (args.Length == 0 || args[0] is "--help" or "-h" or "help")
        {
            if (args.Length > 1 && args[0] == "help") CliHelp.Print(args[1]);
            else CliHelp.Print(null);
            return 0;
        }

        if (args[0] is "--version" or "-v" or "version")
        {
            Console.WriteLine(CliInfo.Version);
            return 0;
        }

        var command = args[0].ToLowerInvariant();
        var rest = args.Skip(1).ToArray();

        try
        {
            return command switch
            {
                "doctor" => await CliCommands.DoctorAsync(rest),
                "users" => CliCommands.Users(rest),
                "apps" => CliCommands.Apps(rest),
                "inspect" => CliCommands.Inspect(rest),
                "export" => CliCommands.Export(rest),
                "migrate" => await CliCommands.MigrateAsync(rest),
                "publish" => CliCommands.Publish(rest),
                _ => throw new CliUsageException($"未知命令: {args[0]}")
            };
        }
        catch (CliUsageException ex)
        {
            WriteFailure(args, ex.Message, 2, usageHint: true);
            return 2;
        }
        catch (CliOperationException ex)
        {
            WriteFailure(args, ex.Message, 1, usageHint: false);
            return 1;
        }
        catch (Exception ex)
        {
            WriteFailure(args, ex.Message, 1, usageHint: false);
            return 1;
        }
    }

    private static void WriteFailure(string[] args, string message, int exitCode, bool usageHint)
    {
        if (args.Contains("--json", StringComparer.Ordinal))
        {
            CliJson.Write(new { ok = false, error = message, exitCode });
        }
        else
        {
            Console.Error.WriteLine($"错误: {message}");
            if (usageHint) Console.Error.WriteLine("运行 `xbot-deployer --help` 查看用法。");
        }
    }
}

internal static class CliInfo
{
    public static string Version
    {
        get
        {
            var assembly = typeof(CliInfo).Assembly;
            var info = assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
            if (!string.IsNullOrWhiteSpace(info)) return info.Split('+')[0];
            return assembly.GetName().Version?.ToString() ?? "unknown";
        }
    }
}

internal static class CliJson
{
    public static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    public static void Write(object value)
    {
        Console.Out.WriteLine(JsonSerializer.Serialize(value, Options));
    }
}

/// <summary>JSON 模式下过程日志写 stderr，保证 stdout 只有一份可解析的 JSON。</summary>
internal sealed class CliLogger
{
    private readonly bool _jsonMode;

    public CliLogger(bool jsonMode)
    {
        _jsonMode = jsonMode;
    }

    public void Info(string message)
    {
        if (_jsonMode) Console.Error.WriteLine(message);
        else Console.Out.WriteLine(message);
    }

    public void Error(string message)
    {
        Console.Error.WriteLine(message);
    }
}

internal static class CliHelp
{
    private const string MainText = """
        xbot-deployer — XbotDeployer 的 agent 可调用命令行工具
        版本: 2.2.1-elements.1（基于上游 v2.2.1 C# 版 + 元素库随迁移走修复）

        用法:
          xbot-deployer <命令> [参数] [--json]

        命令:
          doctor                          检查影刀安装目录、用户 Profile、端口 42500..42505 网关状态
          users                           列出本机影刀用户 Profile
          apps --user <用户> [--search 词] 列出某用户的本地应用（含元素组/元素文件数）
          inspect <应用> --user <用户>    查看应用、元素库、依赖与路径详情
          export <应用...> --out <目录> [--user <用户>] [--encrypt]
                                          导出标准 package.bot zip（只读本地应用，写 zip 到 --out）
          migrate <应用...> --user <来源用户> --target-user <接收账号>
                  [--contact <已保存联系人> | --password-env <变量名> | --password-stdin]
                  [--name <新名称>] [--suffix] [--encrypt] [--no-publish]
                  [--dry-run | --yes]
                                          跨账号迁移（打包 -> 上传 OSS -> 注册 -> 自动发版 -> 校验）
          publish <应用...> --user <用户> [--log <发版说明>] [--dry-run | --yes]
                                          通过本机影刀客户端网关发版（需影刀正在运行）

        通用选项:
          --json                           stdout 只输出机器可读 JSON；过程日志写 stderr
          --help, -h                      显示帮助（可加在命令后，如 `migrate --help`）
          --version                       显示版本

        应用选择器 <应用>:
          应用 UUID（推荐）、完整应用名、或唯一的名称/UUID 前缀。有歧义时会列出候选并要求更精确的选择。

        安全约定:
          * 实际 migrate / publish 必须显式加 --yes；先用 --dry-run 预览。
          * 接收方密码不要写在命令行参数里：用环境变量（默认 XBOT_TARGET_PASSWORD）、
            --password-env 指定变量、--password-stdin，或 --contact 复用 GUI 已保存联系人。
          * 删除（本地/云端）与联系人写操作未开放给 agent，请人工在 GUI 中操作。
          * 退出码: 0 成功；1 业务失败或部分失败（读 stdout JSON 的 ok/summary）；2 参数用法错误。

        更多说明见 agent-skill/xbot-deployer/SKILL.md 与 references/cli-reference.md。
        """;

    private const string MigrateText = """
        用法: xbot-deployer migrate <应用...> --user <来源用户> [选项]

        必填（实际迁移）:
          --target-user <账号>            接收方影刀登录账号
          --yes                           确认执行真实云端写操作
          密码三选一:
            --contact <用户名>            复用 %APPDATA%/XbotDeployer/contacts.db 中 GUI 保存的联系人
            --password-env <变量名>       从环境变量读取密码（默认变量 XBOT_TARGET_PASSWORD）
            --password-stdin              从 stdin 读取一行密码

        选项:
          --dry-run                       只做本地打包演练（含元素库/回填/加密），不上传、不登录；无需密码
          --name <新名称>                 仅单个应用可用；不指定则沿用原名或配合 --suffix
          --suffix                        新名称追加 `_云迁_接收于{时间}`（与 GUI 默认一致）
          --encrypt                       编译 Python 为 .pyc（默认关闭，与 GUI 默认一致）
          --no-publish                    迁移后不自动发版（GUI 默认自动发版）
          --json                          stdout 只输出最终 JSON

        流程: 来源用户/应用解析 -> (dry-run 到此为止) -> 登录接收方 -> 逐应用打包上传注册 ->
              默认自动发版 -> 校验接收方云端列表 -> 汇总。
        部分应用失败时继续处理其余应用，最终 ok=false 且退出码 1。
        """;

    private const string ExportText = """
        用法: xbot-deployer export <应用...> --out <目录> [--user <用户>] [--encrypt] [--json]

        调用与 GUI「导出 Zip」相同的 Packager.BuildAppPackage：标准 package.bot（含元素库随迁移走），
        输出文件名 `<清理后的应用名>_<UUID前8位>.zip`；同名文件会被覆盖。
        --out 不存在会自动创建。--encrypt 编译 Python 源码为 .pyc。只读取本地应用，不访问网络。
        """;

    private const string PublishText = """
        用法: xbot-deployer publish <应用...> --user <用户> [--log <发版说明>] [--dry-run | --yes] [--json]

        通过本机正在运行的影刀客户端 API 网关 (127.0.0.1:42500..42505) 发版，与 GUI「发版/发版选中」一致。
        实际发版必须显式 --yes；--dry-run 只输出将要发版的应用，不调用网关。
        网关不可用（影刀未启动）会逐应用返回失败原因，退出码 1。
        """;

    private const string AppsText = """
        用法: xbot-deployer apps --user <用户> [--search <关键词>] [--json]

        用户选择器可为 UserId、目录名、完整 UserDir 或显示名。仅存在一个 Profile 时 --user 可省略；
        存在多个时必须显式指定。--search 对应用名和 UUID 做不区分大小写的包含匹配。
        输出应用字段: uuid/name/version/robotType/activityCode/packageCode/flowCount/sizeBytes/sizeStr/
        mtimeStr/robotDir/appDir/elementGroups/elementFiles。
        """;

    private const string InspectText = """
        用法: xbot-deployer inspect <应用> --user <用户> [--json]

        返回应用元数据、目录、package.json 依赖声明，以及元素库解析结果:
        selectorsDir（实际选用的 xbot_selectors 目录）、diskGroups（磁盘 element_* 组）、
        declaredCodes（清单原声明）、effectiveCodes（磁盘 ∪ 声明的排序并集）、fileCount（元素文件总数）。
        """;

    private const string DoctorText = """
        用法: xbot-deployer doctor [--json]

        只读检查: 版本、影刀安装目录（Scanner.DetectShadowBotInstallDirs）、候选用户根目录、
        检测到的用户 Profile、本机影刀网关健康状态。不修改任何应用或云端数据。
        """;

    private const string UsersText = """
        用法: xbot-deployer users [--json]

        列出 Scanner.GetShadowBotUsers() 检测到的本机影刀用户 Profile，字段:
        userId/displayName/userDir/appCount。
        """;

    public static void Print(string? command)
    {
        switch (command?.ToLowerInvariant())
        {
            case null or "":
                Console.WriteLine(MainText);
                break;
            case "migrate":
                Console.WriteLine(MigrateText);
                break;
            case "export":
                Console.WriteLine(ExportText);
                break;
            case "publish":
                Console.WriteLine(PublishText);
                break;
            case "apps":
                Console.WriteLine(AppsText);
                break;
            case "inspect":
                Console.WriteLine(InspectText);
                break;
            case "doctor":
                Console.WriteLine(DoctorText);
                break;
            case "users":
                Console.WriteLine(UsersText);
                break;
            default:
                Console.Error.WriteLine($"未知命令: {command}");
                Console.WriteLine(MainText);
                break;
        }
    }
}
