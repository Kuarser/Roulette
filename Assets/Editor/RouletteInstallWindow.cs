#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;
using Debug = UnityEngine.Debug;

namespace RouletteDeluxe.EditorTools
{
    /// <summary>
    /// 菜单工具里统一的安装入口，合并了原「一键出包覆盖安装」与「无线推送（ADB）」两个窗口：
    /// 同一套连接配置下，既可一键 Jenkins 出包并覆盖安装，也可直接推送现有 APK、
    /// 注入热更 DLL（免打包测试，同步 Version.txt），并附带启动、抓日志、清日志、权限自查。
    ///
    /// 约束（来自现场调试记录）：
    ///   - 机柜是纯 64 位固件，装 32 位包会 INSTALL_FAILED_NO_MATCHING_ABIS(-113)。
    ///   - 包体路径会随构建变化，所以支持「最新」自动挑 mtime 最新的 apk。
    ///   - 覆盖安装必须 -r 保留 Application 数据。
    /// </summary>
    public sealed class RouletteInstallWindow : EditorWindow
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
        /// <summary>「最新构建」的搜索根目录（相对工程根），优先看其中的 Signapk。</summary>
        private const string DefaultSearchRoot = "Export";

        // 沿用两个旧窗口共用的连接/包配置键，避免已保存的现场配置失效。
        private const string PrefTarget = "Roulette.WirelessPush.Target";
        private const string PrefApk = "Roulette.WirelessPush.Apk";
        private const string PrefPackage = "Roulette.WirelessPush.Package";
        private const string PrefActivity = "Roulette.WirelessPush.Activity";
        private const string PrefAdb = "Roulette.WirelessPush.Adb";
        // 旧「一键出包」窗口单独存过 apk 路径，合并后首次打开时回退读取。
        private const string LegacyPrefApk = "Roulette.OneClick.Apk";
        private const string PrefDllDir = "Roulette.OneClick.DllDir";

