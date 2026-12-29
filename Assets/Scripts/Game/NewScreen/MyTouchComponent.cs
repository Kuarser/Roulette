using Newtonsoft.Json;
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEngine;
using UnityEngine.Networking;
using static UsbTouchDataParser;

public class MyTouchComponent : MonoBehaviour
{
    private float checkTimer;

    private bool isInited = false;

    private Camera curCamera;
    public Camera CurCamera
    {
        get
        {
            if (curCamera == null)
            {
                if (Camera.allCamerasCount > 0)
                    curCamera = Camera.allCameras[0];
            }
            return curCamera;
        }
    } //供划线组件使用,只读

    private Coroutine setLastTouchPointCancelCoroutine;

    // GUI提示：屏幕对应的usb设备, 下标对应屏幕序号(0..N-1), 每次绑定刷新覆盖
    private readonly string[] guiScreenUsbHints = new string[3];
    // GUI提示：绑定结果, 下标对应屏幕序号(0..N-1), 每次监听刷新覆盖
    private readonly string[] guiBindResultHints = new string[3];
    // GUI提示是否显示, 由按钮控制
    private bool showGuiHints = true;

    /// <summary>
    /// 机柜（rk3576_sbox）触摸走 Android 原生输入 + Java Presentation，
    /// 不使用本组件按 screenConfig 直接打开 USB HID 设备的老路径。
    /// </summary>
    private static bool CabinetUsesNativeTouch
    {
        get
        {
#if UNITY_ANDROID && !UNITY_EDITOR
            try
            {
                using (var build = new AndroidJavaClass("android.os.Build"))
                    return build.GetStatic<string>("DEVICE") == "rk3576_sbox";
            }
            catch (Exception)
            {
                return false;
            }
#else
            return false;
#endif
        }
    }

    private void Start()
    {
        ScreenModel.Instance.InitCamera();
        InputDriverUGUI.Instance.Init();
        // 机柜（rk3576_sbox）的触摸由 Android 原生输入与 Java Presentation 直接负责：
        // 旧的 USB HID 监听按 PC 的 screenConfig 去打开设备，机柜上既绑不上，又会与
        // 系统 hid-multitouch 抢同一块触摸板（表现为触摸板反复重连、点击丢失）。
        if (CabinetUsesNativeTouch)
        {
            Debug.Log("MYTOUCH_CABINET_NATIVE: rk3576_sbox 走 Android 原生触摸，跳过 USB HID 绑定");
            return;
        }
        InitAndroidUsbTouch();

#if UNITY_ANDROID && !UNITY_EDITOR
        var usbDeviceInfoDtos = GetAllUsbDevices();
        for (int i = 0; i < usbDeviceInfoDtos.Length; i++)
            Debug.LogError($"当前连接的USB设备 {i} : {JsonConvert.SerializeObject(usbDeviceInfoDtos[i])}");
        List<string> deviceIds = GetUsbTouchDeviceIds();
        for (int i = 0; i < deviceIds.Count; i++)
            Debug.LogError($"当前可用的USB触摸设备 {i} : {deviceIds[i]}");
#endif


        if (ScreenModel.Instance.HasTouchAdaptations)
        {
            Debug.Log("存在屏幕配置缓存, 使用缓存配置");
            foreach (var item in ScreenModel.Instance.touchAdaptationList)
            {
                Debug.LogError($"Display{item.display} - 触摸设备：{item.deviceId} 绑定中...");
                StartListeningFormAdaptation(item, item.deviceId);
            }
            isInited = true;
        }
        else
        {
            Debug.Log("无屏幕配置缓存, 添加预设配置");
            StartCoroutine(LoadDefaultScreenConfig());
        }

    }

