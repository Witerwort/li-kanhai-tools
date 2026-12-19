using System;
using System.Collections.Generic;

namespace AcceptanceDrills;

internal static class VersionDrill
{
    internal static (bool Available, string? Adapter, string Reason) Resolve(
        string version, IReadOnlyDictionary<string, string> adapters)
    {
        // 调用方的字典可能忽略大小写，必须按登记原文比较。
        foreach (var (registeredVersion, adapter) in adapters)
        {
            if (string.Equals(version, registeredVersion, StringComparison.Ordinal))
                return (true, adapter, string.Empty);
        }

        return (false, null, "未知版本，未找到匹配的适配器。");
    }
}
