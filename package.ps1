$ErrorActionPreference = 'Stop'
Push-Location $PSScriptRoot
try {
    dotnet restore TargetLedger.csproj --locked-mode
    if ($LASTEXITCODE -ne 0) { throw 'Restore failed' }
    dotnet build TargetLedger.csproj -c Release --no-restore -t:Rebuild -warnaserror
    if ($LASTEXITCODE -ne 0) { throw 'Release failed' }
    $bin = Join-Path $PSScriptRoot 'bin/Release'
    $manifest = Get-Content (Join-Path $bin 'TargetLedger.json') -Raw -Encoding UTF8 | ConvertFrom-Json
    $version = $manifest.AssemblyVersion
    $dll = Join-Path $bin 'TargetLedger.dll'
    if ([Reflection.AssemblyName]::GetAssemblyName($dll).Version.ToString() -ne $version -or
        $manifest.InternalName -ne 'TargetLedger' -or $manifest.Author -ne 'Roxyz0501' -or
        $manifest.DalamudApiLevel -ne 15 -or $manifest.RepoUrl -ne 'https://github.com/Roxyz0501/TargetLedger' -or
        $manifest.IconUrl -ne 'https://raw.githubusercontent.com/Roxyz0501/TargetLedger/main/images/icon.png') {
        throw 'Distribution metadata mismatch'
    }
    $null = New-Item -Type Directory -Force -Path artifacts
    $zip = Join-Path $PSScriptRoot "artifacts/TargetLedger-$version.zip"
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    $files = 'TargetLedger.dll','TargetLedger.deps.json','TargetLedger.json','LICENSE','images/icon.png'
    $stream = [IO.File]::Create($zip)
    try {
        $archive = [IO.Compression.ZipArchive]::new($stream, [IO.Compression.ZipArchiveMode]::Create)
        try {
            foreach ($file in $files) {
                $root = if ($file.StartsWith('TargetLedger.')) { $bin } else { $PSScriptRoot }
                $null = [IO.Compression.ZipFileExtensions]::CreateEntryFromFile($archive, (Join-Path $root $file), $file)
            }
        } finally { $archive.Dispose() }
    } finally { $stream.Dispose() }
    $archive = [IO.Compression.ZipFile]::OpenRead($zip)
    try {
        if (Compare-Object $files $archive.Entries.FullName) { throw 'Unexpected archive layout' }
        foreach ($item in $archive.Entries) {
            $root = if ($item.FullName.StartsWith('TargetLedger.')) { $bin } else { $PSScriptRoot }
            $reader = $item.Open()
            try {
                if ((Get-FileHash -InputStream $reader).Hash -ne (Get-FileHash (Join-Path $root $item.FullName)).Hash) {
                    throw "Invalid archive entry $($item.FullName)"
                }
            } finally { $reader.Dispose() }
        }
    } finally { $archive.Dispose() }
    Get-FileHash $zip | Format-List
} finally { Pop-Location }
