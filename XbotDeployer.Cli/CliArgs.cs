using System;
using System.Collections.Generic;

namespace XbotDeployer.Cli;

/// <summary>命令行用法错误（退出码 2）。</summary>
public sealed class CliUsageException : Exception
{
    public CliUsageException(string message) : base(message) { }
}

/// <summary>可预期的业务失败（退出码 1），不输出堆栈。</summary>
public sealed class CliOperationException : Exception
{
    public CliOperationException(string message) : base(message) { }
}

/// <summary>极简、无第三方依赖的 GNU 风格参数解析器：支持 --opt value、--opt=value 与布尔开关。</summary>
public sealed class CliArgs
{
    private readonly Dictionary<string, string> _values = new(StringComparer.Ordinal);
    private readonly HashSet<string> _flags = new(StringComparer.Ordinal);

    public List<string> Positionals { get; } = new();

    public static CliArgs Parse(string[] argv, string[] valueOptions, string[] flagOptions)
    {
        var valueSet = new HashSet<string>(valueOptions, StringComparer.Ordinal);
        var flagSet = new HashSet<string>(flagOptions, StringComparer.Ordinal);
        var result = new CliArgs();

        for (var i = 0; i < argv.Length; i++)
        {
            var token = argv[i];
            if (token == "--")
            {
                for (i++; i < argv.Length; i++) result.Positionals.Add(argv[i]);
                break;
            }

            if (token == "-h")
            {
                result._flags.Add("--help");
                continue;
            }

            if (token.StartsWith("--", StringComparison.Ordinal))
            {
                var eq = token.IndexOf('=');
                var name = eq > 0 ? token[..eq] : token;
                var inline = eq > 0 ? token[(eq + 1)..] : null;

                if (flagSet.Contains(name))
                {
                    if (inline != null) throw new CliUsageException($"选项 {name} 不接受值");
                    result._flags.Add(name);
                    continue;
                }

                if (!valueSet.Contains(name))
                {
                    throw new CliUsageException($"未知选项: {name}");
                }

                string value;
                if (inline != null)
                {
                    value = inline;
                }
                else
                {
                    if (i + 1 >= argv.Length) throw new CliUsageException($"选项 {name} 需要一个值");
                    value = argv[++i];
                }

                if (string.IsNullOrWhiteSpace(value)) throw new CliUsageException($"选项 {name} 的值不能为空");
                result._values[name] = value;
                continue;
            }

            result.Positionals.Add(token);
        }

        return result;
    }

    public bool Has(string flag) => _flags.Contains(flag);

    public string? Get(string option) => _values.TryGetValue(option, out var value) ? value : null;

    public string GetOrDefault(string option, string fallback) =>
        _values.TryGetValue(option, out var value) ? value : fallback;
}
