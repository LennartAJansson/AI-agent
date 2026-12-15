# Startar Qwen3.5-35B-A3B (MoE) i stället för 4B. Ej testat på denna dator.
# Experterna ligger i RAM och resten (attention, KV-cache) på GPU:n, så att det ryms i 8 GB VRAM.
# Vill du gå tillbaka till 4B, kör start.ps1 i stället.

$models = "E:\AI-models\"
$llama  = "E:\AI-models\llama"
$server = Join-Path $llama "llama-server.exe"
$main = "Qwen3.5-35B-A3B-UD-Q4_K_XL.gguf"
$embed = "Qwen3-Embedding-0.6B-Q8_0.gguf"

# --n-cpu-moe 99 lägger alla expertlager på CPU. Ger det laddningsfel i din llama.cpp-version:
# ta bort den raden och prova "-fit", "on" i stället (se kommentaren nedan).
# När det väl fungerar kan du sänka 99 stegvis (t.ex. 30) för att flytta experter till GPU:n så länge VRAM räcker.
Start-Process -FilePath $server -WorkingDirectory $llama -ArgumentList @(
    "-m", "$models\$main",
    "-c", "32768", "-np", "1", "-ngl", "99",
    "--n-cpu-moe", "99",
    # "-fit", "on",
    "-fa", "on", "-ctk", "q8_0", "-ctv", "q8_0",
    "--alias", "qwen35", "--jinja",
    "--host", "0.0.0.0", "--port", "8080"
)

Start-Process -FilePath $server -WorkingDirectory $llama -ArgumentList @(
    "-m", "$models\$embed",
    "-c", "2048", "-b", "2048", "-ub", "2048", "-np", "1", "-ngl", "99",
    "--embedding", "--pooling", "last",
    "--host", "0.0.0.0", "--port", "8081"
)
