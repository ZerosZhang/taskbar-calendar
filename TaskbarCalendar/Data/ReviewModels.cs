using System;

namespace TaskbarCalendar.Data;

/// <summary>
/// 一条需要按艾宾浩斯曲线复习的知识点，标题即唯一键。
/// </summary>
public sealed class ReviewPoint
{
    public string Title { get; set; } = "";

    /// <summary>
    /// 供时光序备忘录富文本使用的 HTML 正文。
    /// </summary>
    public string ContentHtml { get; set; } = "";

    public string ContentHash { get; set; } = "";

    /// <summary>
    /// 首次导入的日期 yyyy-MM-dd，复习日按它往后推算。
    /// </summary>
    public string CreatedDate { get; set; } = "";

    /// <summary>
    /// 下一个复习日 yyyy-MM-dd；已退出曲线时为 null。
    /// </summary>
    public string? NextDueDate { get; set; }

    /// <summary>
    /// 时光序里对应备忘录的 id，未创建时为 null。
    /// </summary>
    public string? MemoId { get; set; }

    /// <summary>
    /// 上一次成功推到时光序的正文哈希，用来判断内容是否有变化。
    /// </summary>
    public string SyncedHash { get; set; } = "";

    /// <summary>
    /// 已从 markdown 中删除，等待同步时移入回收站。
    /// </summary>
    public bool Removed { get; set; }
}
