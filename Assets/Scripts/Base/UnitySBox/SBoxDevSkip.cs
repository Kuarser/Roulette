using Hal;
using SBoxApi;
using System;
using UnityEngine;

/// <summary>
/// 无 SBox 硬件时的启动旁路。
/// 开关状态来自随包的 Resources/SBoxDevSkip.txt（内容 1 开 / 0 关）：编辑器用
/// Tools/Roulette/跳过 SBox 硬件检测 勾选写入，构建时该文本随包打进 resources.assets，实机按同一状态生效。
/// 用纯文本而不是 ScriptableObject，是因为本工程的热更程序集里声明的 SO 放进 Resources 后
/// 构建期脚本不在 AOT 内，反序列化可能丢脚本导致 Resources.Load 拿到 null。
/// 文本缺失或为 0 时完全走原始硬件流程，所以误发不会把旁路带上机台。
/// </summary>
public static class SBoxDevSkip
{
    /// <summary>Resources 下的开关文本名（不含扩展名）。</summary>
    private const string ConfigResourceName = "SBoxDevSkip";

    /// <summary>模拟的分机号（沙箱 DeviceId）。</summary>
    public const int SimulatedMacId = 1;

    /// <summary>模拟的算法卡版本号，便于在机台信息里一眼看出当前是无硬件模式。</summary>
    public const string SimulatedVersion = "DEV-NO-SBOX";

    /// <summary>
    /// 是否走无硬件启动。每次现读，避免编辑器里切换后仍拿到缓存值。
    /// </summary>
    public static bool Enabled
    {
        get
        {
#if SBOX_REQUIRE_HARDWARE
            // Hardware-only hotfixes must also work on older APKs containing a development flag.
            return false;
#else
            TextAsset config = Resources.Load<TextAsset>(ConfigResourceName);
            return config != null && config.text.Trim() == "1";
#endif
        }
    }

    /// <summary>
    /// 开关读取结果的描述，供启动日志判定“包里到底有没有带上配置、值是多少”。
    /// </summary>
    public static string DescribeState()
    {
#if SBOX_REQUIRE_HARDWARE
        return "SBOX_REQUIRE_HARDWARE (ignoring packaged development flag)";
#else
        TextAsset config = Resources.Load<TextAsset>(ConfigResourceName);
        if (config == null)
            return "Resources/" + ConfigResourceName + " 未打进包（按关闭处理）";
        return "Resources/" + ConfigResourceName + " 内容=\"" + config.text.Trim() + "\"";
#endif
    }

    /// <summary>
    /// 初始化 SBox 通讯层。编辑器分支只标记设备未连接；打包后要连 Android 端硬件服务，
    /// 而旁路的前提恰好是那套服务可能不存在，因此失败只记日志、不中断启动。
    /// 无论初始化是否成功都要把 connectDic 补齐，否则后续 Connected() 取不到键会抛 KeyNotFoundException。
    /// </summary>
    public static void PrepareCommunicationLayer()
    {
        try
        {
            SBoxIOStream.Init();
        }
        catch (Exception e)
        {
            Debug.LogWarning("[SBoxDevSkip] SBox 通讯层初始化失败，按无硬件继续: " + e.Message);
        }

        SBoxIOStream.connectDic[(int)SBoxIOStream.SBoxIODevice.SBOX_DEVICE_IDEA] = false;
        SBoxIOStream.connectDic[(int)SBoxIOStream.SBoxIODevice.SBOX_DEVICE_SANDBOX] = false;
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