    private IEnumerator LoadDefaultScreenConfig()
    {
        string path = string.Empty;
        if (Application.isEditor)
            path = Application.dataPath + "/StreamingAssets/screenConfig.json";
        else
            path = Application.persistentDataPath + "/screenConfig.json";
        string localPath = string.Empty;
        if (Application.platform == RuntimePlatform.Android)
            localPath = Application.streamingAssetsPath + "/screenConfig.json";
        else
            localPath = "file:///" + Application.streamingAssetsPath + "/screenConfig.json";
        UnityWebRequest www = UnityWebRequest.Get(localPath);
        yield return www.SendWebRequest();
        if (www.result == UnityWebRequest.Result.ConnectionError
        || www.result == UnityWebRequest.Result.ProtocolError)
        {
            Debug.LogError($"读取屏幕配置错误:{www.error}");
        }
        else if (www.isDone)
        {
            var data = www.downloadHandler.data;
            string jsonStr = System.Text.Encoding.UTF8.GetString(data);
            File.WriteAllText(path, jsonStr);
            List<TouchAdaptationJson> screenJsonConfigs = JsonConvert.DeserializeObject<List<TouchAdaptationJson>>(jsonStr);
            ScreenModel.Instance.InitScreenConfig(screenJsonConfigs);
        }
    }

    //退出应用时会自动调用
    public void OnDestroy()
    {
        DisposeTouchDevice();
    }

    public void Update()
    {
        InputKeyBoard();

#if UNITY_EDITOR
        InputMouse();
#endif

        checkTimer += Time.deltaTime;
        if (checkTimer >= ScreenModel.CheckInternal && isInited)
        {
            checkTimer = 0;
            foreach (var item in ScreenModel.Instance.listeningDic.Keys)
                LoopCheckAdaptation(item);
        }
    }


    private void OnGUI()
    {
        // 菜单按钮位于左上角 (160,10)，与下方旧按钮同一行样式。
        // 只此一个按钮生效；其后的旧 USB 按钮区被 return 有意屏蔽（2026-12-14 提交）。
        GUIStyle menuButtonStyle = new GUIStyle(GUI.skin.button)
        {
            alignment = TextAnchor.MiddleLeft
        };
        if (GUI.Button(new Rect(160, 10, 150, 50), "機櫃選單", menuButtonStyle))
        {
            var game = FindObjectOfType<RouletteDeluxe.RouletteGame>();
            if (game != null) game.ReceiveCabinetSet("");
        }
        // 紧挨机柜菜单按钮的临时资产调试按钮，各点击一次 +100 / -100。
        if (GUI.Button(new Rect(320, 10, 150, 50), "增加資產 +100", menuButtonStyle))
        {
            var game = FindObjectOfType<RouletteDeluxe.RouletteGame>();
            if (game != null) game.DebugAdjustPlayerAssets(100);
        }
        if (GUI.Button(new Rect(480, 10, 150, 50), "減少資產 -100", menuButtonStyle))
        {
            var game = FindObjectOfType<RouletteDeluxe.RouletteGame>();
            if (game != null) game.DebugAdjustPlayerAssets(-100);
        }
        // Door switch test key: same style/size/row as the three debug buttons above,
        // and kept alive by this persistent component in both game and backend menus.
        if (GUI.Button(new Rect(640, 10, 150, 50), RouletteDeluxe.RouletteGame.BallyDoorButtonLabel(), menuButtonStyle))
            RouletteDeluxe.RouletteGame.ToggleBallyDoorTestKey();
        return;
        // 初始化样式
        GUIStyle buttonStyle = new GUIStyle(GUI.skin.button)
        {
            alignment = TextAnchor.MiddleLeft
        };

        // 绘制主按钮 停止监听usb
        if (GUI.Button(new Rect(10, 10, 150, 50), "停止監聽usb", buttonStyle))
            CancelBingding();
        // 绘制主按钮 绑定usb和屏幕
        if (GUI.Button(new Rect(160, 10, 150, 50), "綁定usb和屏幕", buttonStyle))
            Bingding();
        // 绘制主按钮 监听所有usb
        if (GUI.Button(new Rect(310, 10, 150, 50), "監聽所有usb", buttonStyle))
            StartAllListening();
        // 绘制主按钮 反向绑定usb和屏幕
        if (GUI.Button(new Rect(460, 10, 150, 50), "反向綁定usb和屏幕", buttonStyle))
            Bingding(true);
        // 绘制主按钮 显示/隐藏GUI提示
        if (GUI.Button(new Rect(610, 10, 150, 50), showGuiHints ? "隱藏提示" : "顯示提示", buttonStyle))
            showGuiHints = !showGuiHints;

        if (!showGuiHints) return;

        // GUI提示区：按钮下方四块互不重合的区域, 各自刷新显示
        GUIStyle hintStyle = new GUIStyle(GUI.skin.box)
        {
            alignment = TextAnchor.MiddleLeft,
            wordWrap = true,
            fontSize = 14
        };
        const float hintHeight = 34f;
        const float hintSpace = 4f;
        float hintWidth = Mathf.Max(0f, Screen.width - 20f);
        // 前两块：两个屏幕当前对应的usb设备(绑定提示刷新覆盖, 无提示时读配置)
        for (int i = 0; i < guiScreenUsbHints.Length; i++)
        {
            Rect hintRect = new Rect(10f, 70f + i * (hintHeight + hintSpace), hintWidth, hintHeight);
            GUI.Box(hintRect, GetScreenUsbHint(i), hintStyle);
        }
        // 后两块：两个屏幕的绑定结果(每次监听刷新覆盖)
        for (int i = 0; i < guiBindResultHints.Length; i++)
        {
            float y = 70f + (i + guiScreenUsbHints.Length) * (hintHeight + hintSpace);
            Rect hintRect = new Rect(10f, y, hintWidth, hintHeight);
            string result = string.IsNullOrEmpty(guiBindResultHints[i]) ? "暂无" : guiBindResultHints[i];
            GUI.Box(hintRect, $"屏幕{i + 1}(Display{i}) 绑定结果：{result}", hintStyle);
        }
    }

