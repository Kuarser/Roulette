// 已废弃：SBox 旁路开关不再使用 ScriptableObject。
//
// 原因：Base/Game 都是 HybridCLR 热更程序集，热更程序集里声明的 SO 放进 Resources 后，
// 构建期脚本不在 AOT 内，资产反序列化可能丢脚本，Resources.Load 会拿到 null。
//
// 现用方案：Assets/Resources/SBoxDevSkip.txt（内容 1 开 / 0 关），由
// Tools/Roulette/跳过 SBox 硬件检测 菜单写入，纯文本不依赖脚本类型。
// 本文件可以安全删除。
