using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using static UsbTouchDataParser;

public class ScreenModel : BaseManager<ScreenModel>
{
    public enum ScreenMatchMode
    {
        MatchWidth,
        MatchHeight,
        MatchWidthOrHeight
    }

    public const float CheckInternal = 0.1f;
    private const float DefaultCameraSize = 5;

    public List<TouchAdaptation> touchAdaptationList;

    public Dictionary<int, Camera> displayCameraDic;

    /// <summary>
    /// 每个 display 一组触摸点：display → (touchId → TouchPoint)。
    /// 原先是 display0TouchPointDic / display1TouchPointDic 两个具名字典，结构性写死 2 屏；
    /// 改成嵌套字典以支持任意块屏（机柜三屏：topper 0 / 主游戏 1 / iDeck 2）。
    /// 读写一律经 GetTouchPointDic(display)，字典在首次访问时惰性创建。
    /// </summary>
    public Dictionary<int, Dictionary<int, TouchPoint>> touchPointDics =
        new Dictionary<int, Dictionary<int, TouchPoint>>();

    /// <summary>取某块屏的触摸点字典；不存在则创建空字典。</summary>
    public Dictionary<int, TouchPoint> GetTouchPointDic(int display)
    {
        Dictionary<int, TouchPoint> dic;
        if (!touchPointDics.TryGetValue(display, out dic) || dic == null)
        {
            dic = new Dictionary<int, TouchPoint>();
            touchPointDics[display] = dic;
        }
        return dic;
    }

    /// <summary>该屏是否已有触摸点字典（只读查询，不创建）。</summary>
    public bool HasTouchPointDic(int display)
    {
        return touchPointDics.ContainsKey(display) && touchPointDics[display] != null;
    }

    /// <summary>
    /// 存储已开启监听的设备，deviceId - 屏幕信息 的字典映射
    /// </summary>
    public Dictionary<string, TouchAdaptation> listeningDic = new Dictionary<string, TouchAdaptation>();

    public bool HasTouchAdaptations => touchAdaptationList != null && touchAdaptationList.Count > 0;


    public void InitScreenConfig(List<TouchAdaptationJson> screenJsonConfigs)
    {
        touchAdaptationList = new List<TouchAdaptation>();
        foreach (var jsonConfig in screenJsonConfigs)
        {
            TouchAdaptation touchAdaptation = new TouchAdaptation
            {
                display = jsonConfig.display,
                cullingMask = jsonConfig.cullingMask,
                screenHeight = jsonConfig.screenHeight,
                screenWidth = jsonConfig.screenWidth,
                rawMax = new Vector2(jsonConfig.rawMaxX, jsonConfig.rawMaxY),
                deviceId = jsonConfig.deviceId
            };
            touchAdaptationList.Add(touchAdaptation);
            Debug.LogWarning($"屏幕:Display{touchAdaptation.display},高:{touchAdaptation.screenHeight},宽:{touchAdaptation.screenWidth},rawMax:{touchAdaptation.rawMax},大屏协议:{touchAdaptation.UsesLargeTouchProtocol}");
        }
        touchAdaptationList.Sort((a, b) => a.display.CompareTo(b.display));
        VerifyAgainstDisplays();
    }

    /// <summary>
    /// 校验 screenConfig.json 声明的分辨率与系统实际渲染分辨率是否一致。
    /// 触摸坐标按配置的 screenWidth/Height 归一化；配置偏大时触点会超出实际屏幕，
    /// GraphicRaycaster 的视口判定把它当屏幕外丢弃，表现为整屏点不动且没有任何日志，
    /// 所以这里必须主动报错，把隐式契约变成显式断言。
    /// </summary>
    private void VerifyAgainstDisplays()
    {
        if (touchAdaptationList == null) return;
        foreach (TouchAdaptation adaptation in touchAdaptationList)
        {
            int display = adaptation.display;
            if (display < 0 || display >= Display.displays.Length)
            {
                Debug.LogError($"屏幕配置校验失败: Display{display} 不存在，" +
                    $"当前只有 {Display.displays.Length} 块屏。该屏触摸将完全不可用。");
                continue;
            }
            int actualWidth = Display.displays[display].systemWidth;
            int actualHeight = Display.displays[display].systemHeight;
            if (actualWidth == adaptation.screenWidth && actualHeight == adaptation.screenHeight)
                continue;
            Debug.LogError($"屏幕配置校验失败: Display{display} 配置为 " +
                $"{adaptation.screenWidth}x{adaptation.screenHeight}，" +
                $"实际为 {actualWidth}x{actualHeight}。" +
                $"配置偏大时该屏点击会被静默丢弃，请修改 screenConfig.json 后重新打包。");
        }
    }