    /// <summary>
    /// 屏幕对应的usb设备提示文本, 优先取绑定时的提示, 无提示时实时读取配置
    /// </summary>
    private string GetScreenUsbHint(int display)
    {
        string prefix = $"屏幕{display + 1}(Display{display}) 对应USB：";
        if (display >= 0 && display < guiScreenUsbHints.Length && !string.IsNullOrEmpty(guiScreenUsbHints[display]))
            return prefix + guiScreenUsbHints[display];
        var adaptationList = ScreenModel.Instance.touchAdaptationList;
        if (adaptationList == null) return prefix + "无配置";
        for (int i = 0; i < adaptationList.Count; i++)
        {
            TouchAdaptation item = adaptationList[i];
            if (item == null || item.display != display) continue;
            return prefix + (string.IsNullOrEmpty(item.deviceId) ? "未绑定" : item.deviceId);
        }
        return prefix + "无配置";
    }

    /// <summary>
    /// 记录指定屏幕对应的usb设备, 下标对应屏幕序号, 刷新覆盖上一条
    /// </summary>
    private void SetScreenUsbHint(int display, string deviceId)
    {
        if (display < 0 || display >= guiScreenUsbHints.Length) return;
        guiScreenUsbHints[display] = deviceId;
    }

    /// <summary>
    /// 记录指定屏幕的绑定结果, 下标对应屏幕序号, 刷新覆盖上一条
    /// </summary>
    private void SetBindResultHint(int display, string hint)
    {
        if (display < 0 || display >= guiBindResultHints.Length) return;
        guiBindResultHints[display] = hint;
    }

    private void OnApplicationQuit()
    {
        CancelBingding();
    }

    public void CancelBingding()
    {
        StopAllListening();
    }

    public void Bingding(bool isReverse = false)
    {
#if UNITY_ANDROID && !UNITY_EDITOR
        List<string> deviceIds = GetUsbTouchDeviceIds();
        for (int i = 0; i < deviceIds.Count; i++)
            Debug.LogError($"当前可用的USB触摸设备 {i} : {deviceIds[i]}");
        if (isReverse)
            deviceIds.Reverse();
        int succeedCounter = 0;
        for (int i = 0; i < ScreenModel.Instance.touchAdaptationList.Count; i++)
        {
            if (BindingTouchDevice(ScreenModel.Instance.touchAdaptationList[i], deviceIds[i]))
                succeedCounter++;
        }
        if (succeedCounter == ScreenModel.Instance.touchAdaptationList.Count)
        {
            isInited = true;
            UpdateScreenConfig();
        }
#else
        Debug.Log("编辑器模式下,无法绑定");
#endif
    }
    public void StartAllListening()
    {
        Debug.Log("已经绑定了,现在重新开启监听");
        foreach (var item in ScreenModel.Instance.touchAdaptationList)
        {
            StartListeningFormAdaptation(item, item.deviceId);
        }
    }


    #region 配置管理

