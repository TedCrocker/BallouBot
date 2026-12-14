using BallouBot.Core;
using BallouBot.Core.Entities;
using BallouBot.Data;
using BallouBot.Modules.Wowhead.Handlers;
using BallouBot.Modules.Wowhead.Services;
using Discord;
using Discord.WebSocket;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace BallouBot.Modules.Wowhead;

/// <summary>
/// Handles slash commands for configuring and testing the Wowhead module.
/// Commands: /wowhead channel, /wowhead toggle, /wowhead status, /wowhead lookup
/// </summary>
public class WowheadCommands
{
    private readonly IModuleContext _context;
    private readonly WowheadService _service;
    private readonly ILogger<WowheadCommands> _logger;

    public WowheadCommands(IModuleContext context, WowheadService service)
    {
        _context = context;
        _service = service;
        _logger = context.GetLogger<WowheadCommands>();
    }

    /// <summary>
    /// Registers the /wowhead slash command with Discord for all connected guilds.
    /// </summary>
    public async Task RegisterCommandsAsync()
    {
        try
        {
            var command = new SlashCommandBuilder()
                .WithName("wowhead")
                .WithDescription("Configure WoW: Forever link expansion for [bracketed] names.")
                .WithDefaultMemberPermissions(GuildPermission.ManageGuild)
                .AddOption(new SlashCommandOptionBuilder()
                    .WithName("channel")
                    .WithDescription("Set the channel to watch for [bracketed] lookups.")
                    .WithType(ApplicationCommandOptionType.SubCommand)
                    .AddOption("target", ApplicationCommandOptionType.Channel, "The channel to watch.", isRequired: true))
                .AddOption(new SlashCommandOptionBuilder()
                    .WithName("toggle")
                    .WithDescription("Enable or disable Wowhead link expansion.")
                    .WithType(ApplicationCommandOptionType.SubCommand))
                .AddOption(new SlashCommandOptionBuilder()
                    .WithName("status")
                    .WithDescription("Show the current Wowhead link-expansion configuration.")
                    .WithType(ApplicationCommandOptionType.SubCommand))
                .AddOption(new SlashCommandOptionBuilder()
                    .WithName("lookup")
                    .WithDescription("Manually look up a Wowhead entity by name.")
                    .WithType(ApplicationCommandOptionType.SubCommand)
                    .AddOption("name", ApplicationCommandOptionType.String, "The item or quest name to look up.", isRequired: true));

            var builtCommand = command.Build();
            foreach (var guild in _context.Client.Guilds)
            {
                await guild.CreateApplicationCommandAsync(builtCommand);
            }

            _logger.LogInformation("Registered /wowhead slash command on {Count} guild(s).", _context.Client.Guilds.Count);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to register /wowhead slash command.");
        }
    }

    /// <summary>
    /// Routes incoming /wowhead slash commands to the appropriate handler.
    /// </summary>
    public async Task HandleSlashCommandAsync(SocketSlashCommand command)
    {
        if (command.CommandName != "wowhead")
        {
            return;
        }

        var subCommand = command.Data.Options.First();

        try
        {
            switch (subCommand.Name)
            {
                case "channel":
                    await HandleChannelAsync(command, subCommand);
                    break;
                case "toggle":
                    await HandleToggleAsync(command);
                    break;
                case "status":
                    await HandleStatusAsync(command);
                    break;
                case "lookup":
                    await HandleLookupAsync(command, subCommand);
                    break;
                default:
                    await command.RespondAsync("Unknown subcommand.", ephemeral: true);
                    break;
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error handling /wowhead {SubCommand}", subCommand.Name);
            if (!command.HasResponded)
            {
                await command.RespondAsync("An error occurred processing your command.", ephemeral: true);
            }
        }
    }

    private async Task HandleChannelAsync(SocketSlashCommand command, SocketSlashCommandDataOption subCommand)
    {
        var channel = (IChannel)subCommand.Options.First().Value;

        if (channel is not ITextChannel textChannel)
        {
            await command.RespondAsync("Please select a text channel.", ephemeral: true);
            return;
        }

        using var scope = _context.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<BotDbContext>();
        var guildId = command.GuildId!.Value;

        var config = await GetOrCreateConfigAsync(db, guildId);
        config.ChannelId = textChannel.Id;
        config.UpdatedAt = DateTime.UtcNow;
        await db.SaveChangesAsync();

        await command.RespondAsync(
            $"✅ Wowhead link expansion will watch {textChannel.Mention}. " +
            "Post messages containing `[Name]` for an item, quest, NPC, spell, or other entity.",
            ephemeral: true);
    }

    private async Task HandleToggleAsync(SocketSlashCommand command)
    {
        using var scope = _context.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<BotDbContext>();
        var guildId = command.GuildId!.Value;

        var config = await GetOrCreateConfigAsync(db, guildId);
        config.IsEnabled = !config.IsEnabled;
        config.UpdatedAt = DateTime.UtcNow;
        await db.SaveChangesAsync();

        var status = config.IsEnabled ? "✅ enabled" : "❌ disabled";
        await command.RespondAsync($"Wowhead link expansion is now {status}.", ephemeral: true);
    }

    private async Task HandleStatusAsync(SocketSlashCommand command)
    {
        using var scope = _context.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<BotDbContext>();
        var guildId = command.GuildId!.Value;

        var config = await db.WowheadConfigs
            .AsNoTracking()
            .FirstOrDefaultAsync(c => c.GuildId == guildId);

        if (config is null)
        {
            await command.RespondAsync(
                "Wowhead link expansion hasn't been configured yet. Use `/wowhead channel` to get started.",
                ephemeral: true);
            return;
        }

        var statusEmoji = config.IsEnabled ? "✅" : "❌";
        var channelMention = config.ChannelId != 0 ? $"<#{config.ChannelId}>" : "Not set";

        await command.RespondAsync(
            $"**Wowhead Link Expansion — Status**\n" +
            $"Status: {statusEmoji} {(config.IsEnabled ? "Enabled" : "Disabled")}\n" +
            $"Channel: {channelMention}",
            ephemeral: true);
    }

    private async Task HandleLookupAsync(SocketSlashCommand command, SocketSlashCommandDataOption subCommand)
    {
        var name = (string)subCommand.Options.First().Value;
        await command.DeferAsync(ephemeral: true);

        var entity = await _service.LookupAsync(name);

        if (entity is null)
        {
            await command.FollowupAsync($"No matching Wowhead entity named **{name}** was found.", ephemeral: true);
            return;
        }

        await command.FollowupAsync(embed: WowheadMessageHandler.BuildEmbed(entity), ephemeral: true);
    }

    /// <summary>
    /// Gets an existing WowheadConfig for the guild or creates a new one,
    /// also ensuring the parent GuildSettings record exists.
    /// </summary>
    public static async Task<WowheadConfig> GetOrCreateConfigAsync(BotDbContext db, ulong guildId)
    {
        var config = await db.WowheadConfigs.FirstOrDefaultAsync(c => c.GuildId == guildId);
        if (config is not null)
        {
            return config;
        }

        var guildSettings = await db.GuildSettings.FirstOrDefaultAsync(g => g.GuildId == guildId);
        if (guildSettings is null)
        {
            guildSettings = new GuildSettings { GuildId = guildId };
            db.GuildSettings.Add(guildSettings);
            await db.SaveChangesAsync();
        }

        config = new WowheadConfig { GuildId = guildId };
        db.WowheadConfigs.Add(config);
        await db.SaveChangesAsync();

        return config;
    }
}