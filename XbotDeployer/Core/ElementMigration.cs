using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json.Nodes;

namespace XbotDeployer.Core;

/// <summary>
/// 元素库（xbot_selectors）随迁移走。
/// 移植自 fork v1.1.4（c9dcc84）在 Python 版上实测通过的修复：
/// 1) 打包时把应用根目录的 xbot_selectors/ 写入 package.bot 根；
/// 2) package.json.selectordependencies = 磁盘 element_* 目录 ∪ 原声明；
/// 3) 云端注册时登记 elementLibraryCodes，并把 elementLibraryStatus 设为 1。
///
/// 回退开关（保持与 fork v1.1.4 一致的环境变量名）：
///   XBOT_INCLUDE_ELEMENTS=0   关闭元素库打包与登记（默认 1）
///   XBOT_ELEMENT_STATUS=0|1   覆盖注册时的 elementLibraryStatus（默认：开启时 1、关闭时 0）
/// 原 Python 版的 XBOT_ELEMENTS_LAYOUT=wrap 属未验证实验项，未移植；本 fork 只使用实测有效的 root 布局。
/// </summary>
public static class ElementMigration
{
    public const string SelectorsDirName = "xbot_selectors";
    public const string StandardRobotDirName = "xbot_robot";

    /// <summary>是否启用元素库随迁移走；仅当 XBOT_INCLUDE_ELEMENTS 明确为 0 时关闭。</summary>
    public static bool IncludeElements()
    {
        var raw = Environment.GetEnvironmentVariable("XBOT_INCLUDE_ELEMENTS")?.Trim();
        return !string.Equals(raw, "0", StringComparison.Ordinal);
    }

    /// <summary>
    /// 注册 payload 中的 elementLibraryStatus。可用 XBOT_ELEMENT_STATUS 显式覆盖；
    /// 未设置时，开启元素迁移取 1（v1.1.4 实测值），关闭时取 0（与上游一致）。
    /// </summary>
    public static int GetElementLibraryStatus(bool includeElements)
    {
        var raw = Environment.GetEnvironmentVariable("XBOT_ELEMENT_STATUS")?.Trim();
        if (!string.IsNullOrEmpty(raw) && int.TryParse(raw, out var status))
        {
            return status;
        }

        return includeElements ? 1 : 0;
    }

    /// <summary>
    /// 定位应用的 xbot_selectors 目录。标准布局是 xbot_robot 的同级目录；
    /// 兼容 robotDir 本身就是应用根目录、或 xbot_selectors 嵌在 xbot_robot 内的变体。
    /// 两者同时存在时以 xbot_robot 同级目录为准（与 v1.1.4 的查找顺序一致）。
    /// </summary>
    public static string? ResolveSelectorsDir(string robotDir)
    {
        var fullRobotDir = Path.GetFullPath(robotDir)
            .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        var robotDirName = Path.GetFileName(fullRobotDir);

        if (string.Equals(robotDirName, StandardRobotDirName, StringComparison.OrdinalIgnoreCase))
        {
            var parent = Directory.GetParent(fullRobotDir)?.FullName;
            if (!string.IsNullOrEmpty(parent))
            {
                var sibling = Path.Combine(parent, SelectorsDirName);
                if (Directory.Exists(sibling)) return sibling;
            }
        }

        var nested = Path.Combine(fullRobotDir, SelectorsDirName);
        return Directory.Exists(nested) ? nested : null;
    }

    /// <summary>
    /// 元素组 code 集合 = 磁盘上的 element_* 目录 ∪ package.json 的 selectordependencies（仅 element_* 项）。
    /// 使用 Ordinal 排序，保持与 Python sorted(set(...)) 的确定性顺序一致。
    /// </summary>
    public static SortedSet<string> CollectCodes(string? selectorsDir, JsonObject pkgData)
    {
        var codes = new SortedSet<string>(StringComparer.Ordinal);

        if (!string.IsNullOrEmpty(selectorsDir) && Directory.Exists(selectorsDir))
        {
            foreach (var dir in Directory.GetDirectories(selectorsDir))
            {
                var name = Path.GetFileName(dir);
                if (name.StartsWith("element_", StringComparison.OrdinalIgnoreCase))
                {
                    codes.Add(name);
                }
            }
        }

        foreach (var item in ReadStringArray(pkgData["selectordependencies"]))
        {
            if (item.StartsWith("element_", StringComparison.OrdinalIgnoreCase))
            {
                codes.Add(item);
            }
        }

        return codes;
    }

    /// <summary>
    /// 生成注册 payload 中的 elementLibraryCodes。
    /// 开启元素迁移时使用 package.json 中回填后的 selectordependencies（排序去重）；
    /// 关闭时返回空数组，避免向云端登记未随包上传的元素库。
    /// </summary>
    public static JsonArray BuildElementCodesForPayload(JsonObject pkgData, bool includeElements)
    {
        var result = new JsonArray();
        if (!includeElements) return result;

        var codes = new SortedSet<string>(StringComparer.Ordinal);
        foreach (var item in ReadStringArray(pkgData["selectordependencies"]))
        {
            codes.Add(item);
        }

        foreach (var code in codes)
        {
            result.Add(code);
        }

        return result;
    }

    private static IEnumerable<string> ReadStringArray(JsonNode? node)
    {
        if (node is not JsonArray array) yield break;

        foreach (var item in array)
        {
            if (item is JsonValue value && value.TryGetValue<string>(out var text))
            {
                var trimmed = text.Trim();
                if (!string.IsNullOrEmpty(trimmed)) yield return trimmed;
            }
        }
    }
}
