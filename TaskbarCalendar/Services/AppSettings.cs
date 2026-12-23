using System;

namespace TaskbarCalendar.Services;

/// <summary>
/// 用户设置，序列化到 <see cref="AppPaths.SettingsFile"/>。
/// </summary>
public sealed class AppSettings
{
    /// <summary>
    /// 点击拦截方式。
    /// </summary>
    public ClockHitTestMode HitTestMode { get; set; } = ClockHitTestMode.MouseHook;

    /// <summary>
    /// 手动指定的时光序 token；留空时自动读桌面端的登录信息。
    /// </summary>
    public string SgxTokenOverride { get; set; } = "";

    /// <summary>
    /// 复习标签所在的 Obsidian 仓库目录。
    /// </summary>
    public string ReviewVaultPath { get; set; } = "";

    /// <summary>
    /// 需要同步为复习知识点的 frontmatter 标签，不含 #。
    /// </summary>
    public string ReviewTag { get; set; } = "复习";
}