    /// <summary>
    /// 获取到的触摸数据大于实际摄像机数量时,初始化摄像机(本项目暂不处理)
    /// </summary>
    public void InitCamera()
    {
        displayCameraDic = new Dictionary<int, Camera>();
        for (int i = 0; i < Camera.allCameras.Length; i++)
        {
            Camera cam = Camera.allCameras[i];
            displayCameraDic[cam.targetDisplay] = cam;
        }
        if (!HasTouchAdaptations) return;

        // Camera.main 只认「已启用且打了 MainCamera 标签」的相机，场景没就绪或没有这样的相机时它是 null，
        // 直接取 targetDisplay 会 NRE（RouletteGame 里同样取了 Camera.main，那边有判空）。
        Camera mainCamera = Camera.main;
        if (touchAdaptationList[0].display != 0 || mainCamera == null || mainCamera.targetDisplay != 0)
        {
            Debug.LogError(mainCamera == null
                ? "Display 0 must exist and be the main camera: no enabled camera is tagged MainCamera."
                : "Display 0 must exist and be the main camera.");
            return;
        }
    }

    private Camera CreateNewCamera(int display, int cullingMask, int screenWidth, int screenHeight)
    {
        string camName = $"Display{display + 1}Camera";

        GameObject cameraObject = new GameObject(camName);
        Camera camera = cameraObject.AddComponent<Camera>();

        camera.cullingMask = cullingMask;
        SetCameraResolution(camera, screenWidth, screenHeight, display);

        camera.depth = Camera.allCameras[Camera.allCamerasCount - 1].depth + 1;//1//设置比现有depth最大的摄像机的depth都大1
        camera.clearFlags = CameraClearFlags.SolidColor;
        camera.orthographic = true;
        camera.orthographicSize = DefaultCameraSize;
        camera.nearClipPlane = -30;
        camera.farClipPlane = 30;
        camera.useOcclusionCulling = false;

        camera.targetDisplay = display;

#if UNITY_5_4_OR_NEWER
        camera.stereoTargetEye = StereoTargetEyeMask.None;
#endif

#if UNITY_5_6_OR_NEWER
        camera.allowHDR = false;
        camera.allowMSAA = false;
#endif
        return camera;
    }

    private void SetCameraResolution(Camera camera, int screenWidth, int screenHeight, int display)//设置摄像机的分辩率
    {
        if (display == 0)
        {
            SetContentScaleFactor(camera, screenWidth, screenHeight, ScreenMatchMode.MatchHeight);
            return;
        }
    }

    private void SetContentScaleFactor(Camera camera, int screenWidth, int screenHeight, ScreenMatchMode matchMode)
    {
        // 计算缩放因子
        float scaleFactor = 1.0f;

        switch (matchMode)
        {
            case ScreenMatchMode.MatchWidth:
                scaleFactor = (float)Screen.width / screenWidth;
                break;
            case ScreenMatchMode.MatchHeight:
                scaleFactor = (float)Screen.height / screenHeight;
                break;
            case ScreenMatchMode.MatchWidthOrHeight:
                float scaleX = (float)Screen.width / screenWidth;
                float scaleY = (float)Screen.height / screenHeight;
                scaleFactor = Mathf.Min(scaleX, scaleY);
                break;
        }

        // 应用缩放因子到摄像机的正交大小
        camera.orthographicSize = DefaultCameraSize / scaleFactor;
    }


    //计算 touchId（确保唯一性，避免与 Unity 原生 fingerId 0-4 冲突）
    public int GetTouchIdWithDisplay(int display, int touchId)
    {
        return 100 * (1 + display) + touchId;
    }
}
