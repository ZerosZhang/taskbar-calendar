using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using TaskbarCalendar.Data;

namespace TaskbarCalendar.Services;

/// <summary>
/// 复习知识点 → 时光序备忘录的同步：扫描 Obsidian 仓库中带标签的文档更新本地表；每天一次把本地知识点推到
/// 时光序备忘录，并把当天到期的置顶。删除的备忘录只要文档还在仓库里就会重新创建。
/// </summary>
public sealed class ReviewSyncService : IDisposable
{
    private const string DateFormat = "yyyy-MM-dd";

    private const string MetaSourcePath = "source_path";

    private const string MetaLastSyncDate = "last_sync_date";

    /// <summary>
    /// 复习曲线：从首次导入当天起算，第 1、2、4、7、15、30 天，之后每次翻倍。
    /// </summary>
    private static readonly int[] CurveOffsets = BuildCurveOffsets();

    private readonly AppSettings Settings;

    private readonly ReviewDatabase Database;

    private readonly SgxClient Client;

    private readonly SemaphoreSlim Gate = new(1, 1);

    public ReviewSyncService(AppSettings _settings, ReviewDatabase _database, SgxClient _client)
    {
        Settings = _settings;
        Database = _database;
        Client = _client;
    }

    /// <summary>
    /// 扫描 Obsidian 仓库中 frontmatter 带指定标签的文档，导入本地表，返回新增/更新/移除条数；不访问网络。
    /// </summary>
    public (bool Ok, string Message) ImportVault(string _vault_path, string _tag)
    {
        try
        {
            if (Directory.Exists(_vault_path) is false)
            {
                return (false, "仓库目录不存在");
            }

            string _normalized_tag = _tag.Trim().TrimStart('#').Trim();
            if (_normalized_tag.Length == 0)
            {
                return (false, "请先填写要扫描的标签");
            }

            List<ReviewPoint> _points = ReviewVaultScanner.Scan(_vault_path, _normalized_tag);
            if (_points.Count == 0)
            {
                return (false, $"仓库里没有找到带 #{_normalized_tag} 标签的文档");
            }

            (int _added, int _updated, int _removed) = Database.ApplyImport(_points, DateOnly.FromDateTime(DateTime.Today));
            Database.SetMeta(MetaSourcePath, _vault_path);
            // - 刚导入了新内容，清掉当天同步标记，让紧接着的同步把改动推到时光序
            Database.SetMeta(MetaLastSyncDate, "");
            string _message = $"扫描完成：共 {_points.Count} 篇，新增 {_added}，更新 {_updated}，移除 {_removed}";
            AppLog.Write($"复习备忘{_message}");
            return (true, _message);
        }
        catch (Exception _ex) when (_ex is IOException or UnauthorizedAccessException)
        {
            AppLog.Write($"扫描复习文档失败：{_ex.Message}");
            return (false, $"扫描失败：{_ex.Message}");
        }
    }

    public string VaultPath => Settings.ReviewVaultPath;

    public string Tag => Settings.ReviewTag;

    public void SaveVaultConfig(string _vault_path, string _tag)
    {
        Settings.ReviewVaultPath = _vault_path.Trim();
        Settings.ReviewTag = _tag.Trim().TrimStart('#').Trim();
        new SettingsStore().Save(Settings);
    }

    public DateOnly? LastSyncDate
    {
        get
        {
            string? _value = Database.GetMeta(MetaLastSyncDate);
            return DateOnly.TryParseExact(_value, DateFormat, CultureInfo.InvariantCulture, DateTimeStyles.None, out DateOnly _date)
                ? _date
                : null;
        }
    }

