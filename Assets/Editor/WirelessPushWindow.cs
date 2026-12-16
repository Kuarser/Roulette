#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEngine;
using Debug = UnityEngine.Debug;

namespace RouletteDeluxe.EditorTools
{
    /// <summary>
    /// 机柜无线推送窗口：adb connect → install -r → am start → 抓 logcat，一键或分步执行。
    ///
    /// 为什么做成窗口而不是若干菜单项：目标 IP、包体、包名/Activity 都会变，
    /// 每次改代码里的常量不现实；窗口把这几项落进 EditorPrefs，改一次长期有效。
    ///
    /// 约束（来自现场调试记录）：
    ///   - 机柜是纯 64 位固件，装 32 位包会 INSTALL_FAILED_NO_MATCHING_ABIS(-113)。
    ///   - 包体路径会随构建变化，所以支持「最新构建」自动挑 mtime 最新的 apk。
    /// </summary>
    public sealed class WirelessPushWindow : EditorWindow
    {
        // ---- 默认值：取自 RK3576 机柜的历史调试记录 ----
        private const string DefaultTarget = "192.168.3.58:5555";
        private const string DefaultPackage = "com.ChenYao.Roulette";
        private const string DefaultActivity = "xyz.ideax.sandbox.plugin.roulette.RouletteActivity";
        // 旧版一键推送把启动 Activity 写成了 SandboxServiceInterface；manifest 已改到
        // RouletteActivity 后该入口不存在（am start 返回 -92），需要把仍存着旧值的
        // EditorPrefs 迁移过来，否则只改默认常量对已保存过配置的机器无效。
        private const string LegacyDefaultActivity = "xyz.ideax.sandbox.plugin.SandboxServiceInterface";
        private const string DefaultAdb =
            @"C:\Users\user\AppData\Local\Android\Sdk\platform-tools\adb.exe";
        /// <summary>「最新构建」的搜索根目录（相对工程根）。</summary>
        private const string DefaultSearchRoot = "Export";

        private const string PrefTarget = "Roulette.WirelessPush.Target";
        private const string PrefApk = "Roulette.WirelessPush.Apk";
        private const string PrefPackage = "Roulette.WirelessPush.Package";
        private const string PrefActivity = "Roulette.WirelessPush.Activity";
        private const string PrefAdb = "Roulette.WirelessPush.Adb";
        private const string PrefSearchRoot = "Roulette.WirelessPush.SearchRoot";

        /// <summary>抓日志时优先打印的锚点，覆盖三屏链路与常见启动失败。</summary>
        private static readonly string[] LogAnchors =
        {
            "ROULETTE_DISPLAY_BRIDGE", "ROULETTE_NATIVE_DISPLAYS", "RouletteDisplays",
            "ROULETTE_DISPLAY_TARGET", "ROULETTE_DISPLAY_CAMERA_CLAMPED",
            "ROULETTE_DISPLAY_ROUTING", "SBoxDevSkip", "SQLite", "ActivityManager",
            "FATAL", "AndroidRuntime", "Exception"
        };

        private string target;
        private string apkPath;
        private string packageName;
        private string activityName;
        private string adbPath;
        private string searchRoot;

        private Vector2 scroll;
        private readonly StringBuilder output = new StringBuilder();
        private bool busy;

        [MenuItem("Tools/Roulette/无线推送（ADB）", false, 30)]
        private static void Open()
        {
            var window = GetWindow<WirelessPushWindow>(false, "无线推送", true);
            window.minSize = new Vector2(560f, 420f);
            window.Show();
        }

        private void OnEnable()
        {
            target = EditorPrefs.GetString(PrefTarget, DefaultTarget);
            apkPath = EditorPrefs.GetString(PrefApk, string.Empty);
            packageName = EditorPrefs.GetString(PrefPackage, DefaultPackage);
            activityName = EditorPrefs.GetString(PrefActivity, DefaultActivity);
            if (string.IsNullOrEmpty(activityName) || activityName == LegacyDefaultActivity)
                activityName = DefaultActivity;
            adbPath = EditorPrefs.GetString(PrefAdb, DefaultAdb);
            searchRoot = EditorPrefs.GetString(PrefSearchRoot, DefaultSearchRoot);
            if (!File.Exists(adbPath)) adbPath = ResolveAdb() ?? adbPath;
            if (string.IsNullOrEmpty(apkPath)) apkPath = FindLatestApk();
        }

