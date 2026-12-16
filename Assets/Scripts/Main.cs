using Newtonsoft.Json;
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using UnityEngine;
using UnityEngine.Networking;
using UnityEngine.UI;

public class Main : MonoBehaviour
{
    /// <summary> 是否更新: 网络版本比对 /// </summary>
    private bool needUpdateNet = false;

    private UnityWebRequest www;
    [Tooltip("退出按钮")]
    public Button quiteBtn;
    [Tooltip("版本号文本")]
    public Text versionText;
    [Tooltip("进度条 当前进度描述 文本")]
    public Text descText;
    [Tooltip("进度条 当前下载内容描述 文本")]
    public Text downloadDescText;
    [Tooltip("进度条")]
    public ProgressBarUV progressSlider;
    private ProgressMonitor monitor;

    private const float initNetworkTime = 10;
    private const float requestTimeout = 15;
    private const float descShowTime = 2;

    private string downObjName;

    private VersionData curVersionData = new VersionData
    {
        Version = "0.0.0",
    };

    private VersionData netVersionData = new VersionData
    {
        Version = "0.0.0",
    };

    private VersionData localVersionData = new VersionData
    {
        Version = "0.0.0",
    };

    private List<string> dllList = new List<string>
    {
        "UnityWebSocket.Runtime.dll",
        "Base.dll",
        "CryPrinter.dll",
        "Game.dll"
    };

    /// <summary>设备持久化目录缺少 Version.txt 时置位，用于识别手动注入的 DLL。</summary>
    private bool curVersionMissing;

    private void Awake()
    {
        quiteBtn.onClick.AddListener(() => { Application.Quit(); });
        //Debug.Log(StartUpConfig.url);
    }

    private IEnumerator Start()
    {
        Application.runInBackground = true;//设置能后台运行

        monitor = new ProgressMonitor();
        monitor.OnProgressChanged += (progress) =>
        {
            progressSlider.SetProgress(progress);
        };

        //EventCenter在base 里面,而main 这个在assembly_cSharp 里面,引用依赖有问题,base还没有加载,我怎么引用base 的文件EventCenter
        //EventCenter.Instance.AddEventListener<float>(EventHandle.UPDATE_LOAD_SLIDER, (num) => { monitor.Progress = num; });//会引起打包出错,引用依赖问题

        GetCurVersion();
        yield return InitNetwork();
        yield return RefTypes.LoadMetadataForAOTAssemblies();
        GetLocalVersion();
        if (AdoptInjectedHotfix())
        {
            // 手动注入 DLL 后直接加载持久化目录里的 DLL，跳过版本覆盖/远程下载，
            // 否则会在 40% 的 UpdateFromLocal 阶段被 APK 内 DLL 覆盖。
            yield return LoadFromMemory();
            yield break;
        }
        yield return CheckVersion();
    }

    /// <summary>
    /// 判断是否应把 files/ 下的 DLL 当作“已注入的热更代码”直接使用，而不是走
    /// UpdateFromLocal 覆盖或 UpdateFromNet 下载。两种情况成立：
    ///   1. files/Version.txt 缺失，但 files/ 已存在热更 DLL（上次安装/清理把版本文件弄丢）；
    ///   2. APK 内版本更高，但某个 DLL 的修改时间晚于 Version.txt（adb push 会保留本地 mtime）。
    /// 命中后把 Version.txt 同步成 APK 内版本并直接进入 LoadFromMemory。
    /// </summary>
    private bool AdoptInjectedHotfix()
    {
        string dllDir = StartUpConfig.DllPath;
        bool anyDll = false;
        foreach (string name in dllList)
            if (File.Exists(Path.Combine(dllDir, name))) { anyDll = true; break; }
        if (!anyDll) return false;

        bool injectByMissingVersion = curVersionMissing;
        bool injectByNewerDll = false;
        if (!injectByMissingVersion)
        {
            try
            {
                DateTime versionTime = File.GetLastWriteTimeUtc(StartUpConfig.VersionPath);
                foreach (string name in dllList)
                {
                    string file = Path.Combine(dllDir, name);
                    if (File.Exists(file) && File.GetLastWriteTimeUtc(file) > versionTime.AddSeconds(1))
                    {
                        injectByNewerDll = true;
                        break;
                    }
                }
            }
            catch (Exception) { }
        }
        if (!injectByMissingVersion && !injectByNewerDll) return false;

        if (localVersionData == null) localVersionData = new VersionData { Version = "0.0.0" };
        curVersionData = new VersionData { Version = localVersionData.Version };
        curVersionMissing = false;
        try
        {
            SaveVersionFile(curVersionData);
        }
        catch (Exception e)
        {
            Debug.LogWarning("ROULETTE_HOTFIX: 写回 Version.txt 失败: " + e.Message);
        }
        PlayerPrefs.SetString("CurVersion", curVersionData.Version);
        if (versionText != null) versionText.text = $"Version: {curVersionData.Version}";
        Debug.Log("ROULETTE_HOTFIX_ADOPTED: reason=" +
            (injectByMissingVersion ? "missing-version-file" : "dll-newer-than-version") +
            " version=" + curVersionData.Version);
        return true;
    }

