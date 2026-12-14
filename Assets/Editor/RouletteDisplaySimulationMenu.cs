#if UNITY_EDITOR
using UnityEditor;
using UnityEngine;

/// <summary>
/// 编辑器专用：假装机台有 N 块屏，让轮盘 iDeck / topper 的路由分支进入 dedicated
/// 状态，便于在没有第二块屏的开发机上调 UI。真正的副屏点灯必须在机台上验证。
/// 运行时读取的是 PlayerPrefs 键 RouletteSimulateDisplays（见 RouletteDiagnosticUGUI）。
/// </summary>
public static class RouletteDisplaySimulationMenu
{
    private const string PrefKey = "RouletteSimulateDisplays";

    [MenuItem("Tools/Roulette/模拟屏数/关闭模拟 (0)", false, 40)]
    private static void SimulateOff() { Set(0); }

    [MenuItem("Tools/Roulette/模拟屏数/模拟二屏 (2)", false, 41)]
    private static void SimulateTwo() { Set(2); }

    [MenuItem("Tools/Roulette/模拟屏数/模拟三屏 (3)", false, 42)]
    private static void SimulateThree() { Set(3); }

    [MenuItem("Tools/Roulette/模拟屏数/关闭模拟 (0)", true)]
    private static bool ValidateOff() { return Current > 0; }

    [MenuItem("Tools/Roulette/模拟屏数/模拟二屏 (2)", true)]
    private static bool ValidateTwo() { return Current != 2; }

    [MenuItem("Tools/Roulette/模拟屏数/模拟三屏 (3)", true)]
    private static bool ValidateThree() { return Current != 3; }

    private static int Current { get { return PlayerPrefs.GetInt(PrefKey, 0); } }

    private static void Set(int count)
    {
        PlayerPrefs.SetInt(PrefKey, count);
        PlayerPrefs.Save();
        Debug.Log(count == 0
            ? "轮盘模拟屏数已关闭，重新运行后回到真实 display 枚举。"
            : "轮盘模拟 " + count + " 块屏已开启，重新运行后生效；只跑路由分支，不会真的点亮副屏。");
    }
}
#endif
