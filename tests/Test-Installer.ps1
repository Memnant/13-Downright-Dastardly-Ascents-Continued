param([string]$GamePath='D:\Steam\steamapps\common\PEAK', [string]$BaselineDll)
$ErrorActionPreference='Stop'
$projectRoot=Split-Path $PSScriptRoot -Parent
$fixture=Join-Path $projectRoot ('artifacts\installer-fixture-'+[Guid]::NewGuid().ToString('N'))
$testGame=Join-Path $fixture 'PEAK'
$old=Join-Path $testGame 'BepInEx\plugins\old renamed mod\legacy.dll'
$core=Join-Path $testGame 'BepInEx\core'
$config=Join-Path $testGame 'BepInEx\config\13dastardlyascents.cfg'
$native=Join-Path $fixture 'userdata\quicksave.peak'
$record=Join-Path $testGame 'BepInEx\config\13dda-continued\runs\e354b651cbba4c0aaa49765432c2e50a.json'
New-Item -ItemType Directory -Path (Split-Path $native -Parent),(Split-Path $record -Parent) -Force | Out-Null
'native checkpoint before upgrade' | Set-Content -LiteralPath $native -Encoding UTF8
'legacy sidecar before upgrade' | Set-Content -LiteralPath $record -Encoding UTF8
$nativeHash=(Get-FileHash -LiteralPath $native).Hash
$recordHash=(Get-FileHash -LiteralPath $record).Hash
New-Item -ItemType Directory -Path (Split-Path $old -Parent),$core,(Split-Path $config -Parent) -Force | Out-Null
if (-not $BaselineDll) { $BaselineDll = Join-Path $GamePath 'BepInEx\plugins\PeakAscentsContinued\13dda.dll' }
Copy-Item -LiteralPath $BaselineDll -Destination $old
Copy-Item -LiteralPath (Join-Path $GamePath 'BepInEx\core\Mono.Cecil.dll') -Destination $core
'3.0.0--logFile' | Set-Content -LiteralPath (Join-Path $testGame 'version.txt') -Encoding UTF8
"[Ascents]`nAscent 9 = true`nAscent 8 = true" | Set-Content -LiteralPath $config -Encoding UTF8
$oldHash=(Get-FileHash -LiteralPath $old -Algorithm SHA256).Hash
$configHash=(Get-FileHash -LiteralPath $config -Algorithm SHA256).Hash
$candidate=Join-Path $projectRoot 'artifacts\BepInEx\plugins\PeakAscentsContinued\13dda.dll'
$target=Join-Path $testGame 'BepInEx\plugins\PeakAscentsContinued\13dda.dll'
$install=Join-Path $projectRoot 'tools\install.ps1'
$restore=Join-Path $projectRoot 'tools\restore.ps1'
# A hidden DLL is still enumerated by the loader. Never leave a second plugin.
$oldAttributes=[IO.File]::GetAttributes($old)
try {
    [IO.File]::SetAttributes($old,$oldAttributes -bor [IO.FileAttributes]::Hidden)
    $hiddenRejected=$false
    try { & $install -GamePath $testGame -DllPath $candidate -NativeSavePath $native -Apply }
    catch {
        if($_.Exception.Message -notlike '*Hidden Continued DLL*' -or -not $_.Exception.Message.Contains($old)) {throw}
        $hiddenRejected=$true
    }
    if(-not $hiddenRejected -or -not [IO.File]::Exists($old) -or [IO.File]::Exists($target)) {throw 'Hidden plugin was not rejected before installation.'}
} finally { [IO.File]::SetAttributes($old,$oldAttributes) }
$oldFolder=Split-Path $old -Parent
$folderAttributes=[IO.File]::GetAttributes($oldFolder)
try {
    [IO.File]::SetAttributes($oldFolder,$folderAttributes -bor [IO.FileAttributes]::Hidden)
    . (Join-Path $projectRoot 'tools\install-common.ps1')
    $found=@(Find-InstalledMod $testGame)
    if($found.Count -ne 1 -or $found[0] -ne $old) {throw 'Missed a renamed plugin inside a hidden folder.'}
} finally { [IO.File]::SetAttributes($oldFolder,$folderAttributes) }
& (Join-Path $projectRoot 'tools\install.ps1') -GamePath $testGame -DllPath $candidate -NativeSavePath $native
if(-not(Test-Path -LiteralPath $old) -or (Test-Path -LiteralPath $target)){throw 'Preview mutated plugins.'}
'3.0.1' | Set-Content -LiteralPath (Join-Path $testGame 'version.txt') -Encoding UTF8
& (Join-Path $projectRoot 'tools\install.ps1') -GamePath $testGame -DllPath $candidate -NativeSavePath $native
if(-not(Test-Path -LiteralPath $old) -or (Test-Path -LiteralPath $target)){throw 'Patch preview mutated plugins.'}
'3.1.0--logFile' | Set-Content -LiteralPath (Join-Path $testGame 'version.txt') -Encoding UTF8
& (Join-Path $projectRoot 'tools\install.ps1') -GamePath $testGame -DllPath $candidate -NativeSavePath $native
if(-not(Test-Path -LiteralPath $old) -or (Test-Path -LiteralPath $target)){throw 'Minor-version preview mutated plugins.'}
foreach ($unsupported in @('2.6.a','4.0.0','3.00.0','3.0.a','3.0.01','3.01.0','3.0.2147483648','3.2147483648.0','3.0.1--logfile','3.0.--logFile','4.0.0--logFile')) {
    $unsupported | Set-Content -LiteralPath (Join-Path $testGame 'version.txt') -Encoding UTF8
    $versionRejected=$false
    try { & (Join-Path $projectRoot 'tools\install.ps1') -GamePath $testGame -DllPath $candidate -NativeSavePath $native -Apply }
    catch { if ($_.Exception.Message -notlike '*PEAK 3.x*') { throw }; $versionRejected=$true }
    if(-not $versionRejected -or -not(Test-Path -LiteralPath $old) -or (Test-Path -LiteralPath $target)){throw 'Unsupported version was not rejected before mutation.'}
}
'3.0.1--logFile' | Set-Content -LiteralPath (Join-Path $testGame 'version.txt') -Encoding UTF8
# Set-Location alone does not change [Environment]::CurrentDirectory.
Push-Location -LiteralPath $fixture
try {
    & $install -GamePath '.\PEAK' -DllPath (Resolve-Path -LiteralPath $candidate -Relative) -NativeSavePath '.\userdata\quicksave.peak' -Apply
} finally { Pop-Location }
if(Test-Path -LiteralPath $old){throw 'Old renamed DLL would still load.'}
if((Get-FileHash -LiteralPath $target -Algorithm SHA256).Hash -ne (Get-FileHash -LiteralPath $candidate -Algorithm SHA256).Hash){throw 'Candidate differs after install.'}
$backup=Get-ChildItem -LiteralPath (Join-Path $projectRoot 'backups') -Filter manifest.json -Recurse -File |
    Where-Object { (Get-Content -LiteralPath $_.FullName -Raw | ConvertFrom-Json).GamePath -eq $testGame } | Select-Object -Last 1
