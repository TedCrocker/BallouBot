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

        await Assert.That(embed.Title).IsNull();
        await Assert.That(embed.Description).IsEqualTo(
            "```ansi\n\u001b[1;33m\u001b[38;2;255;128;0m" +
            "Thunderfury, Blessed Blade of the Windseeker\u001b[0m\n" +
            "Binds when picked up\n```\n" +
            "https://www.wowhead.com/item=19019");
        await Assert.That(embed.Color!.Value.RawValue).IsEqualTo((uint)0xFF8000);
        await Assert.That(embed.Thumbnail!.Value.Url).IsEqualTo("https://wow.zamimg.com/images/wow/icons/large/inv_sword_39.jpg");
        await Assert.That(embed.Footer).IsNull();
    }

    [Test]
    public async Task BuildEmbed_PutsWhiteTalentNameAndFullSpellUrlAroundTooltip()
    {
        var entity = new WowheadEntity
        {
            Type = "spell", Name = "Boundless Light", Quality = null,
            Url = "https://www.wowhead.com/forever/spell=1328550",
            TooltipText = "Boundless Light\nTalent\nRequires Paladin\nRequires level 1\n" +
                          "Increases the critical strike chance of your Holy Shock spell by 0%."
        };

        var embed = WowheadMessageHandler.BuildEmbed(entity);

        await Assert.That(embed.Description).IsEqualTo(
            "```ansi\n\u001b[1;37m\u001b[38;2;255;255;255mBoundless Light\u001b[0m\n" +
            "Talent\nRequires Paladin\nRequires level 1\n" +
            "Increases the critical strike chance of your Holy Shock spell by 0%.\n```\n" +
            "https://www.wowhead.com/forever/spell=1328550");
        await Assert.That(embed.Color!.Value.RawValue).IsEqualTo((uint)0xFFFFFF);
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
            Type = "item",
            Name = "Forsaken Greataxe",
            Url = "https://www.wowhead.com/forever/item=251533",
            TooltipText = "Forsaken Greataxe\n\nItem Level 24\nDurability 90 / 90\n" +
                          "Sell Price: 36s 29c\nPowered by Wowhead"
        };

        var embed = WowheadMessageHandler.BuildEmbed(entity);

        await Assert.That(embed.Description).IsNotNull();
        await Assert.That(embed.Description!.Split("Forsaken Greataxe").Length).IsEqualTo(2);
        await Assert.That(embed.Description!.StartsWith(
            "```ansi\n\u001b[1;37m\u001b[38;2;255;255;255mForsaken Greataxe\u001b[0m\n" +
            "\u001b[38;2;255;209;0mItem Level 24\u001b[0m",
            StringComparison.Ordinal)).IsTrue();
        await Assert.That(embed.Description!.EndsWith(
            "```\nhttps://www.wowhead.com/forever/item=251533",
            StringComparison.Ordinal)).IsTrue();
        await Assert.That(embed.Description!.Contains("Durability 90 / 90")).IsFalse();
        await Assert.That(embed.Description!.Contains("Sell Price: 36s 29c")).IsTrue();
        await Assert.That(embed.Description!.Contains("Powered by Wowhead")).IsFalse();
        await Assert.That(embed.Description!.Contains("Item Level 24")).IsTrue();
    }

    [Test]
    public async Task BuildEmbed_RetainsDropChanceWhenWowheadProvidesIt()
    {
        var entity = new WowheadEntity
        {
            Name = "Looted Axe",
            TooltipText = "Looted Axe\nItem Level 24\nDropped by: Example Boss\n" +
                          "Drop Chance: 2.5%\nSell Price: 36s 29c"
        };

        var description = WowheadMessageHandler.BuildEmbed(entity).Description!;

        var sourceRow = description.Split('\n').Single(line => line.StartsWith("Dropped by:"));
        await Assert.That(sourceRow).IsEqualTo("Dropped by: Example Boss (2.5%)");
        await Assert.That(description.Contains("Drop Chance")).IsFalse();
        await Assert.That(description.Contains("Sell Price: 36s 29c")).IsTrue();
    }

    [Test]
    public async Task BuildEmbed_DropChanceWithoutSourceStaysOnItsOwnLine()
    {
        var entity = new WowheadEntity
        {
            Name = "Looted Axe",
            TooltipText = "Looted Axe\nItem Level 24\nDrop Chance: 2.5%"
        };

        var description = WowheadMessageHandler.BuildEmbed(entity).Description!;

        await Assert.That(description.Contains("\nDrop Chance: 2.5%")).IsTrue();
    }

    [Test]
    public async Task TryGetWebhookId_ParsesDiscordWebhookUrls()
    {
        var ok = WowheadMessageHandler.TryGetWebhookId("https://discord.com/api/webhooks/123456789012345678/abcDEF-token_", out var id);

        await Assert.That(ok).IsTrue();
        await Assert.That(id).IsEqualTo(123456789012345678UL);
        await Assert.That(WowheadMessageHandler.TryGetWebhookId(null, out _)).IsFalse();
        await Assert.That(WowheadMessageHandler.TryGetWebhookId("https://example.com/hook", out _)).IsFalse();
    }

    [Test]
    public async Task IsOwnTooltipAuthor_MatchesBotUserAndConfiguredWebhookOnly()
    {
        const string webhook = "https://discord.com/api/webhooks/555/token";

        // The bot's own user.
        await Assert.That(WowheadMessageHandler.IsOwnTooltipAuthor(111, false, 111, null)).IsTrue();
        // A webhook message from the configured tooltip webhook.
        await Assert.That(WowheadMessageHandler.IsOwnTooltipAuthor(555, true, 111, webhook)).IsTrue();
        // A different webhook (e.g. a guild-chat bridge) and ordinary users are not ours.
        await Assert.That(WowheadMessageHandler.IsOwnTooltipAuthor(777, true, 111, webhook)).IsFalse();
        await Assert.That(WowheadMessageHandler.IsOwnTooltipAuthor(222, false, 111, webhook)).IsFalse();
        // A non-webhook author must not match by webhook ID alone.
        await Assert.That(WowheadMessageHandler.IsOwnTooltipAuthor(555, false, 111, webhook)).IsFalse();
        await Assert.That(WowheadMessageHandler.IsOwnTooltipAuthor(555, true, null, null)).IsFalse();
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
        await Assert.That(embed.Description!.Contains("\u001b[38;2;255;209;0mItem Level 24\u001b[0m")).IsTrue();
        await Assert.That(embed.Description!.Contains("\u001b[38;2;30;255;0mEquip: Increases movement speed by 2%\u001b[0m")).IsTrue();
    }

    [Test]
    public async Task BuildEmbed_AlignsItemColumnsAndKeepsStatsCopyable()
    {
        var entity = new WowheadEntity
        {
            Type = "item",
            Name = "Forsaken Greataxe",
            TooltipText = "Forsaken Greataxe\nItem Level 24\nBinds when picked up\n" +
                          "Two-Hand Axe\n49 - 74 Damage Speed 3.00\n" +
                          "(20.50 damage per second)\n+8 Strength\n" +
                          "Equip: Increases movement speed by 2% in Silverpine Forest."
        };

        var description = WowheadMessageHandler.BuildEmbed(entity).Description!;
        var lines = description.Split('\n');
        var slot = lines.Single(line => line.StartsWith("Two-Hand "));
        var damage = lines.Single(line => line.StartsWith("49 - 74 Damage "));

        await Assert.That(slot.Length).IsEqualTo(damage.Length);
        await Assert.That(slot.EndsWith("Axe", StringComparison.Ordinal)).IsTrue();
        await Assert.That(damage.EndsWith("Speed 3.00", StringComparison.Ordinal)).IsTrue();
        await Assert.That(description).Contains("+8 Strength");
        await Assert.That(description).Contains("\u001b[38;2;30;255;0mEquip:");
        await Assert.That(description.StartsWith(
            "```ansi\n\u001b[1;37m\u001b[38;2;255;255;255mForsaken Greataxe\u001b[0m\n" +
            "\u001b[38;2;255;209;0mItem Level 24", StringComparison.Ordinal)).IsTrue();
    }

    [Test]
    public async Task AlignTooltipColumns_LeavesOtherLinesAlone()
    {
        await Assert.That(WowheadMessageHandler.AlignTooltipColumns("+8 Strength"))
            .IsEqualTo("+8 Strength");
        await Assert.That(WowheadMessageHandler.AlignTooltipColumns("Level 60 Humanoid"))
            .IsEqualTo("Level 60 Humanoid");
    }

    [Test]
    public async Task QualityColor_ReturnsExpectedColors()
    {
        await Assert.That(WowheadMessageHandler.QualityColor(0).RawValue).IsEqualTo((uint)0x9D9D9D);
        await Assert.That(WowheadMessageHandler.QualityColor(1).RawValue).IsEqualTo((uint)0xFFFFFF);
        await Assert.That(WowheadMessageHandler.QualityColor(2).RawValue).IsEqualTo((uint)0x1EFF00);
        await Assert.That(WowheadMessageHandler.QualityColor(3).RawValue).IsEqualTo((uint)0x0070DD);
        await Assert.That(WowheadMessageHandler.QualityColor(4).RawValue).IsEqualTo((uint)0xA335EE);
        await Assert.That(WowheadMessageHandler.QualityColor(5).RawValue).IsEqualTo((uint)0xFF8000);
        await Assert.That(WowheadMessageHandler.QualityColor(6).RawValue).IsEqualTo((uint)0xE6CC80);
        await Assert.That(WowheadMessageHandler.QualityColor(null).RawValue).IsEqualTo((uint)0xFFC90F);
    }

    [Test]
    public async Task BuildEmbed_ColorsCopyableNameAndPlacesLinkBelow()
    {
        var qualities = new (int Quality, int Fallback, uint Color)[]
        {
            (0, 30, 0x9D9D9D), (1, 37, 0xFFFFFF), (2, 32, 0x1EFF00),
            (3, 34, 0x0070DD), (4, 35, 0xA335EE), (5, 33, 0xFF8000),
            (6, 33, 0xE6CC80)
        };

        foreach (var (quality, fallback, color) in qualities)
        {
            var embed = WowheadMessageHandler.BuildEmbed(new WowheadEntity
            {
                Type = "item", Quality = quality, Name = "Example",
                Url = "https://www.wowhead.com/forever/item=123",
                TooltipText = "Item Level 24"
            });

            await Assert.That(embed.Description!.StartsWith(
                $"```ansi\n\u001b[1;{fallback}m" +
                $"\u001b[38;2;{(color >> 16) & 0xFF};{(color >> 8) & 0xFF};{color & 0xFF}m" +
                "Example\u001b[0m\n\u001b[38;2;255;209;0mItem Level 24\u001b[0m\n```\n" +
                "https://www.wowhead.com/forever/item=123",
                StringComparison.Ordinal)).IsTrue();
            await Assert.That(embed.Color!.Value.RawValue).IsEqualTo(color);
        }
    }
}