        private void OnDisable()
        {
            EditorPrefs.SetString(PrefTarget, target ?? string.Empty);
            EditorPrefs.SetString(PrefApk, apkPath ?? string.Empty);
            EditorPrefs.SetString(PrefPackage, packageName ?? string.Empty);
            EditorPrefs.SetString(PrefActivity, activityName ?? string.Empty);
            EditorPrefs.SetString(PrefAdb, adbPath ?? string.Empty);
            EditorPrefs.SetString(PrefSearchRoot, searchRoot ?? string.Empty);
        }

        private void OnGUI()
        {
            EditorGUILayout.Space();
            EditorGUILayout.LabelField("连接", EditorStyles.boldLabel);
            target = EditorGUILayout.TextField("目标地址 (ip:port)", target);

            EditorGUILayout.Space();
            EditorGUILayout.LabelField("包体", EditorStyles.boldLabel);
            using (new EditorGUILayout.HorizontalScope())
            {
                apkPath = EditorGUILayout.TextField("APK 路径", apkPath);
                if (GUILayout.Button("最新构建", GUILayout.Width(80f)))
                {
                    string latest = FindLatestApk();
                    if (string.IsNullOrEmpty(latest)) Log("未在 " + searchRoot + " 下找到 apk");
                    else apkPath = latest;
                }
                if (GUILayout.Button("浏览…", GUILayout.Width(60f)))
                {
                    string picked = EditorUtility.OpenFilePanel("选择 APK", AbsoluteRoot, "apk");
                    if (!string.IsNullOrEmpty(picked)) apkPath = picked;
                }
            }
            EditorGUILayout.LabelField("搜索根目录", searchRoot);
            DrawApkSummary();

            EditorGUILayout.Space();
            EditorGUILayout.LabelField("启动", EditorStyles.boldLabel);
            packageName = EditorGUILayout.TextField("包名", packageName);
            activityName = EditorGUILayout.TextField("Activity", activityName);
            using (new EditorGUILayout.HorizontalScope())
            {
                EditorGUI.BeginDisabledGroup(busy);
                if (GUILayout.Button("连接", GUILayout.Height(24f))) Run(delegate { Connect(); });
                if (GUILayout.Button("安装并启动", GUILayout.Height(24f)))
                    Run(delegate { if (Install()) Start(); });
                if (GUILayout.Button("抓日志", GUILayout.Height(24f))) Run(delegate { CaptureLog(); });
                if (GUILayout.Button("一键（连接→安装→启动→抓日志）", GUILayout.Height(24f)))
                    Run(FullCycle);
                EditorGUI.EndDisabledGroup();
            }
            using (new EditorGUILayout.HorizontalScope())
            {
                if (GUILayout.Button("一键出包覆盖安装", GUILayout.Height(22f)))
                    RouletteOneClickBuildWindow.Open();
            }

            EditorGUILayout.Space();
            using (new EditorGUILayout.HorizontalScope())
            {
                EditorGUILayout.LabelField("adb 路径", EditorStyles.miniLabel);
                if (GUILayout.Button("自动探测", GUILayout.Width(80f))) adbPath = ResolveAdb() ?? adbPath;
                if (GUILayout.Button("清空输出", GUILayout.Width(80f))) output.Length = 0;
            }
            adbPath = EditorGUILayout.TextField(adbPath);

            EditorGUILayout.Space();
            EditorGUILayout.LabelField("输出", EditorStyles.boldLabel);
            scroll = EditorGUILayout.BeginScrollView(scroll, GUILayout.MinHeight(160f));
            EditorGUILayout.TextArea(output.ToString(), GUILayout.ExpandHeight(true));
            EditorGUILayout.EndScrollView();
        }

        private void DrawApkSummary()
        {
            if (string.IsNullOrEmpty(apkPath) || !File.Exists(apkPath))
            {
                EditorGUILayout.HelpBox("APK 不存在，点「最新构建」或「浏览…」选一个。", MessageType.Warning);
                return;
            }
            var info = new FileInfo(apkPath);
            EditorGUILayout.LabelField(
                string.Format("{0}　{1:yyyy-MM-dd HH:mm}　{2:N0} MB",
                    info.Name, info.LastWriteTime, info.Length / 1024f / 1024f),
                EditorStyles.miniLabel);
        }

