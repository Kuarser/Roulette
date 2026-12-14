#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using UnityEditor;
using UnityEngine;
using Debug = UnityEngine.Debug;

/// <summary>
/// 编辑器专用：轮盘存档与注册表的一键还原入口，把之前几个 session 里零散用过的命令
/// 收成 Tools/Roulette 下的菜单项。
/// 轮盘把待结算/留档写进 PlayerPrefs（Windows 编辑器下就是注册表项
/// HKCU\Software\Unity\UnityEditor\ChenYao\Roulette），把 RNG、自动游戏、SAS 判据写进
/// persistentDataPath 的 roulette_* 文件，玩家记录写在 Assets/game_db.db。
/// 任何一份残留都会让下次启动走进旧局面的恢复流程。
/// </summary>
public static class RouletteSaveRegistryMenu
{
    private const string MenuRoot = "Tools/Roulette/存档与注册表/";

    /// <summary>轮盘存档文件统一前缀（含 _test_ 变体、.new、.lock 副本）。</summary>
    private const string SaveFilePrefix = "roulette_";

    /// <summary>编辑器下的玩家记录库；运行时在 persistentDataPath，编译包里不走这条分支。</summary>
    private const string SaveDatabasePath = "Assets/game_db.db";

    /// <summary>备份目录。Library 由 Unity 自动生成且不入库，适合放可丢弃的本机状态。</summary>
    private const string BackupRoot = "Library/RouletteSaveBackup";

    /// <summary>从另一个 session 里找回的 receipt 清理脚本，只剥 receipt 不动种子。</summary>
    private const string ReceiptScriptPath = "Tools/Roulette/clear-rng-receipt/Clear-RouletteStaleReceipt.ps1";

    private const string RngStateFileName = "roulette_platform_rng_v1.bin";

    private static string SaveDirectory { get { return Application.persistentDataPath; } }

    private static string ProjectRoot
    {
        get { return Path.GetDirectoryName(Path.GetFullPath(Application.dataPath)); }
    }

    /// <summary>编辑器注册表项：PlayerPrefs 在 Windows 编辑器下的真实落点。</summary>
    private static string RegistryPath
    {
        get
        {
#if UNITY_EDITOR_WIN
            return @"HKCU\Software\Unity\UnityEditor\" + Application.companyName + "\\" + Application.productName;
#else
            return "非 Windows 平台，PlayerPrefs 不走注册表";
#endif
        }
    }

    [MenuItem(MenuRoot + "还原存档与注册表", false, 50)]
    private static void RestoreSaveAndRegistry()
    {
        if (!RequireEditMode()) return;

        List<string> files = CollectSaveFiles();
        if (!EditorUtility.DisplayDialog("还原存档与注册表",
                "将丢弃下列本机状态，游戏下次启动从初始局面开始：\n\n" +
                "· 注册表项（PlayerPrefs，含留档、待结算、历史记录）\n" +
                "  " + RegistryPath + "\n" +
                "· 存档文件 " + files.Count + " 个\n" +
                "  " + SaveDirectory + "\\" + SaveFilePrefix + "*\n" +
                "· 玩家记录库 " + SaveDatabasePath + "\n\n" +
                "开发开关（模拟屏数、跳过 SBox 硬件检测）也会回到默认值。\n" +
                "清理前会先备份到 " + BackupRoot + "。继续？", "还原", "取消"))
            return;

        string backupDirectory = BackupFiles(files);
        List<string> failures = DeleteFiles(files);
        ClearRegistry();
        string message = "已还原 " + files.Count + " 个存档文件，并清空 PlayerPrefs。\n" +
                         "备份目录：" + (backupDirectory ?? "（本次没有文件需要备份）");
        if (files.Contains(SaveDatabasePath))
            message += "\n" + SaveDatabasePath + " 会在游戏下次启动时重建；要回到版本库里的版本用：git checkout -- " + SaveDatabasePath;
        Report("还原存档与注册表", message, failures);
    }

