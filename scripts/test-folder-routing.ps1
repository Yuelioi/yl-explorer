$ErrorActionPreference = 'Stop'
& (Join-Path $PSScriptRoot 'folder-routing.ps1') -Action Test
& (Join-Path $PSScriptRoot 'smoke.ps1')
