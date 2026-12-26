# Builds the installer, the portable zip and the update files into release/.
# The installed app looks for updates in the GitHub repository named by <UpdateSource> in src/QuotaBarWin.csproj.
# Raise <Version> in src/QuotaBarWin.csproj first. Keep the earlier files in release/: the small update is made from them.
param(
    [string]$Out = "$PSScriptRoot/release",
    [string]$Version = '',
    [string]$TestSource = ''   # a folder or http address, for trying updates out without GitHub
)
$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $true
$project = "$PSScriptRoot/src/QuotaBarWin.csproj"
if (-not $Version) { $Version = ([xml](Get-Content $project -Raw)).SelectSingleNode('//Version').InnerText }
$source = @(if ($TestSource) { "-p:UpdateSource=$TestSource" })

$files = Join-Path ([IO.Path]::GetTempPath()) "quotabar-pack-$([guid]::NewGuid().ToString('N'))"
try {
    dotnet publish $project -c Release -r win-x64 --self-contained true -p:DebugType=none "-p:Version=$Version" @source -o $files -v q --nologo
    $built = (Get-Item "$files/QuotaBarWin.exe").VersionInfo.ProductVersion -replace '\+.*'
    if ($built -ne $Version) { throw "The built app says it is $built, not $Version." }
    Copy-Item "$PSScriptRoot/README.md", "$PSScriptRoot/THIRD-PARTY-NOTICES.md" $files
    Push-Location $PSScriptRoot
    try {
        dotnet tool restore | Out-Null
        # The id is also the install folder under %LOCALAPPDATA%. It must differ from QuotaBarWin, where the app keeps its cache.
        dotnet vpk pack --skip-updates --packId QuotaBarForWindows --packVersion $Version --runtime win-x64 --packDir $files --mainExe QuotaBarWin.exe `
            --packTitle 'QuotaBar for Windows' --packAuthors 'QuotaBar for Windows' --icon "$PSScriptRoot/src/app.ico" --shortcuts StartMenuRoot --outputDir $Out
    } finally { Pop-Location }
} finally { if (Test-Path $files) { Remove-Item $files -Recurse -Force } }