        // ------------------------------------------------------------ 动作

        /// <summary>整条链路：连上 → 装 → 启 → 抓日志。任一步失败即停。</summary>
        private void FullCycle()
        {
            if (!Connect()) return;
            if (!Install()) return;
            if (!Start()) return;
            CaptureLog();
        }

        private bool Connect()
        {
            if (string.IsNullOrEmpty(target)) { Log("目标地址为空"); return false; }
            bool ok = Adb(true, "connect", target);
            // connect 对已连接的设备返回 0，但仍要确认 devices 列表里出现目标。
            string devices = AdbCapture(true, "devices");
            bool listed = devices != null && devices.IndexOf(
                target.Split(':')[0], StringComparison.Ordinal) >= 0;
            Log(ok && listed ? "连接成功：" + target : "连接可能失败，devices 里没看到目标");
            return ok;
        }

        private bool Install()
        {
            if (string.IsNullOrEmpty(apkPath) || !File.Exists(apkPath))
            {
                Log("APK 不存在：" + apkPath);
                return false;
            }
            // -r 覆盖安装并保留数据；机柜升级必须保留 Application 数据。
            bool ok = Adb(false, "-s", target, "install", "-r", apkPath);
            Log(ok ? "安装成功：" + Path.GetFileName(apkPath) : "安装失败（看上面的 stderr）");
            return ok;
        }

        private bool Start()
        {
            if (string.IsNullOrEmpty(packageName) || string.IsNullOrEmpty(activityName))
            {
                Log("包名或 Activity 为空");
                return false;
            }
            bool ok = Adb(false, "-s", target, "shell", "am",
                "start", "-n", packageName + "/" + activityName);
            Log(ok ? "已发送启动命令" : "启动命令失败");
            return ok;
        }

        /// <summary>抓一次 logcat -d，落盘到工程内 .tmp/adb，并把关键锚点摘出来。</summary>
        private void CaptureLog()
        {
            string raw = AdbCapture(false, "-s", target, "logcat", "-d", "-v", "brief");
            if (raw == null) { Log("抓日志失败"); return; }

            string directory = Path.Combine(AbsoluteRoot, ".tmp", "adb");
            Directory.CreateDirectory(directory);
            string file = Path.Combine(directory,
                "logcat-" + DateTime.Now.ToString("yyyyMMdd-HHmmss") + ".log");
            File.WriteAllText(file, raw, new UTF8Encoding(false));
            Log("日志已保存：" + file + "（" + raw.Length + " 字符）");

            List<string> hits = new List<string>();
            foreach (string line in raw.Split('\n'))
            {
                for (int i = 0; i < LogAnchors.Length; ++i)
                {
                    if (line.IndexOf(LogAnchors[i], StringComparison.Ordinal) >= 0)
                    {
                        hits.Add(line.TrimEnd('\r'));
                        break;
                    }
                }
            }
            Log("—— 关键锚点 " + hits.Count + " 行 ——");
            int from = Mathf.Max(0, hits.Count - 60);
            for (int i = from; i < hits.Count; ++i) Log(hits[i]);
        }

        // ------------------------------------------------------------ adb

        private bool Adb(bool allowFailure, params string[] args)
        {
            int code = Execute(args, allowFailure);
            return code == 0;
        }

        private string AdbCapture(bool allowFailure, params string[] args)
        {
            string stdout;
            Execute(args, allowFailure, out stdout);
            return stdout;
        }

        /// <summary>执行一次 adb。同步阻塞，进度条挡住二次点击。</summary>
        private int Execute(string[] args, bool allowFailure, out string stdout)
        {
            stdout = null;
            if (!File.Exists(adbPath))
            {
                Log("adb 不存在：" + adbPath);
                return -1;
            }
            var startInfo = new ProcessStartInfo(adbPath)
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                WorkingDirectory = AbsoluteRoot
            };
            foreach (string argument in args) startInfo.Arguments += Quote(argument) + " ";

