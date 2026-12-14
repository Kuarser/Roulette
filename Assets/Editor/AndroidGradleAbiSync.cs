using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;

/// <summary>
/// 把 Unity 新导出的 Gradle 工程中与 CPU 架构相关的块，同步进 Export/Build 里长期沿用的 Gradle 工程。
/// 只替换架构相关块，保留其中手工维护的 compileSdk/targetSdk/minSdk 与本地 AAR 依赖。
/// 背景：ExportProject 只覆盖 assets、Il2CppOutputProject、res 与 libs/jniLibs，build.gradle 一直沿用旧值，
/// 因此在 Player Settings 里切换 Target Architectures 后，打出来的 APK 仍然是旧 ABI（安装时报 NO_MATCHING_ABIS）。
/// 该类不依赖 UnityEditor，便于单独编译验证。
/// </summary>
internal static class AndroidGradleAbiSync
{
    /// <summary>与架构相关的 Gradle 块，名字需与 Unity 导出的模板一致。</summary>
    private static readonly string[] ArchitectureBlocks = { "ndk", "packagingOptions", "task BuildIl2CppTask" };

    /// <summary>同步 unityLibrary 与 launcher 两个 Gradle 文件，返回需要打印的日志。</summary>
    public static List<string> SyncFiles(
        string sourceUnityLibraryGradle,
        string targetUnityLibraryGradle,
        string sourceLauncherGradle,
        string targetLauncherGradle)
    {
        if (sourceUnityLibraryGradle == null) throw new ArgumentNullException(nameof(sourceUnityLibraryGradle));
        if (targetUnityLibraryGradle == null) throw new ArgumentNullException(nameof(targetUnityLibraryGradle));
        if (sourceLauncherGradle == null) throw new ArgumentNullException(nameof(sourceLauncherGradle));
        if (targetLauncherGradle == null) throw new ArgumentNullException(nameof(targetLauncherGradle));

        List<string> messages = new List<string>();
        SyncArchitectureBlocks(sourceUnityLibraryGradle, targetUnityLibraryGradle, messages);
        SyncArchitectureBlocks(sourceLauncherGradle, targetLauncherGradle, messages);
        return messages;
    }

    /// <summary>把 source 里的架构相关块搬到 target，然后校验两边的 ABI 声明一致。</summary>
    private static void SyncArchitectureBlocks(string sourcePath, string targetPath, List<string> messages)
    {
        RequireFile(sourcePath);
        RequireFile(targetPath);

        string sourceText = File.ReadAllText(sourcePath);
        string originalText = File.ReadAllText(targetPath);
        string updatedText = originalText;

        foreach (string header in ArchitectureBlocks)
        {
            bool inSource = TryFindBlock(sourceText, header, out int sourceStart, out int sourceEnd);
            // 每次替换后区间会变化，必须在最新文本上重新定位
            bool inTarget = TryFindBlock(updatedText, header, out int targetStart, out int targetEnd);

            if (!inSource && !inTarget)
                continue;
            if (inSource != inTarget)
                throw new InvalidOperationException($"Gradle架构块仅一侧存在，需手动对齐。块:{header} 文件:{targetPath}");

            string sourceBlock = sourceText.Substring(sourceStart, sourceEnd - sourceStart);
            string targetBlock = updatedText.Substring(targetStart, targetEnd - targetStart);
            if (sourceBlock == targetBlock)
                continue;

            updatedText = updatedText.Substring(0, targetStart) + sourceBlock + updatedText.Substring(targetEnd);
            messages.Add($"更新Gradle架构配置:{targetPath} 块:{header}");
        }

        if (updatedText != originalText)
            File.WriteAllText(targetPath, updatedText, new UTF8Encoding(false));

        ValidateAbiFilters(sourcePath, targetPath);
    }

    /// <summary>校验 target 的 abiFilters 与 Unity 导出一致，避免再次静默沿用旧 ABI。</summary>
    private static void ValidateAbiFilters(string sourcePath, string targetPath)
    {
        HashSet<string> expectedAbis = GetAbiFilters(File.ReadAllText(sourcePath));
        HashSet<string> actualAbis = GetAbiFilters(File.ReadAllText(targetPath));
        if (expectedAbis.Count == 0)
            throw new InvalidOperationException($"未解析到abiFilters，Unity导出可能已变更。文件:{sourcePath}");
        if (!expectedAbis.SetEquals(actualAbis))
        {
            throw new InvalidOperationException(
                $"Gradle ABI 未对齐:{targetPath} 期望:[{string.Join(",", expectedAbis)}] 实际:[{string.Join(",", actualAbis)}]");
        }
    }

    /// <summary>取出 ndk.abiFilters 声明的 ABI 集合。</summary>
    internal static HashSet<string> GetAbiFilters(string gradleText)
    {
        HashSet<string> abis = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        Match declaration = Regex.Match(gradleText, @"abiFilters\s+(?<list>[^\r\n]*)");
        if (!declaration.Success)
            return abis;

        foreach (Match abi in Regex.Matches(declaration.Groups["list"].Value, "'([^']+)'"))
            abis.Add(abi.Groups[1].Value);
        return abis;
    }

    /// <summary>定位 "header { ... }" 块，返回包含首尾字符的区间；括号按层级匹配并跳过字符串内的括号。</summary>
    internal static bool TryFindBlock(string text, string header, out int start, out int end)
    {
        start = -1;
        end = -1;

        Match head = Regex.Match(text, @"^[ \t]*" + Regex.Escape(header) + @"[ \t]*\{", RegexOptions.Multiline);
        if (!head.Success)
            return false;

        int depth = 0;
        char quote = '\0';
        for (int i = head.Index + head.Length - 1; i < text.Length; i++)
        {
            char current = text[i];
            if (quote != '\0')
            {
                if (current == '\\') { i++; continue; }
                if (current == quote) quote = '\0';
                continue;
            }

            if (current == '\'' || current == '"')
            {
                quote = current;
                continue;
            }

            if (current == '{')
            {
                depth++;
                continue;
            }

            if (current != '}')
                continue;

            depth--;
            if (depth > 0)
                continue;

            start = head.Index;
            end = i + 1;
            return true;
        }

        throw new InvalidOperationException($"Gradle块未闭合:{header}");
    }

    private static void RequireFile(string path)
    {
        if (!File.Exists(path))
            throw new FileNotFoundException($"Gradle文件不存在:{path}", path);
    }
}
