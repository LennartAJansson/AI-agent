# TODO – förbättringar av kodagenten

Prioriterad lista. P1 = gör först, P3 = när det finns tid. Allt nedan är förslag från en genomgång av koden; inget är testat på din hårdvara om inget annat anges.

Redan gjort: Microsoft Learn MCP-integration (`LearnTools.cs`), ny systemprompt, `-np 1` i `start.ps1`.

## P1 – Gör närmast

- [ ] **Verifiera Learn-integrationen.** Bygg, kontrollera raden "Microsoft Learn ansluten", kör valideringsfrågan (t.ex. Channels mot .NET 11) flera gånger och skriv ner den formulering som fungerar bäst.
- [ ] **Filter vid indexering.** Hoppa över `obj`, `bin`, `.git`, `.vs`, `node_modules` och genererade filer (`*.g.cs`, `*.Designer.cs`, `AssemblyInfo.cs`). Idag indexeras allt som matchar `*.cs`, inklusive genererad kod. Kräver omindexering.
- [ ] **Tåla felaktiga filer.** Fånga fel per fil i `IndexAsync` (läsfel, enorma filer), logga och gå vidare i stället för att avbryta hela körningen.
- [ ] **Verktyget `ReadFile(path, fromLine, toLine)`.** Idag får agenten bara fem utdrag och kan inte läsa mer av en fil den hittat. Begränsa till sökvägar under `CodeIndex:SourcePath`.
- [ ] **Verktyget `FindProjectInfo(path)`.** Läs närmaste `.csproj` och returnera `TargetFramework` och paketversioner, så att agenten vet vilken .NET-version koden riktar sig mot när den validerar mot Learn.
- [ ] **Begränsa verktygsloopen.** Sätt `MaximumIterationsPerRequest` (t.ex. 8) på `UseFunctionInvocation()` så att en liten modell inte fastnar i loopar.
- [ ] **Uppdatera README.** Sökvägen `D:\ConsoleApp2\...` är fel.

## P2 – Bättre sökresultat

- [ ] **Bättre chunkning.** Dela vid metod- och klassgränser (Roslyn eller enkel parsning) i stället för var 2400:e tecken. Lägg en rubrik först i varje chunk: repo, fil, klass, metod. Kräver omindexering.
- [ ] **Hybridsökning.** Lägg till SQLite FTS5 för exakta identifierare (`Channel.CreateBounded`) och slå ihop med vektorträffarna (Reciprocal Rank Fusion).
- [ ] **Fler filtyper.** `*.ts`, `*.html` (Angular), `*.c/.cpp/.h`, `platformio.ini`, `CMakeLists.txt` (ESP32), `*.csproj`, `README.md`, `*.sql`. Uppdatera verktygsbeskrivningen så att den inte säger "C#" om andra språk indexeras.
- [ ] **Hantera historiken.** Konversationen växer utan gräns. Trunkera eller sammanfatta äldre turer så att kontexten inte tar slut.
- [ ] **Sampling-inställningar.** Sätt temperatur m.m. i `ChatOptions` enligt Qwens rekommendationer för verktygsanrop.
- [ ] **Säkra servrarna.** `start.ps1` lyssnar på `0.0.0.0` utan API-nyckel. Byt till `127.0.0.1` på båda servrarna om inget annat skall nå dem.

## P3 – Prestanda och modell

- [ ] **Snabbare sökning.** Normalisera vektorer vid indexering, cacha dem i minnet och använd `TensorPrimitives` (System.Numerics.Tensors finns redan som beroende). Idag läses alla vektorer från SQLite vid varje sökning.
- [ ] **Reranking.** Hämta t.ex. 30 träffar och rerankera till 5 med Qwen3-Reranker-0.6B.
- [ ] **Testa större modell.** Qwen3.5-35B-A3B med experterna i RAM (`--n-cpu-moe`/`-ot`) eller Qwen3.5-9B. Idag används 5,7 av 8 GB VRAM med 4B + embeddingmodellen. Mät svarstid och kvalitet mot 4B; rapporter om `--n-cpu-moe` är blandade, så testa med senaste llama.cpp. Bara `start.ps1` behöver ändras.
- [ ] **Lokal kopia av dokumentationen (offline).** Indexera t.ex. dotnet/docs och dotnet/dotnet-api-docs med samma index som komplement till Learn live.
- [ ] **Städa `EmbeddingModel`-värdet.** Det är en filsökväg med dubbla snedstreck men används bara som etikett. Ändring kräver nytt index.
- [ ] **Ta bort onödigt.** `DeviceTools.GetPositionAsync` tvingar fram Windows Forms och Windows-TFM. Ta bort om det inte behövs.

## Att tänka på

- Frågor till Learn lämnar datorn. Systemprompten säger åt modellen att bara skicka typ- och metodnamn, men det är ingen teknisk spärr.
- Ändrar du källsökväg, embeddingmodell eller chunkning måste indexet byggas om med ny `CodeIndex:DatabasePath`.
