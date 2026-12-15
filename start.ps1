$models = "E:\AI-models\"
$llama  = "E:\AI-models\llama"
$server = Join-Path $llama "llama-server.exe"
$main = "Qwen_Qwen3.5-4B-Q6_K_L.gguf"
$embed = "Qwen3-Embedding-0.6B-Q8_0.gguf"

Start-Process -FilePath $server -WorkingDirectory $llama -ArgumentList @(
    "-m", "$models\$main",
    "-c", "32768", "-np", "1", "-ngl", "99",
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
