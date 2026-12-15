using System.Net;
using System.Text;
using BallouBot.Modules.Wowhead.Services;
using Microsoft.Extensions.Logging;
using Moq;

namespace BallouBot.Modules.Wowhead.Tests;

/// <summary>
/// Tests for WowheadService bracket parsing and tooltip HTML conversion.
/// </summary>
public class WowheadServiceTests
{
    [Test]
    public async Task ExtractBracketQueries_FindsSingleQuery()
    {
        var queries = WowheadService.ExtractBracketQueries("check out [Thunderfury]!");
        await Assert.That(queries.Count).IsEqualTo(1);
        await Assert.That(queries[0]).IsEqualTo("Thunderfury");
    }

    [Test]
    public async Task ExtractBracketQueries_FindsMultipleQueries()
    {
        var queries = WowheadService.ExtractBracketQueries("[Thunderfury] and [Lazy Peons] and [Ashbringer]");
        await Assert.That(queries.Count).IsEqualTo(3);
    }

    [Test]
    public async Task ExtractBracketQueries_ReturnsEmptyWhenNoBrackets()
    {
        var queries = WowheadService.ExtractBracketQueries("Thunderfury without brackets");
        await Assert.That(queries.Count).IsEqualTo(0);
    }

    [Test]
    public async Task ExtractBracketQueries_ReturnsEmptyForNullOrWhitespace()
    {
        await Assert.That(WowheadService.ExtractBracketQueries(null).Count).IsEqualTo(0);
        await Assert.That(WowheadService.ExtractBracketQueries("   ").Count).IsEqualTo(0);
    }

    [Test]
    public async Task ExtractBracketQueries_IgnoresEmptyBrackets()
    {
        var queries = WowheadService.ExtractBracketQueries("[] and [Thunderfury] and [   ]");
        await Assert.That(queries.Count).IsEqualTo(1);
        await Assert.That(queries[0]).IsEqualTo("Thunderfury");
    }

    [Test]
    public async Task ConvertTooltipHtmlToText_HandlesNullAndEmpty()
    {
        await Assert.That(WowheadService.ConvertTooltipHtmlToText(null)).IsEqualTo(string.Empty);
        await Assert.That(WowheadService.ConvertTooltipHtmlToText("  ")).IsEqualTo(string.Empty);
    }

    [Test]
    public async Task ConvertTooltipHtmlToText_RemovesTagsAndComments()
    {
        var html = "<table><tr><td><b class=\"q5\">Thunderfury</b><!--ndstart--><!--ndend-->" +
                   "<span class=\"q\"><br>Item Level <!--ilvl-->40</span><br>Binds when picked up</td></tr></table>";

        var text = WowheadService.ConvertTooltipHtmlToText(html);

        await Assert.That(text).Contains("Thunderfury");
        await Assert.That(text).Contains("Item Level 40");
        await Assert.That(text).Contains("Binds when picked up");
        await Assert.That(text.Contains("<b")).IsFalse();
    }

    [Test]
    public async Task ConvertTooltipHtmlToText_DecodesHtmlEntities()
    {
        var text = WowheadService.ConvertTooltipHtmlToText("<span>Fire &amp; Ice &nbsp;&nbsp; damage</span>");
        await Assert.That(text).Contains("Fire & Ice");
    }

    [Test]
    public async Task ConvertTooltipHtmlToText_SeparatesCells()
    {
        var html = "<table><tr><td>One-Hand</td><th>Sword</th></tr></table>";
        var text = WowheadService.ConvertTooltipHtmlToText(html);
        await Assert.That(text).Contains("One-Hand");
        await Assert.That(text).Contains("Sword");
    }

    [Test]
    public async Task ConvertTooltipHtmlToText_SeparatesTextBeforeTable()
    {
        var html = "Binds when equipped<table width=\"100%\"><tr><td>Two-Hand</td><th>Staff</th></tr></table>";
        var text = WowheadService.ConvertTooltipHtmlToText(html);

        await Assert.That(text).Contains("Binds when equipped");
        await Assert.That(text).Contains("Two-Hand Staff");
        await Assert.That(text.Contains("equippedTwo-Hand")).IsFalse();
    }

    [Test]
    public async Task LookupAsync_ResolvesItemFromSearchAndTooltip()
    {
        var service = CreateService(new StubHttpMessageHandler());

        var entity = await service.LookupAsync("Thunderfury");

        await Assert.That(entity).IsNotNull();
        await Assert.That(entity!.Type).IsEqualTo("item");
        await Assert.That(entity.Id).IsEqualTo(19019);
        await Assert.That(entity.Name).IsEqualTo("Thunderfury, Blessed Blade of the Windseeker");
        await Assert.That(entity.Quality).IsEqualTo(5);
        await Assert.That(entity.Url).IsEqualTo("https://www.wowhead.com/forever/item=19019");
        await Assert.That(entity.IconUrl).IsEqualTo("https://wow.zamimg.com/images/wow/icons/large/inv_sword_39.jpg");
        await Assert.That(entity.TooltipText).Contains("Binds when picked up");
    }

