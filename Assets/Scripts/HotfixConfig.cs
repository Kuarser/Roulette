/// <summary>
/// 启动期热更/加载策略开关（AOT 程序集，随 APK 生效）。
/// </summary>
public static class HotfixConfig
{
    /// <summary>
    /// 是否启用远程热更下载。StartUpConfig.url 目前指向 BaccaratPoker（其它项目），
    /// 远程版本或 DLL 与本工程/AOT 不匹配时会在加载 40% 处卡死，默认关闭；
    /// 换成轮盘自己的正式热更地址后再改为 true。
    /// </summary>
    public const bool UseRemoteUpdate = false;
}
