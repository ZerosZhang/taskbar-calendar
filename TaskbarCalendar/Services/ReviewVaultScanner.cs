using System;
using System.Collections.Generic;
using System.IO;
using TaskbarCalendar.Data;

namespace TaskbarCalendar.Services;

/// <summary>
/// 遍历 Obsidian 仓库，找出 frontmatter 的 tags 命中指定标签的 markdown，
/// 每个文档作为一条复习知识点，标题取文件名。
/// </summary>
public static class ReviewVaultScanner
{
    private static readonly string[] SkipFolders = [".obsidian", ".trash", ".git", ".stfolder", ".syncthing"];

    public static List<ReviewPoint> Scan(string _vault_path, string _tag)
    {
        List<ReviewPoint> _points = [];
        string _normalized_tag = NormalizeTag(_tag);
        if (_normalized_tag.Length == 0 || Directory.Exists(_vault_path) is false)
        {
            return _points;
        }

        Stack<string> _folders = new();
        _folders.Push(_vault_path);
        while (_folders.Count > 0)
        {
            string _folder = _folders.Pop();
            string[] _files;
            string[] _subfolders;
            try
            {
                _files = Directory.GetFiles(_folder, "*.md");
                _subfolders = Directory.GetDirectories(_folder);
            }
            catch (Exception _ex) when (_ex is IOException or UnauthorizedAccessException)
            {
                continue;
            }

            foreach (string _file in _files)
            {
                ReviewPoint? _point = TryReadPoint(_file, _normalized_tag);
                if (_point is not null)
                {
                    _points.Add(_point);
                }
            }

            foreach (string _subfolder in _subfolders)
            {
                if (Array.Exists(SkipFolders, _name => string.Equals(_name, Path.GetFileName(_subfolder), StringComparison.OrdinalIgnoreCase)) is false)
                {
                    _folders.Push(_subfolder);
                }
            }
        }

        return _points;
    }

    private static ReviewPoint? TryReadPoint(string _file, string _tag)
    {
        string _markdown;
        try
        {
            _markdown = File.ReadAllText(_file);
        }
        catch (Exception _ex) when (_ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }

        List<string> _tags = ParseFrontMatterTags(_markdown);
        if (MatchesTag(_tags, _tag) is false)
        {
            return null;
        }

        return ReviewMarkdownParser.ParseDocument(Path.GetFileNameWithoutExtension(_file), _markdown);
    }

    private static string NormalizeTag(string _tag)
    {
        return _tag.Trim().TrimStart('#').Trim();
    }

    /// <summary>
    /// 读取 frontmatter 里 tags / tag 的值，支持行内数组、逗号/空格分隔和块列表。
    /// </summary>
    private static List<string> ParseFrontMatterTags(string _markdown)
    {
        List<string> _tags = [];
        string[] _lines = _markdown.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
        if (_lines.Length == 0 || _lines[0].TrimStart('\uFEFF').Trim() != "---")
        {
            return _tags;
        }

        int _end = -1;
        for (int _i = 1; _i < _lines.Length; _i++)
        {
            string _line = _lines[_i].Trim();
            if (_line == "---" || _line == "...")
            {
                _end = _i;
                break;
            }
        }

        if (_end < 0)
        {
            return _tags;
        }

        for (int _i = 1; _i < _end; _i++)
        {
            if (IsTagKey(_lines[_i], out string _value) is false)
            {
                continue;
            }

            if (_value.Length > 0)
            {
                _tags.AddRange(SplitTags(_value));
                continue;
            }

            while (_i + 1 < _end)
            {
                string _next = _lines[_i + 1].Trim();
                if (_next.Length == 0)
                {
                    _i++;
                    continue;
                }

                if (_next.StartsWith("- ", StringComparison.Ordinal) is false)
                {
                    break;
                }

                _tags.AddRange(SplitTags(_next[2..]));
                _i++;
            }
        }

        return _tags;
    }

    private static bool IsTagKey(string _line, out string _value)
    {
        _value = "";
        if (_line.Length == 0 || char.IsWhiteSpace(_line[0]))
        {
            return false;
        }

        string _trimmed = _line.TrimEnd();
        if (_trimmed.StartsWith("tags:", StringComparison.OrdinalIgnoreCase))
        {
            _value = _trimmed[5..].Trim();
            return true;
        }

        if (_trimmed.StartsWith("tag:", StringComparison.OrdinalIgnoreCase))
        {
            _value = _trimmed[4..].Trim();
            return true;
        }

        return false;
    }

    private static IEnumerable<string> SplitTags(string _text)
    {
        string _clean = _text.Trim();
        if (_clean.StartsWith('['))
        {
            _clean = _clean.TrimStart('[').TrimEnd(']');
        }

        foreach (string _part in _clean.Split([',', ' ', '\t'], StringSplitOptions.RemoveEmptyEntries))
        {
            string _tag = NormalizeTag(_part.Trim('"', '\''));
            if (_tag.Length > 0)
            {
                yield return _tag;
            }
        }
    }

    /// <summary>
    /// 与 Obsidian 一致：标签相等或为其子标签（复习/xxx）都算命中，忽略大小写。
    /// </summary>
    private static bool MatchesTag(List<string> _tags, string _tag)
    {
        foreach (string _candidate in _tags)
        {
            string _normalized = NormalizeTag(_candidate);
            if (string.Equals(_normalized, _tag, StringComparison.OrdinalIgnoreCase)
                || _normalized.StartsWith(_tag + "/", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }
}
