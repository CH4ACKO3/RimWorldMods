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

    $extra = @()
    if ($name -eq 'SimpleMendingYourself') {
        $dll = $env:SimpleMendingAssemblyPath
        if (!$dll) {
            $dll = & "$PSScriptRoot/Fetch-SimpleMending.ps1" -OutputDirectory "$root/artifacts/refs/smy-$([guid]::NewGuid())"
        }
        if ((Get-FileHash -LiteralPath $dll).Hash -ne '54210D9BE6E7D0D77C3B09A5A6112F51EBEDFED619ABE56D5253A39D0DEF030A') {
            throw 'Unexpected Simple Mending assembly'
        }
        $extra = @("-p:SimpleMendingAssemblyPath=$dll")
    }
    dotnet build $project @extra -c Release -o "$out/build"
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
    Get-ChildItem $dir -Directory | Where-Object { $_.Name -notin @('Source','Docs') } | Copy-Item -Destination $package -Recurse -Force
    foreach ($file in 'LoadFolders.xml','LICENSE','README.md') {
        if (Test-Path "$dir/$file") { Copy-Item "$dir/$file" $package }
    }
    if ($Version) {
        $file = "$package/About/About.xml"
        $xml = [xml](Get-Content $file -Raw)
        $node = $xml.SelectSingleNode('/ModMetaData/modVersion')
        if (!$node) { $node = $xml.DocumentElement.AppendChild($xml.CreateElement('modVersion')) }
        if ($node.InnerText -ne $Version) {
            $node.InnerText = $Version
            $xml.Save($file)
        }
    }
    Compress-Archive -Path $package -DestinationPath "$out/$name.zip" -Force
}
