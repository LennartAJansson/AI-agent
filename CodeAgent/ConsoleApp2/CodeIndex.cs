using System.ComponentModel;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Serialization;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;

internal sealed class CodeIndex : IDisposable
{
    private const int ChunkSize = 2400;
    private const int Overlap = 200;
    private const int MaxFiles = 8;          // antal olika filer i ett sökresultat
    private const int MaxExcerptChars = 1800; // längsta utdrag per fil i ett sökresultat
    private readonly string[] _sourcePaths;
    private readonly string _databasePath;
    private readonly Uri _embeddingEndpoint;
    private readonly string _embeddingModel;
    private readonly HttpClient _http = new() { Timeout = TimeSpan.FromMinutes(5) };
    private readonly ILogger<CodeIndex> _logger;

    public CodeIndex(IConfiguration configuration, ILogger<CodeIndex> logger)
    {
        // En eller flera rotmappar: "CodeIndex:SourcePaths" (lista) eller, som tidigare, "CodeIndex:SourcePath" (en mapp).
        var configured = configuration.GetSection("CodeIndex:SourcePaths").Get<string[]>();
        var roots = configured is { Length: > 0 }
            ? configured
            : [configuration["CodeIndex:SourcePath"] ?? throw new InvalidOperationException("CodeIndex:SourcePaths (or CodeIndex:SourcePath) is required.")];
        _sourcePaths = roots.Select(Path.GetFullPath).ToArray();
        _databasePath = Path.GetFullPath(configuration["CodeIndex:DatabasePath"]
            ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ConsoleApp2", "code-index.db"));
        _embeddingEndpoint = new Uri(configuration["CodeIndex:EmbeddingEndpoint"]
            ?? throw new InvalidOperationException("CodeIndex:EmbeddingEndpoint is required."));
        if (!_embeddingEndpoint.IsLoopback || (_embeddingEndpoint.Scheme != Uri.UriSchemeHttp && _embeddingEndpoint.Scheme != Uri.UriSchemeHttps))
            throw new InvalidOperationException("The embedding endpoint must be a local HTTP or HTTPS address.");
        _embeddingModel = configuration["CodeIndex:EmbeddingModel"]
            ?? throw new InvalidOperationException("CodeIndex:EmbeddingModel is required.");
        _logger = logger;
    }

    public async Task IndexAsync(CancellationToken cancellationToken)
    {
        foreach (var root in _sourcePaths)
        {
            if (!Directory.Exists(root))
                throw new DirectoryNotFoundException($"Source directory not found: {root}");
        }

        Directory.CreateDirectory(Path.GetDirectoryName(_databasePath)!);
        using var db = OpenDatabase(create: true);
        Initialize(db);
        ValidateIndex(db);

        var known = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        using (var command = db.CreateCommand())
        {
            command.CommandText = "SELECT path, hash FROM documents";
            using var reader = command.ExecuteReader();
            while (reader.Read())
                known.Add(reader.GetString(0), reader.GetString(1));
        }

        var options = new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint };
        var files = _sourcePaths
            .SelectMany(source => Directory.EnumerateFiles(source, "*.cs", options))
            .Where(file => !IsExcluded(file))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var changed = 0;
        _logger.LogInformation("Indexing {Count} C# files from {Source}. Database: {Database}", files.Length, string.Join("; ", _sourcePaths), _databasePath);

        for (var i = 0; i < files.Length; i++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var path = Path.GetFullPath(files[i]);
            seen.Add(path);
            var text = await File.ReadAllTextAsync(path, cancellationToken);
            var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text)));
            if (!known.TryGetValue(path, out var previousHash) || hash != previousHash)
            {
                var chunks = Split(text).ToArray();
                var vectors = new List<float[]>(chunks.Length);
                // Sökvägen (mapp- och filnamn) tas med när biten görs om till vektor, så att namn som "Channels" och
                // "GenericRepository" också räknas vid sökning. I databasen sparas bara själva koden.
                var header = $"File: {DisplayPath(path)}\n";
                foreach (var batch in chunks.Chunk(8))
                    vectors.AddRange(await EmbedAsync(batch.Select(chunk => header + chunk.Text).ToArray(), cancellationToken));

                using var transaction = db.BeginTransaction();
                using (var delete = db.CreateCommand())
                {
                    delete.Transaction = transaction;
                    delete.CommandText = "DELETE FROM documents WHERE path = $path";
                    delete.Parameters.AddWithValue("$path", path);
                    delete.ExecuteNonQuery();
                }
                using (var insert = db.CreateCommand())
                {
                    insert.Transaction = transaction;
                    insert.CommandText = "INSERT INTO documents(path, hash) VALUES ($path, $hash)";
                    insert.Parameters.AddWithValue("$path", path);
                    insert.Parameters.AddWithValue("$hash", hash);
                    insert.ExecuteNonQuery();
                }
                using (var insert = db.CreateCommand())
                {
                    insert.Transaction = transaction;
                    insert.CommandText = "INSERT INTO chunks(path, ordinal, start_line, end_line, text, vector) VALUES ($path, $ordinal, $start, $end, $text, $vector)";
                    insert.Parameters.Add("$path", SqliteType.Text);
                    insert.Parameters.Add("$ordinal", SqliteType.Integer);
                    insert.Parameters.Add("$start", SqliteType.Integer);
                    insert.Parameters.Add("$end", SqliteType.Integer);
                    insert.Parameters.Add("$text", SqliteType.Text);
                    insert.Parameters.Add("$vector", SqliteType.Blob);
                    for (var j = 0; j < chunks.Length; j++)
                    {
                        insert.Parameters["$path"].Value = path;
                        insert.Parameters["$ordinal"].Value = j;
                        insert.Parameters["$start"].Value = chunks[j].StartLine;
                        insert.Parameters["$end"].Value = chunks[j].EndLine;
                        insert.Parameters["$text"].Value = chunks[j].Text;
                        insert.Parameters["$vector"].Value = ToBytes(vectors[j]);
                        insert.ExecuteNonQuery();
                    }
                }
                transaction.Commit();
                changed++;
            }
            if ((i + 1) % 50 == 0 || i + 1 == files.Length)
                _logger.LogInformation("Processed {Processed}/{Total} files; {Changed} updated.", i + 1, files.Length, changed);
        }

        using (var transaction = db.BeginTransaction())
        using (var delete = db.CreateCommand())
        {
            delete.Transaction = transaction;
            delete.CommandText = "DELETE FROM documents WHERE path = $path";
            var parameter = delete.Parameters.Add("$path", SqliteType.Text);
            foreach (var path in known.Keys.Where(path => !seen.Contains(path)))
            {
                parameter.Value = path;
                delete.ExecuteNonQuery();
            }
            transaction.Commit();
        }
        _logger.LogInformation("Indexing complete: {Count} files, {Changed} updated.", files.Length, changed);
    }

    [Description("Search the locally indexed C# source code for a natural-language query. Returns matching code excerpts with paths and line numbers. Use for questions about the indexed repository.")]
    public async Task<string> SearchAsync([Description("What to find in the C# source code")] string query, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(query))
            throw new ArgumentException("A search query is required.", nameof(query));
        if (!File.Exists(_databasePath))
            return "No code index exists. Run the application with --index first.";

        using var db = OpenDatabase(create: false);
        ValidateIndex(db);
        var queryVector = (await EmbedAsync(["Instruct: Given a question, retrieve C# code that answers it.\nQuery: " + query], cancellationToken))[0];
        var results = new List<(double Score, string Path, long Start, long End, string Text)>();
        using var command = db.CreateCommand();
        command.CommandText = "SELECT path, start_line, end_line, text, vector FROM chunks";
        using var reader = command.ExecuteReader();
        while (reader.Read())
        {
            cancellationToken.ThrowIfCancellationRequested();
            var score = Cosine(queryVector, FromBytes((byte[])reader[4]));
            results.Add((score, reader.GetString(0), reader.GetInt64(1), reader.GetInt64(2), reader.GetString(3)));
        }
        if (results.Count == 0)
            return "The code index contains no searchable source text. Run --index after checking the source directory.";

        // En träff per fil (den bästa biten), så att svaret visar olika filer i stället för flera bitar från samma fil.
        var best = results
            .GroupBy(item => item.Path)
            .Select(group => group.MaxBy(item => item.Score))
            .OrderByDescending(item => item.Score)
            .Take(MaxFiles);
        var output = new StringBuilder();
        foreach (var result in best)
        {
            var excerpt = result.Text.Length > MaxExcerptChars ? result.Text[..MaxExcerptChars] + "\n[...]" : result.Text;
            output.AppendLine($"File: {result.Path}, lines {result.Start}-{result.End}, similarity {result.Score:F3}\n{excerpt}\n");
        }
        return output.ToString();
    }

    private SqliteConnection OpenDatabase(bool create)
    {
        var connection = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = _databasePath,
            Mode = create ? SqliteOpenMode.ReadWriteCreate : SqliteOpenMode.ReadOnly,
            ForeignKeys = true
        }.ToString());
        connection.Open();
        return connection;
    }

    private void Initialize(SqliteConnection db)
    {
        using var command = db.CreateCommand();
        command.CommandText = """
            CREATE TABLE IF NOT EXISTS metadata (key TEXT PRIMARY KEY, value TEXT NOT NULL);
            CREATE TABLE IF NOT EXISTS documents (path TEXT PRIMARY KEY, hash TEXT NOT NULL);
            CREATE TABLE IF NOT EXISTS chunks (path TEXT NOT NULL REFERENCES documents(path) ON DELETE CASCADE,
                ordinal INTEGER NOT NULL, start_line INTEGER NOT NULL, end_line INTEGER NOT NULL,
                text TEXT NOT NULL, vector BLOB NOT NULL, PRIMARY KEY(path, ordinal));
            INSERT OR IGNORE INTO metadata(key, value) VALUES ('source', $source), ('model', $model), ('endpoint', $endpoint), ('format', '1');
            """;
        command.Parameters.AddWithValue("$source", string.Join(";", _sourcePaths));
        command.Parameters.AddWithValue("$model", _embeddingModel);
        command.Parameters.AddWithValue("$endpoint", _embeddingEndpoint.ToString());
        command.ExecuteNonQuery();
    }

    private void ValidateIndex(SqliteConnection db)
    {
        var metadata = new Dictionary<string, string>();
        using var command = db.CreateCommand();
        command.CommandText = "SELECT key, value FROM metadata";
        using var reader = command.ExecuteReader();
        while (reader.Read())
            metadata.Add(reader.GetString(0), reader.GetString(1));
        // Rotmapparna kontrolleras inte här: sökvägarna lagras per fil, och filer från borttagna mappar rensas vid nästa indexering.
        if (!metadata.TryGetValue("model", out var model) || model != _embeddingModel
            || !metadata.TryGetValue("endpoint", out var endpoint) || endpoint != _embeddingEndpoint.ToString()
            || !metadata.TryGetValue("format", out var format) || format != "1")
            throw new InvalidOperationException($"The existing index at {_databasePath} was built with different settings. Choose a new CodeIndex:DatabasePath and reindex.");
    }

    private async Task<float[][]> EmbedAsync(string[] input, CancellationToken cancellationToken)
    {
        using var response = await _http.PostAsJsonAsync(_embeddingEndpoint, new { model = _embeddingModel, input }, cancellationToken);
        response.EnsureSuccessStatusCode();
        var result = await response.Content.ReadFromJsonAsync<EmbeddingResponse>(cancellationToken: cancellationToken)
            ?? throw new InvalidOperationException("Embedding server returned an empty response.");
        if (result.Data is null || result.Data.Length != input.Length)
            throw new InvalidOperationException("Embedding server returned an unexpected number of vectors.");
        var vectors = new float[input.Length][];
        foreach (var item in result.Data)
        {
            if (item.Index < 0 || item.Index >= vectors.Length || vectors[item.Index] is not null
                || item.Embedding is null || item.Embedding.Length == 0 || item.Embedding.Any(value => !float.IsFinite(value)))
                throw new InvalidOperationException("Embedding server returned an invalid vector.");
            vectors[item.Index] = item.Embedding;
        }
        return vectors;
    }

    private static readonly string[] ExcludedFolders = ["bin", "obj", ".git", ".vs", "node_modules"];

    // Hoppar över byggmappar och genererad kod, som inte hör hemma i ett index över egna exempel.
    private static bool IsExcluded(string path)
    {
        var segments = path.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        if (segments.Any(segment => ExcludedFolders.Contains(segment, StringComparer.OrdinalIgnoreCase)))
            return true;
        var name = segments[^1];
        return name.EndsWith(".g.cs", StringComparison.OrdinalIgnoreCase)
            || name.EndsWith(".g.i.cs", StringComparison.OrdinalIgnoreCase)
            || name.EndsWith(".Designer.cs", StringComparison.OrdinalIgnoreCase)
            || name.EndsWith(".AssemblyInfo.cs", StringComparison.OrdinalIgnoreCase);
    }

    // Sökväg relativt rotmappens överordnade mapp, t.ex. "GithubBackup\Channels\...", så att rotmappens namn också räknas.
    private string DisplayPath(string path)
    {
        var root = _sourcePaths.FirstOrDefault(candidate => path.StartsWith(candidate, StringComparison.OrdinalIgnoreCase));
        if (root is null)
            return path;
        var parent = Path.GetDirectoryName(root.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)) ?? root;
        return Path.GetRelativePath(parent, path);
    }

    private static IEnumerable<CodeChunk> Split(string text)
    {
        for (var start = 0; start < text.Length;)
        {
            var end = Math.Min(start + ChunkSize, text.Length);
            if (end < text.Length)
            {
                // Klipp vid sista radbrytningen i den sista fjärdedelen av fönstret, så att biten inte slutar mitt i en rad.
                var minEnd = start + ChunkSize * 3 / 4;
                var lineBreak = text.LastIndexOf('\n', end - 1, end - minEnd);
                if (lineBreak >= 0)
                    end = lineBreak + 1;
            }
            if (end < text.Length && char.IsHighSurrogate(text[end - 1]) && char.IsLowSurrogate(text[end]))
                end--;
            var part = text[start..end];
            if (!string.IsNullOrWhiteSpace(part))
            {
                var startLine = 1 + text.AsSpan(0, start).Count('\n');
                yield return new CodeChunk(part, startLine, startLine + part.AsSpan().TrimEnd("\r\n".AsSpan()).Count('\n'));
            }
            if (end == text.Length)
                break;
            start = end - Overlap;
            if (start > 0 && char.IsLowSurrogate(text[start]) && char.IsHighSurrogate(text[start - 1]))
                start--;
            // Starta nästa bit i början av en rad om det finns en radbrytning i överlappet.
            var nextLine = text.IndexOf('\n', start, end - start);
            if (nextLine >= 0)
                start = nextLine + 1;
        }
    }

    private static byte[] ToBytes(float[] vector)
    {
        var bytes = new byte[vector.Length * sizeof(float)];
        Buffer.BlockCopy(vector, 0, bytes, 0, bytes.Length);
        return bytes;
    }

    private static float[] FromBytes(byte[] bytes)
    {
        if (bytes.Length == 0 || bytes.Length % sizeof(float) != 0)
            throw new InvalidOperationException("The index contains an invalid vector.");
        var vector = new float[bytes.Length / sizeof(float)];
        Buffer.BlockCopy(bytes, 0, vector, 0, bytes.Length);
        return vector;
    }

    private static double Cosine(float[] left, float[] right)
    {
        if (left.Length != right.Length)
            throw new InvalidOperationException("The embedding dimensions do not match the stored index. Reindex using a new database path.");
        double dot = 0, leftNorm = 0, rightNorm = 0;
        for (var i = 0; i < left.Length; i++)
        {
            dot += (double)left[i] * right[i];
            leftNorm += (double)left[i] * left[i];
            rightNorm += (double)right[i] * right[i];
        }
        if (leftNorm == 0 || rightNorm == 0)
            throw new InvalidOperationException("Cannot compare an empty embedding vector.");
        return dot / Math.Sqrt(leftNorm * rightNorm);
    }

    public void Dispose() => _http.Dispose();

    private sealed record CodeChunk(string Text, int StartLine, int EndLine);
    private sealed record EmbeddingResponse([property: JsonPropertyName("data")] EmbeddingItem[] Data);
    private sealed record EmbeddingItem([property: JsonPropertyName("index")] int Index, [property: JsonPropertyName("embedding")] float[] Embedding);
}
