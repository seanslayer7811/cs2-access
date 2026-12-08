# Sets up the local AI for CS2 Access's City helper: installs Ollama (a free program that runs AI
# models on this computer) and downloads a model. Nothing is sent over the internet when you play;
# the download happens once, here.
# Usage: powershell -ExecutionPolicy Bypass -File setup-local-ai.ps1 [-Model qwen2.5:14b]
# qwen2.5:14b (about 9 GB) suits a graphics card with 12 GB or more; qwen2.5:7b (about 5 GB) for less.
param([string]$Model = "qwen2.5:14b")
$ErrorActionPreference = "Stop"
function Say($t) { Write-Host $t }

$exe = Join-Path $env:LOCALAPPDATA "Programs\Ollama\ollama.exe"
if (-not (Test-Path $exe) -and -not (Get-Command ollama -ErrorAction SilentlyContinue)) {
    Say "Installing Ollama..."
    winget install --id Ollama.Ollama -e --accept-source-agreements --accept-package-agreements
    if (-not (Test-Path $exe)) { Say "Ollama did not install. Get it from https://ollama.com/download and run this again."; exit 1 }
}
$ollama = if (Test-Path $exe) { $exe } else { (Get-Command ollama).Source }

# Make sure it is running.
try { Invoke-RestMethod -Uri http://localhost:11434/api/tags -TimeoutSec 3 | Out-Null }
catch {
    Say "Starting Ollama..."
    Start-Process -FilePath $ollama -ArgumentList "serve" -WindowStyle Hidden
    Start-Sleep 5
}

Say "Downloading the model $Model (this takes a while, once)..."
& $ollama pull $Model
if ($LASTEXITCODE -ne 0) { Say "The download failed. Check the internet connection and run this again."; exit 1 }

# Tell the mod which model to use.
$dir = Join-Path $env:LOCALAPPDATA "CS2 Access"
New-Item -ItemType Directory -Force $dir | Out-Null
Set-Content -Path (Join-Path $dir "local-model.txt") -Value $Model -Encoding ASCII

Say "Testing it..."
$body = @{ model = $Model; stream = $false; messages = @(@{ role = "user"; content = "Say OK" }) } | ConvertTo-Json -Depth 4
try {
    $r = Invoke-RestMethod -Uri http://localhost:11434/api/chat -Method Post -Body $body -ContentType "application/json" -TimeoutSec 300
    Say ("The local AI answered: " + $r.message.content)
    Say "Done. In the game: H, then Enter on the first entry, and type what you want."
} catch { Say "The model is installed but did not answer: $($_.Exception.Message)" }
