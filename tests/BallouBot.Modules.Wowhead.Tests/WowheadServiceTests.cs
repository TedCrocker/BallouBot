using System.Net;
using System.Text;
using BallouBot.Modules.Wowhead.Handlers;
using BallouBot.Modules.Wowhead.Models;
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
    public async Task ConvertTooltipHtmlToText_KeepsPairedItemRowsForAlignment()
    {
        var html = "<table><tr><td>Two-Hand</td><th>Axe</th></tr>" +
                   "<tr><td>49 - 74 Damage</td><th>Speed 3.00</th></tr></table>";

        var text = WowheadService.ConvertTooltipHtmlToText(html);

        await Assert.That(text).Contains("Two-Hand Axe");
        await Assert.That(text).Contains("49 - 74 Damage Speed 3.00");
    }

    [Test]
    public async Task ConvertTooltipHtmlToText_PreservesMoneyUnitsAndSeparatesLootDetails()
    {
        var html = "Sell Price: <span class=\"moneygold\">1</span> " +
                   "<span class=\"moneysilver\">31</span> " +
                   "<span class=\"moneycopper\">89</span> " +
                   "Dropped by: Sneed Drop Chance: 31.00%";

        var text = WowheadService.ConvertTooltipHtmlToText(html);

        await Assert.That(text).IsEqualTo("Sell Price: 1g 31s 89c\nDropped by: Sneed\nDrop Chance: 31.00%");
        await Assert.That(WowheadService.ConvertTooltipHtmlToText(
            "Sell Price: <span class=\"moneycopper\">62</span>"))
            .IsEqualTo("Sell Price: 62c");
    }

    [Test]
    public async Task ConvertTooltipHtmlToText_SeparatesNestedSlotTableFromBinding()
    {
        var html = "<table><tr><td>Item Level 48<br>Binds when picked up" +
                   "<table width=\"100%\"><tr><td>Legs</td><th>Leather</th></tr></table>" +
                   "124 Armor</td></tr></table>";

        var text = WowheadService.ConvertTooltipHtmlToText(html);

        // The converter may emit a blank line after the nested table (FormatTooltipForDiscord
        // drops blank lines), so compare the non-empty lines.
        var lines = text.Split('\n').Where(static l => l.Length > 0).ToArray();
        await Assert.That(lines).IsEquivalentTo(new[] { "Item Level 48", "Binds when picked up", "Legs Leather", "124 Armor" });
    }

    [Test]
    public async Task ConvertTooltipHtmlToText_SeparatesSpellNameAndTalentLabel()
    {
        var html = "<table><tr><td><a><b>Boundless Light</b></a>" +
                   "<div class=\"q0\">Talent</div>" +
                   "<div>Requires Paladin</div></td></tr></table>";

        var text = WowheadService.ConvertTooltipHtmlToText(html);

        await Assert.That(text).Contains("Boundless Light\nTalent");
        await Assert.That(text).Contains("Requires Paladin");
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
    public async Task LookupAsync_UsesSearchQualityWhenTooltipOmitsIt()
    {
        var handler = new StubHttpMessageHandler
        {
            SearchJson = """{"results":[{"id":278975,"name":"Inverted Stopwatch","typeName":"Item","quality":4}]}""",
            TooltipJson = """{"name":"Inverted Stopwatch","tooltip":"<b>Inverted Stopwatch</b><br>Item Level 70"}"""
        };

        var entity = await CreateService(handler).LookupAsync("Inverted Stopwatch");

        await Assert.That(entity).IsNotNull();
        await Assert.That(entity!.Quality).IsEqualTo(4);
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

    [Test]
    public async Task ExtractWowheadLinks_FindsForeverAndPlainUrls()
    {
        var links = WowheadService.ExtractWowheadLinks(
            "look https://www.wowhead.com/forever/item=19019/thunderfury and " +
            "http://wowhead.com/quest=5441 or [x](https://WWW.WOWHEAD.COM/SPELL=1326550?y=1)");

        await Assert.That(links.Count).IsEqualTo(3);
        await Assert.That(links[0]).IsEqualTo(new WowheadLink("item", 19019));
        await Assert.That(links[1]).IsEqualTo(new WowheadLink("quest", 5441));
        await Assert.That(links[2]).IsEqualTo(new WowheadLink("spell", 1326550));
    }

    [Test]
    public async Task ExtractWowheadLinks_IgnoresOtherSitesAndUnsupportedTypes()
    {
        await Assert.That(WowheadService.ExtractWowheadLinks(null).Count).IsEqualTo(0);
        await Assert.That(WowheadService.ExtractWowheadLinks("https://example.com/item=19019").Count).IsEqualTo(0);
        await Assert.That(WowheadService.ExtractWowheadLinks("https://www.wowhead.com/guide=123").Count).IsEqualTo(0);
    }

    [Test]
    public async Task LookupByIdAsync_FetchesTooltipWithoutSearch()
    {
        var entity = await CreateService(new StubHttpMessageHandler { SearchJson = "{}" }).LookupByIdAsync("ITEM", 19019);

        await Assert.That(entity).IsNotNull();
        await Assert.That(entity!.Type).IsEqualTo("item");
        await Assert.That(entity.Id).IsEqualTo(19019);
        await Assert.That(entity.Name).IsEqualTo("Thunderfury, Blessed Blade of the Windseeker");
        await Assert.That(entity.Url).IsEqualTo("https://www.wowhead.com/forever/item=19019");
    }

    [Test]
    public async Task LookupByIdAsync_RejectsUnsupportedTypeAndBadId()
    {
        var service = CreateService(new StubHttpMessageHandler());

        await Assert.That(await service.LookupByIdAsync("guide", 1)).IsNull();
        await Assert.That(await service.LookupByIdAsync("item", 0)).IsNull();
    }

    [Test]
    public async Task ResolveEntities_LinkTakesPrecedenceOverSameNameAndDeduplicates()
    {
        var service = CreateService(new StubHttpMessageHandler());

        var entities = await WowheadMessageHandler.ResolveEntitiesAsync(
            service,
            [new WowheadLink("item", 19019), new WowheadLink("item", 19019)],
            ["Thunderfury, Blessed Blade of the Windseeker", "Thunderfury"]);

        await Assert.That(entities.Count).IsEqualTo(1);
        await Assert.That(entities[0].Id).IsEqualTo(19019);
    }

    [Test]
    public async Task ResolveEntities_CapsLookupsPerMessage()
    {
        var service = CreateService(new StubHttpMessageHandler());

        var entities = await WowheadMessageHandler.ResolveEntitiesAsync(
            service,
            [new WowheadLink("item", 19019), new WowheadLink("quest", 5441), new WowheadLink("npc", 448), new WowheadLink("spell", 1326550)],
            ["Thunderfury"]);

        await Assert.That(entities.Count).IsEqualTo(3);
    }

    [Test]
    public async Task ExtractWowheadLinks_ReadsRandomEnchantmentId()
    {
        var links = WowheadService.ExtractWowheadLinks(
            "https://www.wowhead.com/forever/item=15280/wizards-hand?rand=1882 and " +
            "<https://www.wowhead.com/item=15280?foo=1&rand=-7> and https://www.wowhead.com/item=15280?rand=0");

        await Assert.That(links[0]).IsEqualTo(new WowheadLink("item", 15280, 1882));
        await Assert.That(links[1]).IsEqualTo(new WowheadLink("item", 15280, -7));
        await Assert.That(links[2]).IsEqualTo(new WowheadLink("item", 15280));
    }

    [Test]
    public async Task LookupByIdAsync_RequestsRandomEnchantmentRoll()
    {
        var handler = new RoutingHandler();
        handler.Tooltips["item/15280?rand=1882"] = """{"name":"Wizard's Hand of Fiery Wrath","quality":2,"tooltip":"<b>Wizard's Hand of Fiery Wrath</b><br>+11 Fire Spell Damage"}""";

        var entity = await CreateService(handler).LookupByIdAsync("item", 15280, 1882);

        await Assert.That(entity).IsNotNull();
        await Assert.That(entity!.Name).IsEqualTo("Wizard's Hand of Fiery Wrath");
        await Assert.That(entity.RandomPropertyId).IsEqualTo(1882);
        await Assert.That(entity.TooltipText).Contains("+11 Fire Spell Damage");
        await Assert.That(entity.Url).IsEqualTo("https://www.wowhead.com/forever/item=15280?rand=1882");
    }

    [Test]
    public async Task LookupAsync_ResolvesRandomSuffixNameToBaseItem()
    {
        var handler = new RoutingHandler();
        handler.Searches["Wizard's Hand"] = """{"results":[{"id":15280,"name":"Wizard's Hand","typeName":"Item","icon":"inv_wand_07","quality":2}]}""";
        handler.Tooltips["item/15280"] = """{"name":"Wizard's Hand","quality":2,"tooltip":"<b>Wizard's Hand</b><br>Wand<br><span>&lt;Random enchantment&gt;</span><br>Requires Level 48"}""";

        var entity = await CreateService(handler).LookupAsync("Wizard's Hand of Shadow Wrath");

        await Assert.That(entity).IsNotNull();
        await Assert.That(entity!.Id).IsEqualTo(15280);
        await Assert.That(entity.Name).IsEqualTo("Wizard's Hand of Shadow Wrath");
        await Assert.That(entity.TooltipText).Contains("<Random enchantment: of Shadow Wrath, stats vary>");
        await Assert.That(entity.Url).IsEqualTo("https://www.wowhead.com/forever/item=15280");
    }

    [Test]
    public async Task LookupAsync_IgnoresSuffixWhenBaseItemHasNoRandomEnchantment()
    {
        var handler = new RoutingHandler();
        handler.Searches["Wizard's Hand"] = """{"results":[{"id":15280,"name":"Wizard's Hand","typeName":"Item"}]}""";
        handler.Tooltips["item/15280"] = """{"name":"Wizard's Hand","tooltip":"<b>Wizard's Hand</b><br>Wand"}""";

        await Assert.That(await CreateService(handler).LookupAsync("Wizard's Hand of Shadow Wrath")).IsNull();
    }

    [Test]
    public async Task LookupAsync_PrefersExactNameContainingOf()
    {
        var handler = new RoutingHandler();
        handler.Searches["Hand of Ragnaros"] = """{"results":[{"id":17182,"name":"Hand of Ragnaros","typeName":"Item","quality":5}]}""";
        handler.Tooltips["item/17182"] = """{"name":"Hand of Ragnaros","quality":5,"tooltip":"<b>Hand of Ragnaros</b>"}""";

        var entity = await CreateService(handler).LookupAsync("Hand of Ragnaros");

        await Assert.That(entity!.Id).IsEqualTo(17182);
        await Assert.That(handler.SearchedTerms).IsEquivalentTo(new[] { "Hand of Ragnaros" });
    }

    private static WowheadService CreateService(HttpMessageHandler handler, RandomEnchantCatalog? catalog = null)
    {
        var httpClient = new HttpClient(handler);
        var logger = new Mock<ILogger<WowheadService>>();
        return new WowheadService(httpClient, logger.Object, catalog ?? RandomEnchantCatalog.Empty);
    }

    private const string WizardsHandSearch = """{"results":[{"id":15280,"name":"Wizard's Hand","typeName":"Item","icon":"inv_wand_07","quality":2}]}""";
    private const string WizardsHandTooltip = """{"name":"Wizard's Hand","quality":2,"tooltip":"<b>Wizard's Hand</b><br>Wand<br><span>&lt;Random enchantment&gt;</span><br>Requires Level 48"}""";

    private static readonly RandomEnchantCatalog TestCatalog = RandomEnchantCatalog.Parse("""
        {"items":{"15280":5289},
         "groups":{"5289":[[1843,1.5],[1878,2.0],[1882,2.0],[1886,1.0],[600,1.0]]},
         "rolls":{"1843":["of Shadow Wrath",["+10 Shadow Spell Damage"]],
                  "1878":["of Fiery Wrath",["+6 Fire Spell Damage"]],
                  "1882":["of Fiery Wrath",["+11 Fire Spell Damage"]],
                  "1886":["of Fiery Wrath",["+17 Fire Spell Damage"]],
                  "600":["of the Monkey",["+8 Agility","+8 Stamina"]]}}
        """);

    [Test]
    public async Task LookupAsync_PostsExactItemWhenSuffixHasOneRoll()
    {
        var handler = new RoutingHandler();
        handler.Searches["Wizard's Hand"] = WizardsHandSearch;
        handler.Tooltips["item/15280"] = WizardsHandTooltip;
        handler.Tooltips["item/15280?rand=1843"] = """{"name":"Wizard's Hand of Shadow Wrath","tooltip":"<b>Wizard's Hand of Shadow Wrath</b><br>+10 Shadow Spell Damage"}""";

        var entity = await CreateService(handler, TestCatalog).LookupAsync("wizard's hand of shadow wrath");

        await Assert.That(entity).IsNotNull();
        await Assert.That(entity!.Name).IsEqualTo("Wizard's Hand of Shadow Wrath");
        await Assert.That(entity.RandomPropertyId).IsEqualTo(1843);
        await Assert.That(entity.Quality).IsEqualTo(2);
        await Assert.That(entity.TooltipText).Contains("+10 Shadow Spell Damage");
        await Assert.That(entity.Url).IsEqualTo("https://www.wowhead.com/forever/item=15280?rand=1843");
    }

    [Test]
    public async Task LookupAsync_ShowsStatRangeWhenSuffixHasSeveralRolls()
    {
        var handler = new RoutingHandler();
        handler.Searches["Wizard's Hand"] = WizardsHandSearch;
        handler.Tooltips["item/15280"] = WizardsHandTooltip;

        var entity = await CreateService(handler, TestCatalog).LookupAsync("Wizard's Hand of fiery wrath");

        await Assert.That(entity).IsNotNull();
        await Assert.That(entity!.Name).IsEqualTo("Wizard's Hand of Fiery Wrath");
        await Assert.That(entity.RandomPropertyId).IsNull();
        await Assert.That(entity.TooltipText).Contains("<Random enchantment: of Fiery Wrath: +6–17 Fire Spell Damage>");
    }

    [Test]
    public async Task RandomEnchantCatalog_DescribesRangesPerStat()
    {
        RandomEnchantRoll Roll(params string[] stats) => new(1, 1, "of X", stats);

        await Assert.That(RandomEnchantCatalog.DescribeRange([Roll("+8 Agility", "+8 Stamina"), Roll("+12 Agility", "+11 Stamina")]))
            .IsEqualTo("+8–12 Agility, +8–11 Stamina");
        await Assert.That(RandomEnchantCatalog.DescribeRange([Roll("+1% Block"), Roll("+4% Block")])).IsEqualTo("+1–4% Block");
        await Assert.That(RandomEnchantCatalog.DescribeRange([Roll("Mace Skill +2"), Roll("Mace Skill +6")])).IsEqualTo("Mace Skill +2–6");
        await Assert.That(RandomEnchantCatalog.DescribeRange([Roll("+10 Shadow Spell Damage")])).IsEqualTo("+10 Shadow Spell Damage");
    }

    [Test]
    public async Task RandomEnchantCatalog_EmbeddedDataKnowsWizardsHand()
    {
        var rolls = RandomEnchantCatalog.Default.GetRolls(15280, "of Shadow Wrath");

        await Assert.That(rolls.Count).IsEqualTo(1);
        await Assert.That(rolls[0].Id).IsEqualTo(1843);
        await Assert.That(rolls[0].Stats).IsEquivalentTo(new[] { "+10 Shadow Spell Damage" });
        await Assert.That(RandomEnchantCatalog.Default.GetRolls(15280, "of the Bear").Count).IsEqualTo(0);
        await Assert.That(RandomEnchantCatalog.Default.GetRolls(19019, "of Shadow Wrath").Count).IsEqualTo(0);
    }

    private sealed class StubHttpMessageHandler : HttpMessageHandler
    {
        public string SearchJson { get; set; } =
            """{"results":[{"id":19019,"name":"Thunderfury, Blessed Blade of the Windseeker","typeName":"Item","icon":"inv_sword_39","quality":5,"popularity":2}]}""";

        public string? TooltipJson { get; set; }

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
                json = TooltipJson ?? """{"name":"Thunderfury, Blessed Blade of the Windseeker","quality":5,"icon":"inv_sword_39","tooltip":"<table><tr><td><b class=\"q5\">Thunderfury</b><br>Binds when picked up</td></tr></table>"}""";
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

    /// <summary>
    /// Answers searches by exact query and tooltips by "type/id" (plus "?rand=N").
    /// </summary>
    private sealed class RoutingHandler : HttpMessageHandler
    {
        public Dictionary<string, string> Searches { get; } = new(StringComparer.OrdinalIgnoreCase);
        public Dictionary<string, string> Tooltips { get; } = new();
        public List<string> SearchedTerms { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var uri = request.RequestUri!;
            var query = System.Web.HttpUtility.ParseQueryString(uri.Query);
            string? json;

            if (uri.AbsolutePath.Contains("suggestions-template"))
            {
                var term = query["q"] ?? string.Empty;
                SearchedTerms.Add(term);
                json = Searches.GetValueOrDefault(term, """{"results":[]}""");
            }
            else
            {
                var key = uri.AbsolutePath[(uri.AbsolutePath.IndexOf("/tooltip/", StringComparison.Ordinal) + 9)..];
                if (query["rand"] is { } rand) key += $"?rand={rand}";
                json = Tooltips.GetValueOrDefault(key);
            }

            return Task.FromResult(json is null
                ? new HttpResponseMessage(HttpStatusCode.NotFound)
                : new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(json, Encoding.UTF8, "application/json") });
        }
    }
}
