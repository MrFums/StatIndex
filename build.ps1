# Builds the plugin for SPT 5.0 and 4.1, zips them to dist\5.0 and dist\4.1, installs each to its SPT folder.
#   .\build.ps1 [-Spt 5.0|4.1] [-SPTPath D:\SPT] [-NoInstall] [-VirusTotal]
# Without -Spt it builds both. SPT folders are read from spt-path.txt (5.0) and spt41-path.txt (4.1); -SPTPath needs -Spt.
# -VirusTotal uploads each shipped DLL to VirusTotal (public) and writes "name: report link" lines to dist\virustotal.txt.
# It needs the API key in the user environment variable VT_API_KEY.
param(
    [ValidateSet('5.0', '4.1')] [string[]] $Spt = @('5.0', '4.1'),
    [string] $SPTPath = '',
    [switch] $NoInstall,
    [switch] $VirusTotal
)

$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot
if ($SPTPath -and $Spt.Count -ne 1) { throw '-SPTPath is one SPT folder, so say which version it is with -Spt 5.0 or -Spt 4.1.' }
$project = Join-Path $root 'StatIndex\StatIndex.csproj'
$version = ([xml](Get-Content $project)).Project.PropertyGroup.Version | Where-Object { $_ } | Select-Object -First 1
$pluginVersion = Select-String -Path (Join-Path $root 'StatIndex\Plugin.cs') -Pattern 'Version = "(.+)"' | ForEach-Object { $_.Matches[0].Groups[1].Value }
if ($pluginVersion -ne $version) {
    throw "Version mismatch: StatIndex.csproj $version, Plugin.cs $pluginVersion."
}

# where each version's SPT folder is, checked before anything is built
$folders = @{}
foreach ($v in $Spt) {
    $pathFile = Join-Path $root $(if ($v -eq '5.0') { 'spt-path.txt' } else { 'spt41-path.txt' })
    $folder = $SPTPath
    if (-not $folder -and (Test-Path $pathFile)) { $folder = (Get-Content $pathFile -TotalCount 1).Trim() }
    $needs = if ($v -eq '5.0') { 'BepInEx\interop\Assembly-CSharp.dll' } else { 'EscapeFromTarkov_Data\Managed\Assembly-CSharp.dll' }
    if (-not $folder -or -not (Test-Path (Join-Path $folder $needs))) {
        $hint = if ($v -eq '5.0') { ' Start the game once first, so BepInEx can make BepInEx\interop.' } else { '' }
        throw "Point the script at your SPT $v folder: -Spt $v -SPTPath D:\SPT, or put the path in $(Split-Path $pathFile -Leaf).$hint"
    }
    $folders[$v] = $folder
}

# the SDK may be installed per-user, so it may not be on PATH
$userDotnet = Join-Path $env:LOCALAPPDATA 'Microsoft\dotnet\dotnet.exe'
$dotnet = if (Test-Path $userDotnet) { $userDotnet } else { 'dotnet' }
$dist = Join-Path $root 'dist'
Add-Type -AssemblyName System.IO.Compression, System.IO.Compression.FileSystem

