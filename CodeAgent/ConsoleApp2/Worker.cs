using Microsoft.Extensions.Logging;

/// <summary>Den interaktiva chattloopen. Körs direkt från Program.cs.</summary>
internal sealed class Worker(AiAgent agent, CodeIndex codeIndex, ILogger<Worker> logger)
{
    // Tar bort kodstaket (```csharp och ```) och backticks/fetstil som modellen ändå skriver ut.
    private static void WriteCleanLine(string line)
    {
        if (line.TrimStart().StartsWith("```"))
            return;
        Console.WriteLine(line.Replace("`", "").Replace("**", ""));
    }

    public async Task RunAsync(CancellationToken cancellationToken)
    {
        Console.WriteLine("AI-agent redo. Skriv en fråga, /index för att uppdatera indexet eller /exit för att avsluta.");
        Console.WriteLine();

        while (!cancellationToken.IsCancellationRequested)
        {
            Console.Write("> ");
            var prompt = Console.ReadLine();
            if (prompt is null || string.Equals(prompt.Trim(), "/exit", StringComparison.OrdinalIgnoreCase))
            {
                return;
            }

            if (string.IsNullOrWhiteSpace(prompt))
            {
                continue;
            }

            try
            {
                if (string.Equals(prompt.Trim(), "/index", StringComparison.OrdinalIgnoreCase))
                {
                    Console.WriteLine("Indexering startar...");
                    await codeIndex.IndexAsync(cancellationToken);
                    Console.WriteLine("Indexeringen är klar.");
                }
                else
                {
                    Console.WriteLine();
                    // Skriver ut rad för rad så att Markdown-tecken kan rensas bort (konsolen kan inte rendera dem).
                    var line = new System.Text.StringBuilder();
                    await foreach (var text in agent.AskAsync(prompt, cancellationToken))
                    {
                        foreach (var ch in text)
                        {
                            if (ch == '\n')
                            {
                                WriteCleanLine(line.ToString());
                                line.Clear();
                            }
                            else
                            {
                                line.Append(ch);
                            }
                        }
                    }
                    if (line.Length > 0)
                        WriteCleanLine(line.ToString());
                    Console.WriteLine();
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogError("Något gick fel: {Message}", ex.Message); // kort meddelande i stället för hela stacktracen
                if (ex.Message.Contains("exceed_context", StringComparison.OrdinalIgnoreCase))
                    Console.WriteLine("Kontexten blev full. Ställ en snävare fråga, eller starta om för att tömma historiken.");
            }

            Console.WriteLine();
        }
    }
}