if(-not $backup){throw 'Missing backup manifest.'}
'edited config after install' | Set-Content -LiteralPath $config -Encoding UTF8
'native checkpoint after upgrade' | Set-Content -LiteralPath $native -Encoding UTF8
'schema 2 sidecar after upgrade' | Set-Content -LiteralPath $record -Encoding UTF8
$extraRecord="$record.bak"
'sidecar backup after upgrade' | Set-Content -LiteralPath $extraRecord -Encoding UTF8
$before=@{}
foreach($path in $native,$record,$extraRecord,$target,$config) { $before[$path]=(Get-FileHash -LiteralPath $path).Hash }
foreach($blocked in $native,$record) {
    # Allow backup and hashing but force a sharing violation during commit.
    $lock=[IO.File]::Open($blocked,'Open','Read','Read')
    $message=$null
    try { & $restore -BackupDirectory $backup.DirectoryName -RestoreSaves -NativeSavePath $native -Apply | Out-Null }
    catch { $message=$_.Exception.Message }
    finally { $lock.Dispose() }
    if($message -notmatch 'All changes rolled back\. Current saves preserved at: (.+)$') {throw "Missing rollback or recovery path on locked file: $message"}
    $recovery=$Matches[1]
    foreach($path in $native,$record,$extraRecord) {
        $copy=Join-Path $recovery (Split-Path $path -Leaf)
        if((Get-FileHash -LiteralPath $copy).Hash -ne $before[$path]) {throw "Recovery file differs: $copy"}
    }
    foreach($path in $before.Keys) {
        if((Get-FileHash -LiteralPath $path).Hash -ne $before[$path]) { throw "Interrupted rollback changed $path" }
    }
    if([IO.File]::Exists($old) -or (Get-ChildItem -LiteralPath $fixture -Force -Recurse -File -Filter '.13dda-*')) { throw 'Rollback left duplicate or temporary files.' }
}
Push-Location -LiteralPath $fixture
try {
    & $restore -BackupDirectory (Resolve-Path -LiteralPath $backup.DirectoryName -Relative) -RestoreSaves -NativeSavePath '.\userdata\quicksave.peak' -Apply
} finally { Pop-Location }
if(Test-Path -LiteralPath $extraRecord) {throw 'Explicit save rollback retained a record not present at installation.'}
if((Get-FileHash -LiteralPath $native).Hash -ne $nativeHash -or (Get-FileHash -LiteralPath $record).Hash -ne $recordHash) {throw 'Native save and sidecar pair failed to restore.'}
if((Get-FileHash -LiteralPath $old -Algorithm SHA256).Hash -ne $oldHash){throw 'Old DLL failed to restore.'}
if((Get-FileHash -LiteralPath $config -Algorithm SHA256).Hash -ne $configHash){throw 'Original config failed to restore.'}
if(Test-Path -LiteralPath $target){throw 'Continued DLL remained after restore.'}
if(-not(Get-ChildItem -LiteralPath $backup.DirectoryName -Filter 'config-before-restore-*.cfg')){throw 'User config edit was not preserved.'}
# A normal rollback must not rewind progress.
& (Join-Path $projectRoot 'tools\install.ps1') -GamePath $testGame -DllPath $candidate -NativeSavePath $native -Apply
$secondBackup=Get-ChildItem -LiteralPath (Join-Path $projectRoot 'backups') -Filter manifest.json -Recurse -File |
    Where-Object { (Get-Content -LiteralPath $_.FullName -Raw | ConvertFrom-Json).GamePath -eq $testGame -and $_.FullName -ne $backup.FullName } | Select-Object -Last 1
