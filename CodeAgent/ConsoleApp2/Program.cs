using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

using OpenAI;

using System.ClientModel;

Console.OutputEncoding = System.Text.Encoding.UTF8; // åäö och specialtecken i svaren

var indexing = args.Contains("--index", StringComparer.OrdinalIgnoreCase);
var builder = Host.CreateApplicationBuilder(new HostApplicationBuilderSettings
{
    Args = args.Where(arg => !arg.Equals("--index", StringComparison.OrdinalIgnoreCase)).ToArray(),
    ContentRootPath = AppContext.BaseDirectory
});

// Kompakt loggning på en rad per meddelande (visas t.ex. under indexering).
builder.Logging.ClearProviders();
builder.Logging.AddSimpleConsole(o => { o.SingleLine = true; o.TimestampFormat = "HH:mm:ss "; });

const int MaxToolResultChars = 5000; // ca 1 500 tokens per Learn-svar

var endpoint = new Uri(builder.Configuration["AI:Endpoint"] ?? "http://localhost:8080/v1");
var model = builder.Configuration["AI:Model"] ?? "local-model";
var apiKey = builder.Configuration["AI:ApiKey"] ?? "local";

builder.Services.AddSingleton<IChatClient>(_ =>
    new ChatClientBuilder(new OpenAI.Chat.ChatClient(model, new ApiKeyCredential(apiKey), new OpenAIClientOptions { Endpoint = endpoint }).AsIChatClient())
        .UseFunctionInvocation(configure: f =>
        {
            f.MaximumIterationsPerRequest = 8; // tak på antal verktygsrundor per fråga
            // Kontexten är liten (32k tokens), så varje verktygssvar avkortas. Kodindexet har redan sin egen gräns (5 utdrag).
            f.FunctionInvoker = async (context, cancellationToken) =>
            {
                var result = await context.Function.InvokeAsync(context.Arguments, cancellationToken);
                if (context.Function.Name == "Search")
                    return result;
                var text = result as string ?? System.Text.Json.JsonSerializer.Serialize(result);
                return text.Length <= MaxToolResultChars ? text : text[..MaxToolResultChars] + "\n[... avkortat]";
            };
        })
        .Build());

var learn = new LearnTools();
var learnEndpoint = builder.Configuration["Learn:Endpoint"];
if (!indexing && !string.IsNullOrWhiteSpace(learnEndpoint)) // tomt värde stänger av Learn
{
    await learn.ConnectAsync(learnEndpoint, CancellationToken.None);
}
builder.Services.AddSingleton(learn);

builder.Services.AddSingleton<DeviceTools>();
builder.Services.AddSingleton<CodeIndex>();
builder.Services.AddSingleton<AiAgent>();
builder.Services.AddSingleton<Worker>();

// Hosten används bara som DI-container och för konfiguration; själva programmet körs direkt här.
using var host = builder.Build();
if (indexing)
{
    // Ctrl+C avbryter indexeringen snyggt (du kan köra den igen och fortsätta).
    using var cancellation = new CancellationTokenSource();
    Console.CancelKeyPress += (_, e) => { e.Cancel = true; cancellation.Cancel(); };
    await host.Services.GetRequiredService<CodeIndex>().IndexAsync(cancellation.Token);
}
else
{
    // Ctrl+C avslutar programmet direkt. /exit avslutar också.
    await host.Services.GetRequiredService<Worker>().RunAsync(CancellationToken.None);
}
