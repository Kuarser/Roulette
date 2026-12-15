#if UNITY_ANDROID && !UNITY_EDITOR
using System;
using UnityEngine;

namespace RouletteDeluxe
{
    /// <summary>
    /// 机柜三屏原生输出桥（对应 Assets/Plugins/Android/roulette-displays.jar）。
    ///
    /// Android 上 Unity 只渲染自己的主窗口，副屏如果没有独立 Surface，系统就会把主屏镜像过去，
    /// 表现为"几块屏显示同样的元素、完全没有副屏 UI"。真正的挂接方式是：
    /// 原生侧开 android.app.Presentation 窗口，再用 UnityPlayer.displayChanged(slot, surface)
    /// 把该窗口的 Surface 交给 Unity，Unity 才会多出第 slot 号显示输出。
    ///
    /// slot 约定（与 jar 内一致，不可随意改）：slot 1 = 主游戏 original，slot 2 = iDeck。
    /// 因此三块内容的 Unity 显示索引是：第一屏 topper 0、第二屏主游戏 1、第三屏 iDeck 2。
    /// 第一屏是 Activity 主窗口，不需要 Presentation。
    ///
    /// 整类只在 Android 播放器里编译；编辑器无原生桥，走既有模拟/预览分支。
    /// </summary>
    internal static class RouletteDisplayBridge
    {
        private const string ClassName = "xyz.ideax.sandbox.plugin.roulette.RouletteDisplays";
        private static bool bound;

        /// <summary>挂接副屏输出。重复调用由原生侧做幂等处理。</summary>
        internal static void Bind(string receiver)
        {
            if (bound) return;
            try
            {
                using (var bridge = new AndroidJavaClass(ClassName))
                {
                    bridge.CallStatic("bind", receiver ?? "");
                    bound = true;
                    Debug.Log("ROULETTE_DISPLAY_BRIDGE: bind ok");
                }
            }
            catch (Exception error)
            {
                Debug.LogError("ROULETTE_DISPLAY_BRIDGE_FAILED: " + error);
            }
        }

        /// <summary>挂接副屏输出（无触摸接收器）。</summary>
        internal static void Bind() { Bind(""); }

        /// <summary>摘掉副屏输出。先摘 Surface 再关窗口的顺序在原生侧保证。</summary>
        internal static void Unbind()
        {
            if (!bound) return;
            bound = false;
            try
            {
                using (var bridge = new AndroidJavaClass(ClassName))
                {
                    bridge.CallStatic("unbind");
                    Debug.Log("ROULETTE_DISPLAY_BRIDGE: unbind ok");
                }
            }
            catch (Exception error)
            {
                Debug.LogError("ROULETTE_DISPLAY_BRIDGE_UNBIND_FAILED: " + error);
            }
        }

        /// <summary>iDeck 输出是否已挂上，用于判定副屏是否真的在显示内容。</summary>
        internal static bool DeckAttached()
        {
            try
            {
                using (var bridge = new AndroidJavaClass(ClassName))
                    return bridge.CallStatic<bool>("deckAttached");
            }
            catch (Exception error)
            {
                Debug.LogError("ROULETTE_DISPLAY_BRIDGE_QUERY_FAILED: " + error);
                return false;
            }
        }

        /// <summary>
        /// 原生侧槽位状态一行摘要（哪个 slot 挂到哪块 display、是否在显示）。
        /// 排查"副屏黑屏"时先看这一行：slot 为空说明 Presentation 没建起来，
        /// slot 有值但未显示说明窗口被系统拒绝或已被 dismiss。
        /// </summary>
        internal static string Status()
        {
            try
            {
                using (var bridge = new AndroidJavaClass(ClassName))
                    return bridge.CallStatic<string>("status");
            }
            catch (Exception error)
            {
                return "查询失败: " + error.Message;
            }
        }
    }
}
#endif
