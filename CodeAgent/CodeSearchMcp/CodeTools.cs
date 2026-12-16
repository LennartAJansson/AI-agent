using System.ComponentModel;
using System.Text;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using ModelContextProtocol.Server;

/// <summary>De två verktyg som Claude får: sök i kodindexet och läs en hel fil.</summary>
[McpServerToolType]
public sealed class CodeTools
{
    private const int MaxReadChars = 20000; // ca 5 000 tokens per läsning
    private readonly CodeIndex _index;
    private readonly string[] _roots;

    public CodeTools(IServiceProvider services)
    {
        _index = services.GetRequiredService<CodeIndex>();
        var configuration = services.GetRequiredService<IConfiguration>();
        var configured = configuration.GetSection("CodeIndex:SourcePaths").Get<string[]>();
        var roots = configured is { Length: > 0 } ? configured : [configuration["CodeIndex:SourcePath"] ?? ""];
        _roots = roots.Where(root => !string.IsNullOrWhiteSpace(root)).Select(Path.GetFullPath).ToArray();
    }

    [McpServerTool(Name = "search_code", ReadOnly = true)]
    [Description("Semantic search in the user's own collection of C# code examples (about 4000 files). " +
                 "Returns up to 8 different files with full path, line range, similarity score and a code excerpt. " +
                 "Use short descriptive queries in English or Swedish, for example 'System.Threading.Channels producer consumer'. " +
                 "The index finds files by meaning, so check the excerpt before claiming a file contains something.")]
    public Task<string> SearchCode(
        [Description("What to look for, e.g. 'generic repository pattern' or 'FastEndpoints endpoint'")] string query,
        CancellationToken cancellationToken)
        => _index.SearchAsync(query, cancellationToken);

    [McpServerTool(Name = "read_file", ReadOnly = true)]
    [Description("Read a C# file from the user's code collection, with line numbers. Use the full path exactly as returned by search_code. " +
                 "Only .cs files inside the indexed folders can be read. Long files are cut off; the result then says which startLine to use to continue.")]
    public async Task<string> ReadFile(
        [Description("Full file path as returned by search_code")] string path,
        [Description("First line to read (1-based). Default 1")] int startLine = 1,
        [Description("Last line to read. 0 means to the end of the file")] int endLine = 0,
        CancellationToken cancellationToken = default)
    {
        var full = Path.GetFullPath(path);
        if (!full.EndsWith(".cs", StringComparison.OrdinalIgnoreCase) || !_roots.Any(root => IsUnder(full, root)))
            return "Access denied: only .cs files inside the indexed folders can be read.";
        if (!File.Exists(full))
            return $"File not found: {full}";

        var lines = await File.ReadAllLinesAsync(full, cancellationToken);
        var first = Math.Max(1, startLine);
        var last = endLine <= 0 ? lines.Length : Math.Min(endLine, lines.Length);
        var output = new StringBuilder();
        output.AppendLine($"File: {full} ({lines.Length} lines)");
        for (var line = first; line <= last; line++)
        {
            if (output.Length > MaxReadChars)
            {
                output.AppendLine($"[cut off at line {line - 1}; call read_file again with startLine={line} to continue]");
                break;
            }
            output.AppendLine($"{line,4}: {lines[line - 1]}");
        }
        return output.ToString();
    }

    private static bool IsUnder(string path, string root)
        => path.StartsWith(root.TrimEnd('\\', '/') + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
}
