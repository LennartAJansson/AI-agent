using Microsoft.Extensions.AI;
using ModelContextProtocol.Client;

/// <summary>
/// Kopplar upp mot Microsoft Learn MCP Server och gör dess verktyg
/// (microsoft_docs_search, microsoft_docs_fetch, microsoft_code_sample_search)
/// tillgängliga för agenten. Går det inte att nå Learn fortsätter agenten utan verktygen.
/// </summary>
internal sealed class LearnTools
{
    private McpClient? _client; // hålls vid liv så länge appen kör

    public IReadOnlyList<AITool> Tools { get; private set; } = [];

    public async Task ConnectAsync(string endpoint, CancellationToken cancellationToken)
    {
        try
        {
            var transport = new HttpClientTransport(new HttpClientTransportOptions { Endpoint = new Uri(endpoint) });
            _client = await McpClient.CreateAsync(transport, cancellationToken: cancellationToken);
            var tools = await _client.ListToolsAsync(cancellationToken: cancellationToken);
            // microsoft_docs_fetch returnerar hela sidor och fyller snabbt den lilla kontexten (32k tokens), så den är avstängd.
            // microsoft_docs_search ger redan relevanta avsnitt, begränsade av maxTokenBudget i adressen.
            var useful = tools.Where(t => t.Name != "microsoft_docs_fetch").ToList();
            Tools = [.. useful]; // McpClientTool är en AIFunction, så de kan användas direkt i ChatOptions.Tools
            Console.WriteLine($"Microsoft Learn ansluten: {string.Join(", ", useful.Select(t => t.Name))}");
        }
        catch (Exception ex)
        {
            Console.WriteLine($"Microsoft Learn kunde inte nås ({ex.Message}). Agenten körs utan Learn.");
        }
    }
}
