using System.Diagnostics;
using System.Text.Json;
using BallouBot.Modules.Wowhead.Handlers;
using BallouBot.Modules.Wowhead.Models;
using BallouBot.Modules.Wowhead.Services;
using BallouBot.Tools.WowheadPreview;
using Discord;
using Microsoft.Extensions.Logging.Abstractions;

// Previews Wowhead tooltip embeds without Discord, using the bot's real formatting code.
//
//   dotnet run --project tools/BallouBot.Tools.WowheadPreview                 -> all samples/*.json
//   dotnet run --project tools/BallouBot.Tools.WowheadPreview -- samples/x.json
//   dotnet run --project tools/BallouBot.Tools.WowheadPreview -- --live "Thunderfury" "Lazy Peons"
//   dotnet run --project tools/BallouBot.Tools.WowheadPreview -- --link https://www.wowhead.com/forever/item=19019
//   add --no-open to skip launching the browser; --out <file> to choose the HTML path.

var argList = args.ToList();
var noOpen = argList.Remove("--no-open");
var outPath = Path.GetFullPath("wowhead-preview.html");
var outIndex = argList.IndexOf("--out");
if (outIndex >= 0 && outIndex + 1 < argList.Count)
{
    outPath = Path.GetFullPath(argList[outIndex + 1]);
    argList.RemoveRange(outIndex, 2);
}

var entities = new List<WowheadEntity>();

if (argList.Count > 0 && argList[0] is "--live" or "--link")
{
    using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(15) };
    http.DefaultRequestHeaders.UserAgent.ParseAdd("BallouBot/1.0 (Discord Bot; Wowhead Preview Tool)");
    var service = new WowheadService(http, NullLogger<WowheadService>.Instance);
    var byLink = argList[0] == "--link";

    foreach (var input in argList.Skip(1))
    {
        if (byLink)
        {
            // Same extraction + lookup the bot does when someone pastes a Wowhead link.
            var links = WowheadService.ExtractWowheadLinks(input);
            if (links.Count == 0)
            {
                Console.WriteLine($"No supported Wowhead link in '{input}'.");
            }

            foreach (var link in links)
            {
                var linked = await service.LookupByIdAsync(link.Type, link.Id);
                if (linked is null)
                {
                    Console.WriteLine($"No tooltip for {link.Type}={link.Id}.");
                    continue;
                }
                entities.Add(linked);
            }

            continue;
        }

        var entity = await service.LookupAsync(input);
        if (entity is null)
        {
            Console.WriteLine($"No match for '{input}'.");
            continue;
        }
        entities.Add(entity);
    }
}
else
{
    var files = argList.Count > 0
        ? argList.ToArray()
        : Directory.GetFiles(Path.Combine(AppContext.BaseDirectory, "samples"), "*.json");

    foreach (var file in files)
    {
        var sample = JsonSerializer.Deserialize<Sample>(File.ReadAllText(file), new JsonSerializerOptions { PropertyNameCaseInsensitive = true })
                     ?? throw new InvalidOperationException($"Could not read {file}");
        entities.Add(new WowheadEntity
        {
            Type = sample.Type,
            Id = sample.Id,
            Name = sample.Name,
            Quality = sample.Quality,
            Icon = sample.Icon,
            // Same HTML -> text conversion the live service applies to Wowhead's response.
            TooltipText = WowheadService.ConvertTooltipHtmlToText(sample.TooltipHtml),
            Url = $"https://www.wowhead.com/forever/{sample.Type}={sample.Id}",
            IconUrl = string.IsNullOrEmpty(sample.Icon) ? string.Empty : $"https://wow.zamimg.com/images/wow/icons/large/{sample.Icon}.jpg",
        });
    }
}

if (entities.Count == 0)
{
    Console.WriteLine("Nothing to render.");
    return 1;
}

var embeds = new List<Embed>();
foreach (var entity in entities)
{
    var embed = WowheadMessageHandler.BuildEmbed(entity);
    embeds.Add(embed);
    Console.WriteLine($"=== {embed.Title} (color #{embed.Color?.RawValue:X6})");
    Console.WriteLine(embed.Description);
}

File.WriteAllText(outPath, HtmlRenderer.Render(embeds));
Console.WriteLine($"Wrote {outPath}");

if (!noOpen)
{
    Process.Start(new ProcessStartInfo(outPath) { UseShellExecute = true });
}

return 0;

internal sealed record Sample(string Type, long Id, string Name, int? Quality, string Icon, string TooltipHtml);
