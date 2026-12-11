#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;

/// <summary>
/// 编辑器专用：把轮盘存档与注册表还原成首次运行的初始状态。
/// 轮盘把待结算/留档写进 PlayerPrefs（Windows 上就是编辑器注册表项
/// HKCU\Software\Unity\UnityEditor\ChenYao\Roulette），把 RNG、自动游戏、
/// SAS 判据写进 persistentDataPath 的 roulette_* 文件，玩家记录写在
/// Assets/game_db.db。任何一份残留都会让下次启动走进旧局面的恢复流程，
/// 所以这里把三份一起清掉，并且先在 Library 里留一份可回退的备份。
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

    private static string SaveDirectory { get { return Application.persistentDataPath; } }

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
        // 运行中数据库和存档文件可能被占用，删一半再报错会让状态更难判断。
        if (EditorApplication.isPlayingOrWillChangePlaymode)
        {
            EditorUtility.DisplayDialog("还原存档与注册表",
                "请先退出运行模式再还原。运行中存档文件可能被占用，删到一半会留下更脏的状态。", "知道了");
            return;
        }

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
        PlayerPrefs.DeleteAll();
        PlayerPrefs.Save();
        // 存档库是 Assets 下的资产，删完要让 Unity 立刻看到文件已消失。
        if (files.Contains(SaveDatabasePath)) AssetDatabase.Refresh();

        string message = "已还原 " + files.Count + " 个存档文件，并清空 PlayerPrefs。\n" +
                         "备份目录：" + (backupDirectory ?? "（本次没有文件需要备份）");
        if (failures.Count > 0)
        {
            message += "\n\n以下文件删除失败，请手动处理后重试：\n" + string.Join("\n", failures.ToArray());
            Debug.LogError("[RouletteSave] 还原未完全成功。\n" + message);
            EditorUtility.DisplayDialog("还原存档与注册表", message, "知道了");
            return;
        }

        Debug.Log("[RouletteSave] 存档与注册表已还原到初始状态。\n" + message);
        EditorUtility.DisplayDialog("还原存档与注册表", message, "好");
    }

    [MenuItem(MenuRoot + "打开存档与注册表位置", false, 51)]
    private static void RevealSaveLocation()
    {
        Directory.CreateDirectory(SaveDirectory);
        Debug.Log("[RouletteSave] 存档目录：" + SaveDirectory + "\n[RouletteSave] 注册表项：" + RegistryPath);
        EditorUtility.RevealInFinder(SaveDirectory);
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
        return failures;
    }
}
#endif
