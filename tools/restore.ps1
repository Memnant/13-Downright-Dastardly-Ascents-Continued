param([Parameter(Mandatory=$true)][string]$BackupDirectory,[switch]$Apply,[switch]$RestoreSaves,
    [string]$NativeSavePath=(Join-Path $env:USERPROFILE 'AppData\LocalLow\LandCrab\PEAK\quicksave.peak'))
. (Join-Path $PSScriptRoot 'install-common.ps1')
$BackupDirectory=(Resolve-InstallPath $BackupDirectory).TrimEnd('\')
$manifest=Get-Content -LiteralPath (Join-Path $BackupDirectory 'manifest.json') -Raw -Encoding UTF8 | ConvertFrom-Json
if($manifest.Schema -notin @(1,2) -or $manifest.TargetRelative -ne 'BepInEx\plugins\PeakAscentsContinued\13dda.dll') {throw 'Unexpected backup manifest.'}
$NativeSavePath=Resolve-InstallPath $NativeSavePath
if($RestoreSaves) {
    if($manifest.Schema -ne 2 -or $NativeSavePath -ne $manifest.NativeSavePath) {throw 'Save restore requires a matching native save path and schema-2 backup.'}
    if($manifest.NativeSaveExisted) { Assert-Hash (Join-Path $BackupDirectory 'native-quicksave.peak') $manifest.NativeSaveSHA256 }
}
$target=Safe-GamePath $manifest.GamePath $manifest.TargetRelative
$config=Safe-GamePath $manifest.GamePath 'BepInEx\config\13dastardlyascents.cfg'
$plan=[ordered]@{}
# A null source removes an installed file only if there is no original to put back.
$plan[$target]=$null
if(-not $manifest.OriginalConfigExisted) { $plan[$config]=$null }
foreach($entry in $manifest.Entries) {
    $isRecord=$entry.RelativePath -match '^BepInEx\\config\\13dda-continued\\runs\\[0-9a-f]{32}\.json(\.bak)?$'
    if(-not $isRecord -and $entry.RelativePath -ne 'BepInEx\config\13dastardlyascents.cfg' -and
        $entry.RelativePath -notlike 'BepInEx\plugins\*.dll') {throw 'Backup entry is outside the mod/config scope.'}
    if($isRecord -and -not $RestoreSaves) {continue}
    $destination=Safe-GamePath $manifest.GamePath $entry.RelativePath
    if($entry.RelativePath -like '*.dll' -and $destination -ne $target -and (Test-Path -LiteralPath $destination)) {
        Assert-Hash $destination $entry.SHA256
    }
    $backupFile=Safe-GamePath $BackupDirectory $entry.RelativePath
    Assert-Hash $backupFile $entry.SHA256
    $plan[$destination]=@{Source=$backupFile;Hash=$entry.SHA256}
}
if(Test-Path -LiteralPath $target){Assert-Hash $target $manifest.InstalledSHA256}
[PSCustomObject]@{Action=if($Apply){'RESTORE'}else{'PREVIEW_ONLY'};GamePath=$manifest.GamePath;RemoveInstalledDll=$target;RestoreSaves=[bool]$RestoreSaves;RestoreEntries=@($manifest.Entries | Where-Object { -not $_.SaveMetadata -or $RestoreSaves } | ForEach-Object RelativePath)} | Format-List
if(-not $Apply){Write-Output 'Preview only. Add -Apply to restore.';return}
Assert-PeakClosed
# Preserve current progress and any config edits before staging replacements.
if(Test-Path -LiteralPath $config) { Copy-Item -LiteralPath $config -Destination (Join-Path $BackupDirectory ('config-before-restore-'+[Guid]::NewGuid().ToString('N')+'.cfg')) }
$recovery=$null
if($RestoreSaves) {
    $recovery=Join-Path $BackupDirectory ('saves-before-restore-'+[Guid]::NewGuid().ToString('N'))
    New-Item -ItemType Directory -Path $recovery | Out-Null
    $runDirectory=Safe-GamePath $manifest.GamePath 'BepInEx\config\13dda-continued\runs'
    foreach($record in Get-RunMetadata $runDirectory) {
        $current=Safe-GamePath $manifest.GamePath ('BepInEx\config\13dda-continued\runs\'+$record.Name)
        $copy=Join-Path $recovery $record.Name
        Copy-Item -LiteralPath $current -Destination $copy
        Assert-Hash $copy (Get-FileHash -LiteralPath $current).Hash
        if(-not $plan.Contains($current)) { $plan[$current]=$null }
    }
    if(Test-Path -LiteralPath $NativeSavePath) { Copy-Item -LiteralPath $NativeSavePath -Destination (Join-Path $recovery 'quicksave.peak'); Assert-Hash (Join-Path $recovery 'quicksave.peak') (Get-FileHash -LiteralPath $NativeSavePath).Hash }
    Write-Output "Current saves preserved at: $recovery"
    $plan[$NativeSavePath]=if($manifest.NativeSaveExisted) {
        @{Source=(Join-Path $BackupDirectory 'native-quicksave.peak');Hash=$manifest.NativeSaveSHA256}
    } else { $null }
}

# Game and native saves may live on different volumes. Stage beside each target
# and retain the old files until every replacement has been verified.
$journal=[Collections.Generic.List[object]]::new()
$committed=$false
try {
    foreach($path in $plan.Keys) {
        $desired=$plan[$path]
        $oldHash=if(Test-Path -LiteralPath $path) { (Get-FileHash -LiteralPath $path -Algorithm SHA256).Hash }
        if($oldHash -eq $desired.Hash) {continue}
        $base=Join-Path (Split-Path $path -Parent) ('.13dda-'+[Guid]::NewGuid().ToString('N'))
        $change=@{Path=$path;OldHash=$oldHash;NewHash=$desired.Hash;Stage="$base.tmp";Previous="$base.previous";Applied=$false}
        $journal.Add($change)
        if($desired) {
            [void][IO.Directory]::CreateDirectory((Split-Path $path -Parent))
            [IO.File]::Copy($desired.Source,$change.Stage)
            Assert-Hash $change.Stage $change.NewHash
        }
    }
    foreach($change in $journal) {
        if($change.OldHash) { Assert-Hash $change.Path $change.OldHash }
        if(-not $change.NewHash) { [IO.File]::Move($change.Path,$change.Previous) }
        elseif($change.OldHash) { [IO.File]::Replace($change.Stage,$change.Path,$change.Previous) }
        else { [IO.File]::Move($change.Stage,$change.Path) }
        $change.Applied=$true
        if($change.NewHash) { Assert-Hash $change.Path $change.NewHash }
    }
    $committed=$true
} catch {
    $problem=$_.Exception.Message
    $failed=@()
    for($i=$journal.Count-1;$i -ge 0;$i--) {
        $change=$journal[$i]
        try {
            # ReplaceFile may have moved the old file before reporting failure.
            if([IO.File]::Exists($change.Previous)) {
                if([IO.File]::Exists($change.Path)) {
                    [IO.File]::Replace($change.Previous,$change.Path,[Management.Automation.Language.NullString]::Value)
                } else { [IO.File]::Move($change.Previous,$change.Path) }
                Assert-Hash $change.Path $change.OldHash
            } elseif($change.Applied) {
                if($change.OldHash) { throw 'Missing rollback file.' }
                Assert-Hash $change.Path $change.NewHash
                [IO.File]::Delete($change.Path)
            }
        } catch { $failed+=" $($change.Path) ($($change.Previous)): $($_.Exception.Message)" }
    }
    $result=if($failed.Count) { "Manual recovery required:$failed" } else { 'All changes rolled back.' }
    if($recovery) { $result+=" Current saves preserved at: $recovery" }
    throw "Restore failed: $problem $result"
} finally {
    foreach($change in $journal) {
        try {
            if([IO.File]::Exists($change.Stage)) { [IO.File]::Delete($change.Stage) }
            if($committed -and [IO.File]::Exists($change.Previous)) { [IO.File]::Delete($change.Previous) }
        } catch { Write-Warning "Could not remove temporary restore file: $($_.Exception.Message)" }
    }
}
Write-Output 'Original DLL/config files restored. Saves change only when -RestoreSaves is specified; that option restores the native save and metadata together.'