    private IEnumerator InitNetwork()
    {
        descText.text = "正在等待网络初始化...";

        float time = 0f;
        //float checkInterval = 0.5f;

        monitor.Progress = 0f;

        while (Application.internetReachability == NetworkReachability.NotReachable && time < initNetworkTime)
        {
            yield return null;
            time += Time.deltaTime;
            monitor.Progress = time / initNetworkTime * 0.1f;
        }

        monitor.Progress = 0.1f;
    }

    private IEnumerator CheckVersion()
    {
        if (!HotfixConfig.UseRemoteUpdate)
        {
            Debug.Log("ROULETTE_VERSION: remote update disabled (HotfixConfig.UseRemoteUpdate=false)");
            netVersionData = new VersionData { Version = "0.0.0" };
            yield return CompareVersion();
            yield break;
        }
        descText.text = "正在网络版本检测...";
        yield return new WaitForSeconds(descShowTime);
        string versionUrl = StartUpConfig.url + "/Version.txt";
        www = UnityWebRequest.Get(versionUrl);
        www.timeout = 20;
        downObjName = "Version.txt";
        yield return www.SendWebRequest();
        if (www.result == UnityWebRequest.Result.ConnectionError
           || www.result == UnityWebRequest.Result.ProtocolError)
        {
            descText.text = $"网络请求超时:{www.error}";
            yield return new WaitForSeconds(descShowTime);
            yield return CompareVersion();
        }
        else if (www.isDone)
        {
            netVersionData = JsonConvert.DeserializeObject<VersionData>(www.downloadHandler.text);
            if (netVersionData == null) netVersionData = new VersionData { Version = "0.0.0" };
            yield return CompareVersion();
        }
    }

    private IEnumerator CompareVersion()
    {
        monitor.Progress = 0.15f;
        descText.text = "正在版本比对...";
        yield return new WaitForSeconds(descShowTime);
        GetLocalVersion();
        if (netVersionData == null) netVersionData = new VersionData { Version = "0.0.0" };
        Debug.Log($"ROULETTE_VERSION: cur={curVersionData.Version} local={localVersionData.Version} net={netVersionData.Version}");
        needUpdateNet = StartUpUtils.ParseVersion(netVersionData.Version) > StartUpUtils.ParseVersion(curVersionData.Version);
        if (needUpdateNet)
        {
            if (StartUpUtils.ParseVersion(netVersionData.Version) > StartUpUtils.ParseVersion(localVersionData.Version))
                yield return UpdateFromNet();
            else
                yield return UpdateFromLocal();
        }
        else
        {
            if (StartUpUtils.ParseVersion(localVersionData.Version) > StartUpUtils.ParseVersion(curVersionData.Version))
                yield return UpdateFromLocal();
            else
                yield return LoadFromMemory();
        }
    }

    private void GetCurVersion()
    {
        if (File.Exists(StartUpConfig.VersionPath))
        {
            string versionJson = File.ReadAllText(StartUpConfig.VersionPath);
            curVersionData = JsonConvert.DeserializeObject<VersionData>(versionJson);
            if (curVersionData == null) curVersionData = new VersionData { Version = "0.0.0" };
            PlayerPrefs.SetString("CurVersion", curVersionData.Version);
            versionText.text = $"Version: {curVersionData.Version}";
        }
        else
        {
            curVersionMissing = true;
            Debug.Log("ROULETTE_STARTUP: files/Version.txt missing, adopt check will run");
        }
    }

