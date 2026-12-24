#!/usr/bin/env pwsh
# Start StoryTime stack when Docker Desktop is running
Set-Location $PSScriptRoot\..
docker compose up --build -d
docker compose ps
Write-Host "Web: http://localhost:8080"
Write-Host "API: http://localhost:5080/health"
