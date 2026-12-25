using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json.Serialization;

namespace XbotDeployer.Core;

/// <summary>
/// 读取影刀 Account.xml 中由影刀客户端本地保存的密码（仅本机、仅内存、仅用于接收方 PasswordBox 自动填充）。
/// 通过已安装的 PowerShell 7 子进程调用 ShadowBot.Runtime.PasswordCrypto.Decode：
///   - 影子客户端该程序集带混淆模块初始化器，在 .NET 10 单文件进程中直接加载会失败或偶发崩溃，子进程隔离最稳；
///   - 密码密文经匿名 stdin 传入，明文经匿名 stdout 以 Base64 返回，不落盘、不写日志、不进入 CLI JSON；
///   - 机器没有 PowerShell 7 或影刀升级改变内部实现时，全部回退为手动输入密码，不影响其它功能。
/// </summary>
internal static class ShadowBotPasswordReader
{
    private static readonly string DecodeScript = string.Join("\n", new[]
    {
        "$ErrorActionPreference = 'Stop'",
        "try {",
        "  $asm = [System.Reflection.Assembly]::LoadFrom($env:XBOT_DECODE_RUNTIME)",
        "  $type = $asm.GetType('ShadowBot.Runtime.PasswordCrypto', $true)",
        "  $method = $type.GetMethods([System.Reflection.BindingFlags]'Public,NonPublic,Static') | Where-Object { $_.Name -eq 'Decode' -and $_.GetParameters().Count -eq 1 } | Select-Object -First 1",
        "  if ($null -eq $method) { exit 3 }",
        "  while ($true) {",
        "    $line = [Console]::In.ReadLine()",
        "    if ($null -eq $line) { break }",
        "    $line = $line.Trim()",
        "    if ($line.Length -eq 0) { [Console]::Out.WriteLine('FAIL'); continue }",
        "    try {",
        "      $plain = [string]$method.Invoke($null, @($line))",
        "      if (-not [string]::IsNullOrEmpty($plain) -and $plain -ne $line) {",
        "        [Console]::Out.WriteLine([Convert]::ToBase64String([Text.Encoding]::UTF8.GetBytes($plain)))",
        "      } else { [Console]::Out.WriteLine('FAIL') }",
        "    } catch { [Console]::Out.WriteLine('FAIL') }",
        "  }",
        "} catch { exit 1 }"
    });

    /// <summary>批量解码。返回与入参等长的数组；无法解码的位置为 null。绝不抛异常。</summary>
    public static string?[] TryDecodeMany(IReadOnlyList<string?> ciphers)
    {
        var result = new string?[ciphers.Count];
        var pending = new List<(int Index, string Cipher)>();
        for (var i = 0; i < ciphers.Count; i++)
        {
            if (!string.IsNullOrWhiteSpace(ciphers[i])) pending.Add((i, ciphers[i]!.Trim()));
        }

        if (pending.Count == 0) return result;

        try
        {
            var pwsh = FindPwsh7();
            var runtime = ShadowBotRuntimeLocator.FindRuntimeAssemblyPath();
            if (string.IsNullOrEmpty(pwsh) || string.IsNullOrEmpty(runtime)) return result;

            var psi = new ProcessStartInfo(pwsh)
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                StandardInputEncoding = new UTF8Encoding(false),
                StandardOutputEncoding = new UTF8Encoding(false),
                StandardErrorEncoding = new UTF8Encoding(false)
            };
            psi.ArgumentList.Add("-NoLogo");
            psi.ArgumentList.Add("-NoProfile");
            psi.ArgumentList.Add("-NonInteractive");
            psi.ArgumentList.Add("-EncodedCommand");
            psi.ArgumentList.Add(Convert.ToBase64String(Encoding.Unicode.GetBytes(DecodeScript)));
            psi.Environment["XBOT_DECODE_RUNTIME"] = runtime;

            using var process = Process.Start(psi);
            if (process is null) return result;

            // 先异步读取输出，避免子进程写满管道时与父进程互相等待。
            var outputTask = process.StandardOutput.ReadToEndAsync();
            var errorTask = process.StandardError.ReadToEndAsync();
            foreach (var item in pending)
            {
                process.StandardInput.WriteLine(item.Cipher);
            }
            process.StandardInput.Close();

            if (!process.WaitForExit(20000))
            {
                try { process.Kill(entireProcessTree: true); } catch { }
                return result;
            }

            var output = outputTask.GetAwaiter().GetResult();
            _ = errorTask.GetAwaiter().GetResult();
            var lines = output.Split(new[] { "\r\n", "\n", "\r" }, StringSplitOptions.RemoveEmptyEntries);
            for (var i = 0; i < pending.Count && i < lines.Length; i++)
            {
                var raw = lines[i].Trim();
                if (string.IsNullOrEmpty(raw) || raw == "FAIL") continue;
                try
                {
                    var plain = Encoding.UTF8.GetString(Convert.FromBase64String(raw));
                    if (!string.IsNullOrEmpty(plain) && !string.Equals(plain, pending[i].Cipher, StringComparison.Ordinal))
                    {
                        result[pending[i].Index] = plain;
                    }
                }
                catch
                {
                    // 单条输出损坏不影响其它账号
                }
            }
        }
        catch
        {
            // 读取失败自动回退为手动输入
        }

