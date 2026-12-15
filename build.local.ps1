# Local helper: keeps build output in a short path (Windows MAX_PATH = 260) when the repository
# lives in a deeply nested folder. CI does not need it.
param([string]$Target = "build", [string]$Configuration = "Release")
$artifacts = Join-Path $env:TEMP "stein-art"
dotnet $Target SteinAnimation.sln -c $Configuration "-p:ArtifactsPath=$artifacts" @args