    private void GetLocalVersion()
    {
        StartUpUtils.GetFromStreamingAssets("Version.txt", (data) =>
        {
            string versionJson = System.Text.Encoding.UTF8.GetString(data);
            localVersionData = JsonConvert.DeserializeObject<VersionData>(versionJson);
            if (localVersionData == null) localVersionData = new VersionData { Version = "0.0.0" };
        });
    }

    private IEnumerator UpdateFromNet()
    {
        descText.text = "正在网络更新...";
        monitor.Progress = 0.4f;
        bool failed = false;
        for (int i = 0; i < dllList.Count; i++)
        {
            string dllUrl = StartUpConfig.url + "/Lib/" + dllList[i];
            downObjName = $"{dllList[i]}";
            www = UnityWebRequest.Get(dllUrl);
            // 不设超时会在服务器不响应时永远停在 40%。
            www.timeout = (int)requestTimeout;
            yield return www.SendWebRequest();
            if (www.result == UnityWebRequest.Result.ConnectionError
            || www.result == UnityWebRequest.Result.ProtocolError)
            {
                descText.text = $"网络更新代码文件错误:{www.error}";
                Debug.LogError($"ROULETTE_HOTFIX_NET_ERROR dll={dllList[i]} error={www.error}");
                failed = true;
                break;
            }
            if (www.isDone)
            {
                byte[] data = www.downloadHandler.data;
                if (!IsManagedAssembly(data))
                {
                    Debug.LogError($"ROULETTE_HOTFIX_NET_BAD_DLL dll={dllList[i]} len={(data == null ? 0 : data.Length)}");
                    failed = true;
                    break;
                }
                if (!SafeWriteAllBytes(StartUpConfig.DllPath + "/" + dllList[i], data)) { failed = true; break; }
            }
        }

        if (failed)
        {
            // 下载失败时不留下半套 DLL，直接用现有 files/ 启动。
            descText.text = "网络更新失败，使用本地代码";
            Debug.LogError("ROULETTE_HOTFIX: remote update aborted, fallback to existing files");
            LoadDllFromMemory();
            yield return LoadAssetBundleFromMemoryAsync(false);
            yield break;
        }
        LoadDllFromMemory();
        StartCoroutine(LoadAssetBundleFromNet());
    }

    private IEnumerator LoadAssetBundleFromNet()
    {
        descText.text = "正在替换网络更新资源...";
        www = UnityWebRequestAssetBundle.GetAssetBundle(StartUpConfig.url + "/AssetBundles/AssetBundles");
        downObjName = $"AssetBundles";
        yield return www.SendWebRequest();
        if (www.result == UnityWebRequest.Result.ConnectionError
            || www.result == UnityWebRequest.Result.ProtocolError)
        {
            descText.text = $"网络更新资源文件错误:{www.error}";
        }
        else if (www.isDone)
        {
            AssetBundle bundle = DownloadHandlerAssetBundle.GetContent(www);
            AssetBundleManifest manifest = bundle.LoadAsset<AssetBundleManifest>("AssetBundleManifest");
            string[] names = manifest.GetAllAssetBundles();
            AssetBundle.UnloadAllAssetBundles(true);
            www = UnityWebRequest.Get(StartUpConfig.url + "/AssetBundles/AssetBundles");
            downObjName = $"AssetBundles";
            yield return www.SendWebRequest();
            if (www.result == UnityWebRequest.Result.ConnectionError
            || www.result == UnityWebRequest.Result.ProtocolError)
            {
                descText.text = $"读取资源依赖文件错误:{www.error}";
            }
            else if (www.isDone)
                SafeWriteAllBytes(StartUpConfig.AssetBundlePath + "/AssetBundles", www.downloadHandler.data);
            for (int i = 0; i < names.Length; i++)
            {
                www = UnityWebRequest.Get(StartUpConfig.url + "/AssetBundles/" + names[i]);
                downObjName = $"{names[i]}";
                yield return www.SendWebRequest();
                if (www.result == UnityWebRequest.Result.ConnectionError
                || www.result == UnityWebRequest.Result.ProtocolError)
                {
                    descText.text = $"网络更新资源文件错误:{www.error}";
                }
                else if (www.isDone)
                    SafeWriteAllBytes(StartUpConfig.AssetBundlePath + "/" + names[i], www.downloadHandler.data);
            }
            monitor.Progress = 0.8f;
            yield return LoadAssetBundleFromMemoryAsync(true);
        }
    }

