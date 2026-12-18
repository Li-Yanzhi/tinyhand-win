#Requires -Version 7.4
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string] $Compiler,
    [string] $Version = '0.0.0',
    [string] $OutputDirectory = (Join-Path $PSScriptRoot '..\artifacts\installer')
)

$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $true
$compilerPath = (Resolve-Path -LiteralPath $Compiler).Path
$repo = Split-Path -Parent $PSScriptRoot
$parsedVersion = $null
if ($Version -notmatch '^[0-9]+\.[0-9]+\.[0-9]+$' -or
    -not [version]::TryParse($Version, [ref] $parsedVersion) -or $Version -ne $parsedVersion.ToString(3) -or
    $parsedVersion.Major -gt 65534 -or $parsedVersion.Minor -gt 65534 -or $parsedVersion.Build -gt 65534) {
    throw 'Version must contain three canonical numeric components from 0 to 65534.'
}
$output = (New-Item -ItemType Directory -Path $OutputDirectory -Force).FullName
$work = (New-Item -ItemType Directory -Path (Join-Path ([IO.Path]::GetTempPath()) "TinyHand.Build.$([guid]::NewGuid().ToString('N'))")).FullName
try {
    $payload = Join-Path $work 'payload'
    dotnet publish (Join-Path $repo 'src\TinyHand.Win\TinyHand.Win.csproj') -c Release -r win-x64 --self-contained false `
        -p:DebugType=None -p:Version=$Version -o $payload
    $appVersion = [Reflection.AssemblyName]::GetAssemblyName((Join-Path $payload 'TinyHand.Win.dll')).Version
    if ($appVersion.ToString(3) -ne $Version -or $appVersion.Revision -ne 0) {
        throw "The published app version $appVersion does not match $Version."
    }

    Add-Type -AssemblyName System.Drawing
    foreach ($file in Get-ChildItem -LiteralPath (Join-Path $payload 'assets') -Filter 'hand_*.png' -File) {
        $source = [Drawing.Image]::FromFile($file.FullName)
        $temporaryPng = "$($file.FullName).tmp"
        try {
            $scale = [Math]::Min(1.0, 1024.0 / [Math]::Max($source.Width, $source.Height))
            $width = [Math]::Max(1, [int]($scale * $source.Width))
            $height = [Math]::Max(1, [int]($scale * $source.Height))
            $bitmap = [Drawing.Bitmap]::new($width, $height, [Drawing.Imaging.PixelFormat]::Format32bppArgb)
            try {
                $gfx = [Drawing.Graphics]::FromImage($bitmap)
                try {
                    $gfx.InterpolationMode = [Drawing.Drawing2D.InterpolationMode]::HighQualityBicubic
                    $gfx.DrawImage($source, 0, 0, $width, $height)
                } finally { $gfx.Dispose() }
                $bitmap.Save($temporaryPng, [Drawing.Imaging.ImageFormat]::Png)
            } finally { $bitmap.Dispose() }
        } finally { $source.Dispose() }
        [IO.File]::Move($temporaryPng, $file.FullName, $true)
    }

    dotnet run --project (Join-Path $repo 'tests\TinyHand.Win.Tests.csproj') -c Release -- --package $payload
    $manifest = Invoke-RestMethod 'https://dotnetcli.blob.core.windows.net/dotnet/release-metadata/10.0/releases.json'
    $release = $manifest.releases | Where-Object { $_.'release-version' -eq $manifest.'latest-release' }
    $runtime = $release.windowsdesktop.files | Where-Object { $_.rid -eq 'win-x64' -and $_.name -eq 'windowsdesktop-runtime-win-x64.exe' }
    if ($runtime.url -notmatch '^https://builds\.dotnet\.microsoft\.com/dotnet/WindowsDesktop/[0-9.]+/windowsdesktop-runtime-[0-9.]+-win-x64\.exe$' `
        -or $runtime.hash -notmatch '^[a-fA-F0-9]{128}$') {
        throw 'Microsoft did not return valid x64 .NET Desktop Runtime metadata.'
    }
    $runtimeExe = Join-Path $work 'runtime.exe'
    Invoke-WebRequest -Uri $runtime.url -OutFile $runtimeExe
    if ((Get-FileHash -LiteralPath $runtimeExe -Algorithm SHA512).Hash -ne $runtime.hash) {
        throw 'The downloaded .NET Desktop Runtime did not match the official SHA-512 hash.'
    }
    $sha256 = (Get-FileHash -LiteralPath $runtimeExe -Algorithm SHA256).Hash.ToLowerInvariant()
    & $compilerPath "/DAppVersion=$Version" "/DPayloadDir=$payload" "/DOutputDir=$output" `
        "/DRuntimeUrl=$($runtime.url)" "/DRuntimeSha256=$sha256" (Join-Path $PSScriptRoot 'TinyHand.iss')
    $setup = Get-Item -LiteralPath (Join-Path $output 'TinyHand.Win-Setup-x64.exe')
    if ($setup.Length -gt 10MB) {
        throw "The installer exceeds the 10 MiB budget: $($setup.Length) bytes."
    }
    Write-Host "Installer: $($setup.FullName), $($setup.Length) bytes."
} finally {
    Remove-Item -LiteralPath $work -Recurse -Force
}
