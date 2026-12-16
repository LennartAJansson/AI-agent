# CodeSearchMcp

MCP-server (stdio) som ger Claude tillgång till samma kodindex som ConsoleApp2 använder.
Ingen kod kopieras: projektet länkar `CodeIndex.cs` och `appsettings.json` från ConsoleApp2,
så index, mappar och embedding-inställningar är alltid desamma.

Verktyg:

- `search_code(query)` - semantisk sökning, upp till 8 olika filer med sökväg, radintervall och utdrag.
- `read_file(path, startLine, endLine)` - läser en `.cs`-fil (bara inom de indexerade mapparna), med radnummer.

## Krav

- Embedding-servern måste köra (port 8081, startas av `start.ps1` / `start-35b.ps1`). Chattmodellen behövs inte:
  det är Claude som svarar.
- Indexet måste vara byggt (`/index` i ConsoleApp2).

## Bygg

    dotnet publish E:\AI-Models\CodeAgent\CodeSearchMcp -c Release -o E:\AI-Models\CodeAgent\publish\CodeSearchMcp

## Koppla till Claude Desktop

Lägg till i `%APPDATA%\Claude\claude_desktop_config.json` och starta om Claude Desktop:

    {
      "mcpServers": {
        "kodsok": {
          "command": "E:\\AI-Models\\CodeAgent\\publish\\CodeSearchMcp\\CodeSearchMcp.exe"
        }
      }
    }

## Koppla till Claude Code

    claude mcp add kodsok -- E:\AI-Models\CodeAgent\publish\CodeSearchMcp\CodeSearchMcp.exe

## Säkerhet

Servern är skrivskyddad. `read_file` läser bara `.cs`-filer under de mappar som står i `CodeIndex:SourcePaths`.
Sökresultat och filinnehåll skickas till Claude, alltså lämnar de din dator. Indexera inte hemligheter.
