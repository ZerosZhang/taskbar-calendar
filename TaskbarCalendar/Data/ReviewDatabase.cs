using System;
using System.Collections.Generic;
using System.Globalization;
using Microsoft.Data.Sqlite;

namespace TaskbarCalendar.Data;

/// <summary>
/// 复习知识点的本地表和同步元数据，与时光序缓存表同库不同表。
/// </summary>
public sealed class ReviewDatabase
{
    private const string DateFormat = "yyyy-MM-dd";

    private readonly string DatabasePath;

    public ReviewDatabase(string _database_path)
    {
        DatabasePath = _database_path;
    }

    public void Initialize()
    {
        using SqliteConnection _connection = Open();
        using SqliteCommand _command = _connection.CreateCommand();
        _command.CommandText = """
            CREATE TABLE IF NOT EXISTS review_point (
                title          TEXT PRIMARY KEY,
                content_html   TEXT    NOT NULL,
                content_hash   TEXT    NOT NULL,
                created_date   TEXT    NOT NULL,
                next_due_date  TEXT,
                memo_id        TEXT,
                synced_hash    TEXT    NOT NULL DEFAULT '',
                removed        INTEGER NOT NULL DEFAULT 0
            );

            CREATE TABLE IF NOT EXISTS review_meta (
                key   TEXT PRIMARY KEY,
                value TEXT NOT NULL
            );
            """;
        _command.ExecuteNonQuery();
    }

    /// <summary>
    /// 用一次导入的结果更新本地表：新增、改内容、标记删除。
    /// </summary>
    public (int Added, int Updated, int Removed) ApplyImport(
        IReadOnlyList<ReviewPoint> _parsed, DateOnly _today)
    {
        using SqliteConnection _connection = Open();
        using SqliteTransaction _transaction = _connection.BeginTransaction();

        Dictionary<string, ReviewPoint> _existing = new(StringComparer.Ordinal);
        using (SqliteCommand _list = _connection.CreateCommand())
        {
            _list.Transaction = _transaction;
            _list.CommandText = "SELECT title, content_hash, memo_id, removed FROM review_point";
            using SqliteDataReader _reader = _list.ExecuteReader();
            while (_reader.Read())
            {
                _existing[_reader.GetString(0)] = new ReviewPoint
                {
                    Title = _reader.GetString(0),
                    ContentHash = _reader.GetString(1),
                    MemoId = _reader.IsDBNull(2) ? null : _reader.GetString(2),
                    Removed = _reader.GetInt32(3) != 0
                };
            }
        }

        string _today_text = _today.ToString(DateFormat, CultureInfo.InvariantCulture);
        string _first_due = _today.AddDays(1).ToString(DateFormat, CultureInfo.InvariantCulture);
        HashSet<string> _seen = new(StringComparer.Ordinal);
        int _added = 0;
        int _updated = 0;
        int _removed = 0;

        foreach (ReviewPoint _point in _parsed)
        {
            if (_seen.Add(_point.Title) is false)
            {
                continue;
            }

            if (_existing.TryGetValue(_point.Title, out ReviewPoint? _old) is false)
            {
                Execute(_connection, _transaction, """
                    INSERT INTO review_point (title, content_html, content_hash, created_date, next_due_date, memo_id, synced_hash, removed)
                    VALUES ($title, $html, $hash, $created, $due, NULL, '', 0)
                    """,
                    ("$title", _point.Title), ("$html", _point.ContentHtml), ("$hash", _point.ContentHash),
                    ("$created", _today_text), ("$due", _first_due));
                _added++;
                continue;
            }

            if (_old.Removed)
            {
                // - 删除后又加回来：当作新知识点重新开始曲线，沿用原来的备忘录
                Execute(_connection, _transaction, """
                    UPDATE review_point
                    SET content_html = $html, content_hash = $hash, created_date = $created, next_due_date = $due,
                        synced_hash = '', removed = 0
                    WHERE title = $title
                    """,
                    ("$title", _point.Title), ("$html", _point.ContentHtml), ("$hash", _point.ContentHash),
                    ("$created", _today_text), ("$due", _first_due));
                _updated++;
                continue;
            }

            if (string.Equals(_old.ContentHash, _point.ContentHash, StringComparison.Ordinal) is false)
            {
                Execute(_connection, _transaction,
                    "UPDATE review_point SET content_html = $html, content_hash = $hash WHERE title = $title",
                    ("$title", _point.Title), ("$html", _point.ContentHtml), ("$hash", _point.ContentHash));
                _updated++;
            }
        }

        foreach (KeyValuePair<string, ReviewPoint> _pair in _existing)
        {
            if (_pair.Value.Removed || _seen.Contains(_pair.Key))
            {
                continue;
            }

            Execute(_connection, _transaction,
                "UPDATE review_point SET removed = 1, next_due_date = NULL WHERE title = $title",
                ("$title", _pair.Key));
            _removed++;
        }

        _transaction.Commit();
        return (_added, _updated, _removed);
    }

