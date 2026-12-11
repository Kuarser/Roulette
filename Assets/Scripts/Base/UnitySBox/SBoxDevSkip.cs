#if UNITY_EDITOR
using Hal;
using SBoxApi;
using UnityEngine;

/// <summary>
/// 编辑器专用：无 SBox 硬件时的启动旁路。
/// 算法卡是认证计量设备，所以整类只在编辑器编译；正式包里不残留任何旁路代码。
/// </summary>
public static class SBoxDevSkip
{
    /// <summary>PlayerPrefs 开关键名。</summary>
    private const string PrefKey = "SBoxDevSkipEnabled";

    /// <summary>模拟的分机号（沙箱 DeviceId）。</summary>
    public const int SimulatedMacId = 1;

    /// <summary>模拟的算法卡版本号，便于在机台信息里一眼看出当前是无硬件模式。</summary>
    public const string SimulatedVersion = "DEV-NO-SBOX";

    /// <summary>
    /// 是否走无硬件启动。默认开启，可用 Tools/Roulette/跳过 SBox 硬件检测 切换。
    /// </summary>
    public static bool Enabled
    {
        get { return PlayerPrefs.GetInt(PrefKey, 1) == 1; }
    }

    /// <summary>写入开关值，重启游戏后生效。</summary>
    public static void SetEnabled(bool enabled)
    {
        PlayerPrefs.SetInt(PrefKey, enabled ? 1 : 0);
        PlayerPrefs.Save();
        Debug.Log($"[SBoxDevSkip] 无硬件启动已{(enabled ? "开启" : "关闭")}，重新运行后生效。");
    }

    /// <summary>
    /// 初始化 SBox 通讯层。编辑器分支只会把设备标记为未连接并填充 connectDic，
    /// 不会访问 Android 端服务。必须先填字典，否则后续 Connected() 取不到键会抛异常。
    /// </summary>
    public static void PrepareCommunicationLayer()
    {
        SBoxIOStream.Init();
    }

    /// <summary>
    /// 构造一份默认算法卡配置，用来替代 20002 读配置回包。
    /// 取值都落在 IOCanvasModel 的合法区间内，只保证界面与流程能跑通，不代表任何真实赔率或派彩。
    /// </summary>
    public static SBoxConfData CreateDefaultConf()
    {
        return new SBoxConfData
        {
            result = 0,
            PwdType = 3,                        // 超级管理员权限，方便开发期直接进后台
            GameGear = 0,
            difficulty = 0,
            odds = 0,
            WinLock = 0,
            MachineId = 1,
            LineId = 1,
            TicketMode = 0,
            TicketValue = 1,
            scoreTicket = 1,                    // 退票换算的除数，必须 >= 1
            CoinValue = 100,                    // 投币比例，多处做除数，必须 > 0
            MaxBet = IOCanvasModel.MIN_MAX_BET,
            MinBet = IOCanvasModel.MIN_MIN_BET,
            CountDown = 15,
            MachineIdLock = 0,
            BetsMinOfJackpot = 0,
            JackpotStartValue = 0,
            LimitBetsWins = 3000,
            ReturnScore = 500,
            SwitchBetsUnitMin = 10,
            SwitchBetsUnitMid = 50,
            SwitchBetsUnitMax = 100,
            ScoreUpUnit = 1000,
            PrintMode = 0,                      // 不打印，避免没有打印机时报警
            ShowMode = 0,
            CheckTime = 30,
            OpenBoxTime = 30,
            PrintLevel = 0,
            PlayerWinLock = 100000,
            LostLock = 500000,
            LostLockCustom = 300000,
            PulseValue = 1,                     // 脉冲比例，0 会触发无效退票判定
            NewGameMode = 0,
            NetJackpot = 0,
            JackpotLevel = 0,
            CutOdds = IOCanvasModel.MIN_CUTODDS,
            // BetSwitch 保持全 0：UpdateBetSwitchFromConf 会自动回落到 DEFAULT_BET_SWITCH
        };
    }
}
#endif
