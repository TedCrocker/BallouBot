using BallouBot.Core;
using BallouBot.Modules.Wowhead.Handlers;
using BallouBot.Modules.Wowhead.Services;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace BallouBot.Modules.Wowhead;

/// <summary>
/// Wowhead module — watches a configured channel for messages containing [bracketed]
/// item or quest names and replies with the matching Wowhead tooltip as a Discord embed.
/// </summary>
[BotModule("wowhead")]
public class WowheadModule : IModule
{
    private HttpClient? _httpClient;
    private WowheadMessageHandler? _messageHandler;
    private WowheadCommands? _commands;

    /// <inheritdoc />
    public string Name => "Wowhead Links";

    /// <inheritdoc />
    public string Description => "Expands [bracketed] names and pasted Wowhead links (items, quests, NPCs, spells, and more) into WoW: Forever tooltips in a configured channel.";

    /// <inheritdoc />
    public string Version => "1.0.0";

    /// <inheritdoc />
    public void ConfigureServices(IServiceCollection services)
    {
        // Services are created manually in InitializeAsync using the IModuleContext.
    }

    /// <inheritdoc />
    public async Task InitializeAsync(IModuleContext context)
    {
        var logger = context.GetLogger<WowheadModule>();

        _httpClient = new HttpClient();
        _httpClient.DefaultRequestHeaders.UserAgent.ParseAdd("BallouBot/1.0 (Discord Bot; Wowhead Module)");
        _httpClient.Timeout = TimeSpan.FromSeconds(15);

        var service = new WowheadService(_httpClient, context.GetLogger<WowheadService>());

        // Watch messages for [bracketed] lookups and pasted Wowhead links in the configured channel.
        _messageHandler = new WowheadMessageHandler(context, service);
        context.Client.MessageReceived += _messageHandler.HandleMessageReceivedAsync;

        // Register slash commands for configuration and manual lookup.
        _commands = new WowheadCommands(context, service);
        context.Client.SlashCommandExecuted += _commands.HandleSlashCommandAsync;
        context.Client.Ready += async () => await _commands.RegisterCommandsAsync();

        // If the client is already connected (Ready already fired), register commands now.
        if (context.Client.ConnectionState == Discord.ConnectionState.Connected)
        {
            await _commands.RegisterCommandsAsync();
        }

        logger.LogInformation("Wowhead module initialized.");
    }

    /// <inheritdoc />
    public Task ShutdownAsync()
    {
        _httpClient?.Dispose();
        _httpClient = null;
        _messageHandler = null;
        _commands = null;
        return Task.CompletedTask;
    }
}