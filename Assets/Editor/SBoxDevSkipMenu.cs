using UnityEditor;
using UnityEngine;

/// <summary>
/// SBox 硬件旁路的编辑器菜单开关。开关值存在 PlayerPrefs 里，重启运行后生效。
/// </summary>
public static class SBoxDevSkipMenu
{
    private const string MenuPath = "Tools/Roulette/跳过 SBox 硬件检测";

    [MenuItem(MenuPath, false, 1)]
    private static void ToggleEnabled()
    {
        SBoxDevSkip.SetEnabled(!SBoxDevSkip.Enabled);
    }

    [MenuItem(MenuPath, true)]
    private static bool ToggleEnabledValidate()
    {
        Menu.SetChecked(MenuPath, SBoxDevSkip.Enabled);
        return true;
    }
}
