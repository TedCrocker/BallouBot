using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using Discord;

namespace BallouBot.Tools.WowheadPreview;

/// <summary>
/// Renders a Discord <see cref="Embed"/> as a standalone HTML page that approximates how
/// Discord displays it (dark theme, coloured left border, thumbnail, ANSI code block).
/// </summary>
internal static class HtmlRenderer
{
    public static string Render(IReadOnlyList<Embed> embeds)
    {
        var sb = new StringBuilder();
        sb.AppendLine("<!doctype html><html><head><meta charset=\"utf-8\"><title>Wowhead embed preview</title>");
        sb.AppendLine("<style>");
        sb.AppendLine("body{background:#313338;color:#dbdee1;font-family:'gg sans','Segoe UI',Helvetica,Arial,sans-serif;padding:24px}");
        sb.AppendLine(".embed{display:grid;grid-template-columns:auto;max-width:520px;margin:0 0 16px;background:#2b2d31;border-left:4px solid #888;border-radius:4px;padding:8px 16px 16px 12px;position:relative}");
        sb.AppendLine(".thumb{position:absolute;top:8px;right:16px;width:64px;height:64px;border-radius:4px}");
        sb.AppendLine(".title{font-weight:600;font-size:16px;margin-top:8px;padding-right:80px}");
        sb.AppendLine(".title a{color:#00a8fc;text-decoration:none}.title a:hover{text-decoration:underline}");
        sb.AppendLine("pre{background:#1e1f22;border:1px solid #1a1b1e;border-radius:4px;padding:8px;margin:8px 0 0;white-space:pre-wrap;font:14px Consolas,'Courier New',monospace;color:#b5bac1}");
        sb.AppendLine(".plain{margin-top:8px;font-size:14px;word-break:break-all}.plain a{color:#00a8fc;text-decoration:none}");
        sb.AppendLine("</style></head><body>");

        foreach (var embed in embeds)
        {
            var color = embed.Color?.RawValue ?? 0x202225;
            sb.Append("<div class=\"embed\" style=\"border-left-color:#").Append(color.ToString("X6")).AppendLine("\">");

            if (embed.Thumbnail is { } thumb)
            {
                sb.Append("<img class=\"thumb\" src=\"").Append(WebUtility.HtmlEncode(thumb.Url)).AppendLine("\" alt=\"\">");
            }

            if (!string.IsNullOrEmpty(embed.Title))
            {
                var title = WebUtility.HtmlEncode(embed.Title);
                sb.Append("<div class=\"title\">");
                sb.Append(string.IsNullOrEmpty(embed.Url)
                    ? title
                    : $"<a href=\"{WebUtility.HtmlEncode(embed.Url)}\">{title}</a>");
                sb.AppendLine("</div>");
            }

            if (!string.IsNullOrWhiteSpace(embed.Description))
            {
                sb.AppendLine(RenderDescription(embed.Description));
            }

            sb.AppendLine("</div>");
        }

        sb.AppendLine("</body></html>");
        return sb.ToString();
    }

    private static readonly string[] PaletteColors =
    [
        "#4f545c", "#dc322f", "#859900", "#b58900", "#268bd2", "#d33682", "#2aa198", "#ffffff",
    ];

    private static string RenderDescription(string description)
    {
        // Split into ```ansi code blocks and the plain text around them (e.g. the URL line below).
        var sb = new StringBuilder();
        var pos = 0;
        foreach (Match block in Regex.Matches(description, @"```ansi\n(.*?)\n```", RegexOptions.Singleline))
        {
            AppendPlain(sb, description[pos..block.Index]);
            sb.Append("<pre>").Append(RenderAnsi(block.Groups[1].Value)).Append("</pre>");
            pos = block.Index + block.Length;
        }

        AppendPlain(sb, description[pos..]);
        return sb.ToString();
    }

    private static void AppendPlain(StringBuilder sb, string text)
    {
        text = text.Trim();
        if (text.Length == 0)
        {
            return;
        }

        var encoded = WebUtility.HtmlEncode(text).Replace("\n", "<br>");
        encoded = Regex.Replace(encoded, @"https?://[^\s<]+", m => $"<a href=\"{m.Value}\">{m.Value}</a>");
        sb.Append("<div class=\"plain\">").Append(encoded).Append("</div>");
    }

    /// <summary>
    /// Converts ANSI SGR sequences (reset, bold, 30-37 palette, 38;2;r;g;b true colour) to styled spans.
    /// </summary>
    private static string RenderAnsi(string text)
    {
        var sb = new StringBuilder();
        var open = false;
        var pos = 0;
        string? color = null;
        var bold = false;
        foreach (Match m in Regex.Matches(text, "\u001b\\[([\\d;]*)m"))
        {
            sb.Append(WebUtility.HtmlEncode(text[pos..m.Index]));
            pos = m.Index + m.Length;

            if (open)
            {
                sb.Append("</span>");
                open = false;
            }

            // Styles accumulate until a reset (0), as in a real terminal / Discord ANSI block.
            var codes = m.Groups[1].Value.Split(';', StringSplitOptions.RemoveEmptyEntries).Select(int.Parse).ToArray();
            if (codes.Length == 0 || codes[0] == 0)
            {
                color = null;
                bold = false;
            }

            for (var i = 0; i < codes.Length; i++)
            {
                if (codes[i] == 1) bold = true;
                else if (codes[i] is >= 30 and <= 37) color = PaletteColors[codes[i] - 30];
                else if (codes[i] == 38 && i + 4 < codes.Length && codes[i + 1] == 2)
                {
                    color = $"rgb({codes[i + 2]},{codes[i + 3]},{codes[i + 4]})";
                    i += 4;
                }
            }

            if (color is not null || bold)
            {
                sb.Append("<span style=\"")
                  .Append(color is null ? string.Empty : $"color:{color};")
                  .Append(bold ? "font-weight:bold;" : string.Empty)
                  .Append("\">");
                open = true;
            }
        }

        sb.Append(WebUtility.HtmlEncode(text[pos..]));
        if (open)
        {
            sb.Append("</span>");
        }

        return sb.ToString();
    }
}