        return result;
    }

    /// <summary>查找 PowerShell 7+ 可执行文件（pwsh.exe）；找不到返回 null。</summary>
    internal static string? FindPwsh7()
    {
        try
        {
            var candidates = new List<string>();
            foreach (var env in new[]
                     {
                         Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                         Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
                         Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86)
                     })
            {
                if (!string.IsNullOrEmpty(env))
                {
                    candidates.Add(Path.Combine(env, "Programs", "PowerShell", "7", "pwsh.exe"));
                    candidates.Add(Path.Combine(env, "PowerShell", "7", "pwsh.exe"));
                }
            }

            var pathEnv = Environment.GetEnvironmentVariable("PATH") ?? "";
            foreach (var dir in pathEnv.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
            {
                try
                {
                    var candidate = Path.Combine(dir.Trim().Trim('"'), "pwsh.exe");
                    candidates.Add(candidate);
                }
                catch
                {
                    // 忽略 PATH 中非法目录
                }
            }

            foreach (var candidate in candidates)
            {
                try
                {
                    if (File.Exists(candidate)) return Path.GetFullPath(candidate);
                }
                catch
                {
                    // ignore invalid candidate
                }
            }
        }
        catch
        {
            // ignore probing failures
        }

        return null;
    }
}

/// <summary>只做文件定位：查找影刀客户端安装目录中的 ShadowBot.Runtime.dll（不加载它）。</summary>
internal static class ShadowBotRuntimeLocator
{
    public static string? FindRuntimeAssemblyPath()
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var dir in EnumerateCandidateDirs())
        {
            if (string.IsNullOrWhiteSpace(dir)) continue;
            try
            {
                var fullDir = Path.GetFullPath(dir);
                if (!seen.Add(fullDir)) continue;
                var candidate = Path.Combine(fullDir, "ShadowBot.Runtime.dll");
                if (File.Exists(candidate)) return candidate;
            }
            catch
            {
                // 忽略不可访问的候选目录
            }
        }
        return null;
    }

    private static IEnumerable<string> EnumerateCandidateDirs()
    {
        // 1. 正在运行的影刀客户端所在目录（最准确：实际版本目录）
        foreach (var processName in new[] { "ShadowBot.Shell", "ShadowBot" })
        {
            Process[] processes;
            try
            {
                processes = Process.GetProcessesByName(processName);
            }
            catch
            {
                continue;
            }

            foreach (var process in processes)
            {
                string? dir = null;
                try
                {
                    var exe = process.MainModule?.FileName;
                    if (!string.IsNullOrEmpty(exe)) dir = Path.GetDirectoryName(exe);
                }
                catch
                {
                    // 进程权限或已退出
                }
                finally
                {
                    process.Dispose();
                }
                if (!string.IsNullOrEmpty(dir)) yield return dir;
            }
        }

        // 2. Scanner 已探测的安装根（含 shadowbot-* 版本子目录）
        List<string> roots;
        try
        {
            roots = Scanner.DetectShadowBotInstallDirs();
        }
        catch
        {
            roots = new List<string>();
        }

        // 3. 常见真实安装根目录（含 D:\Program_Files\ShadowBot 这类下划线目录）
        try
        {
            foreach (var drive in DriveInfo.GetDrives().Where(d => d.IsReady))
            {
                roots.Add(Path.Combine(drive.Name, "Program_Files", "ShadowBot"));
                roots.Add(Path.Combine(drive.Name, "Program Files", "ShadowBot"));
                roots.Add(Path.Combine(drive.Name, "Program Files (x86)", "ShadowBot"));
                roots.Add(Path.Combine(drive.Name, "ShadowBot"));
            }
        }
        catch
        {
            // 忽略驱动器枚举失败
        }

        var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        roots.Add(Path.Combine(localAppData, "Programs", "ShadowBot"));
        roots.Add(Path.Combine(localAppData, "ShadowBot"));

        var seenRoots = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var root in roots)
        {
            if (string.IsNullOrWhiteSpace(root)) continue;
            string fullRoot;
            try
            {
                fullRoot = Path.GetFullPath(root);
            }
            catch
            {
                continue;
            }
            if (!seenRoots.Add(fullRoot) || !Directory.Exists(fullRoot)) continue;
            yield return fullRoot;

            string[] subDirs;
            try
            {
                subDirs = Directory.GetDirectories(fullRoot, "shadowbot-*");
            }
            catch
            {
                continue;
            }
            foreach (var subDir in subDirs.OrderByDescending(Path.GetFileName, StringComparer.OrdinalIgnoreCase))
            {
                yield return subDir;
            }
        }
    }
}