    private IEnumerator UpdateFromLocal()
    {
        monitor.Progress = 0.4f;
        descText.text = "正在本地更新...";
        Debug.Log("ROULETTE_STARTUP_STAGE: update-local");
        yield return new WaitForSeconds(descShowTime);

        descText.text = "正在替换本地更新资源...";
        CopyDllFromStreamingAssets();
        LoadDllFromMemory();
        Debug.Log("ROULETTE_STARTUP_STAGE: update-local dll loaded");
        yield return new WaitForSeconds(descShowTime);
        yield return CopyAssetBundleFromStreamingAssets();
    }

    private IEnumerator LoadFromMemory()
    {
        LoadDllFromMemory();
        yield return LoadAssetBundleFromMemoryAsync(false);
    }

    private void LoadDllFromMemory()
    {
        for (int i = 0; i < dllList.Count; i++)
        {
            string name = dllList[i];
            string path = StartUpConfig.DllPath + "/" + name;
            string source = "persistent";
            byte[] bytes = null;
            try
            {
                if (File.Exists(path))
                    bytes = File.ReadAllBytes(path);
                else
                {
                    source = "streaming";
                    StartUpUtils.GetFromStreamingAssets("Lib/" + name, (data) => { bytes = data; });
                }
            }
            catch (Exception e)
            {
                Debug.LogError($"ROULETTE_HOTFIX_READ_FAILED dll={name} error={e}");
            }

            if (bytes == null || bytes.Length == 0)
            {
                Debug.LogError($"ROULETTE_HOTFIX_MISSING dll={name} source={source}");
                continue;
            }

            try
            {
                Assembly loaded = Assembly.Load(bytes);
                if (source == "streaming") SafeWriteAllBytes(path, bytes);
                Debug.Log($"ROULETTE_HOTFIX_LOADED dll={name} source={source} len={bytes.Length} asm={loaded.FullName}");
            }
            catch (Exception e)
            {
                // DLL 损坏/与 APK 不配套时不能静默卡死，回退到 APK 里的同名 DLL。
                Debug.LogError($"ROULETTE_HOTFIX_LOAD_FAILED dll={name} source={source} len={bytes.Length} error={e}");
                bool fallbackOk = false;
                StartUpUtils.GetFromStreamingAssets("Lib/" + name, (data) =>
                {
                    try
                    {
                        Assembly.Load(data);
                        SafeWriteAllBytes(path, data);
                        fallbackOk = true;
                        Debug.Log($"ROULETTE_HOTFIX_FALLBACK dll={name} len={data.Length}");
                    }
                    catch (Exception fe)
                    {
                        Debug.LogError($"ROULETTE_HOTFIX_FALLBACK_FAILED dll={name} error={fe}");
                    }
                });
                if (!fallbackOk)
                    Debug.LogError($"ROULETTE_HOTFIX_UNAVAILABLE dll={name}: APK 内置 DLL 也无法加载");
            }
        }
    }

    /// <summary>粗略判断是否为 PE 托管程序集，避免把下载到 HTML 错误页/空数据写进 files/。</summary>
    /// <summary>
    /// 鍐欐枃浠讹紱澶辫触鏃跺皾璇曞垹闄ゅ悗閲嶅缓銆傜敤浜?adb 鎺ㄩ€佽繘鏉ョ殑鏂囦欢灞炰富涓?shell銆佸簲鐢ㄦ棤娉曡鐩栫殑鎯呭喌銆?    /// </summary>
    private static bool SafeWriteAllBytes(string path, byte[] data)
    {
        try { File.WriteAllBytes(path, data); return true; }
        catch (Exception e) { Debug.LogWarning($"ROULETTE_WRITE_RETRY path={path} error={e.Message}"); }
        try
        {
            if (File.Exists(path)) File.Delete(path);
            File.WriteAllBytes(path, data);
            Debug.Log($"ROULETTE_WRITE_RECREATED path={path} len={data.Length}");
            return true;
        }
        catch (Exception e)
        {
            Debug.LogError($"ROULETTE_WRITE_FAILED path={path} error={e}");
            return false;
        }
    }

