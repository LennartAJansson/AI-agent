using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

// MCP-server över stdio: Claude startar programmet och pratar med det via stdin/stdout.
// Därför får inget annat skrivas till stdout. All loggning går till stderr.
var builder = Host.CreateApplicationBuilder(new HostApplicationBuilderSettings
{
    Args = args,
    ContentRootPath = AppContext.BaseDirectory // appsettings.json ligger bredvid exe-filen, oavsett var Claude startar den
});

builder.Logging.ClearProviders();
builder.Logging.AddConsole(o => o.LogToStandardErrorThreshold = LogLevel.Trace);

builder.Services.AddSingleton<CodeIndex>();
builder.Services
    .AddMcpServer()
    .WithStdioServerTransport()
    .WithTools<CodeTools>();

await builder.Build().RunAsync();
