param(
    [string]$Configuration = "Release",
    [string]$ClassIslandDir = "",
    [string]$DistDir = ""
)

$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $MyInvocation.MyCommand.Path
$project = Join-Path $root "AIIsland.Agent.csproj"

function Resolve-ClassIslandDir {
    param([string]$Explicit)

    if ($Explicit) {
        return $Explicit
    }

    if ($env:CLASSISLAND_DIR) {
        return $env:CLASSISLAND_DIR
    }

    # Prefer the running ClassIsland instance so portable/custom installs work without extra setup.
    foreach ($processName in @("ClassIsland.Desktop", "ClassIsland")) {
        try {
            $process = Get-Process -Name $processName -ErrorAction SilentlyContinue |
                Where-Object { $_.Path } |
                Select-Object -First 1
            if ($process) {
                return (Split-Path -Parent $process.Path)
            }
        }
        catch {
            # Fall through to default install locations if the process path cannot be read.
        }
    }

    $candidates = @()
    if ($env:ProgramFiles) {
        $candidates += (Join-Path $env:ProgramFiles "ClassIsland\app-2.1.0.1-0")
    }
    if (${env:ProgramFiles(x86)}) {
        $candidates += (Join-Path ${env:ProgramFiles(x86)} "ClassIsland\app-2.1.0.1-0")
    }
    if ($env:LOCALAPPDATA) {
        $candidates += (Join-Path $env:LOCALAPPDATA "Programs\ClassIsland\app-2.1.0.1-0")
    }
    foreach ($candidate in $candidates) {
        if ($candidate -and (Test-Path (Join-Path $candidate "ClassIsland.dll"))) {
            return $candidate
        }
    }

    return ""
}

$ClassIslandDir = Resolve-ClassIslandDir -Explicit $ClassIslandDir
if (-not $ClassIslandDir) {
    throw @"
ClassIsland installation directory not found. Specify it in one of these ways:
  .\build.ps1 -ClassIslandDir "C:\Program Files\ClassIsland\app-2.1.0.1-0"
  set the CLASSISLAND_DIR environment variable
  or start ClassIsland first (the script reads the running process path)
"@
}
if (-not (Test-Path (Join-Path $ClassIslandDir "ClassIsland.dll"))) {
    throw "Invalid ClassIsland directory (ClassIsland.dll is missing): $ClassIslandDir"
}

function Resolve-DotnetExe {
    if ($env:DOTNET_ROOT) {
        $candidate = Join-Path $env:DOTNET_ROOT "dotnet.exe"
        if (Test-Path $candidate) { return $candidate }
    }

    $command = Get-Command dotnet -ErrorAction SilentlyContinue
    if ($command) { return $command.Source }
    return ""
}

$dotnet = Resolve-DotnetExe
if (-not $dotnet) {
    throw "dotnet not found. Install the .NET 8 SDK, or set DOTNET_ROOT to an SDK directory."
}

$buildArgs = @($project, "-c", $Configuration, "-v", "minimal", "-p:ClassIslandDir=$ClassIslandDir")

Write-Host "ClassIsland: $ClassIslandDir" -ForegroundColor DarkGray
Write-Host "dotnet: $dotnet" -ForegroundColor DarkGray
Write-Host "Building $project ..." -ForegroundColor Cyan
& $dotnet build @buildArgs
if ($LASTEXITCODE -ne 0) { throw "Build failed (exit $LASTEXITCODE)" }

$bin = Join-Path $root "bin\$Configuration"
if (-not (Test-Path $bin)) { throw "Build output not found: $bin" }

$distParent = if ($DistDir) { $DistDir } else { Join-Path (Split-Path -Parent $root) "dist" }
$dist = Join-Path $distParent "AIIsland.Agent"
if (Test-Path $dist) { Remove-Item $dist -Recurse -Force }
New-Item -ItemType Directory -Path $dist -Force | Out-Null

Copy-Item (Join-Path $bin "AIIsland.Agent.dll") $dist
Copy-Item (Join-Path $bin "AIIsland.Agent.pdb") $dist -ErrorAction SilentlyContinue
# ClassIsland loads plugins through AssemblyDependencyResolver, which requires
# <plugin>.deps.json next to the dll; without it the host reports
# "Failed to locate managed application".
Copy-Item (Join-Path $bin "AIIsland.Agent.deps.json") $dist
Copy-Item (Join-Path $bin "AIIsland.Agent.runtimeconfig.json") $dist -ErrorAction SilentlyContinue
Copy-Item (Join-Path $root "manifest.yml") $dist
Copy-Item (Join-Path $root "icon.png") $dist
Copy-Item (Join-Path $root "icon.ico") $dist -ErrorAction SilentlyContinue
Copy-Item (Join-Path $root "icon.svg") $dist -ErrorAction SilentlyContinue
Copy-Item (Join-Path $root "README.md") $dist
New-Item -ItemType Directory -Path (Join-Path $dist "prompts") -Force | Out-Null
Copy-Item (Join-Path $root "prompts\system-prompt.md") (Join-Path $dist "prompts") -ErrorAction SilentlyContinue
New-Item -ItemType Directory -Path (Join-Path $dist "docs") -Force | Out-Null
Copy-Item (Join-Path $root "docs\*.md") (Join-Path $dist "docs") -ErrorAction SilentlyContinue
New-Item -ItemType Directory -Path (Join-Path $dist "skills") -Force | Out-Null
Copy-Item (Join-Path $root "skills\*.md") (Join-Path $dist "skills") -ErrorAction SilentlyContinue

# Install zip: archive root contains the plugin files directly.
$distZip = Join-Path $distParent "AIIsland.Agent.zip"
if (Test-Path $distZip) { Remove-Item $distZip -Force }
Compress-Archive -Path (Join-Path $dist "*") -DestinationPath $distZip -CompressionLevel Optimal

Write-Host "Packaged to $dist" -ForegroundColor Green
Write-Host "Zip: $distZip" -ForegroundColor Green
Get-ChildItem $dist -Recurse | Select-Object FullName, Length | Format-Table -AutoSize