    /// <summary>淇濆瓨 Version.txt锛屾潈闄愪笉瓒虫椂鍒犻櫎閲嶅缓锛岄伩鍏嶁€渢xt 鍐欏叆澶辫触鈥濆悗鐗堟湰鐘舵€佷涪澶便€?/summary>
    private static void SaveVersionFile(VersionData data)
    {
        if (data == null) return;
        string json = JsonConvert.SerializeObject(data);
        try { File.WriteAllText(StartUpConfig.VersionPath, json); return; }
        catch (Exception e) { Debug.LogWarning($"ROULETTE_VERSION_WRITE_RETRY error={e.Message}"); }
        try
        {
            if (File.Exists(StartUpConfig.VersionPath)) File.Delete(StartUpConfig.VersionPath);
            File.WriteAllText(StartUpConfig.VersionPath, json);
            Debug.Log("ROULETTE_VERSION_WRITE_RECREATED");
        }
        catch (Exception e)
        {
            Debug.LogError($"ROULETTE_VERSION_WRITE_FAILED path={StartUpConfig.VersionPath} error={e}");
        }
    }
    private static bool IsManagedAssembly(byte[] data)
    {
        return data != null && data.Length > 1024 && data[0] == 0x4D && data[1] == 0x5A;
    }

    private void CopyDllFromStreamingAssets()
    {
        for (int i = 0; i < dllList.Count; i++)
        {
            string path = StartUpConfig.DllPath + "/" + dllList[i];
            StartUpUtils.GetFromStreamingAssets("Lib/" + dllList[i], (data) =>
            {
                SafeWriteAllBytes(path, data);
            });
        }
    }

    private IEnumerator CopyAssetBundleFromStreamingAssets()
    {
        AssetBundleCreateRequest createRequest = null;
        StartUpUtils.GetFromStreamingAssets("AssetBundles/AssetBundles", (data) =>
        {
            SafeWriteAllBytes(StartUpConfig.AssetBundlePath + "/AssetBundles", data);
            createRequest = AssetBundle.LoadFromMemoryAsync(data);
        });
        monitor.Progress = 0.6f;
        progressSlider.step *= 5;
        if (createRequest == null)
        {
            Debug.LogError("ROULETTE_AB_LOCAL: AssetBundles request missing");
            yield break;
        }
        yield return createRequest;
        if (createRequest == null || createRequest.assetBundle == null)
        {
            Debug.LogError("ROULETTE_AB_LOCAL: AssetBundles failed to load");
            yield break;
        }
        {
            AssetBundle bundle = createRequest.assetBundle;
            AssetBundleManifest manifest = bundle.LoadAsset<AssetBundleManifest>("AssetBundleManifest");
            if (manifest == null)
            {
                Debug.LogError("ROULETTE_AB_LOCAL: AssetBundleManifest missing");
                yield break;
            }
            string[] names = manifest.GetAllAssetBundles();
            GameObject prefab = null;
            descText.text = "正在加载资源...";
            for (int i = 0; i < names.Length; i++)
            {
                createRequest = null;
                StartUpUtils.GetFromStreamingAssets("AssetBundles/" + names[i], (data) =>
                {
                    SafeWriteAllBytes(StartUpConfig.AssetBundlePath + "/" + names[i], data);
                    createRequest = AssetBundle.LoadFromMemoryAsync(data);
                });
                yield return createRequest;
                if (createRequest != null && createRequest.assetBundle != null)
                {
                    bundle = createRequest.assetBundle;
                    StartUpConfig.bundleDic[names[i]] = bundle;
                    if (names[i] == "load")
                        prefab = bundle.LoadAsset<GameObject>("load");
                }
                else
                {
                    Debug.LogError("ROULETTE_AB_LOCAL: bundle missing " + names[i]);
                }
            }
            if (prefab != null)
            {
                SaveVersionFile(localVersionData);
                curVersionData = localVersionData;
                PlayerPrefs.SetString("CurVersion", curVersionData.Version);
                PlayerPrefs.GetString("CurVersion", "0.0.0");
                versionText.text = $"Version: {curVersionData.Version}";
                monitor.Progress = 0.9f;//等一下
                yield return new WaitForSeconds(descShowTime);
                GameObject gameObject = Instantiate(prefab, transform);
            }
            else
            {
                Debug.LogError("ROULETTE_AB_LOCAL: 'load' prefab missing, cannot start game");
            }
        }
    }

