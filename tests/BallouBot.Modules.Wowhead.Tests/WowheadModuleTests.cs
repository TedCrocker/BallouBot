using BallouBot.Core.Entities;
using BallouBot.Modules.Wowhead.Handlers;
using BallouBot.Modules.Wowhead.Models;
using Discord;

namespace BallouBot.Modules.Wowhead.Tests;

/// <summary>
/// Tests for the WowheadModule metadata.
/// </summary>
public class WowheadModuleTests
{
    [Test]
    public async Task WowheadModule_HasCorrectName()
    {
        var module = new WowheadModule();
        await Assert.That(module.Name).IsEqualTo("Wowhead Links");
    }

    [Test]
    public async Task WowheadModule_HasVersion()
    {
        var module = new WowheadModule();
        await Assert.That(module.Version).IsNotNull();
        await Assert.That(module.Version.Length).IsGreaterThan(0);
    }

    [Test]
    public async Task WowheadModule_HasBotModuleAttribute()
    {
        var attr = typeof(WowheadModule)
            .GetCustomAttributes(typeof(BallouBot.Core.BotModuleAttribute), false)
            .FirstOrDefault() as BallouBot.Core.BotModuleAttribute;

        await Assert.That(attr).IsNotNull();
        await Assert.That(attr!.Id).IsEqualTo("wowhead");
    }

    [Test]
    public async Task WowheadModule_ImplementsIModule()
    {
        await Assert.That(new WowheadModule() is BallouBot.Core.IModule).IsTrue();
    }

    [Test]
    public async Task WowheadModule_ShutdownAsync_DoesNotThrow()
    {
        var module = new WowheadModule();
        await module.ShutdownAsync();
    }
}

/// <summary>
/// Tests for the WowheadConfig entity defaults.
/// </summary>
public class WowheadConfigTests
{
    [Test]
    public async Task WowheadConfig_Defaults()
    {
        var config = new WowheadConfig();

        await Assert.That(config.Id).IsEqualTo(0);
        await Assert.That(config.GuildId).IsEqualTo((ulong)0);
        await Assert.That(config.ChannelId).IsEqualTo((ulong)0);
        await Assert.That(config.IsEnabled).IsTrue();
        await Assert.That(config.WebhookUrl).IsNull();
    }
}

/// <summary>
/// Tests for Wowhead webhook URL validation.
/// </summary>
public class WowheadWebhookTests
{
    [Test]
    public async Task IsValidWebhookUrl_AcceptsDiscordWebhookUrls()
    {
        await Assert.That(WowheadCommands.IsValidWebhookUrl("https://discord.com/api/webhooks/123/abc")).IsTrue();
        await Assert.That(WowheadCommands.IsValidWebhookUrl("https://discordapp.com/api/webhooks/123/abc")).IsTrue();
    }

    [Test]
    public async Task IsValidWebhookUrl_RejectsInvalidUrls()
    {
        await Assert.That(WowheadCommands.IsValidWebhookUrl("https://example.com/api/webhooks/123/abc")).IsFalse();
        await Assert.That(WowheadCommands.IsValidWebhookUrl("not a url")).IsFalse();
        await Assert.That(WowheadCommands.IsValidWebhookUrl("")).IsFalse();
        await Assert.That(WowheadCommands.IsValidWebhookUrl(null)).IsFalse();
    }
}

/// <summary>
/// Tests for Wowhead embed building and quality colour mapping.
/// </summary>
public class WowheadEmbedTests
{
    [Test]
    public async Task BuildEmbed_SetsCoreFields()
    {
        var entity = new WowheadEntity
        {
            Type = "item",
            Id = 19019,
            Name = "Thunderfury, Blessed Blade of the Windseeker",
            Quality = 5,
            TooltipText = "Binds when picked up",
            Url = "https://www.wowhead.com/item=19019",
            IconUrl = "https://wow.zamimg.com/images/wow/icons/large/inv_sword_39.jpg"
        };

        var embed = WowheadMessageHandler.BuildEmbed(entity);

        await Assert.That(embed.Title).IsEqualTo("Thunderfury, Blessed Blade of the Windseeker");
        await Assert.That(embed.Description).IsEqualTo("```ansi\nBinds when picked up\n```");
        await Assert.That(embed.Url).IsEqualTo("https://www.wowhead.com/item=19019");
        await Assert.That(embed.Color!.Value.RawValue).IsEqualTo((uint)0xFF8000);
        await Assert.That(embed.Thumbnail!.Value.Url).IsEqualTo("https://wow.zamimg.com/images/wow/icons/large/inv_sword_39.jpg");
    }

