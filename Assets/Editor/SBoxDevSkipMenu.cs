using System.IO;
using UnityEditor;
using UnityEngine;

/// <summary>
/// SBox 硬件旁路的编辑器菜单开关。
/// 勾选状态写入 Assets/Resources/SBoxDevSkip.txt（1 开 / 0 关），该文本随包打进 resources.assets，
/// 因此打包结果直接由这里的当前选择决定。
/// </summary>
public static class SBoxDevSkipMenu
{
    private const string MenuPath = "Tools/Roulette/跳过 SBox 硬件检测";
    private const string ConfigAssetPath = "Assets/Resources/SBoxDevSkip.txt";

    [MenuItem(MenuPath, false, 1)]
    private static void ToggleEnabled()
    {
        bool enabled = !SBoxDevSkip.Enabled;
        Directory.CreateDirectory(Path.GetDirectoryName(ConfigAssetPath));
        File.WriteAllText(ConfigAssetPath, enabled ? "1\n" : "0\n");
        AssetDatabase.ImportAsset(ConfigAssetPath);
        Debug.Log($"[SBoxDevSkip] 无硬件启动已{(enabled ? "开启" : "关闭")}；" +
            "状态已写入 " + ConfigAssetPath + "，下次打包按此生效。");
    }

    [MenuItem(MenuPath, true)]
    private static bool ToggleEnabledValidate()
    {
        Menu.SetChecked(MenuPath, SBoxDevSkip.Enabled);
        return true;
    }
}