    /// <summary>
    /// 当天第一次调用时执行完整同步；当天已同步过则直接跳过。
    /// </summary>
    public async Task<(bool Ok, string Message)> SyncDailyAsync(CancellationToken _cancellation = default)
    {
        await Gate.WaitAsync(_cancellation);
        try
        {
            DateOnly _today = DateOnly.FromDateTime(DateTime.Today);
            if (LastSyncDate == _today && IsFullySynced())
            {
                return (true, "今天已同步过复习备忘");
            }

            string? _token = ResolveToken();
            if (string.IsNullOrEmpty(_token))
            {
                return (false, "未找到时光序登录信息，无法同步复习备忘");
            }

            if (Database.GetAll(true).Count == 0)
            {
                // ! 还不能标记今天已同步：否则当天导入后会被当成已完成而跳过
                return (true, "没有需要同步的复习知识点");
            }

            (string _folder_id, string _folder_name) = await Client.ResolveMemoFolderAsync(_token, _cancellation);
            List<MemoSummary> _memos = await Client.ListMemosAsync(_token, _folder_id, _cancellation);
            Dictionary<string, MemoSummary> _by_id = _memos.ToDictionary(_memo => _memo.Id, StringComparer.Ordinal);
            Dictionary<string, MemoSummary> _by_title = new(StringComparer.Ordinal);
            foreach (MemoSummary _memo in _memos)
            {
                _by_title.TryAdd(_memo.Title, _memo);
            }

            int _created = 0;
            int _updated = 0;
            int _pinned = 0;
            int _trashed = 0;
            string? _first_due_memo_id = null;

            foreach (ReviewPoint _point in Database.GetAll(true))
            {
                if (_point.Removed)
                {
                    if (string.IsNullOrEmpty(_point.MemoId) is false && _by_id.ContainsKey(_point.MemoId))
                    {
                        await Client.TrashMemoAsync(_token, _point.MemoId, _cancellation);
                        _trashed++;
                    }

                    Database.DeletePoint(_point.Title);
                    continue;
                }

                bool _exists = string.IsNullOrEmpty(_point.MemoId) is false && _by_id.ContainsKey(_point.MemoId);
                if (_exists is false && _by_title.TryGetValue(_point.Title, out MemoSummary _same_title))
                {
                    // - 本地没有关联（换了电脑/重建库）但时光序里已有同名备忘：接管并刷新正文
                    await Client.UpdateMemoAsync(_token, _folder_id, _same_title.Id, _point.Title, _point.ContentHtml, _cancellation);
                    Database.UpdateMemoLink(_point.Title, _same_title.Id, _point.ContentHash);
                    _point.MemoId = _same_title.Id;
                    _point.SyncedHash = _point.ContentHash;
                    _exists = true;
                    _updated++;
                }
                else if (_exists is false)
                {
                    // - 本地没有关联，或用户把时光序里的备忘录删了：重新创建
                    string _memo_id = await Client.CreateMemoAsync(_token, _folder_id, _point.Title, _point.ContentHtml, _cancellation);
                    Database.UpdateMemoLink(_point.Title, _memo_id, _point.ContentHash);
                    _by_id[_memo_id] = new MemoSummary(_memo_id, _point.Title, false);
                    _by_title[_point.Title] = new MemoSummary(_memo_id, _point.Title, false);
                    _point.MemoId = _memo_id;
                    _point.SyncedHash = _point.ContentHash;
                    _created++;
                }
                else if (string.Equals(_point.SyncedHash, _point.ContentHash, StringComparison.Ordinal) is false)
                {
                    await Client.UpdateMemoAsync(_token, _folder_id, _point.MemoId!, _point.Title, _point.ContentHtml, _cancellation);
                    Database.UpdateSyncedHash(_point.Title, _point.ContentHash);
                    _point.SyncedHash = _point.ContentHash;
                    _updated++;
                }

                if (IsDue(_point, _today))
                {
                    _first_due_memo_id ??= _point.MemoId;
                    if (_by_id[_point.MemoId!].Top is false)
                    {
                        await Client.PinMemoAsync(_token, _point.MemoId!, true, _cancellation);
                        _pinned++;
                    }

                    DateOnly? _created_date = ParseDate(_point.CreatedDate);
                    DateOnly? _next = _created_date is null ? null : ComputeNextDue(_created_date.Value, _today);
                    Database.UpdateNextDue(_point.Title, _next?.ToString(DateFormat, CultureInfo.InvariantCulture));
                }
            }

            // - 有到期内容时，给第一条到期的备忘录设一个 5 分钟后的提醒，提醒去时光序看置顶
            string _remind_text = "";
            if (_first_due_memo_id is not null)
            {
                DateTime _remind_at = DateTime.Now.AddMinutes(5);
                await Client.SetMemoRemindAsync(_token, _first_due_memo_id, _remind_at, _cancellation);
                _remind_text = $"，提醒 {_remind_at:HH:mm}";
            }

            Database.SetMeta(MetaLastSyncDate, _today.ToString(DateFormat, CultureInfo.InvariantCulture));
            string _message = $"复习备忘已同步到时光序「{_folder_name}」：新建 {_created}，更新 {_updated}，置顶 {_pinned}，移除 {_trashed}{_remind_text}";
            AppLog.Write(_message);
            return (true, _message);
        }
        catch (OperationCanceledException)
        {
            return (false, "复习备忘同步已取消");
        }
        catch (SgxException _ex)
        {
            AppLog.Write($"复习备忘同步失败：{_ex.Message}");
            return (false, $"复习备忘同步失败：{_ex.Message}");
        }
        catch (Exception _ex)
        {
            AppLog.Write($"复习备忘同步失败：{_ex}");
            return (false, $"复习备忘同步失败：{_ex.Message}");
        }
        finally
        {
            Gate.Release();
        }
    }