    private IEnumerator LoadAssetBundleFromMemoryAsync(bool isNetUpdate)
    {
        monitor.Progress = 0.6f;
        progressSlider.step *= 5;
        descText.text = "正在加载资源...";
        AssetBundleCreateRequest createRequest = null;
        bool needCopy = !File.Exists(StartUpConfig.AssetBundlePath + "/AssetBundles");
        if (needCopy)
        {
            StartUpUtils.GetFromStreamingAssets("AssetBundles/AssetBundles", (data) =>
            {
                SafeWriteAllBytes(StartUpConfig.AssetBundlePath + "/AssetBundles", data);
                createRequest = AssetBundle.LoadFromMemoryAsync(data);
            });
        }
        else
            createRequest = AssetBundle.LoadFromMemoryAsync(File.ReadAllBytes(StartUpConfig.AssetBundlePath + "/AssetBundles"));
        if (createRequest == null)
        {
            Debug.LogError("ROULETTE_AB_MEMORY: AssetBundles load request missing");
            yield break;
        }
        yield return createRequest;
        GameObject prefab = null;
        if (createRequest == null || createRequest.assetBundle == null)
        {
            Debug.LogError("ROULETTE_AB_MEMORY: AssetBundles failed to load");
            yield break;
        }
        {
            AssetBundle bundle = createRequest.assetBundle;
            AssetBundleManifest manifest = bundle.LoadAsset<AssetBundleManifest>("AssetBundleManifest");
            if (manifest == null)
            {
                Debug.LogError("ROULETTE_AB_MEMORY: AssetBundleManifest missing");
                yield break;
            }
            string[] names = manifest.GetAllAssetBundles();
            for (int i = 0; i < names.Length; i++)
            {
                createRequest = null;
                needCopy = !File.Exists(StartUpConfig.AssetBundlePath + "/" + names[i]);
                if (needCopy)
                {
                    StartUpUtils.GetFromStreamingAssets("AssetBundles/" + names[i], (data) =>
                    {
                        SafeWriteAllBytes(StartUpConfig.AssetBundlePath + "/" + names[i], data);
                        createRequest = AssetBundle.LoadFromMemoryAsync(data);
                    });
                }
                else
                    createRequest = AssetBundle.LoadFromMemoryAsync(File.ReadAllBytes(StartUpConfig.AssetBundlePath + "/" + names[i]));

                yield return createRequest;
                if (createRequest != null && createRequest.assetBundle != null)
                {
                    bundle = createRequest.assetBundle;
                    StartUpConfig.bundleDic[names[i]] = bundle;
                    if (names[i] == "load")
                        prefab = bundle.LoadAsset<GameObject>("load");
                }
                else
                {
                    Debug.LogError("ROULETTE_AB_MEMORY: bundle missing " + names[i]);
                }
            }
            if (prefab != null)
            {
                if (isNetUpdate)
                {
                    curVersionData = netVersionData;
                    SaveVersionFile(curVersionData);
                    PlayerPrefs.SetString("CurVersion", curVersionData.Version);
                    versionText.text = $"Version: {curVersionData.Version}";
                }
                monitor.Progress = 0.9f;//等一下
                yield return new WaitForSeconds(descShowTime);
                GameObject instantiated = Instantiate(prefab, transform);
                Debug.Log("ROULETTE_STARTUP: game prefab instantiated");
            }
            else
            {
                Debug.LogError("ROULETTE_AB_MEMORY: 'load' prefab missing, cannot start game");
            }
        }
    }

    private void Update()
    {
        if (www != null && www.downloadProgress != 1 && www.downloadProgress != 0)
        {
            downloadDescText.text = $"{downObjName}:" + (www.downloadProgress * 100).ToString("#0") + "%";
            //Debug.Log(descText.text + ":" + www.downloadProgress);
        }
        else
            downloadDescText.text = "";
    }


    //public void RefMethods()
    //{
    //    // 让AOT编译器生成这些泛型方法
    //    var dummy = new AndroidJavaClass("dummy");
    //    dummy.CallStatic<bool>("dummy");
    //    dummy.CallStatic<string>("dummy");
    //    // 你用到的所有泛型类型都要写一遍
    //}
}
