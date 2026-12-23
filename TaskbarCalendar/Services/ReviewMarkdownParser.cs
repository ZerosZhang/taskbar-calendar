using System;
using System.Collections.Generic;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using TaskbarCalendar.Data;

namespace TaskbarCalendar.Services;

/// <summary>
/// 解析复习用 markdown：每个二级标题（## 标题）是一条知识点，标题下正文作为备忘录内容。
/// 正文里的 HTML 标签（如 font color）原样保留，markdown 列表转成对应的 HTML 列表。
/// </summary>
public static partial class ReviewMarkdownParser
{
    public static List<ReviewPoint> Parse(string _markdown)
    {
        string[] _lines = _markdown.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
        int _start = SkipFrontMatter(_lines);

        List<ReviewPoint> _points = [];
        string? _title = null;
        List<string> _body = [];

        void Flush()
        {
            if (_title is null)
            {
                return;
            }

            string _html = ToHtml(_body);
            if (_html.Length > 0)
            {
                _points.Add(new ReviewPoint
                {
                    Title = _title,
                    ContentHtml = _html,
                    ContentHash = Hash(_html)
                });
            }
        }

        for (int _i = _start; _i < _lines.Length; _i++)
        {
            string _line = _lines[_i];
            if (_line.StartsWith("## ", StringComparison.Ordinal) || _line.StartsWith("# ", StringComparison.Ordinal))
            {
                Flush();
                _title = _line.TrimStart('#').Trim();
                _body = [];
                continue;
            }

            if (_title is not null)
            {
                _body.Add(_line);
            }
        }

        Flush();
        return _points;
    }

    /// <summary>
    /// 解析单篇文档为一条知识点：跳过 frontmatter，正文整体转 HTML，标题用传入值（文件名）。
    /// </summary>
    public static ReviewPoint? ParseDocument(string _title, string _markdown)
    {
        string[] _lines = _markdown.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
        int _start = SkipFrontMatter(_lines);
        string _html = ToHtml([.. _lines[_start..]]);
        if (_html.Length == 0 || string.IsNullOrWhiteSpace(_title))
        {
            return null;
        }

        return new ReviewPoint
        {
            Title = _title.Trim(),
            ContentHtml = _html,
            ContentHash = Hash(_html)
        };
    }

    private static int SkipFrontMatter(string[] _lines)
    {
        if (_lines.Length == 0 || _lines[0].Trim() != "---")
        {
            return 0;
        }

        for (int _i = 1; _i < _lines.Length; _i++)
        {
            if (_lines[_i].Trim() == "---")
            {
                return _i + 1;
            }
        }

        return 0;
    }

    private static string ToHtml(List<string> _lines)
    {
        StringBuilder _html = new();
        List<string> _paragraph = [];
        string? _listTag = null;
        bool _has_gap = false;

        // - 时光序的富文本编辑器把 <p> 的间距清零了，空行要用一个空的 <p><br></p> 表示
        void BeginBlock()
        {
            if (_has_gap && _html.Length > 0)
            {
                _html.Append("<p><br></p>");
            }

            _has_gap = false;
        }

        void FlushParagraph()
        {
            if (_paragraph.Count == 0)
            {
                return;
            }

            BeginBlock();
            string _text = string.Join("<br>", _paragraph.ConvertAll(InlineToHtml));
            _html.Append("<p>").Append(_text).Append("</p>");
            _paragraph.Clear();
        }

        void CloseList()
        {
            if (_listTag is null)
            {
                return;
            }

            _html.Append("</").Append(_listTag).Append('>');
            _listTag = null;
        }

        foreach (string _raw in _lines)
        {
            string _line = _raw.TrimEnd();
            if (_line.Trim().Length == 0)
            {
                FlushParagraph();
                CloseList();
                if (_html.Length > 0)
                {
                    _has_gap = true;
                }

                continue;
            }

            Match _unordered = UnorderedItem().Match(_line);
            Match _ordered = OrderedItem().Match(_line);
            if (_unordered.Success || _ordered.Success)
            {
                FlushParagraph();
                string _tag = _unordered.Success ? "ul" : "ol";
                if (_listTag != _tag)
                {
                    CloseList();
                    BeginBlock();
                    _html.Append('<').Append(_tag).Append('>');
                    _listTag = _tag;
                }

                string _content = _unordered.Success ? _unordered.Groups[1].Value : _ordered.Groups[1].Value;
                _html.Append("<li>").Append(InlineToHtml(_content.Trim())).Append("</li>");
                _has_gap = false;
                continue;
            }

            CloseList();
            _paragraph.Add(_line.Trim());
        }

        FlushParagraph();
        CloseList();
        return _html.ToString();
    }

    /// <summary>
    /// 行内转换：去掉三个反引号/反引号代码标记，** 加粗转 strong，其余（含 font 等 HTML）保留。
    /// </summary>
    private static string InlineToHtml(string _text)
    {
        string _result = Backtick().Replace(_text, "$1");
        _result = Bold().Replace(_result, "<strong>$1</strong>");
        return _result;
    }

    private static string Hash(string _text)
    {
        byte[] _bytes = SHA256.HashData(Encoding.UTF8.GetBytes(_text));
        return Convert.ToHexString(_bytes);
    }

    [GeneratedRegex(@"^\s*[-*]\s+(.*)$")]
    private static partial Regex UnorderedItem();

    [GeneratedRegex(@"^\s*\d+\.\s+(.*)$")]
    private static partial Regex OrderedItem();

    [GeneratedRegex("`([^`]*)`")]
    private static partial Regex Backtick();

    [GeneratedRegex(@"\*\*([^*]+)\*\*")]
    private static partial Regex Bold();
}