    public List<string> GetUsbTouchDeviceIds()
    {
        List<string> deiviceIds = new List<string>();
        UsbDeviceInfoDto[] devcies = GetAllUsbDevices();
        for (int i = 0; i < devcies.Length; i++)
        {
            if (!IsTouchDevice(devcies[i])) continue;
            deiviceIds.Add(devcies[i].deviceId);
        }
        return deiviceIds;
    }
    private bool IsTouchDevice(UsbDeviceInfoDto usbDeviceInfoDto)
    {
        if (usbDeviceInfoDto == null) return false;
        for (int i = 0; i < usbDeviceInfoDto.interfaces.Length; i++)
        {
            if (usbDeviceInfoDto.interfaces[i].interfaceClass == 3)//HID设备
                return true;
        }
        return false;
    }

    /// <summary>
    /// 绑定
    /// 设置屏幕与USB触摸设备的关联映射
    /// </summary>
    /// <param name="display">屏幕编号</param>
    /// <param name="newDeviceId">关联的设备Id，解绑就给空</param>
    /// <returns></returns>
    public bool BindingTouchDevice(TouchAdaptation touchAdaptation, string newDeviceId)
    {
        Debug.Log($"newDeviceId:{newDeviceId}");
        try
        {
            if (touchAdaptation == null)
            {
                Debug.LogError("touchAdaptation is null");
                return false;
            }

            if (touchAdaptation.deviceId == newDeviceId)
            {
                Debug.LogWarning("请勿重复绑定");
                return true;
            }
            string oldDeviceId = touchAdaptation.deviceId;

            if (!string.IsNullOrEmpty(oldDeviceId))
            {
                StopListening(oldDeviceId);
                if (ScreenModel.Instance.listeningDic.ContainsKey(oldDeviceId))
                    ScreenModel.Instance.listeningDic.Remove(oldDeviceId);
            }

            bool listenResult = StartListeningFormAdaptation(touchAdaptation, newDeviceId);
            if (!listenResult) return false;

            Debug.Log($"关联屏幕：Display{touchAdaptation.display} - 触摸设备：{newDeviceId} 绑定成功");//GUI提示
            SetScreenUsbHint(touchAdaptation.display, newDeviceId);
            return true;
        }
        catch (Exception e)
        {
            Debug.LogError($"保存屏幕配置失败：{e}");
            return false;
        }
    }

    private void UpdateScreenConfig()
    {
        string path = string.Empty;
        if (Application.isEditor)
            path = Application.dataPath + "/StreamingAssets/screenConfig.json";
        else
            path = Application.persistentDataPath + "/screenConfig.json";
        List<TouchAdaptationJson> touchAdaptationJsonList = new List<TouchAdaptationJson>();
        for (int i = 0; i < ScreenModel.Instance.touchAdaptationList.Count; i++)
        {
            TouchAdaptationJson touchAdaptationJson = new TouchAdaptationJson
            {
                display = ScreenModel.Instance.touchAdaptationList[i].display,
                cullingMask = ScreenModel.Instance.touchAdaptationList[i].cullingMask,
                screenHeight = ScreenModel.Instance.touchAdaptationList[i].screenHeight,
                screenWidth = ScreenModel.Instance.touchAdaptationList[i].screenWidth,
                rawMaxX = (int)ScreenModel.Instance.touchAdaptationList[i].rawMax.x,
                rawMaxY = (int)ScreenModel.Instance.touchAdaptationList[i].rawMax.y,
                deviceId = ScreenModel.Instance.touchAdaptationList[i].deviceId
            };
            touchAdaptationJsonList.Add(touchAdaptationJson);
        }
        string jsonStr = JsonConvert.SerializeObject(touchAdaptationJsonList);
        File.WriteAllText(path, jsonStr);

        Debug.LogError("初始化监听完成, 并保存配置");
    }

    //根据关联映射开启指定usb设备监听
    private bool StartListeningFormAdaptation(TouchAdaptation adaptation, string deviceId)
    {
        if (string.IsNullOrEmpty(deviceId)) return false;
        var startListeningResult = StartListening(deviceId, adaptation.screenWidth, adaptation.screenHeight);
        if (!startListeningResult.success)
        {
            Debug.LogError($"开启usb触摸监听失败: Display{adaptation.display} - 触摸设备：{adaptation.deviceId} - error：{startListeningResult.error}");//GUI提示
            SetBindResultHint(adaptation.display, $"失败 - error：{startListeningResult.error}");
            return false;
        }
        ScreenModel.Instance.listeningDic[deviceId] = adaptation;
        adaptation.deviceId = deviceId;
        Debug.LogError($"开启usb触摸监听成功: Display{adaptation.display} - 触摸设备：{adaptation.deviceId}");//GUI提示
        SetBindResultHint(adaptation.display, $"成功 - 触摸设备：{adaptation.deviceId}");
        return true;
    }

