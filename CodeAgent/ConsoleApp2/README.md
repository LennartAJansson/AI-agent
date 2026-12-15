# Lokal kodsökning

Agenten kan söka semantiskt i C#-filer under `E:\GithubBackup`. Den använder en OpenAI-kompatibel embeddingserver på `http://localhost:8081/v1/embeddings` och chattservern som är konfigurerad under `AI:Endpoint`. Chattmodellen måste stödja verktygsanrop.

## Indexera

Starta embeddingservern och kör från en terminal:

```powershell
dotnet run --project D:\ConsoleApp2\ConsoleApp2\ConsoleApp2.csproj -- --index
```

Du kan också skriva `/index` vid appens prompt för att uppdatera indexet utan att starta om. Chatten väntar medan indexeringen körs; därefter kan du fortsätta ställa frågor. Ctrl+C avslutar appen och avbryter indexeringen.

Kör något av kommandona igen för att indexera nya och ändrade filer. Saknade filer tas bort från indexet när hela genomgången har slutförts. Vid avbrott kan kommandot köras igen. Symboliska länkar och andra reparse points följs inte. Inga källfiler ändras.

Indexet lagras som standard i `%LOCALAPPDATA%\ConsoleApp2\code-index.db`. Det innehåller både textutdrag och embeddings, så skydda filen på samma sätt som källkoden. Indexet kan vara ofullständigt medan indexering pågår.

## Sök

Starta appen normalt och ställ en fråga om koden, till exempel: `Var hanteras autentisering?`. Agenten kan då anropa sökverktyget, få upp till fem relevanta utdrag med sökvägar och radnummer och använda dem i sitt svar. Kontrollera alltid svaret mot originalfilerna; semantisk sökning kan missa träffar.

Källtexter skickas till den konfigurerade lokala embeddingservern. Utdrag som hittas skickas även till den konfigurerade chattservern, som bör vara lokal om koden ska stanna på datorn. Kontrollera konfigurationen innan den ändras.

## Microsoft Learn

Vid start ansluter agenten till Microsofts Learn MCP-server (`Learn:Endpoint`) och får verktygen `microsoft_docs_search`, `microsoft_docs_fetch` och `microsoft_code_sample_search`. Med dem kan agenten kontrollera kod mot aktuell .NET-dokumentation som modellen själv inte känner till. Nås inte Learn körs agenten som vanligt utan verktygen.

Sökfrågor till Learn skickas över internet. Systemprompten säger åt modellen att bara skicka typ- och metodnamn, aldrig egen källkod, men det är en instruktion till modellen och ingen teknisk spärr.

## Konfiguration

`appsettings.json` innehåller `CodeIndex:SourcePath`, `CodeIndex:EmbeddingEndpoint` och `CodeIndex:EmbeddingModel`. Den valfria inställningen `CodeIndex:DatabasePath` ändrar indexfilens sökväg. Inställningarna kan också anges som miljövariabler med dubbla understreck, exempelvis `CodeIndex__SourcePath`.

Om källsökvägen, embeddingmodellen eller embeddingserverns adress ändras måste ett nytt index byggas. Ange då en ny `CodeIndex:DatabasePath` och kör indexeringskommandot. Indexeringen kräver att embeddingservern kan ta emot OpenAI-kompatibla förfrågningar för flera texter åt gången.
