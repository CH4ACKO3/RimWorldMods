param([ValidateSet('verify','bootstrap','publish','validate')]$Mode='verify',
      [string]$Mod, [string]$Notes)
$ErrorActionPreference='Stop'
. "$PSScriptRoot/SteamSession.ps1"
if ($Mode -ne 'verify') {
    if ($Mod -cnotmatch '^[A-Za-z0-9_]+$' -or $Mod -eq 'all') { throw 'Select exactly one mod' }
    $root=Join-Path $env:RUNNER_TEMP 'payload'
    Expand-Archive -LiteralPath "artifacts/$Mod/$Mod.zip" -DestinationPath $root
    $content="$root/$Mod".Replace('\','/')
    $about=([xml](Get-Content "$content/About/About.xml" -Raw)).ModMetaData
    $idFile="$content/About/PublishedFileId.txt"
    $id='0'
    if (Test-Path $idFile) {
        $id=(Get-Content $idFile -Raw).Trim()
        if ($id -notmatch '^[1-9][0-9]+$') { throw 'Invalid Workshop ID' }
    }
    if ($Mode -eq 'bootstrap' -and $id -ne '0') { throw 'Already linked' }
    if ($Mode -eq 'publish' -and $id -eq '0') { throw 'Missing Workshop ID' }
    $vdf="$root/upload.vdf"
    $lines=@('"workshopitem"','{','"appid" "294100"',('"publishedfileid" "'+$id+'"'),('"contentfolder" "'+$content+'"'))
    if ($id -eq '0') {
        $title=$about.name
        if (!$title -or $title -match '["\\\r\n]') { throw 'Invalid item title' }
        $lines+='"visibility" "2"'
        $lines+='"title" "'+$title+'"'
    } else {
        if (!$Notes -or $Notes.Length -gt 500 -or $Notes -match '["\\\r\n]') { throw 'Invalid change note' }
        $lines+='"changenote" "'+$Notes+'"'
    }
    if (Test-Path "$content/About/Preview.png") { $lines+='"previewfile" "'+$content+'/About/Preview.png"' }
    $lines+'}' | Set-Content $vdf -Encoding utf8NoBOM
    if ($Mode -eq 'validate') { Write-Host "Validated $Mod ($id)"; return }
}
if (!$env:STEAM_USERNAME -or !$env:STEAM_CONFIG_VDF_BASE64) { throw 'Missing Steam credentials' }
$steam=Join-Path $env:RUNNER_TEMP 'publisher-steam'
New-Item $steam -ItemType Directory | Out-Null
Invoke-WebRequest https://steamcdn-a.akamaihd.net/client/installer/steamcmd.zip -OutFile "$steam/steam.zip"
Expand-Archive "$steam/steam.zip" $steam
Push-Location $steam
try {
    & ./steamcmd.exe +quit *> $null
    if ($LASTEXITCODE -notin 0,7) { throw 'SteamCMD setup failed' }
    [IO.File]::WriteAllBytes("$steam/config/config.vdf",[Convert]::FromBase64String($env:STEAM_CONFIG_VDF_BASE64))
    Restore-SteamSession $steam
    $login=@('+@ShutdownOnFailedCommand','1','+@NoPromptForPassword','1','+login',$env:STEAM_USERNAME)
    & ./steamcmd.exe @login +quit *> $null
    $accountId=76561198282827726L-76561197960265728L
    if ($LASTEXITCODE -or !(Select-String -LiteralPath logs/connection_log.txt -SimpleMatch "RecvMsgClientLogOnResponse() : [U:1:$accountId] 'OK'" -Quiet)) { throw 'SteamCMD owner login failed' }
    Save-SteamSession $steam
    if ($Mode -eq 'verify') { Write-Host 'Steam owner verified. No upload.'; return }
    & ./steamcmd.exe @login +workshop_build_item $vdf +quit *> $null
    $code=$LASTEXITCODE
    if (!$code) { Save-SteamSession $steam }
    if ((Get-Content $vdf -Raw) -notmatch '"publishedfileid"\s+"([1-9][0-9]+)"') { throw 'Check Workshop before retrying' }
    $actual=$Matches[1]
    if ($code -or ($id -ne '0' -and $actual -ne $id) -or !(Select-String -LiteralPath logs/workshop_log.txt -Pattern ("Upload finished for workshop item "+$actual+" : OK\s*$") -Quiet)) { throw "Check item $actual before retrying" }
    "Workshop $Mod https://steamcommunity.com/sharedfiles/filedetails/?id=$actual" >> $env:GITHUB_STEP_SUMMARY
    if ($Mode -eq 'bootstrap') { "Save $actual in mods/$Mod/About/PublishedFileId.txt before tagging." >> $env:GITHUB_STEP_SUMMARY }
} finally { Pop-Location }