    #endregion

    #region 输入处理
    private void InputKeyBoard()
    {
        if (Input.GetKeyDown(KeyCode.F1))
            Bingding();//默认绑定
        if (Input.GetKeyDown(KeyCode.F2))
            StopAllListening();//取消监听
        if (Input.GetKeyDown(KeyCode.F3))
        {
            StopAllListening();
            Bingding(true);//反向绑定
        }
    }

    private int curDisplay = 0;
    // 用户按过 RightAlt 后不再自动对齐，后续完全尊重手动选择。
    private bool editorDisplayChosenByUser;
    Vector3 tempInputMousePos = Vector3.zero;
    private void InputMouse()
    {
        //编辑器下切换display，同一时间只会有一个屏幕处理按键处理
        if (ScreenModel.Instance.displayCameraDic != null && Input.GetKeyDown(KeyCode.RightAlt))
        {
            curDisplay++;
            if (curDisplay >= ScreenModel.Instance.displayCameraDic.Count)
                curDisplay = 0;
            curCamera = ScreenModel.Instance.displayCameraDic[curDisplay];//供编辑器鼠标模拟触摸点使用
            editorDisplayChosenByUser = true;
            Debug.Log($"使用鼠标模拟触摸点,当前响应屏幕：Display{curDisplay + 1},事件响应摄像机：{curCamera}");
        }
        TryAlignEditorMouseToRoulette();
        if (Input.GetMouseButtonDown(0))
        {
            //Debug.Log("鼠标点击 按下");
            InputMouseDriver(true, TouchPhase.Began, curDisplay);
            tempInputMousePos = Input.mousePosition;
        }
        else if (Input.GetMouseButton(0))
        {
            //Debug.Log("鼠标点击 移动");
            if (tempInputMousePos.Equals(Input.mousePosition))
            {
                InputMouseDriver(true, TouchPhase.Stationary, curDisplay);//按下后静止不动
            }
            else
            {
                InputMouseDriver(true, TouchPhase.Moved, curDisplay);//按下后移动
            }
            tempInputMousePos = Input.mousePosition;
        }
        else if (Input.GetMouseButtonUp(0))
        {
            //Debug.Log("鼠标点击 弹起");
            InputMouseDriver(false, TouchPhase.Ended, curDisplay);
            tempInputMousePos = Vector3.zero;
        }
    }

    // 轮盘画布创建后，编辑器下的鼠标模拟默认路由到轮盘所在屏，
    // 否则默认的 Display1 无法操作台面。
    // 仅在纯轮盘机台（原九门 UICanvas 已清除）自动对齐，避免影响百家乐调试；
    // 用户按过 RightAlt 后也不再覆盖。
    private void TryAlignEditorMouseToRoulette()
    {
        if (editorDisplayChosenByUser) return;
        if (View.OriginalBaccaratUiPresent) return;
        int rouletteDisplay = RouletteDeluxe.RouletteTouchFeed.TargetDisplay;
        if (rouletteDisplay <= 0 || rouletteDisplay == curDisplay) return;
        if (ScreenModel.Instance.displayCameraDic == null ||
            !ScreenModel.Instance.displayCameraDic.ContainsKey(rouletteDisplay)) return;
        curDisplay = rouletteDisplay;
        curCamera = ScreenModel.Instance.displayCameraDic[rouletteDisplay];
        Debug.Log($"鼠标模拟触摸点已对齐轮盘屏：Display{curDisplay + 1}");
    }

