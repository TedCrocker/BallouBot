using BallouBot.Core;
using BallouBot.Modules.Wowhead.Handlers;
using BallouBot.Modules.Wowhead.Services;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace BallouBot.Modules.Wowhead;

/// <summary>
/// Wowhead module — watches a configured channel for bracketed names or Wowhead URLs
/// and replies with the matching tooltip as a Discord embed.
/// </summary>
[BotModule("wowhead")]
public class WowheadModule : IModule
{
    private IModuleContext? _context;
    private HttpClient? _httpClient;
    private WowheadMessageHandler? _messageHandler;
    private WowheadCommands? _commands;

    /// <inheritdoc />
    public string Name => "Wowhead Links";

    /// <inheritdoc />
    public string Description => "Expands bracketed names and Wowhead URLs into WoW: Forever tooltips in a configured channel.";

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
        if (_context is not null)
        {
            return;
        }

        _context = context;
        var logger = context.GetLogger<WowheadModule>();

        try
        {
            _httpClient = new HttpClient();
            _httpClient.DefaultRequestHeaders.UserAgent.ParseAdd("BallouBot/1.0 (Discord Bot; Wowhead Module)");
            _httpClient.Timeout = TimeSpan.FromSeconds(15);

            var service = new WowheadService(_httpClient, context.GetLogger<WowheadService>());

            // Watch messages for bracketed names and direct Wowhead URLs.
            _messageHandler = new WowheadMessageHandler(context, service);
            context.Client.MessageReceived += _messageHandler.HandleMessageReceivedAsync;

            // Register slash commands for configuration and manual lookup.
            _commands = new WowheadCommands(context, service);
            context.Client.SlashCommandExecuted += _commands.HandleSlashCommandAsync;
            context.Client.Ready += OnClientReadyAsync;

            // If the client is already connected (Ready already fired), register commands now.
            if (context.Client.ConnectionState == Discord.ConnectionState.Connected)
            {
                await _commands.RegisterCommandsAsync();
            }

            logger.LogInformation("Wowhead module initialized.");
        }
        catch
        {
            await ShutdownAsync();
            throw;
        }
    }

    private Task OnClientReadyAsync() => _commands?.RegisterCommandsAsync() ?? Task.CompletedTask;

    /// <inheritdoc />
    public Task ShutdownAsync()
    {
        if (_context is not null)
        {
            if (_messageHandler is not null)
            {
                _context.Client.MessageReceived -= _messageHandler.HandleMessageReceivedAsync;
            }

            if (_commands is not null)
            {
                _context.Client.SlashCommandExecuted -= _commands.HandleSlashCommandAsync;
            }

            _context.Client.Ready -= OnClientReadyAsync;
        }

        _httpClient?.Dispose();
        _httpClient = null;
        _messageHandler = null;
        _commands = null;
        _context = null;
        return Task.CompletedTask;
    }
}