        /// <summary>抓日志时优先打印的锚点，合并了两个旧窗口关注的启动/显示/异常关键字。</summary>
        private static readonly string[] LogAnchors =
        {
            "ROULETTE_STARTUP", "ROULETTE_CANVAS_ROUTE",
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
        private string dllDir = ".tmp/build-check-android";
        private bool restartAfterInstall = true;
        private bool captureLogAfterInstall = true;

        private Vector2 scroll;
        private readonly StringBuilder output = new StringBuilder();
        private bool busy;

        [MenuItem("Tools/Roulette/安装工具（出包 / 无线ADB注入）", false, 30)]
        public static void Open()
        {
            var window = GetWindow<RouletteInstallWindow>(false, "安装工具", true);
            window.minSize = new Vector2(620f, 520f);
            window.Show();
        }

        private void OnEnable()
        {
            target = EditorPrefs.GetString(PrefTarget, DefaultTarget);
            apkPath = EditorPrefs.GetString(PrefApk, string.Empty);
            if (string.IsNullOrEmpty(apkPath))
                apkPath = EditorPrefs.GetString(LegacyPrefApk, string.Empty);
            packageName = EditorPrefs.GetString(PrefPackage, DefaultPackage);
            activityName = EditorPrefs.GetString(PrefActivity, DefaultActivity);
            if (string.IsNullOrEmpty(activityName) || activityName == LegacyDefaultActivity)
                activityName = DefaultActivity;
            adbPath = EditorPrefs.GetString(PrefAdb, DefaultAdb);
            dllDir = EditorPrefs.GetString(PrefDllDir, ".tmp/build-check-android");
            if (!File.Exists(adbPath)) adbPath = ResolveAdb() ?? adbPath;
            if (string.IsNullOrEmpty(apkPath) || !File.Exists(apkPath)) apkPath = FindLatestApk();
        }

        private void OnDisable()
        {
            EditorPrefs.SetString(PrefTarget, target ?? string.Empty);
            EditorPrefs.SetString(PrefApk, apkPath ?? string.Empty);
            EditorPrefs.SetString(PrefPackage, packageName ?? string.Empty);
            EditorPrefs.SetString(PrefActivity, activityName ?? string.Empty);
            EditorPrefs.SetString(PrefAdb, adbPath ?? string.Empty);
            EditorPrefs.SetString(PrefDllDir, dllDir ?? string.Empty);
        }

        private void OnGUI()
        {
            EditorGUILayout.Space();
            EditorGUILayout.LabelField("连接", EditorStyles.boldLabel);
            target = EditorGUILayout.TextField("目标地址 (ip:port)", target);
            using (new EditorGUILayout.HorizontalScope())
            {
                adbPath = EditorGUILayout.TextField("adb 路径", adbPath);
                if (GUILayout.Button("自动探测", GUILayout.Width(80f))) adbPath = ResolveAdb() ?? adbPath;
                EditorGUI.BeginDisabledGroup(busy);
                if (GUILayout.Button("连接", GUILayout.Width(70f))) Run(delegate { Connect(); });
                EditorGUI.EndDisabledGroup();
            }
            packageName = EditorGUILayout.TextField("包名", packageName);
            activityName = EditorGUILayout.TextField("Activity", activityName);

            EditorGUILayout.Space();
            EditorGUILayout.LabelField("出包与覆盖安装", EditorStyles.boldLabel);
            EditorGUILayout.LabelField("当前版本：" + PlayerSettings.bundleVersion, EditorStyles.miniLabel);
            using (new EditorGUILayout.HorizontalScope())
            {
                apkPath = EditorGUILayout.TextField("签名 APK", apkPath);
                if (GUILayout.Button("最新", GUILayout.Width(60f))) apkPath = FindLatestApk();
                if (GUILayout.Button("浏览…", GUILayout.Width(70f)))
                {
                    string picked = EditorUtility.OpenFilePanel("选择 APK", SignDirectory, "apk");
                    if (!string.IsNullOrEmpty(picked)) apkPath = picked;
                }
            }
            DrawApkSummary();
            restartAfterInstall = EditorGUILayout.ToggleLeft("安装后启动应用", restartAfterInstall);
            captureLogAfterInstall = EditorGUILayout.ToggleLeft("安装后抓一次日志", captureLogAfterInstall);

            EditorGUI.BeginDisabledGroup(busy);
            if (GUILayout.Button("一键：出包 → 覆盖安装 → 启动 → 抓日志", GUILayout.Height(32f)))
                Run(OneClick);
            using (new EditorGUILayout.HorizontalScope())
            {
                if (GUILayout.Button("仅出包", GUILayout.Height(24f))) Run(delegate { BuildOnly(); });
                if (GUILayout.Button("覆盖安装（当前 APK）", GUILayout.Height(24f))) Run(InstallOnly);
                if (GUILayout.Button("读取设备版本", GUILayout.Height(24f))) Run(ReadDeviceVersion);
            }
            using (new EditorGUILayout.HorizontalScope())
            {
                if (GUILayout.Button("抓日志", GUILayout.Height(22f))) Run(CaptureLog);
                if (GUILayout.Button("清日志", GUILayout.Height(22f))) Run(ClearLog);
                if (GUILayout.Button("打开签名目录", GUILayout.Height(22f)))
                    EditorUtility.RevealInFinder(SignDirectory);
            }
            EditorGUI.EndDisabledGroup();
            EditorGUILayout.HelpBox(
                "出包与 Tools/Build App 走同一条 Jenkins 流程（增量版本号、AB、DLL、导出、Gradle、签名）。" +
                "构建期间编辑器会阻塞数分钟。", MessageType.Info);

            EditorGUILayout.Space();
            EditorGUILayout.LabelField("无线 ADB 调试注入（免打包测试，推送后同步 Version.txt）", EditorStyles.boldLabel);
            dllDir = EditorGUILayout.TextField("DLL 目录", dllDir);
            EditorGUI.BeginDisabledGroup(busy);
            if (GUILayout.Button("注入 DLL 并重启（同步版本，自动抓日志）", GUILayout.Height(24f)))
                Run(InjectHotfix);
            if (GUILayout.Button("ADB 权限自查（写/删/chmod）", GUILayout.Height(22f)))
                Run(CheckAdbPermissions);
            EditorGUI.EndDisabledGroup();

            EditorGUILayout.Space();
            using (new EditorGUILayout.HorizontalScope())
            {
                EditorGUILayout.LabelField("输出", EditorStyles.boldLabel);
                if (GUILayout.Button("清空", GUILayout.Width(60f))) output.Length = 0;
            }
            scroll = EditorGUILayout.BeginScrollView(scroll, GUILayout.MinHeight(170f));
            EditorGUILayout.TextArea(output.ToString(), GUILayout.ExpandHeight(true));
            EditorGUILayout.EndScrollView();
        }

        private void DrawApkSummary()
        {
            if (string.IsNullOrEmpty(apkPath) || !File.Exists(apkPath))
            {
                EditorGUILayout.LabelField("APK 不存在（先出包或点“最新”）", EditorStyles.miniLabel);
                return;
            }
            var info = new FileInfo(apkPath);
            EditorGUILayout.LabelField(
                string.Format("{0}　{1:yyyy-MM-dd HH:mm}　{2:N1} MB",
                    info.Name, info.LastWriteTime, info.Length / 1024f / 1024f),
                EditorStyles.miniLabel);
        }

        // ------------------------------------------------------------ 动作

        /// <summary>出包后接着覆盖安装；启动与抓日志由两个开关控制。</summary>
        private void OneClick()
        {
            if (!BuildOnly()) return;
            if (!InstallSelectedApk()) return;
            if (captureLogAfterInstall) CaptureLog();
        }

        private bool BuildOnly()
        {
            try
            {
                EditorUtility.DisplayProgressBar("安装工具", "正在构建并签名，请稍候…", 0.4f);
                Log("开始出包（Tools/Build App 同款流程）…");
                string built = JekinsBuildTools.BuildAndSignSilent();
                apkPath = built;
                EditorPrefs.SetString(PrefApk, apkPath ?? string.Empty);
                if (string.IsNullOrEmpty(built) || !File.Exists(built))
                {
                    Log("出包结束但没有找到签名 APK：" + built);
                    return false;
                }
                Log("出包完成：" + built);
                Log("版本：" + PlayerSettings.bundleVersion + "　大小：" +
                    new FileInfo(built).Length / 1024f / 1024f + " MB");
                return true;
            }
            catch (Exception exception)
            {
                Log("出包失败：" + exception.Message);
                return false;
            }
            finally
            {
                EditorUtility.ClearProgressBar();
            }
        }

        private void InstallOnly()
        {
            if (!InstallSelectedApk())
            {
                Log("覆盖安装未完成");
                return;
            }
            if (captureLogAfterInstall) CaptureLog();
        }

        /// <summary>连上目标 → 用当前 APK 覆盖安装 → 按开关重启。</summary>
        private bool InstallSelectedApk()
        {
            if (string.IsNullOrEmpty(apkPath) || !File.Exists(apkPath))
            {
                Log("APK 不存在：" + apkPath);
                return false;
            }
            if (!Connect()) return false;
            EditorUtility.DisplayProgressBar("安装工具", "正在覆盖安装…", 0.8f);
            try
            {
                Log("安装：" + apkPath);
                // -r 覆盖安装并保留数据；机柜升级必须保留 Application 数据。
                bool installed = Adb(300000, "install", "-r", apkPath);
                if (!installed)
                {
                    Log("覆盖安装失败（看上面的 stderr）");
                    return false;
                }
                Log("覆盖安装成功：" + Path.GetFileName(apkPath));
                if (restartAfterInstall) RestartApp();
                return true;
            }
            finally
            {
                EditorUtility.ClearProgressBar();
            }
        }

        private bool Connect()
        {
            if (string.IsNullOrEmpty(target)) { Log("目标地址为空"); return false; }
            bool ok = AdbRaw(30000, "connect", target);
            // connect 对已连接的设备返回 0，但仍要确认 devices 列表里出现目标。
            string devices = AdbCaptureRaw(30000, "devices");
            bool listed = devices.IndexOf(target.Split(':')[0], StringComparison.Ordinal) >= 0;
            Log(ok && listed ? "连接成功：" + target : "连接可能失败，devices 里没看到目标");
            return ok && listed;
        }

        private void RestartApp()
        {
            if (string.IsNullOrEmpty(packageName) || string.IsNullOrEmpty(activityName))
            {
                Log("包名或 Activity 为空，跳过启动");
                return;
            }
            Adb(30000, "shell", "am force-stop " + packageName);
            bool ok = Adb(30000, "shell", "am start -n " + packageName + "/" + activityName);
            Log(ok ? "已启动：" + packageName + "/" + activityName : "启动失败");
        }

        private void ReadDeviceVersion()
        {
            string dump = AdbCapture(30000, "shell",
                "dumpsys package " + packageName + " | grep -E 'versionName|lastUpdateTime'");
            if (string.IsNullOrEmpty(dump)) Log("读取失败");
            else Log(dump.Trim());
        }

        /// <summary>注入前先确认本地 DLL 与 Version.txt 齐全，再连设备推送。</summary>
        private void InjectHotfix()
        {
            string dir = Path.Combine(AbsoluteRoot, dllDir ?? string.Empty);
            if (!Directory.Exists(dir)) { Log("DLL 目录不存在：" + dir); return; }
            string[] names = { "UnityWebSocket.Runtime.dll", "Base.dll", "CryPrinter.dll", "Game.dll" };
            string game = Path.Combine(dir, "Game.dll");
            if (!File.Exists(game)) { Log("缺少 Game.dll：" + game); return; }
            string localVersion = Path.Combine(AbsoluteRoot, "Assets", "StreamingAssets", "Version.txt");
            if (!File.Exists(localVersion)) { Log("缺少本地 Version.txt：" + localVersion); return; }
            if (!Connect()) return;

            string remoteDir = "/sdcard/Android/data/" + packageName + "/files";
            string stamp = DateTime.Now.ToString("yyyyMMdd-HHmmss");
            CheckAdbPermissions();
            Adb(30000, "shell", "am force-stop " + packageName);
            Adb(30000, "shell", "mkdir -p " + remoteDir + "/.bak/" + stamp);
            int pushed = 0;
            foreach (string name in names)
            {
                string local = Path.Combine(dir, name);
                if (!File.Exists(local)) { Log("跳过（不存在）：" + name); continue; }
                Adb(30000, "shell", "cp " + remoteDir + "/" + name + " " + remoteDir + "/.bak/" + stamp + "/" + name + " 2>/dev/null; true");
                if (!Adb(60000, "push", local, remoteDir + "/" + name)) { Log("推送失败：" + name); return; }
                // adb push 落盘文件属主是 shell，chmod 666 让应用也能覆盖写（否则会报 txt/文件写入失败）。
                Adb(20000, "shell", "chmod 666 " + remoteDir + "/" + name + " 2>/dev/null; true");
                pushed++;
                Log("已推送：" + name + " (" + new FileInfo(local).Length + " B)");
            }
            // 同步 Version.txt：让启动走 LoadFromMemory 分支，避免 40% 的 UpdateFromLocal 覆盖注入的 DLL。
            Adb(30000, "shell", "cp " + remoteDir + "/Version.txt " + remoteDir + "/.bak/" + stamp + "/Version.txt 2>/dev/null; true");
            if (!Adb(30000, "push", localVersion, remoteDir + "/Version.txt"))
            {
                Log("Version.txt 同步失败");
                return;
            }
            Adb(20000, "shell", "chmod 666 " + remoteDir + "/Version.txt 2>/dev/null; true");
            string remoteVersion = AdbCapture(20000, "shell", "cat " + remoteDir + "/Version.txt");
            Log("已同步 Version.txt：" + File.ReadAllText(localVersion).Trim() + "　设备内容=" + remoteVersion.Trim() + "　推送 DLL 数=" + pushed);
            Adb(30000, "shell", "logcat -c");
            RestartApp();
            System.Threading.Thread.Sleep(20000);
            CaptureLog();
        }

        private void CheckAdbPermissions()
        {
            string adbEnabled = AdbCapture(15000, "shell", "settings get global adb_enabled").Trim();
            string identity = AdbCapture(15000, "shell", "id").Trim();
            Log("adb_enabled=" + adbEnabled + "　" + identity);
            string dir = "/sdcard/Android/data/" + packageName + "/files";
            string probe = AdbCapture(20000, "shell",
                "touch " + dir + "/.dsh_write_test && chmod 666 " + dir + "/.dsh_write_test && rm -f " + dir + "/.dsh_write_test && echo WRITE_OK 2>&1");
            Log("写/删自测：" + probe.Trim());
            string ver = AdbCapture(15000, "shell", "ls -l " + dir + "/Version.txt " + dir + "/Game.dll 2>&1");
            Log("文件属主：" + ver.Trim());
        }

        /// <summary>抓一次 logcat -d，落盘到工程内 .tmp/adb，并把关键锚点摘出来。</summary>
        private void CaptureLog()
        {
            string raw = AdbCapture(60000, "shell", "logcat -d -v brief");
            if (string.IsNullOrEmpty(raw)) { Log("抓日志失败"); return; }
            string file = SaveArtifact("logcat", raw);
            Log("日志已保存：" + file + "（" + raw.Length + " 字符）");

            var hits = new List<string>();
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
            int from = Mathf.Max(0, hits.Count - 80);
            for (int i = from; i < hits.Count; ++i) Log(hits[i]);
        }

        private void ClearLog()
        {
            Adb(20000, "shell", "logcat -c");
            Log("已清空设备 logcat");
        }

        // ------------------------------------------------------------ adb

        /// <summary>对目标设备执行 adb（自动补 -s target）。</summary>
        private bool Adb(int timeoutMs, params string[] args)
        {
            string ignored;
            return Execute(args, true, timeoutMs, out ignored) == 0;
        }

        /// <summary>不绑定具体设备的 adb 命令，用于 connect / devices。</summary>
        private bool AdbRaw(int timeoutMs, params string[] args)
        {
            string ignored;
            return Execute(args, false, timeoutMs, out ignored) == 0;
        }

        private string AdbCapture(int timeoutMs, params string[] args)
        {
            string stdout;
            Execute(args, true, timeoutMs, out stdout);
            return stdout ?? string.Empty;
        }

        private string AdbCaptureRaw(int timeoutMs, params string[] args)
        {
            string stdout;
            Execute(args, false, timeoutMs, out stdout);
            return stdout ?? string.Empty;
        }

        /// <summary>执行一次 adb。同步阻塞，进度条挡住二次点击。</summary>
        private int Execute(string[] args, bool withSerial, int timeoutMs, out string stdout)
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
            var command = new StringBuilder();
            if (withSerial) command.Append("-s ").Append(Quote(target)).Append(' ');
            foreach (string argument in args) command.Append(Quote(argument)).Append(' ');
            startInfo.Arguments = command.ToString();

            Log("> adb " + startInfo.Arguments.Trim());
            try
            {
                using (var process = new Process { StartInfo = startInfo })
                {
                    var standard = new StringBuilder();
                    var error = new StringBuilder();
                    process.OutputDataReceived += delegate (object s, DataReceivedEventArgs e)
                    { if (e.Data != null) standard.AppendLine(e.Data); };
                    process.ErrorDataReceived += delegate (object s, DataReceivedEventArgs e)
                    { if (e.Data != null) error.AppendLine(e.Data); };
                    process.Start();
                    process.BeginOutputReadLine();
                    process.BeginErrorReadLine();

                    // install 在 320MB 包上可能几十秒；调用方按动作给足超时。
                    if (!process.WaitForExit(Mathf.Max(5000, timeoutMs)))
                    {
                        try { process.Kill(); } catch (Exception) { }
                        Log("adb 超时（" + timeoutMs + "ms）");
                        return -1;
                    }
                    // WaitForExit(ms) 不等待异步输出读完，再等一次保证 stdout/stderr 完整。
                    process.WaitForExit();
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

        /// <summary>带空格的参数补引号；内部双引号转义，避免 CreateProcess 拆断。</summary>
        private static string Quote(string value)
        {
            if (string.IsNullOrEmpty(value)) return "\"\"";
            return value.IndexOf(' ') >= 0 ? "\"" + value.Replace("\"", "\\\"") + "\"" : value;
        }

        private static string Trim(string text)
        {
            text = text.Trim();
            const int limit = 6000;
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
                EditorUtility.DisplayProgressBar("安装工具", "正在执行…", 0.5f);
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

        private static string SignDirectory
        {
            get { return Path.Combine(AbsoluteRoot, "Export", "Signapk"); }
        }

        private static string ArtifactDirectory
        {
            get
            {
                string directory = Path.Combine(AbsoluteRoot, ".tmp", "adb");
                Directory.CreateDirectory(directory);
                return directory;
            }
        }

        private static string SaveArtifact(string name, string content)
        {
            string file = Path.Combine(ArtifactDirectory,
                name + "-" + DateTime.Now.ToString("yyyyMMdd-HHmmss") + ".log");
            File.WriteAllText(file, content, new UTF8Encoding(false));
            return file;
        }

        /// <summary>优先取 Export/Signapk 下 mtime 最新的 APK；没有再看整个 Export。</summary>
        private string FindLatestApk()
        {
            string newest = FindNewestApk(SignDirectory);
            if (!string.IsNullOrEmpty(newest)) return newest;
            return FindNewestApk(Path.Combine(AbsoluteRoot, DefaultSearchRoot));
        }

        /// <summary>挑目录下 mtime 最新的 apk（只扫 Export，避免扫到 Library 缓存）。</summary>
        private string FindNewestApk(string root)
        {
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