    [Test]
    public async Task LookupAsync_ResolvesQuest()
    {
        var handler = new StubHttpMessageHandler
        {
            SearchJson = """{"results":[{"id":5441,"name":"Lazy Peons","typeName":"Quest","popularity":0}]}"""
        };
        var service = CreateService(handler);

        var entity = await service.LookupAsync("Lazy Peons");

        await Assert.That(entity).IsNotNull();
        await Assert.That(entity!.Type).IsEqualTo("quest");
        await Assert.That(entity.Id).IsEqualTo(5441);
        await Assert.That(entity.Url).IsEqualTo("https://www.wowhead.com/forever/quest=5441");
    }

    [Test]
    public async Task LookupAsync_ResolvesNpc()
    {
        var handler = new StubHttpMessageHandler
        {
            SearchJson = """{"results":[{"id":448,"name":"Hogger","typeName":"NPC","popularity":0}]}"""
        };
        var service = CreateService(handler);

        var entity = await service.LookupAsync("Hogger");

        await Assert.That(entity).IsNotNull();
        await Assert.That(entity!.Type).IsEqualTo("npc");
        await Assert.That(entity.Id).IsEqualTo(448);
        await Assert.That(entity.Url).IsEqualTo("https://www.wowhead.com/forever/npc=448");
        await Assert.That(entity.IconUrl).IsEqualTo(string.Empty);
        await Assert.That(entity.TooltipText).Contains("Level 11");
    }

    [Test]
    public async Task LookupAsync_ResolvesSpell()
    {
        var handler = new StubHttpMessageHandler
        {
            SearchJson = """{"results":[{"id":1326550,"name":"Chains of Hogger","typeName":"Spell","icon":"inv_belt_18","popularity":0}]}"""
        };
        var service = CreateService(handler);

        var entity = await service.LookupAsync("Chains of Hogger");

        await Assert.That(entity).IsNotNull();
        await Assert.That(entity!.Type).IsEqualTo("spell");
        await Assert.That(entity.Id).IsEqualTo(1326550);
        await Assert.That(entity.Quality).IsNull();
        await Assert.That(entity.IconUrl).IsEqualTo("https://wow.zamimg.com/images/wow/icons/large/inv_belt_18.jpg");
        await Assert.That(entity.Url).IsEqualTo("https://www.wowhead.com/forever/spell=1326550");
    }

    [Test]
    public async Task LookupAsync_ReturnsNullForUnsupportedType()
    {
        var handler = new StubHttpMessageHandler
        {
            SearchJson = """{"results":[{"id":123,"name":"A Guide","typeName":"Guide","popularity":0}]}"""
        };
        var service = CreateService(handler);

        var entity = await service.LookupAsync("A Guide");

        await Assert.That(entity).IsNull();
    }

    [Test]
    public async Task LookupAsync_ReturnsNullForEmptyQuery()
    {
        var service = CreateService(new StubHttpMessageHandler());
        await Assert.That(await service.LookupAsync("   ")).IsNull();
        await Assert.That(await service.LookupAsync(null)).IsNull();
    }

    private static WowheadService CreateService(HttpMessageHandler handler)
    {
        var httpClient = new HttpClient(handler);
        var logger = new Mock<ILogger<WowheadService>>();
        return new WowheadService(httpClient, logger.Object);
    }

    private sealed class StubHttpMessageHandler : HttpMessageHandler
    {
        public string SearchJson { get; set; } =
            """{"results":[{"id":19019,"name":"Thunderfury, Blessed Blade of the Windseeker","typeName":"Item","icon":"inv_sword_39","quality":5,"popularity":2}]}""";

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var url = request.RequestUri!.ToString();
            string json;

            if (url.Contains("suggestions-template"))
            {
                json = SearchJson;
            }
            else if (url.Contains("/tooltip/quest/"))
            {
                json = """{"name":"Lazy Peons","tooltip":"<table><tr><td><b class=\"q\">Lazy Peons</b></td></tr></table>"}""";
            }
            else if (url.Contains("/tooltip/item/"))
            {
                json = """{"name":"Thunderfury, Blessed Blade of the Windseeker","quality":5,"icon":"inv_sword_39","tooltip":"<table><tr><td><b class=\"q5\">Thunderfury</b><br>Binds when picked up</td></tr></table>"}""";
            }
            else if (url.Contains("/tooltip/npc/"))
            {
                json = """{"name":"Hogger","tooltip":"<table><tr><td><b class=\"q\">Hogger</b></td></tr><tr><td>Level 11 Humanoid (Elite)</td></tr></table>"}""";
            }
            else if (url.Contains("/tooltip/spell/"))
            {
                json = """{"name":"Chains of Hogger","icon":"inv_belt_18","quality":-1,"tooltip":"<a class=\"whtt-name\" href=\"/forever/spell=1326550\">Chains of Hogger</a><br />100 yd range<br />Instant"}""";
            }
            else
            {
                json = "{}";
            }

            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(json, Encoding.UTF8, "application/json")
            });
        }
    }
}