    [MenuItem(MenuRoot + "清除未提交的 RNG 抽奖凭据", false, 51)]
    private static void ClearStaleRngReceipt()
    {
        if (!RequireEditMode()) return;

        string script = Path.Combine(ProjectRoot, ReceiptScriptPath);
        if (!File.Exists(script))
        {
            EditorUtility.DisplayDialog("清除未提交的 RNG 抽奖凭据",
                "找不到清理脚本：\n" + script, "知道了");
            return;
        }

        // 先 -WhatIf 只报告；这一步不会写盘，所以可以直接跑。
        bool ran;
        int exitCode;
        string output = RunReceiptScript(script, true, out ran, out exitCode);
        if (!ran || exitCode != 0)
        {
            Debug.LogError("[RouletteSave] receipt 预检失败（exit=" + exitCode + "）：\n" + output);
            EditorUtility.DisplayDialog("清除未提交的 RNG 抽奖凭据", "预检失败，详见控制台：\n" + output, "知道了");
            return;
        }

        if (output.Contains("receipt : none"))
        {
            Debug.Log("[RouletteSave] 没有未提交的 receipt，无需清理。\n" + output);
            EditorUtility.DisplayDialog("清除未提交的 RNG 抽奖凭据",
                "当前存档里没有未提交的 RNG receipt，不用清理。\n\n" + Tail(output, 1200), "好");
            return;
        }

        if (!EditorUtility.DisplayDialog("清除未提交的 RNG 抽奖凭据",
                "会把未提交的 receipt 剥掉，保留同一份 RNG 种子与词表，等价于游戏自己 Acknowledge 之后的状态。\n" +
                "脚本会先把原文件备份到脚本目录下的 backup。\n\n预检结果：\n" + Tail(output, 900), "清除", "取消"))
            return;

        output = RunReceiptScript(script, false, out ran, out exitCode);
        Debug.Log("[RouletteSave] receipt 清理 exit=" + exitCode + "\n" + output);
        EditorUtility.DisplayDialog("清除未提交的 RNG 抽奖凭据",
            exitCode == 0 ? "已清除。\n\n" + Tail(output, 1200) : "清理失败，详见控制台：\n" + Tail(output, 1200),
            "好");
    }

    [MenuItem(MenuRoot + "仅清空注册表（PlayerPrefs）", false, 52)]
    private static void ClearRegistryOnly()
    {
        if (!EditorUtility.DisplayDialog("仅清空注册表",
                "只清 PlayerPrefs，不动存档文件和记录库。\n  " + RegistryPath, "清空", "取消"))
            return;
        ClearRegistry();
        Debug.Log("[RouletteSave] 已清空 PlayerPrefs：" + RegistryPath);
        EditorUtility.DisplayDialog("仅清空注册表", "已清空 PlayerPrefs。", "好");
    }

    [MenuItem(MenuRoot + "仅删除存档文件", false, 53)]
    private static void DeleteSaveFilesOnly()
    {
        if (!RequireEditMode()) return;

        List<string> files = CollectSaveFiles();
        if (!EditorUtility.DisplayDialog("仅删除存档文件",
                "只删存档文件和记录库，不动注册表。共 " + files.Count + " 个：\n" +
                SaveDirectory + "\\" + SaveFilePrefix + "*\n" + SaveDatabasePath, "删除", "取消"))
            return;
        List<string> failures = DeleteFiles(files);
        Report("仅删除存档文件", "已删除 " + (files.Count - failures.Count) + " 个文件。", failures);
    }

    [MenuItem(MenuRoot + "打开存档与注册表位置", false, 54)]
    private static void RevealSaveLocation()
    {
        Directory.CreateDirectory(SaveDirectory);
        Debug.Log("[RouletteSave] 存档目录：" + SaveDirectory + "\n[RouletteSave] 注册表项：" + RegistryPath);
        EditorUtility.RevealInFinder(SaveDirectory);
    }