    public List<ReviewPoint> GetAll(bool _include_removed = false)
    {
        using SqliteConnection _connection = Open();
        using SqliteCommand _command = _connection.CreateCommand();
        _command.CommandText = """
            SELECT title, content_html, content_hash, created_date, next_due_date, memo_id, synced_hash, removed
            FROM review_point
            """ + (_include_removed ? "" : " WHERE removed = 0") + " ORDER BY title";

        List<ReviewPoint> _points = [];
        using SqliteDataReader _reader = _command.ExecuteReader();
        while (_reader.Read())
        {
            _points.Add(new ReviewPoint
            {
                Title = _reader.GetString(0),
                ContentHtml = _reader.GetString(1),
                ContentHash = _reader.GetString(2),
                CreatedDate = _reader.GetString(3),
                NextDueDate = _reader.IsDBNull(4) ? null : _reader.GetString(4),
                MemoId = _reader.IsDBNull(5) ? null : _reader.GetString(5),
                SyncedHash = _reader.GetString(6),
                Removed = _reader.GetInt32(7) != 0
            });
        }

        return _points;
    }

    public void UpdateMemoLink(string _title, string _memo_id, string _synced_hash)
    {
        Execute("UPDATE review_point SET memo_id = $memo, synced_hash = $hash WHERE title = $title",
            ("$title", _title), ("$memo", _memo_id), ("$hash", _synced_hash));
    }

    public void UpdateSyncedHash(string _title, string _synced_hash)
    {
        Execute("UPDATE review_point SET synced_hash = $hash WHERE title = $title",
            ("$title", _title), ("$hash", _synced_hash));
    }

    public void UpdateNextDue(string _title, string? _next_due)
    {
        Execute("UPDATE review_point SET next_due_date = $due WHERE title = $title",
            ("$title", _title), ("$due", (object?)_next_due ?? DBNull.Value));
    }

    public void DeletePoint(string _title)
    {
        Execute("DELETE FROM review_point WHERE title = $title", ("$title", _title));
    }

    public string? GetMeta(string _key)
    {
        using SqliteConnection _connection = Open();
        using SqliteCommand _command = _connection.CreateCommand();
        _command.CommandText = "SELECT value FROM review_meta WHERE key = $key";
        _command.Parameters.AddWithValue("$key", _key);
        return _command.ExecuteScalar() as string;
    }

    public void SetMeta(string _key, string _value)
    {
        Execute("""
            INSERT INTO review_meta (key, value) VALUES ($key, $value)
            ON CONFLICT(key) DO UPDATE SET value = excluded.value
            """,
            ("$key", _key), ("$value", _value));
    }

    public int CountActive()
    {
        using SqliteConnection _connection = Open();
        using SqliteCommand _command = _connection.CreateCommand();
        _command.CommandText = "SELECT COUNT(*) FROM review_point WHERE removed = 0";
        return Convert.ToInt32(_command.ExecuteScalar() ?? 0);
    }

    private void Execute(string _sql, params (string Name, object Value)[] _parameters)
    {
        using SqliteConnection _connection = Open();
        Execute(_connection, null, _sql, _parameters);
    }

    private static void Execute(
        SqliteConnection _connection, SqliteTransaction? _transaction, string _sql,
        params (string Name, object Value)[] _parameters)
    {
        using SqliteCommand _command = _connection.CreateCommand();
        _command.Transaction = _transaction;
        _command.CommandText = _sql;
        foreach ((string _name, object _value) in _parameters)
        {
            _command.Parameters.AddWithValue(_name, _value);
        }

        _command.ExecuteNonQuery();
    }

    private SqliteConnection Open()
    {
        SqliteConnectionStringBuilder _builder = new()
        {
            DataSource = DatabasePath,
            Mode = SqliteOpenMode.ReadWriteCreate,
            Cache = SqliteCacheMode.Shared
        };

        SqliteConnection _connection = new(_builder.ToString());
        _connection.Open();
        return _connection;
    }
}