    private void InputMouseDriver(bool isDown, TouchPhase touchPhase, int display = 0)
    {
        //鼠标点击转为触摸信息，走触摸处理
        UsbTouchDataParser.TouchPoint touchPoint = new UsbTouchDataParser.TouchPoint()
        {
            pos = Input.mousePosition,
            isTouching = isDown,
            phase = touchPhase,
            id = 1,
            deviceId = "EditorMouse",//一般用来求 display 的,没用
            display = display
        };
        ScreenModel.Instance.GetTouchPointDic(display)[0] = touchPoint;//用于 MyTriggerDetection //鼠标模拟的触摸点 一般只有一个,所以只存1

        ScreenModel.Instance.displayCameraDic.TryGetValue(display, out Camera cameraEntity);
        InputDriverUGUI.Instance.SetInput(touchPoint, cameraEntity); //editor 鼠标模拟触摸点输入处理
        // 轮盘画布是 Overlay + targetDisplay，原生 GraphicRaycaster 无法判定归属，
        // 只把绑定到该屏的事件转给它，避免另一块屏的点击命中轮盘。
        RouletteDeluxe.RouletteTouchFeed.Forward(touchPoint);

    }
    #endregion



    #region AndroidTouchComponent

    private const string UsbControllerClass = "com.android.systemHelper.usb.UsbController";
    private AndroidJavaClass sUsbControllerClass;

    private UsbDataReceiver receiver;
    private UsbTouchDataParser dataParser;



    private void InitAndroidUsbTouch()
    {
        GameObject go = new GameObject("UsbDataReceiver");
        receiver = go.AddComponent<UsbDataReceiver>();
        receiver.OnReceivedHandle += OnHandleUsbData;

        dataParser = new UsbTouchDataParser();

        var result = Init();
        if (!result)
            Debug.LogError("UsbPlugin init failed ");
    }

    private void DisposeTouchDevice()
    {
        if (Application.platform != RuntimePlatform.Android)
        {
            return;
        }

        Shutdown();

        if (receiver != null && receiver.gameObject != null)
        {
            receiver.OnReceivedHandle -= OnHandleUsbData;
            GameObject.Destroy(receiver.gameObject);
        }

        sUsbControllerClass = null;

        receiver = null;
    }

    /// <summary>
    /// 获取usb 触摸数据
    /// </summary>
    /// <param name="deviceId">usb 输入设备屏幕的名称</param>
    /// <param name="data">usb 输入数据</param>
    private void OnHandleUsbData(string deviceId, byte[] data)
    {
        ScreenModel.Instance.listeningDic.TryGetValue(deviceId, out TouchAdaptation adaptation);
        if (adaptation == null) return;

        if (setLastTouchPointCancelCoroutine != null)
        {
            StopCoroutine(setLastTouchPointCancelCoroutine);
            setLastTouchPointCancelCoroutine = null;
        }

        // 解析触摸点数据
        Dictionary<int, TouchPoint> curTouchPointDic = dataParser.ParseAllTouchData(data, adaptation, true, true);

        // 字典是相位机的状态载体：只有先登记本轮触点，下面的遍历才会执行，
        // UpdateTouchPointPhase 才能在按下/移动/抬起之间推进状态并触发事件。
        Dictionary<int, TouchPoint> localDic =
            ScreenModel.Instance.GetTouchPointDic(adaptation.display);
        SyncTouchPointDictionary(localDic, curTouchPointDic, deviceId, adaptation.display);

        foreach (TouchPoint touchPoint in localDic.Values)
        {
            touchPoint.deviceId = deviceId;
            touchPoint.display = ScreenModel.Instance.listeningDic[deviceId].display;
            UpdateTouchPointPhase(touchPoint, curTouchPointDic);//用传入数据更新本地触摸点的状态
        }

        if (curTouchPointDic.Count == 1 && !curTouchPointDic.Values.ElementAt(0).isTouching)
            setLastTouchPointCancelCoroutine = StartCoroutine(SetLastTouchPointCancel(adaptation.display));
    }