            Log("> adb " + string.Join(" ", args));
            try
            {
                using (var process = new Process { StartInfo = startInfo })
                {
                    StringBuilder standard = new StringBuilder();
                    StringBuilder error = new StringBuilder();
                    process.OutputDataReceived += delegate (object s, DataReceivedEventArgs e)
                    { if (e.Data != null) standard.AppendLine(e.Data); };
                    process.ErrorDataReceived += delegate (object s, DataReceivedEventArgs e)
                    { if (e.Data != null) error.AppendLine(e.Data); };
                    process.Start();
                    process.BeginOutputReadLine();
                    process.BeginErrorReadLine();

                    // install 在 320MB 包上可能几十秒，给足 3 分钟。
                    if (!process.WaitForExit(180000))
                    {
                        try { process.Kill(); } catch (Exception) { }
                        Log("adb 超时（180s）");
                        return -1;
                    }
                    stdout = standard.ToString();
                    string stderr = error.ToString();
                    if (stdout.Length > 0) Log(Trim(stdout));
                    if (stderr.Length > 0) Log("[stderr] " + Trim(stderr));
                    return process.ExitCode;
                }
            }
            catch (Exception exception)
            {
                Log("adb 调用异常：" + exception.Message);
                return -1;
            }
        }

        private int Execute(string[] args, bool allowFailure)
        {
            string ignored;
            return Execute(args, allowFailure, out ignored);
        }

        /// <summary>参数里带空格/中文时补引号；adb 自己不解 shell 引号，但空路径会断参数。</summary>
        private static string Quote(string value)
        {
            if (string.IsNullOrEmpty(value)) return "\"\"";
            return value.IndexOf(' ') >= 0 ? "\"" + value + "\"" : value;
        }

        private static string Trim(string text)
        {
            text = text.Trim();
            const int limit = 4000;
            return text.Length <= limit ? text : text.Substring(text.Length - limit);
        }

        private void Log(string message)
        {
            output.AppendLine(message);
            scroll.y = float.MaxValue;
            Repaint();
        }

        /// <summary>包住一次动作：置忙、刷一次 UI、异常统一记录。</summary>
        private void Run(Action action)
        {
            if (busy) return;
            busy = true;
            try
            {
                EditorUtility.DisplayProgressBar("无线推送", "正在执行 adb…", 0.5f);
                action();
            }
            catch (Exception exception)
            {
                Log("异常：" + exception);
            }
            finally
            {
                EditorUtility.ClearProgressBar();
                busy = false;
                Repaint();
            }
        }

        // ------------------------------------------------------------ 路径

        private static string AbsoluteRoot
        {
            get
            {
                // Assets 的上一级就是工程根。
                return Directory.GetParent(Application.dataPath).FullName;
            }
        }

        /// <summary>挑 mtime 最新的 apk（默认只在 Export 下找，避免扫到 Library 缓存）。</summary>
        private string FindLatestApk()
        {
            string root = Path.Combine(AbsoluteRoot, string.IsNullOrEmpty(searchRoot)
                ? DefaultSearchRoot : searchRoot);
            if (!Directory.Exists(root)) return string.Empty;
            FileInfo newest = null;
            try
            {
                foreach (string file in Directory.EnumerateFiles(
                    root, "*.apk", SearchOption.AllDirectories))
                {
                    var info = new FileInfo(file);
                    if (newest == null || info.LastWriteTime > newest.LastWriteTime) newest = info;
                }
            }
            catch (Exception exception)
            {
                Log("扫描 apk 失败：" + exception.Message);
                return string.Empty;
            }
            return newest == null ? string.Empty : newest.FullName;
        }

        /// <summary>优先用 Unity 自带的 adb，再退回 SDK 默认位置与 PATH。</summary>
        private static string ResolveAdb()
        {
            var candidates = new List<string>
            {
                DefaultAdb,
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    @"Android\Sdk\platform-tools\adb.exe")
            };
            string editorAdb = Path.Combine(
                EditorApplication.applicationContentsPath, @"PlaybackEngines\AndroidPlayer\SDK\platform-tools\adb.exe");
            candidates.Add(editorAdb);
            foreach (string candidate in candidates)
                if (File.Exists(candidate)) return candidate;
            return null;
        }
    }
}
#endif