/// <summary>接收方账号下拉项：手动保存的联系人 或 本机影刀用户；只显示登录账号一行，密码仅填入掩码控件。</summary>
public sealed class ReceiverAccountOption
{
    /// <summary>下拉框显示的单行文本（联系人 Username 或本机影刀用户 LoginName）。</summary>
    public required string DisplayText { get; init; }
    public required string LoginName { get; init; }
    /// <summary>本机用户的 Account.xml UserName 登录别名，用于与已保存联系人去重匹配。</summary>
    public string? AccountUserName { get; init; }

    /// <summary>仅用于填入 PasswordBox；不序列化、不显示明文。</summary>
    [JsonIgnore]
    public string? Password { get; init; }

    public bool IsLocalUser { get; init; }

    public bool HasPassword => !string.IsNullOrEmpty(Password);
}

public static class ReceiverAccountDirectory
{
    /// <summary>
    /// 把 Scanner 检测到的本机影刀用户转成接收方账号候选项。
    /// 尽力读取影刀本地保存密码；读取失败不影响账号选择，只回退为手动输入密码。
    /// </summary>
    public static List<ReceiverAccountOption> BuildFromUsers(IEnumerable<ShadowBotUser> users)
    {
        var list = users.ToList();
        var decoded = ShadowBotPasswordReader.TryDecodeMany(list.Select(u => u.LocalPasswordCipher).ToList());

        var options = new List<ReceiverAccountOption>();
        for (var i = 0; i < list.Count; i++)
        {
            var user = list[i];
            var password = i < decoded.Length ? decoded[i] : null;
            options.Add(new ReceiverAccountOption
            {
                // 本机用户选项只显示登录账号一行（例如 15120344700），不再显示辅助说明 / 掩码状态行。
                DisplayText = user.LoginName,
                LoginName = user.LoginName,
                AccountUserName = user.AccountUserName,
                Password = password,
                IsLocalUser = true
            });
        }

        return options;
    }

    /// <summary>
    /// 合并下拉选项：手动保存的联系人排在前面（按最近使用时间 / 创建时间倒序），
    /// 本机影刀用户排在后面（保持 Scanner 的最近活跃顺序）。
    /// 同一账号只保留一条：联系人优先（使用其已保存密码与最后使用记录），
    /// 通过 LoginName 或 AccountUserName 匹配的本机用户条目会被去重，不再重复出现在下面。
    /// </summary>
    public static List<ReceiverAccountOption> MergeChoices(
        IEnumerable<ContactItem> savedContacts,
        IEnumerable<ReceiverAccountOption> localUserOptions)
    {
        var locals = localUserOptions.ToList();
        var consumedLocal = new bool[locals.Count];
        var choices = new List<ReceiverAccountOption>();
        var seenContactNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        var orderedContacts = savedContacts
            .OrderByDescending(GetLastUsedSortKey)
            .ThenByDescending(c => c.Id)
            .ToList();

        foreach (var contact in orderedContacts)
        {
            var username = contact.Username.Trim();
            if (username.Length == 0 || !seenContactNames.Add(username)) continue;

            ReceiverAccountOption? matchedLocal = null;
            for (var i = 0; i < locals.Count; i++)
            {
                if (!SameAccount(locals[i], username)) continue;
                consumedLocal[i] = true;
                matchedLocal ??= locals[i];
            }

            choices.Add(new ReceiverAccountOption
            {
                DisplayText = username,
                LoginName = username,
                AccountUserName = matchedLocal?.AccountUserName,
                Password = contact.Password,
                IsLocalUser = false
            });
        }

        var seenLocalAliases = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        for (var i = 0; i < locals.Count; i++)
        {
            if (consumedLocal[i]) continue;
            var local = locals[i];
            var isDuplicate = !seenLocalAliases.Add(local.LoginName);
            if (!string.IsNullOrWhiteSpace(local.AccountUserName) &&
                !string.Equals(local.AccountUserName, local.LoginName, StringComparison.OrdinalIgnoreCase) &&
                !seenLocalAliases.Add(local.AccountUserName!))
            {
                isDuplicate = true;
            }
            if (!isDuplicate) choices.Add(local);
        }

        return choices;
    }

    private static bool SameAccount(ReceiverAccountOption localOption, string savedUsername)
    {
        return string.Equals(localOption.LoginName, savedUsername, StringComparison.OrdinalIgnoreCase)
            || (!string.IsNullOrWhiteSpace(localOption.AccountUserName) &&
                string.Equals(localOption.AccountUserName, savedUsername, StringComparison.OrdinalIgnoreCase));
    }

    private static DateTime GetLastUsedSortKey(ContactItem contact)
    {
        var raw = string.IsNullOrWhiteSpace(contact.LastUsedAt) ? contact.CreatedAt : contact.LastUsedAt;
        if (DateTime.TryParse(
                raw,
                CultureInfo.InvariantCulture,
                DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal,
                out var parsed))
        {
            return parsed;
        }
        return DateTime.MinValue;
    }
}