    /// <summary>
    /// 把本轮解析出的触点登记进本地字典，并回收已完成抬起流程的触点。
    /// 字典是相位机的状态载体：UpdateTouchPointPhase 只能遍历字典里已有的点，
    /// 所以必须先登记，否则按下/抬起事件永远不会被触发。
    /// </summary>
    private void SyncTouchPointDictionary(Dictionary<int, TouchPoint> localDic,
        Dictionary<int, TouchPoint> curTouchPointDic, string deviceId, int display)
    {
        foreach (KeyValuePair<int, TouchPoint> pair in curTouchPointDic)
        {
            if (localDic.ContainsKey(pair.Key)) continue;
            TouchPoint added = pair.Value;
            added.deviceId = deviceId;
            added.display = display;
            // 初态必须是 Canceled：UpdateTouchPointPhase 只有看到 Canceled/Ended 才会
            // 派发 Began 事件。若这里直接写 Began，同一次遍历会把它当成「已在按下中」
            // 降级成 Moved，按下事件永远发不出去，点击不会成立。
            added.phase = TouchPhase.Canceled;
            localDic[pair.Key] = added;
        }

        // 本轮已消失的点保留到 Canceled 为止，让相位机走完 Ended → Canceled。
        List<int> finished = null;
        foreach (TouchPoint local in localDic.Values)
        {
            if (curTouchPointDic.ContainsKey(local.id)) continue;
            if (local.phase != TouchPhase.Canceled) continue;
            if (finished == null) finished = new List<int>();
            finished.Add(local.id);
        }
        if (finished == null) return;
        foreach (int id in finished) localDic.Remove(id);
    }

    private IEnumerator SetLastTouchPointCancel(int display)
    {
        yield return null;
        foreach (var touchPoint in ScreenModel.Instance.GetTouchPointDic(display).Values)
        {
            touchPoint.phase = TouchPhase.Canceled;
            RouletteDeluxe.RouletteTouchFeed.Forward(touchPoint);
        }
        setLastTouchPointCancelCoroutine = null;
    }

    private void LoopCheckAdaptation(string deviceId)
    {
        ScreenModel.Instance.listeningDic.TryGetValue(deviceId, out TouchAdaptation adaptation);
        if (adaptation == null)
        {
            Debug.LogError("adaptation can not be null");
            return;
        }

        int display = adaptation.display;

        ScreenModel.Instance.displayCameraDic.TryGetValue(display, out Camera cameraEntity);
        if (cameraEntity == null)
        {
            Debug.LogError($"未找到Display{display}对应的相机");
            return;
        }
        else
            curCamera = cameraEntity;

        foreach (TouchPoint touchPoint in ScreenModel.Instance.GetTouchPointDic(display).Values)
        {
            if (touchPoint.phase != TouchPhase.Moved
                || string.IsNullOrEmpty(touchPoint.deviceId)
                || !touchPoint.deviceId.Equals(deviceId)) continue;
            InputDriverUGUI.Instance.SetInput(touchPoint, cameraEntity);//move事件持续触发
            RouletteDeluxe.RouletteTouchFeed.Forward(touchPoint);
        }
    }


    /// <summary>
    /// 根据usb 触摸点数据 更新本地的触摸点字典
    /// 注:以下关于pos的赋值位置不要轻易改动
    /// 更不要在ended中给pos赋默认值,会导致抬起事件位置错误
    /// </summary>
    /// <param name="touchPoint">本地的触摸点字典的一个触摸点,更新的</param>
    /// <param name="curTouchPointDic">usb 所有触摸点,对比的</param>
    private void UpdateTouchPointPhase(TouchPoint touchPoint, Dictionary<int, TouchPoint> curTouchPointDic)
    {
        if (curTouchPointDic.ContainsKey(touchPoint.id))
        {
            var curPoint = curTouchPointDic[touchPoint.id];
            touchPoint.isTouching = true;

            if (touchPoint.phase == TouchPhase.Canceled || touchPoint.phase == TouchPhase.Ended)
            {
                touchPoint.phase = TouchPhase.Began;
                //触发事件前需要传入新位置
                touchPoint.pos = curPoint.pos;
                OnAdaptationStateChange(touchPoint);
            }
            else
            {
                touchPoint.phase = (touchPoint.pos == curPoint.pos) ? TouchPhase.Stationary : TouchPhase.Moved;
                //要做移动事件区分, 先区分后赋值
                touchPoint.pos = curPoint.pos;
            }
        }
        else if (touchPoint.phase != TouchPhase.Canceled)
        {
            touchPoint.isTouching = false;
            if (touchPoint.phase == TouchPhase.Ended)
                touchPoint.phase = TouchPhase.Canceled;
            else
            {
                touchPoint.phase = TouchPhase.Ended;
                OnAdaptationStateChange(touchPoint);
            }
        }
    }