    /// <summary>运行模式里 SQLite 和存档文件可能被占用，删一半会留下更脏的状态。</summary>
    private static bool RequireEditMode()
    {
        if (!EditorApplication.isPlayingOrWillChangePlaymode) return true;
        EditorUtility.DisplayDialog("轮盘存档与注册表",
            "请先退出运行模式再操作。运行中存档文件可能被占用，删到一半会留下更脏的状态。", "知道了");
        return false;
    }

    /// <summary>备份目录里的 receipt 清理脚本；-ExecutionPolicy Bypass 是之前 session 踩过的坑。</summary>
    private static string RunReceiptScript(string script, bool preview, out bool ran, out int exitCode)
    {
        string statePath = Path.Combine(SaveDirectory, RngStateFileName);
        ProcessStartInfo startInfo = new ProcessStartInfo("powershell.exe",
            "-NoProfile -NonInteractive -ExecutionPolicy Bypass -File \"" + script + "\"" +
            " -StatePath \"" + statePath + "\"" + (preview ? " -WhatIf" : string.Empty))
        {
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true,
            WorkingDirectory = ProjectRoot,
        };
        try
        {
            using (Process process = Process.Start(startInfo))
            {
                string output = process.StandardOutput.ReadToEnd() + process.StandardError.ReadToEnd();
                exitCode = process.ExitCode;
                ran = true;
                return output;
            }
        }
        catch (Exception error)
        {
            ran = false;
            exitCode = -1;
            return error.Message;
        }
    }

    private static void ClearRegistry()
    {
        PlayerPrefs.DeleteAll();
        PlayerPrefs.Save();
    }

    private static void Report(string title, string message, List<string> failures)
    {
        if (failures.Count == 0)
        {
            Debug.Log("[RouletteSave] " + message);
            EditorUtility.DisplayDialog(title, message, "好");
            return;
        }

        message += "\n\n以下文件删除失败，请手动处理后重试：\n" + string.Join("\n", failures.ToArray());
        Debug.LogError("[RouletteSave] 未完全成功。\n" + message);
        EditorUtility.DisplayDialog(title, message, "知道了");
    }

    /// <summary>待还原的文件：persistentDataPath 下的轮盘存档 + 编辑器玩家记录库。</summary>
    private static List<string> CollectSaveFiles()
    {
        List<string> files = new List<string>();
        if (Directory.Exists(SaveDirectory))
        {
            foreach (string path in Directory.GetFiles(SaveDirectory, "*", SearchOption.TopDirectoryOnly))
            {
                if (Path.GetFileName(path).StartsWith(SaveFilePrefix, StringComparison.Ordinal))
                    files.Add(path);
            }
        }
        if (File.Exists(SaveDatabasePath)) files.Add(SaveDatabasePath);
        return files;
    }

    /// <summary>整批复制到 Library 下的时间戳目录，返回目录路径；没有文件时返回 null。</summary>
    private static string BackupFiles(List<string> files)
    {
        if (files.Count == 0) return null;
        string directory = Path.Combine(BackupRoot, DateTime.Now.ToString("yyyyMMdd-HHmmss"));
        Directory.CreateDirectory(directory);
        foreach (string source in files)
            File.Copy(source, Path.Combine(directory, Path.GetFileName(source)), true);
        return Path.GetFullPath(directory);
    }

    /// <summary>逐个删除并收集失败项，交给调用方一次性提示，避免删一半静默通过。</summary>
    private static List<string> DeleteFiles(List<string> files)
    {
        List<string> failures = new List<string>();
        foreach (string path in files)
        {
            try { File.Delete(path); }
            catch (Exception error) { failures.Add(path + "：" + error.Message); }
        }
        // 存档库是 Assets 下的资产，删完要让 Unity 立刻看到文件已消失。
        if (files.Contains(SaveDatabasePath)) AssetDatabase.Refresh();
        return failures;
    }

    private static string Tail(string text, int maximum)
    {
        return text.Length <= maximum ? text : "…" + text.Substring(text.Length - maximum);
    }
}
#endif
