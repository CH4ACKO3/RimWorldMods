param([string]$Mod = 'all', [string]$Version)
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot
$mods = Get-ChildItem "$root/mods" -Directory | Where-Object { $Mod -eq 'all' -or $_.Name -ceq $Mod }
if (!$mods) { throw "Unknown mod $Mod" }

$ids = @{}
foreach ($file in Get-ChildItem "$root/mods/*/About/PublishedFileId.txt") {
    $id = (Get-Content $file -Raw).Trim()
    if ($id -notmatch '^[1-9][0-9]+$' -or $ids.ContainsKey($id)) { throw "Invalid or duplicate Workshop ID in $file" }
    $ids[$id] = $file
}

foreach ($dir in $mods) {
    $name = $dir.Name
    $project = "$dir/Source/$name.csproj"
    $out = "$root/artifacts/$name"
    if ((Select-String -LiteralPath $project -SimpleMatch '$(CombatExtendedAssemblyPath)') -and !$env:CombatExtendedAssemblyPath) {
        $zip = "$root/artifacts/ce.zip"
        New-Item "$root/artifacts/refs" -ItemType Directory -Force | Out-Null
        if (!(Test-Path $zip)) {
            Invoke-WebRequest 'https://github.com/CombatExtended-Continued/CombatExtended/releases/download/v1.6.7.4.0/CombatExtended-v1.6.7.4.0.zip' -OutFile $zip
        }
        if ((Get-FileHash $zip).Hash -ne '29b75a55bfb2935ba4cbe85a0cb312490f4a100c1dd1d2e59bce31ef3d0df35a') { throw 'CE checksum mismatch' }
        $archive = [IO.Compression.ZipFile]::OpenRead($zip)
        try {
            [IO.Compression.ZipFileExtensions]::ExtractToFile($archive.GetEntry('CombatExtended/Assemblies/CombatExtended.dll'), "$root/artifacts/refs/CombatExtended.dll", $true)
        } finally { $archive.Dispose() }
    }

    dotnet build $project -c Release -o "$out/build"
    if ($LASTEXITCODE) { throw "Build failed for $name" }
    $package = "$out/package/$name"
    if (Test-Path -LiteralPath $package) {
        if ((Resolve-Path -LiteralPath $package).Path -ne [IO.Path]::GetFullPath($package)) { throw 'Unexpected package path' }
        Remove-Item -LiteralPath $package -Recurse -Force
    }
    $assemblies = "$package/Assemblies"
    if ($name -eq 'LocalResearchSearch' -or (Test-Path "$dir/1.7")) { $assemblies = "$package/1.7/Assemblies" }
    New-Item $assemblies -ItemType Directory -Force | Out-Null
    Copy-Item "$out/build/$name.dll" $assemblies
    Get-ChildItem $dir -Directory | Where-Object Name -ne Source | Copy-Item -Destination $package -Recurse -Force
    if ($Version) {
        $file = "$package/About/About.xml"
        $xml = [xml](Get-Content $file -Raw)
        $node = $xml.SelectSingleNode('/ModMetaData/modVersion')
        if (!$node) { $node = $xml.DocumentElement.AppendChild($xml.CreateElement('modVersion')) }
        $node.InnerText = $Version
        $xml.Save($file)
    }
    Compress-Archive -Path $package -DestinationPath "$out/$name.zip" -Force
}