    /// <summary>
    /// 当天的同步是否真的全部完成了：没有待移除的，且每条都关联了备忘录、正文也是最新的。
    /// 防止启动时还没有导入数据就误标「今天已同步」。
    /// </summary>
    private bool IsFullySynced()
    {
        foreach (ReviewPoint _point in Database.GetAll(true))
        {
            if (_point.Removed
                || string.IsNullOrEmpty(_point.MemoId)
                || string.Equals(_point.SyncedHash, _point.ContentHash, StringComparison.Ordinal) is false)
            {
                return false;
            }
        }

        return true;
    }

    private static bool IsDue(ReviewPoint _point, DateOnly _today)
    {
        if (_point.NextDueDate is null)
        {
            return false;
        }

        DateOnly? _due = ParseDate(_point.NextDueDate);
        return _due is not null && _due.Value <= _today;
    }

    private static DateOnly? ParseDate(string _text)
    {
        return DateOnly.TryParseExact(_text, DateFormat, CultureInfo.InvariantCulture, DateTimeStyles.None, out DateOnly _date)
            ? _date
            : null;
    }

    /// <summary>
    /// 下一个复习日：在曲线里找第一个严格晚于今天的日期；超出最后节点返回 null。
    /// </summary>
    public static DateOnly? ComputeNextDue(DateOnly _created, DateOnly _after)
    {
        foreach (int _offset in CurveOffsets)
        {
            DateOnly _date = _created.AddDays(_offset);
            if (_date > _after)
            {
                return _date;
            }
        }

        return null;
    }

    private static int[] BuildCurveOffsets()
    {
        List<int> _offsets = [1, 2, 4, 7, 15, 30];
        int _last = 30;
        while (_last < 3650)
        {
            _last *= 2;
            _offsets.Add(Math.Min(_last, 3650));
        }

        return [.. _offsets];
    }

    private string? ResolveToken()
    {
        if (string.IsNullOrWhiteSpace(Settings.SgxTokenOverride) is false)
        {
            return Settings.SgxTokenOverride.Trim();
        }

        return SgxTokenReader.ReadLatest()?.Token;
    }

    public void Dispose()
    {
        Gate.Dispose();
    }
}
