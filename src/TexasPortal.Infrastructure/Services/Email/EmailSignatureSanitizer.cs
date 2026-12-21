using System;
using System.Net;
using System.Text.RegularExpressions;

namespace TexasPortal.Infrastructure.Services.Email;

public static partial class EmailSignatureSanitizer
{
    [GeneratedRegex(@"<(script|iframe|object|embed|form)\b[^>]*>[\s\S]*?</\1>", RegexOptions.IgnoreCase | RegexOptions.Compiled)]
    private static partial Regex DangerousBlockTagRegex();

    [GeneratedRegex(@"<(script|iframe|object|embed|form|meta|link|base)\b[^>]*\/?>", RegexOptions.IgnoreCase | RegexOptions.Compiled)]
    private static partial Regex DangerousSingleTagRegex();

    [GeneratedRegex(@"\s+on[a-z0-9_-]+\s*=\s*(?:""[^""]*""|'[^']*'|[^\s>]+)", RegexOptions.IgnoreCase | RegexOptions.Compiled)]
    private static partial Regex EventHandlerAttrRegex();

    [GeneratedRegex(@"(href|src)\s*=\s*([""'])\s*(?:javascript|vbscript|data\s*:\s*text\/html)\s*:[^""']*\2", RegexOptions.IgnoreCase | RegexOptions.Compiled)]
    private static partial Regex DangerousUrlAttrQuotedRegex();

    [GeneratedRegex(@"(href|src)\s*=\s*(?:javascript|vbscript)\s*:[^\s>]+", RegexOptions.IgnoreCase | RegexOptions.Compiled)]
    private static partial Regex DangerousUrlAttrUnquotedRegex();

    [GeneratedRegex(@"expression\s*\(", RegexOptions.IgnoreCase | RegexOptions.Compiled)]
    private static partial Regex CssExpressionRegex();

    [GeneratedRegex(@"<br\s*\/?>", RegexOptions.IgnoreCase | RegexOptions.Compiled)]
    private static partial Regex BrTagRegex();

    [GeneratedRegex(@"<\/(?:p|div|tr|li|h[1-6]|table|blockquote)>", RegexOptions.IgnoreCase | RegexOptions.Compiled)]
    private static partial Regex BlockClosingTagRegex();

    [GeneratedRegex(@"<style\b[^>]*>[\s\S]*?</style>", RegexOptions.IgnoreCase | RegexOptions.Compiled)]
    private static partial Regex StyleBlockRegex();

    [GeneratedRegex(@"<[^>]+>", RegexOptions.Compiled)]
    private static partial Regex AnyHtmlTagRegex();

    [GeneratedRegex(@"[ \t]+\r?\n", RegexOptions.Compiled)]
    private static partial Regex TrailingSpacePerLineRegex();

    [GeneratedRegex(@"\n{3,}", RegexOptions.Compiled)]
    private static partial Regex ExcessiveNewlinesRegex();

    public static string SanitizeHtml(string? html)
    {
        if (string.IsNullOrWhiteSpace(html))
            return string.Empty;

        var cleaned = DangerousBlockTagRegex().Replace(html, string.Empty);
        cleaned = DangerousSingleTagRegex().Replace(cleaned, string.Empty);
        cleaned = EventHandlerAttrRegex().Replace(cleaned, string.Empty);
        cleaned = DangerousUrlAttrQuotedRegex().Replace(cleaned, "$1=\"#\"");
        cleaned = DangerousUrlAttrUnquotedRegex().Replace(cleaned, "$1=\"#\"");
        cleaned = CssExpressionRegex().Replace(cleaned, string.Empty);

        return cleaned.Trim();
    }

    public static string ToPlainText(string? html)
    {
        if (string.IsNullOrWhiteSpace(html))
            return string.Empty;

        var text = StyleBlockRegex().Replace(html, string.Empty);
        text = BrTagRegex().Replace(text, "\n");
        text = BlockClosingTagRegex().Replace(text, "\n");
        text = AnyHtmlTagRegex().Replace(text, string.Empty);
        text = WebUtility.HtmlDecode(text).Replace("\r\n", "\n").Replace('\u00A0', ' ');
        text = TrailingSpacePerLineRegex().Replace(text, "\n");
        text = ExcessiveNewlinesRegex().Replace(text, "\n\n");

        return text.Trim();
    }
}