    private void OnAdaptationStateChange(TouchPoint touchPoint)
    {
        ScreenModel.Instance.displayCameraDic.TryGetValue(touchPoint.display, out Camera cameraEntity);
        InputDriverUGUI.Instance.SetInput(touchPoint, cameraEntity);//bengin 和 ended 事件触发
        RouletteDeluxe.RouletteTouchFeed.Forward(touchPoint);
    }

    #region Android
    public bool Init()
    {
        sUsbControllerClass = new AndroidJavaClass(UsbControllerClass);
        return CallControllerStatic<bool>("init");
    }

    /// <summary>
    /// 获取Usb设备信息
    /// </summary>
    /// <returns></returns>
    private UsbDeviceInfoDto[] GetAllUsbDevices()
    {
        string json = CallControllerStatic<string>("getConnectedDevices");
        if (string.IsNullOrEmpty(json))
        {
            return new UsbDeviceInfoDto[0];
        }
        string wrappedJson = "{\"devices\":" + json + "}";
        var wrapper = JsonConvert.DeserializeObject<UsbDeviceListWrapper>(wrappedJson);
        if (wrapper == null || wrapper.devices == null)
        {
            return new UsbDeviceInfoDto[0];
        }
        return wrapper.devices;
    }

    /// <summary>
    /// 开启Usb设备数据监听
    /// </summary>
    /// <param name="deviceId">设备Id</param>
    /// <param name="interfaceIndex">接口下标</param>
    /// <param name="endpointIndex">端点下标</param>
    /// <returns></returns>
    public StartListeningResult StartListening(string deviceId, int interfaceIndex, int endpointIndex, int screenWidth, int screenHeight)
    {
        if (string.IsNullOrEmpty(deviceId))
        {
            return new StartListeningResult() { success = false, error = "deviceId 不能为空" };
        }
        var resultJson = CallControllerStatic<string>("startListening", deviceId, interfaceIndex, endpointIndex);
        var result = JsonConvert.DeserializeObject<StartListeningResult>(resultJson);
        return result;
    }
    public StartListeningResult StartListening(string deviceId, int screenWidth, int screenHeight)
    {
        // 默认使用0号位接口配置配置、0号位端点配置
        return StartListening(deviceId, 0, 0, screenWidth, screenHeight);
    }

    /// <summary>
    /// 停止Usb设备数据监听
    /// </summary>
    /// <param name="deviceId">设备Id</param>
    /// <returns></returns>
    public bool StopListening(string deviceId)
    {
        if (string.IsNullOrEmpty(deviceId))
            return false;
        var isSuccess = CallControllerStatic<bool>("stopListening", deviceId);
        return isSuccess;
    }

    /// <summary>
    /// 检查Usb设备是否正在监听
    /// </summary>
    /// <param name="deviceId">设备Id</param>
    /// <returns></returns>
    public bool IsListening(string deviceId)
    {
        if (string.IsNullOrEmpty(deviceId))
        {
            return false;
        }
        return CallControllerStatic<bool>("isListening", deviceId);
    }

    void StopAllListening()
    {
        Debug.LogError("取消监听");
        foreach (var temp in GetUsbTouchDeviceIds())
        {
            if (IsListening(temp))
                StopListening(temp);
        }
    }

    /// <summary>
    /// 释放Usb控制器资源
    /// </summary>
    public void Shutdown()
    {
        CallControllerStatic("shutdown");
    }

    private T CallControllerStatic<T>(string methodName, params object[] args)
    {
        if (!EnsureAndroid())
        {
            return default;
        }
        try
        {
            return sUsbControllerClass.CallStatic<T>(methodName, args);
        }
        catch (AndroidJavaException e)
        {
            Debug.LogError($"UsbController.{methodName} call failed: {e.Message}");
            return default;
        }
    }
    private void CallControllerStatic(string methodName)
    {
        if (!EnsureAndroid())
        {
            return;
        }
        try
        {
            sUsbControllerClass.CallStatic(methodName);
        }
        catch (AndroidJavaException e)
        {
            Debug.LogError($"UsbController.{methodName} call failed: {e.Message}");
            return;
        }
    }

    private bool EnsureAndroid()
    {
        if (Application.platform != RuntimePlatform.Android)
        {
            return false;
        }
        if (sUsbControllerClass == null)
        {
            return false;
        }
        return true;
    }
    #endregion

    #endregion
}