'progress to preserve' | Set-Content -LiteralPath $native -Encoding UTF8
'metadata to preserve' | Set-Content -LiteralPath $record -Encoding UTF8
$latestNative=(Get-FileHash -LiteralPath $native).Hash
$latestRecord=(Get-FileHash -LiteralPath $record).Hash
& (Join-Path $projectRoot 'tools\restore.ps1') -BackupDirectory $secondBackup.DirectoryName -Apply
if((Get-FileHash -LiteralPath $native).Hash -ne $latestNative -or (Get-FileHash -LiteralPath $record).Hash -ne $latestRecord) {throw 'Default rollback changed saved progress.'}
# Fresh BepInEx profiles have no runs directory or prior plugin to back up.
$freshGame=Join-Path $fixture 'fresh-PEAK'
$freshCore=Join-Path $freshGame 'BepInEx\core'
New-Item -ItemType Directory -Path $freshCore -Force | Out-Null
Copy-Item -LiteralPath (Join-Path $core 'Mono.Cecil.dll') -Destination $freshCore
Copy-Item -LiteralPath (Join-Path $testGame 'version.txt') -Destination $freshGame
$freshSave=Join-Path $freshGame 'quicksave.peak'
& (Join-Path $projectRoot 'tools\install.ps1') -GamePath $freshGame -DllPath $candidate -NativeSavePath $freshSave -Apply
$freshTarget=Join-Path $freshGame 'BepInEx\plugins\PeakAscentsContinued\13dda.dll'
if((Get-FileHash -LiteralPath $freshTarget).Hash -ne (Get-FileHash -LiteralPath $candidate).Hash){throw 'Fresh install without save metadata failed.'}
$freshBackup=Get-ChildItem -LiteralPath (Join-Path $projectRoot 'backups') -Filter manifest.json -Recurse -File |
    Where-Object { (Get-Content -LiteralPath $_.FullName -Raw | ConvertFrom-Json).GamePath -eq $freshGame } | Select-Object -First 1
$freshManifest=Get-Content -LiteralPath $freshBackup.FullName -Raw | ConvertFrom-Json
if(-not $freshManifest.Completed -or $freshManifest.Entries.Count -ne 0 -or $freshManifest.NativeSaveExisted){throw 'Unexpected fresh install backup contents.'}
& (Join-Path $projectRoot 'tools\restore.ps1') -BackupDirectory $freshBackup.DirectoryName -Apply
if((Test-Path -LiteralPath $freshTarget) -or (Test-Path -LiteralPath $freshSave)){throw 'Fresh install rollback left a plugin or created a save.'}
# Manifest traversal must be rejected before any file mutation.
. (Join-Path $projectRoot 'tools\install-common.ps1')
$rejected=$false
try { $null=Safe-GamePath $testGame '..\outside.dll' } catch { $rejected=$true }
if(-not $rejected){throw 'Traversal not rejected.'}
[PSCustomObject]@{Status='PASSED_INSTALL_RESTORE_FIXTURE';PluginSHA256=(Get-FileHash -LiteralPath $candidate).Hash;Fixture=$fixture;RealGameModified=$false;NumericPatchPreviewAccepted=$true;OtherVersionsRejectedBeforeMutation=$true;RenamedDllFound=$true;PreviewReadOnly=$true;HashesRestored=$true;NewConfigEditPreserved=$true;NativeAndSidecarPairRestored=$true;DefaultRollbackPreservesProgress=$true;PathTraversalRejected=$true;HiddenDllRejected=$true;RelativePathsResolved=$true;LockedNativeRolledBack=$true;LockedRecordRolledBack=$true;RecoveryCopiesVerified=$true} |
    ConvertTo-Json | Set-Content -LiteralPath (Join-Path $projectRoot 'artifacts\installer-tests.json') -Encoding UTF8
Write-Output 'Installer/restore fixture passed; the actual game was not modified.'