$stages = @()
foreach ($v in $Spt) {
    & $dotnet build $project -c Release --nologo "-p:Spt=$v" "-p:SPTPath=$($folders[$v])"
    if ($LASTEXITCODE -ne 0) { throw "Plugin build for SPT $v failed." }

    $stage = Join-Path $dist "$v\StatIndex-$version"
    if (Test-Path $stage) { Remove-Item $stage -Recurse -Force }
    $plugin = Join-Path $stage 'BepInEx\plugins\StatIndex'
    New-Item -ItemType Directory -Force $plugin | Out-Null
    Copy-Item (Join-Path $root "StatIndex\bin\$v\StatIndex.dll"), (Join-Path $root 'LICENSE'), (Join-Path $root "files\$v\statindex-data.json") $plugin
    $stages += $stage

    $zip = "$stage$(if ($v -eq '5.0') { '-spt5' }).zip"
    if (Test-Path $zip) { Remove-Item $zip }
    # forward slashes so every unzip tool sees folders
    $archive = [System.IO.Compression.ZipFile]::Open($zip, 'Create')
    try {
        Get-ChildItem $stage -Recurse -File | ForEach-Object {
            $entry = $_.FullName.Substring($stage.Length + 1).Replace('\', '/')
            [System.IO.Compression.ZipFileExtensions]::CreateEntryFromFile($archive, $_.FullName, $entry) | Out-Null
        }
    }
    finally {
        $archive.Dispose()
    }
    Write-Host "Packed $zip"
}

if ($VirusTotal) {
    $key = [Environment]::GetEnvironmentVariable('VT_API_KEY', 'User')
    if (-not $key) { $key = $env:VT_API_KEY }
    if (-not $key) { throw 'Set the VirusTotal API key first: [Environment]::SetEnvironmentVariable(''VT_API_KEY'', ''<key>'', ''User'')' }

    # the DLLs that ship, from the zips' staging folders
    $dlls = Get-ChildItem $stages -Recurse -File -Filter *.dll
    if (-not $dlls) { throw 'No DLLs to upload.' }

    # VirusTotal uploads are public: stop if a DLL holds a local path or a private word.
    # private-terms.txt (gitignored) holds your own words, one per line.
    $private = @('C:\Users', 'C:/Users')
    $termsFile = Join-Path $root 'private-terms.txt'
    if (Test-Path $termsFile) { $private += Get-Content $termsFile | Where-Object { $_.Trim() } | ForEach-Object { $_.Trim() } }
    foreach ($file in $dlls) {
        $text = [System.Text.Encoding]::GetEncoding(28591).GetString([System.IO.File]::ReadAllBytes($file.FullName))
        $wide = [System.Text.Encoding]::Unicode.GetString([System.IO.File]::ReadAllBytes($file.FullName))
        foreach ($p in $private) {
            if ($text.IndexOf($p, [StringComparison]::OrdinalIgnoreCase) -ge 0 -or $wide.IndexOf($p, [StringComparison]::OrdinalIgnoreCase) -ge 0) {
                throw "Not uploading: $($file.Name) contains '$p'."
            }
        }
    }

    $lines = @()
    foreach ($file in $dlls) {
        # upload from the DLL's folder by bare name, so only the file name is sent
        Push-Location $file.DirectoryName
        try { $response = & curl.exe -s -S --fail-with-body -X POST 'https://www.virustotal.com/api/v3/files' -H "x-apikey: $key" -F "file=@$($file.Name)" }
        finally { Pop-Location }
        if ($LASTEXITCODE -ne 0) { throw "VirusTotal upload of $($file.Name) failed: $response" }
        $sha = (Get-FileHash $file.FullName -Algorithm SHA256).Hash.ToLowerInvariant()
        $lines += "$($file.Name) ($($file.FullName.Substring($dist.Length + 1).Split('\')[0])): https://www.virustotal.com/gui/file/$sha"
    }
    Set-Content -Path (Join-Path $dist 'virustotal.txt') -Value $lines -Encoding ascii
    Write-Host 'VirusTotal (scans take a minute or two to finish):'
    $lines | ForEach-Object { Write-Host "  $_" }
}

if (-not $NoInstall) {
    foreach ($v in $Spt) {
        $dest = Join-Path $folders[$v] 'BepInEx\plugins\StatIndex'
        New-Item -ItemType Directory -Force $dest | Out-Null
        # learned-locks.json is the player's, leave it
        try { Copy-Item (Join-Path $dist "$v\StatIndex-$version\BepInEx\plugins\StatIndex\*") -Destination $dest -Force -ErrorAction Stop; Write-Host "Installed to $dest" }
        catch { Write-Warning "Couldn't copy the plugin into $dest. Close the game and build again. ($($_.Exception.Message))" }
    }
}