    [Test]
    public async Task BuildEmbed_TruncatesLongDescriptions()
    {
        var entity = new WowheadEntity
        {
            Name = "Long Item",
            TooltipText = new string('x', 3000)
        };

        var embed = WowheadMessageHandler.BuildEmbed(entity);

        await Assert.That(embed.Description).IsNotNull();
        await Assert.That(embed.Description!.Length).IsLessThanOrEqualTo(2048);
    }

    [Test]
    public async Task BuildEmbed_RemovesHiddenLines()
    {
        var entity = new WowheadEntity
        {
            Name = "Forsaken Greataxe",
            TooltipText = "Forsaken Greataxe\nItem Level 24\nDurability 90 / 90\nSell Price: 36 29\nPowered by Wowhead"
        };

        var embed = WowheadMessageHandler.BuildEmbed(entity);

        await Assert.That(embed.Description).IsNotNull();
        await Assert.That(embed.Description!.Contains("Forsaken Greataxe")).IsFalse();
        await Assert.That(embed.Description!.Contains("Durability 90 / 90")).IsFalse();
        await Assert.That(embed.Description!.Contains("Sell Price: 36 29")).IsFalse();
        await Assert.That(embed.Description!.Contains("Powered by Wowhead")).IsFalse();
        await Assert.That(embed.Description!.Contains("Item Level 24")).IsTrue();
    }

    [Test]
    public async Task BuildEmbed_ColorsItemLevelYellowAndEquipGreen()
    {
        var entity = new WowheadEntity
        {
            Name = "Test Item",
            TooltipText = "Item Level 24\nEquip: Increases movement speed by 2%"
        };

        var embed = WowheadMessageHandler.BuildEmbed(entity);

        await Assert.That(embed.Description).IsNotNull();
        await Assert.That(embed.Description!.Contains("\u001b[33mItem Level 24\u001b[0m")).IsTrue();
        await Assert.That(embed.Description!.Contains("\u001b[32mEquip: Increases movement speed by 2%\u001b[0m")).IsTrue();
    }

    [Test]
    public async Task FormatTooltip_MergesSpeedAndDps()
    {
        var entity = new WowheadEntity { Name = "X", TooltipText = "Speed 3.00\n(20.50 damage per second)" };
        var text = WowheadMessageHandler.FormatTooltipForDiscord(entity);
        await Assert.That(text).Contains("Speed 3.00 (20.50 damage per second)");
    }

    [Test]
    public async Task FormatTooltip_FormatsDroppedByWithChance()
    {
        var entity = new WowheadEntity { Name = "X", TooltipText = "Dropped by: Deathless Marrow\nDrop Chance: 27.74%" };
        var text = WowheadMessageHandler.FormatTooltipForDiscord(entity);
        await Assert.That(text).Contains("Dropped By: Deathless Marrow (27.74%)");
    }

    [Test]
    public async Task QualityColor_ReturnsExpectedColors()
    {
        await Assert.That(WowheadMessageHandler.QualityColor(0).RawValue).IsEqualTo((uint)0x9D9D9D);
        await Assert.That(WowheadMessageHandler.QualityColor(2).RawValue).IsEqualTo((uint)0x1EFF00);
        await Assert.That(WowheadMessageHandler.QualityColor(3).RawValue).IsEqualTo((uint)0x0070DD);
        await Assert.That(WowheadMessageHandler.QualityColor(4).RawValue).IsEqualTo((uint)0xA335EE);
        await Assert.That(WowheadMessageHandler.QualityColor(5).RawValue).IsEqualTo((uint)0xFF8000);
        await Assert.That(WowheadMessageHandler.QualityColor(null).RawValue).IsEqualTo((uint)0xFFC90F);
    }
}