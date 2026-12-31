using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using Mids_Reborn.Core.Utils;

namespace Mids_Reborn.UI.Forms.ImportExportItems;

internal static class ForumPostPreview
{
    private static readonly Regex BbTag = new(@"\[(?:/?(?:b|i|u|list|size|color)(?:=""[^""]*"")?|\*)\]",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);

    internal static string Render(string source, ColorTheme theme, bool plainText)
    {
        var background = theme.DarkTheme ? "#101923" : "#ffffff";
        var foreground = theme.DarkTheme ? "#e8f1fa" : "#172331";
        var body = plainText ? $"<pre>{WebUtility.HtmlEncode(source)}</pre>" : RenderBbCode(source);
        return $$"""
            <!doctype html>
            <html><head><meta charset="utf-8">
            <meta http-equiv="Content-Security-Policy" content="default-src 'none'; style-src 'unsafe-inline'; base-uri 'none'; form-action 'none'">
            <style>
              :root { color-scheme: {{(theme.DarkTheme ? "dark" : "light")}}; }
              html, body { margin: 0; min-height: 100%; background: {{background}}; color: {{foreground}}; }
              body { font: 14px/1.5 'Segoe UI', sans-serif; padding: 22px 26px; overflow-wrap: anywhere; }
              article { white-space: pre-wrap; }
              pre { white-space: pre-wrap; word-break: break-word; font: 13px/1.45 Consolas, monospace; margin: 0; }
              ul { margin: 0; padding-left: 24px; }
              li { padding-left: 2px; }
              hr { border: 0; border-top: 1px solid #58718a; margin: 12px 0; }
              ::-webkit-scrollbar { width: 11px; }
              ::-webkit-scrollbar-track { background: {{background}}; }
              ::-webkit-scrollbar-thumb { background: #527ca5; border: 2px solid {{background}}; border-radius: 8px; }
            </style></head><body><article>{{body}}</article></body></html>
            """;
    }

    private static string RenderBbCode(string source)
    {
        var html = new StringBuilder(source.Length + 128);
        var cursor = 0;
        var listOpen = false;
        var itemOpen = false;
        foreach (Match match in BbTag.Matches(source))
        {
            html.Append(WebUtility.HtmlEncode(source.AsSpan(cursor, match.Index - cursor).ToString()));
            var tag = match.Value.ToLowerInvariant();
            if (tag == "[list]")
            {
                html.Append("<ul>");
                listOpen = true;
            }
            else if (tag == "[*]" && listOpen)
            {
                if (itemOpen) html.Append("</li>");
                html.Append("<li>");
                itemOpen = true;
            }
            else if (tag == "[/list]" && listOpen)
            {
                if (itemOpen) html.Append("</li>");
                html.Append("</ul>");
                listOpen = itemOpen = false;
            }
            else if (tag is "[b]" or "[i]" or "[u]") html.Append('<').Append(tag[1]).Append('>');
            else if (tag is "[/b]" or "[/i]" or "[/u]") html.Append("</").Append(tag[2]).Append('>');
            else if (tag.StartsWith("[color=\"#", StringComparison.Ordinal) &&
                     tag.Length is 17 or 19 && tag[^2] == '"' && tag[^1] == ']'
                     && tag.AsSpan(9, tag.Length - 11).ToString().All(Uri.IsHexDigit))
                html.Append("<span style=\"color:").Append(tag.AsSpan(8, tag.Length - 10)).Append("\">");
            else if (tag == "[/color]" || tag == "[/size]") html.Append("</span>");
            else if (tag.StartsWith("[size=\"", StringComparison.Ordinal) &&
                     int.TryParse(tag.AsSpan(7, tag.Length - 9), out var size))
                html.Append("<span style=\"font-size:").Append(Math.Clamp(size + 8, 10, 18)).Append("px\">");
            else html.Append(WebUtility.HtmlEncode(match.Value));
            cursor = match.Index + match.Length;
        }

        html.Append(WebUtility.HtmlEncode(source.AsSpan(cursor).ToString()));
        if (itemOpen) html.Append("</li>");
        if (listOpen) html.Append("</ul>");
        return html.ToString();
    }
}
