$ErrorActionPreference = 'Stop'

$dotnetDir = Join-Path $env:LOCALAPPDATA "Microsoft\dotnet"
$jdkDir = Join-Path $env:LOCALAPPDATA "Programs\jdk-21"
$androidSdkDir = Join-Path $env:LOCALAPPDATA "Android\Sdk"

$env:DOTNET_ROOT = $dotnetDir
$env:JAVA_HOME = $jdkDir
$env:ANDROID_HOME = $androidSdkDir
$env:ANDROID_SDK_ROOT = $androidSdkDir

$desiredPaths = @(
    $dotnetDir,
    (Join-Path $jdkDir "bin"),
    (Join-Path $androidSdkDir "platform-tools"),
    (Join-Path $androidSdkDir "cmdline-tools\latest\bin")
)

$existingEntries = @()
if ($env:PATH) {
    $existingEntries = $env:PATH -split ';' | Where-Object { $_ -and $_.Trim() -ne '' }
}

$normalizedDesired = $desiredPaths | ForEach-Object { $_.TrimEnd('\') }
$filteredExisting = $existingEntries | Where-Object {
    $norm = $_.TrimEnd('\')
    -not ($normalizedDesired -contains $norm)
}

$env:PATH = (($desiredPaths + $filteredExisting) -join ';')
