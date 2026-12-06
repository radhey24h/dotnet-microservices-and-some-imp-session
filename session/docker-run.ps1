<#
.SYNOPSIS
  Runs one Session demo inside the official .NET 10 SDK container (no local .NET build needed).

.DESCRIPTION
  Useful when your machine cannot run locally built .NET binaries (for example Windows App Control /
  Smart App Control blocks unsigned DLLs) or when you do not have the .NET 10 SDK installed.

.EXAMPLE
  .\docker-run.ps1 Microservices/03-Resilience                       # interactive menu
  .\docker-run.ps1 Microservices/03-Resilience breaker               # one scenario
  .\docker-run.ps1 DotNetCore/05-AsyncAwait --all                    # everything
  .\docker-run.ps1 Microservices/01-Cqrs -Port 5301                  # web demo, then browse http://localhost:5301
#>
param(
    [Parameter(Mandatory, Position = 0)][string]$Project,
    [Parameter(Position = 1, ValueFromRemainingArguments)][string[]]$DemoArgs = @(),
    [int]$Port = 0
)

$project = $Project -replace '\\', '/'
$docker = @('run', '--rm')

# Allocate a TTY only when this script itself runs in a real terminal (needed for the interactive menu).
if (-not [Console]::IsInputRedirected) { $docker += '-it' } else { $docker += '-i' }

$docker += @('-v', "${PSScriptRoot}:/s", '-v', 'session-nuget:/root/.nuget/packages', '-w', "/s/$project")

if ($Port -gt 0) {
    $docker += @('-p', "${Port}:${Port}", '-e', "ASPNETCORE_URLS=http://0.0.0.0:$Port", '-e', 'ASPNETCORE_ENVIRONMENT=Development')
}

$docker += @('mcr.microsoft.com/dotnet/sdk:10.0', 'dotnet', 'run', '--')
$docker += $DemoArgs

Write-Host "docker $($docker -join ' ')" -ForegroundColor DarkGray
& docker @docker
