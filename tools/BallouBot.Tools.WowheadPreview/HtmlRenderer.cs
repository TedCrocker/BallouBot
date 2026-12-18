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
        sb.AppendLine(".c33{color:#b58900}.c32{color:#859900}");
        sb.AppendLine("</style></head><body>");

        foreach (var embed in embeds)
        {
            var color = embed.Color?.RawValue ?? 0x202225;
            sb.Append("<div class=\"embed\" style=\"border-left-color:#").Append(color.ToString("X6")).AppendLine("\">");

            if (embed.Thumbnail is { } thumb)
            {
                sb.Append("<img class=\"thumb\" src=\"").Append(WebUtility.HtmlEncode(thumb.Url)).AppendLine("\" alt=\"\">");
            }

            var title = WebUtility.HtmlEncode(embed.Title ?? string.Empty);
            sb.Append("<div class=\"title\">");
            sb.Append(string.IsNullOrEmpty(embed.Url)
                ? title
                : $"<a href=\"{WebUtility.HtmlEncode(embed.Url)}\">{title}</a>");
            sb.AppendLine("</div>");

            if (!string.IsNullOrWhiteSpace(embed.Description))
            {
                sb.AppendLine(RenderDescription(embed.Description));
            }

            sb.AppendLine("</div>");
        }

        sb.AppendLine("</body></html>");
        return sb.ToString();
    }

    private static string RenderDescription(string description)
    {
        var match = Regex.Match(description, @"^```ansi\n(.*)\n```$", RegexOptions.Singleline);
        if (!match.Success)
        {
            return "<div>" + WebUtility.HtmlEncode(description).Replace("\n", "<br>") + "</div>";
        }

        var encoded = WebUtility.HtmlEncode(match.Groups[1].Value);
        encoded = Regex.Replace(encoded, "\u001b\\[(\\d+)m", m =>
            m.Groups[1].Value == "0" ? "</span>" : $"<span class=\"c{m.Groups[1].Value}\">");
        return "<pre>" + encoded + "</pre>";
    }
}
