<#
.SYNOPSIS
    One-command local builder, packager, and server/release deployer for the
    RustMUSH Unity 3D standalone client (Windows x64, Linux x64, macOS Universal).

.DESCRIPTION
    1. Runs the fast .NET C# & NUnit preflight (`unity/CI~/TacSim.CI.csproj`) unless -SkipTests is set.
    2. Auto-detects the Unity Editor matching `unity/ProjectSettings/ProjectVersion.txt`.
       With -PackFolder, imports the bought model packs again when the importer has changed since
       the last import in this checkout.
    3. Imports Unity's own TextMeshPro resources in an editor run of its own, when the checkout has none.
       Then invokes `TacSim.Editor.TacSimStandaloneBuilder.Build*Batch` in headless batchmode
       (automatically staging sanitized fallback content packs via `IPreprocessBuildWithReport`).
    4. Strips `*_DoNotShip` / `*_BackUpThisFolder_*` folders, creates zipped release bundles +
       `<archive>.zip.json` sidecar manifests + `SHA256SUMS.txt` under `unity/Builds/Releases/`.
    5. When `-DeployTarget` is passed (e.g. `root@conclav.io:/opt/rustmush/clients`), atomically
       uploads each `.zip` + `.zip.json` over SSH (`scp` to `.part` -> `mv` + `chmod 0644`) so
       Caddy serves the archive immediately and `mush-net-web` advertises it on the login page.
    6. Optionally also uploads to a GitHub Release when `-Upload` is passed.

.EXAMPLE
    .\scripts\release-unity-client.ps1 -DeployTarget "root@conclav.io:/opt/rustmush/clients" -SshPort 2222 -IdentityFile "C:\Users\faeni\antigravity\rustmush\hostinger"
    Builds the Windows x64 player, writes its sidecar manifest, and deploys it atomically to conclav.io.

.EXAMPLE
    .\scripts\release-unity-client.ps1 -OnlyIfChanged -DeployTarget "root@conclav.io:/opt/rustmush/clients" -SshPort 2222 -KeepLast 5
    Skips the build if nothing under `unity/` or `crates/tacsim/content/` changed since the last
    local build; otherwise rebuilds, deploys to conclav.io, and keeps the 5 newest zips per platform.

.EXAMPLE
    .\scripts\release-unity-client.ps1 -Targets Windows64,Linux64 -DryRun -DeployTarget "root@conclav.io:/opt/rustmush/clients" -SshPort 2222
    Previews exact Unity, scp, and ssh commands without building or uploading.
#>
[CmdletBinding()]
param(
    [ValidateSet("Windows64", "Linux64", "macOS")]
    [string[]]$Targets = @("Windows64"),

    [string]$UnityPath = "",

    [switch]$OnlyIfChanged,

    # The folder of the bought model packs. An old import can lack what a newer importer unpacks.
    [string]$PackFolder = "",

    [switch]$SkipTests,

    [switch]$SkipBuild,

    [string]$DeployTarget = "",

    [int]$SshPort = 22,

    [string]$IdentityFile = "",

    [int]$KeepLast = 5,

    [switch]$Upload,

    [string]$ReleaseTag = "unity-client-latest",

    [string]$ReleaseTitle = "",

    [bool]$Prerelease = $true,

    [switch]$AllowGraybox,

    # Build although the shaders of some bought materials are missing. The log names those materials.
    [switch]$AllowMissingShaders,

    [switch]$DryRun
)

Set-StrictMode -Version Latest
$ErrorActionPreference = "Stop"

$RepoRoot = (Resolve-Path (Join-Path $PSScriptRoot "..")).Path
$UnityProject = Join-Path $RepoRoot "unity"
$BuildsRoot = Join-Path $UnityProject "Builds"
$ReleasesDir = Join-Path $BuildsRoot "Releases"
$LogsDir = Join-Path $UnityProject "Logs"
$LastBuildShaFile = Join-Path $BuildsRoot ".last-unity-build-sha"
$LastImportFile = Join-Path $BuildsRoot ".last-pack-import"
$ImporterSources = @(
    "Assets\_TacSim\Scripts\Editor\AssetPackImporter.cs",
    "Assets\_TacSim\Scripts\Runtime\Core\UnityPackageArchiveExtractor.cs"
)

$WatchPaths = @(
    "unity/Assets/_TacSim",
    "unity/Packages",
    "unity/ProjectSettings",
    "crates/tacsim/content"
)

function Write-Utf8NoBom([string]$Path, [string]$Text) {
    $enc = New-Object System.Text.UTF8Encoding($false)
    [System.IO.File]::WriteAllText($Path, $Text, $enc)
}

function Get-GitOutput([string[]]$GitArgs) {
    $out = & git -C $RepoRoot @GitArgs 2>$null
    if ($LASTEXITCODE -ne 0) { return "" }
    return (($out | Out-String).Trim())
}

function Resolve-UnityEditorVersion {
    $verFile = Join-Path $UnityProject "ProjectSettings\ProjectVersion.txt"
    if (-not (Test-Path $verFile)) {
        throw "Could not find $verFile"
    }
    foreach ($line in Get-Content $verFile) {
        if ($line -match '^m_EditorVersion:\s*(\S+)') {
            return $Matches[1]
        }
    }
    throw "Could not parse m_EditorVersion from $verFile"
}

function Resolve-UnityExecutable([string]$ExpectedVersion, [string]$ExplicitPath) {
    if (-not [string]::IsNullOrWhiteSpace($ExplicitPath)) {
        if (-not (Test-Path $ExplicitPath)) {
            throw "Explicit -UnityPath not found: $ExplicitPath"
        }
        return (Resolve-Path $ExplicitPath).Path
    }

    if (-not [string]::IsNullOrWhiteSpace($env:UNITY_EDITOR_PATH) -and (Test-Path $env:UNITY_EDITOR_PATH)) {
        return (Resolve-Path $env:UNITY_EDITOR_PATH).Path
    }

    $candidates = @(
        "C:\Program Files\Unity\Hub\Editor\$ExpectedVersion\Editor\Unity.exe",
        "C:\Program Files\Unity\$ExpectedVersion\Editor\Unity.exe",
        "D:\Program Files\Unity\Hub\Editor\$ExpectedVersion\Editor\Unity.exe"
    )
    foreach ($c in $candidates) {
        if (Test-Path $c) { return $c }
    }

    throw "Unity Editor $ExpectedVersion not found. Install it via Unity Hub or pass -UnityPath <path-to-Unity.exe> (or set UNITY_EDITOR_PATH)."
}

function Parse-DeployTarget([string]$RawTarget) {
    if ($RawTarget -notmatch '^([^:\s]+):(/[^ \t\r\n]+)$') {
        throw "-DeployTarget must have the form 'user@host:/absolute/remote/dir' (got '$RawTarget')."
    }
    $remoteHost = $Matches[1]
    $remoteDir = $Matches[2].TrimEnd('/')
    if ($remoteDir -match '\.\.' -or $remoteDir -match "['`";|&`$]") {
        throw "Unsafe remote directory in -DeployTarget: '$remoteDir'"
    }
    return @{
        Host = $remoteHost
        Dir  = $remoteDir
    }
}

$HeadFullSha = Get-GitOutput @("rev-parse", "HEAD")
$HeadShortSha = Get-GitOutput @("rev-parse", "--short=9", "HEAD")
$BranchName = Get-GitOutput @("rev-parse", "--abbrev-ref", "HEAD")
$UnityVersion = Resolve-UnityEditorVersion
$UnityExe = Resolve-UnityExecutable -ExpectedVersion $UnityVersion -ExplicitPath $UnityPath
$ParsedDeploy = if (-not [string]::IsNullOrWhiteSpace($DeployTarget)) {
    Parse-DeployTarget -RawTarget $DeployTarget
} else {
    $null
}

Write-Host "== RustMUSH Unity Standalone Release Builder ==" -ForegroundColor Cyan
Write-Host "  Repo:    $RepoRoot ($BranchName @ $HeadShortSha)"
Write-Host "  Unity:   $UnityVersion -> $UnityExe"
Write-Host "  Targets: $($Targets -join ', ')"
if ($ParsedDeploy) {
    Write-Host "  Deploy:  $($ParsedDeploy.Host):$($ParsedDeploy.Dir) (port $SshPort, keep last $KeepLast)"
}

# Optional change check against last recorded build SHA
if ($OnlyIfChanged -and (Test-Path $LastBuildShaFile)) {
    $lastSha = (Get-Content $LastBuildShaFile -Raw).Trim()
    if (-not [string]::IsNullOrWhiteSpace($lastSha)) {
        $changedFiles = & git -C $RepoRoot diff --name-only $lastSha HEAD -- @WatchPaths 2>$null
        $dirtyTracked = & git -C $RepoRoot status --porcelain -- @WatchPaths 2>$null | Where-Object { $_ -notmatch 'TacSimHumanoid\.controller$' }
        if ($LASTEXITCODE -eq 0 -and -not $changedFiles -and -not $dirtyTracked) {
            Write-Host "No Unity/content changes since last build ($lastSha). Skipping build." -ForegroundColor Yellow
            exit 0
        }
    }
}

# Guard against a live Unity GUI lockfile before starting batchmode (stale lockfiles
# left behind by an aborted batchmode run are unlocked and safe to remove).
$Lockfile = Join-Path $UnityProject "Temp\UnityLockfile"
if (-not $DryRun -and (Test-Path $Lockfile)) {
    $lockHeld = $false
    try {
        $fs = [System.IO.File]::Open($Lockfile, [System.IO.FileMode]::Open, [System.IO.FileAccess]::ReadWrite, [System.IO.FileShare]::None)
        $fs.Close()
    } catch {
        $lockHeld = $true
    }
    if ($lockHeld) {
        throw "Unity Editor currently has '$UnityProject' open (locked $Lockfile). Close the Unity Editor before running a batchmode build."
    }
    Remove-Item -Force $Lockfile -ErrorAction SilentlyContinue
}

# 1. Fast .NET CI compile & NUnit preflight
if (-not $SkipTests) {
    $ciProj = Join-Path $UnityProject "CI~\TacSim.CI.csproj"
    Write-Host "`n[1/5] Running .NET C# & NUnit preflight..." -ForegroundColor Cyan
    if ($DryRun) {
        Write-Host "  [DryRun] dotnet test `"$ciProj`" --configuration Release --verbosity minimal"
    } else {
        & dotnet test $ciProj --configuration Release --verbosity minimal
        if ($LASTEXITCODE -ne 0) {
            throw ".NET preflight failed (exit $LASTEXITCODE). Aborting Unity player build."
        }
    }
}

New-Item -ItemType Directory -Force -Path $ReleasesDir, $LogsDir | Out-Null

$TargetMeta = @{
    "Windows64" = @{
        Method  = "TacSim.Editor.TacSimStandaloneBuilder.BuildWindows64Batch"
        ExeName = "RustMUSH_TacSim.exe"
        Slug    = "windows-x64"
    }
    "Linux64" = @{
        Method  = "TacSim.Editor.TacSimStandaloneBuilder.BuildLinux64Batch"
        ExeName = "RustMUSH_TacSim.x86_64"
        Slug    = "linux-x64"
    }
    "macOS" = @{
        Method  = "TacSim.Editor.TacSimStandaloneBuilder.BuildMacOSBatch"
        ExeName = "RustMUSH_TacSim.app"
        Slug    = "macos-universal"
    }
}

$BuiltEntries = New-Object System.Collections.Generic.List[hashtable]
$TimestampUtc = (Get-Date).ToUniversalTime().ToString("yyyy-MM-ddTHH:mm:ssZ")

# Runs the Unity editor headless and stops with the message of the build, or else the end of the log, when it fails.
function Invoke-Unity([string]$Method, [string]$LogFile, [switch]$NoQuit) {
    $unityArgs = @("-batchmode")
    if (-not $NoQuit) { $unityArgs += "-quit" }
    $unityArgs += @("-nographics", "-projectPath", "`"$UnityProject`"", "-executeMethod", $Method, "-logFile", "`"$LogFile`"")
    if ($DryRun) {
        Write-Host "     [DryRun] `"$UnityExe`" $($unityArgs -join ' ')"
        return
    }
    $proc = Start-Process -FilePath $UnityExe -ArgumentList $unityArgs -Wait -PassThru -NoNewWindow
    if ($proc.ExitCode -eq 0) { return }
    Write-Host "`nUnity failed in $Method (exit $($proc.ExitCode)). From ${LogFile}:" -ForegroundColor Red
    if (Test-Path $LogFile) {
        $lines = @(Get-Content $LogFile)
        $stop = $lines | Select-String -SimpleMatch "BuildFailedException:" | Select-Object -First 1
        $shown = if ($stop) { $lines | Select-Object -Skip ($stop.LineNumber - 1) -First 200 } else { $lines | Select-Object -Last 40 }
        $shown | ForEach-Object { Write-Host "  $_" }
    }
    throw "Unity failed in $Method."
}

# 2. Build each requested target via Unity batchmode
Write-Host "`n[2/5] Building standalone target(s)..." -ForegroundColor Cyan
if (-not $SkipBuild -and -not [string]::IsNullOrWhiteSpace($PackFolder)) {
    if (-not (Test-Path $PackFolder)) { throw "-PackFolder not found: $PackFolder" }
    $importer = ($ImporterSources | ForEach-Object { (Get-FileHash -Path (Join-Path $UnityProject $_) -Algorithm SHA256).Hash }) -join " "
    $imported = if (Test-Path $LastImportFile) { (Get-Content $LastImportFile -Raw).Trim() } else { "" }
    if ($imported -eq $importer) {
        Write-Host "  -> The model packs were imported by this importer already"
    } else {
        Write-Host "  -> Importing the model packs from $PackFolder"
        $prevPacks = $env:TACSIM_3D_ASSETS
        try {
            $env:TACSIM_3D_ASSETS = $PackFolder
            Invoke-Unity -Method "TacSim.Editor.AssetPackImporter.ImportAllBatch" -LogFile (Join-Path $LogsDir "release-pack-import.log")
        } finally {
            $env:TACSIM_3D_ASSETS = $prevPacks
        }
        if (-not $DryRun) { Write-Utf8NoBom -Path $LastImportFile -Text ($importer + "`n") }
    }
}
# Without these resources the player shows no 3D text. The import works on after its method returns, so no -quit.
if (-not $SkipBuild -and -not (Test-Path (Join-Path $UnityProject "Assets\TextMesh Pro\Resources\TMP Settings.asset"))) {
    Write-Host "  -> TextMeshPro resources are missing; importing them"
    Invoke-Unity -Method "TacSim.Editor.TacSimStandaloneBuilder.ImportTextMeshProBatch" -LogFile (Join-Path $LogsDir "release-textmeshpro.log") -NoQuit
}
foreach ($t in $Targets) {
    $meta = $TargetMeta[$t]
    $stageDir = Join-Path $BuildsRoot $t
    $outExe = Join-Path $stageDir $meta.ExeName
    $logFile = Join-Path $LogsDir "release-$($meta.Slug).log"
    # Keep commit-stamped filenames whenever deploying to the multi-version server folder
    # (or versioned GitHub Releases); only collapse to rolling filename on *-latest GH Releases.
    $zipName = if ($Upload -and -not $ParsedDeploy -and $ReleaseTag -like "*-latest") {
        "RustMUSH_TacSim-$($meta.Slug).zip"
    } else {
        "RustMUSH_TacSim-$($meta.Slug)-$HeadShortSha.zip"
    }
    $zipPath = Join-Path $ReleasesDir $zipName
    $sidecarPath = "$zipPath.json"

    Write-Host "  -> $t ($($meta.Method)) => $zipName"

    if ($DryRun) {
        Write-Host "     [DryRun] TACSIM_BUILD_OUTPUT=$outExe"
        Invoke-Unity -Method $meta.Method -LogFile $logFile
        $BuiltEntries.Add(@{
            Target      = $t
            Slug        = $meta.Slug
            ZipName     = $zipName
            ZipPath     = $zipPath
            SidecarPath = $sidecarPath
            Sha256      = ""
            SizeBytes   = 0
        })
        continue
    }

    if ($SkipBuild) {
        Write-Host "     Skipping Unity build (-SkipBuild); packaging existing $stageDir..."
    } else {
        if (-not $AllowGraybox) {
            $idaDir = Join-Path $UnityProject "Assets\Ida Faber"
            $hskDir = Join-Path $UnityProject "Assets\Heavy Station Kit"
            if (-not (Test-Path $idaDir) -or -not (Test-Path $hskDir)) {
                throw "Commercial 3D asset packs are missing from '$UnityProject\Assets' (expected 'Ida Faber' and 'Heavy Station Kit'). Import them via 'TacSim -> 1. Import Vertical Slice Assets' or run from the checkout that has them imported (pass -AllowGraybox to override)."
            }
        }
        if (Test-Path $stageDir) {
            Remove-Item -Recurse -Force $stageDir
        }
        New-Item -ItemType Directory -Force -Path $stageDir | Out-Null

        $prevEnv = $env:TACSIM_BUILD_OUTPUT
        $prevGraybox = $env:TACSIM_ALLOW_GRAYBOX
        $prevShaders = $env:TACSIM_ALLOW_MISSING_SHADERS
        try {
            $env:TACSIM_BUILD_OUTPUT = $outExe
            if ($AllowGraybox) { $env:TACSIM_ALLOW_GRAYBOX = "1" } else { $env:TACSIM_ALLOW_GRAYBOX = $null }
            if ($AllowMissingShaders) { $env:TACSIM_ALLOW_MISSING_SHADERS = "1" } else { $env:TACSIM_ALLOW_MISSING_SHADERS = $null }
            Invoke-Unity -Method $meta.Method -LogFile $logFile
        } finally {
            $env:TACSIM_BUILD_OUTPUT = $prevEnv
            $env:TACSIM_ALLOW_GRAYBOX = $prevGraybox
            $env:TACSIM_ALLOW_MISSING_SHADERS = $prevShaders
        }
    }

    if (-not (Test-Path $outExe)) {
        throw "Expected standalone build output was not found: $outExe"
    }

    # Remove Unity "DoNotShip" / backup artifacts before zipping
    Get-ChildItem -Path $stageDir -Directory | Where-Object {
        $_.Name -like "*_DoNotShip" -or $_.Name -like "*_BackUpThisFolder_*"
    } | Remove-Item -Recurse -Force

    # Stamp StreamingAssets/build_info.json inside the built player so the in-game
    # Bug Reporter and Auto-Updater know the exact commit & target of this archive.
    $streamingDir = if ($t -eq "macOS") {
        Join-Path $outExe "Contents\Resources\Data\StreamingAssets"
    } else {
        Join-Path $stageDir "RustMUSH_TacSim_Data\StreamingAssets"
    }
    New-Item -ItemType Directory -Force -Path $streamingDir | Out-Null
    $buildInfoObj = [ordered]@{
        commit        = $HeadShortSha
        full_commit   = $HeadFullSha
        built_at_utc  = $TimestampUtc
        target        = $meta.Slug
        version       = "0.1.0"
        unity_version = $UnityVersion
    }
    Write-Utf8NoBom -Path (Join-Path $streamingDir "build_info.json") -Text (($buildInfoObj | ConvertTo-Json -Depth 4) + "`n")

    # Stamp a small build-manifest.json inside the archive beside the executable
    $innerManifest = [ordered]@{
        product       = "RustMUSH TacSim 3D Client"
        target        = $meta.Slug
        commit        = $HeadFullSha
        short_commit  = $HeadShortSha
        branch        = $BranchName
        unity_version = $UnityVersion
        built_at_utc  = $TimestampUtc
    } | ConvertTo-Json -Depth 3
    Write-Utf8NoBom -Path (Join-Path $stageDir "build-manifest.json") -Text ($innerManifest + "`n")

    if (Test-Path $zipPath) {
        Remove-Item -Force $zipPath
    }
    # Use .NET ZipFile::CreateFromDirectory directly (streams in Create mode with Zip64 support
    # and clean root-relative entry paths — avoids PowerShell 5.1 Compress-Archive's 2 GiB
    # Update-mode MemoryStream cap AND avoids bsdtar's leading `./` entries that break Windows
    # Explorer's Extract All).
    Write-Host "     Compressing -> $zipPath"
    Add-Type -AssemblyName System.IO.Compression
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    [System.IO.Compression.ZipFile]::CreateFromDirectory(
        $stageDir,
        $zipPath,
        [System.IO.Compression.CompressionLevel]::Optimal,
        $false
    )

    # Sanity-check the archive so Windows Explorer / unzip can always open and extract it
    $checkZip = [System.IO.Compression.ZipFile]::OpenRead($zipPath)
    try {
        if ($checkZip.Entries.Count -eq 0) {
            throw "Generated archive $zipPath has 0 entries."
        }
        foreach ($ze in $checkZip.Entries) {
            if ($ze.FullName.StartsWith("./") -or $ze.FullName.StartsWith("/") -or $ze.FullName.Contains("..")) {
                throw "Generated archive $zipPath contains unsafe or Explorer-incompatible entry path '$($ze.FullName)'."
            }
        }
    } finally {
        $checkZip.Dispose()
    }

    $hash = (Get-FileHash -Path $zipPath -Algorithm SHA256).Hash.ToLowerInvariant()
    $sizeBytes = (Get-Item $zipPath).Length

    # Write sidecar `<archive>.zip.json` read by `mush-net-web` GET /api/client-downloads
    $sidecarManifest = [ordered]@{
        product       = "RustMUSH TacSim 3D Client"
        target        = $meta.Slug
        filename      = $zipName
        commit        = $HeadFullSha
        short_commit  = $HeadShortSha
        branch        = $BranchName
        unity_version = $UnityVersion
        built_at_utc  = $TimestampUtc
        sha256        = $hash
        size_bytes    = $sizeBytes
    } | ConvertTo-Json -Depth 3
    Write-Utf8NoBom -Path $sidecarPath -Text ($sidecarManifest + "`n")

    $BuiltEntries.Add(@{
        Target      = $t
        Slug        = $meta.Slug
        ZipName     = $zipName
        ZipPath     = $zipPath
        SidecarPath = $sidecarPath
        Sha256      = $hash
        SizeBytes   = $sizeBytes
    })
}

# 3. Write SHA256SUMS.txt and record last-built SHA
Write-Host "`n[3/5] Writing checksums & build marker..." -ForegroundColor Cyan
$ChecksumFile = Join-Path $ReleasesDir "SHA256SUMS.txt"
if ($DryRun) {
    Write-Host "  [DryRun] Write sidecar .zip.json manifests, $ChecksumFile, and record $HeadFullSha -> $LastBuildShaFile"
} else {
    $sumLines = foreach ($entry in $BuiltEntries) {
        "$($entry.Sha256)  $($entry.ZipName)"
    }
    Write-Utf8NoBom -Path $ChecksumFile -Text (($sumLines -join "`n") + "`n")
    Write-Utf8NoBom -Path $LastBuildShaFile -Text ($HeadFullSha + "`n")
    foreach ($line in $sumLines) {
        Write-Host "  $line" -ForegroundColor Gray
    }
}

# 4. Optional atomic SSH/SCP deploy to conclav.io clients folder
if ($ParsedDeploy) {
    $rHost = $ParsedDeploy.Host
    $rDir = $ParsedDeploy.Dir
    Write-Host "`n[4/5] Deploying atomically to ${rHost}:${rDir}..." -ForegroundColor Cyan

    $sshBaseArgs = @("-p", "$SshPort")
    $scpBaseArgs = @("-P", "$SshPort")
    if (-not [string]::IsNullOrWhiteSpace($IdentityFile)) {
        if (-not (Test-Path $IdentityFile)) {
            throw "SSH -IdentityFile not found: $IdentityFile"
        }
        $resolvedKey = (Resolve-Path $IdentityFile).Path
        $sshBaseArgs += @("-i", $resolvedKey)
        $scpBaseArgs += @("-i", $resolvedKey)
    }

    if (-not $DryRun) {
        if (-not (Get-Command ssh -ErrorAction SilentlyContinue) -or -not (Get-Command scp -ErrorAction SilentlyContinue)) {
            throw "OpenSSH 'ssh' and 'scp' are required in PATH for -DeployTarget."
        }
        & ssh @sshBaseArgs $rHost "mkdir -p '$rDir' && chmod 755 '$rDir'"
        if ($LASTEXITCODE -ne 0) { throw "Failed to prepare remote directory $rDir on $rHost." }
    } else {
        Write-Host "  [DryRun] ssh $($sshBaseArgs -join ' ') $rHost `"mkdir -p '$rDir' && chmod 755 '$rDir'`""
    }

    foreach ($entry in $BuiltEntries) {
        $zName = $entry.ZipName
        $zPart = "$rDir/$zName.part"
        $zFinal = "$rDir/$zName"
        $mName = "$zName.json"
        $mPart = "$rDir/$mName.part"
        $mFinal = "$rDir/$mName"

        if ($DryRun) {
            Write-Host "  [DryRun] scp $($scpBaseArgs -join ' ') `"$($entry.ZipPath)`" `"${rHost}:${zPart}`""
            Write-Host "  [DryRun] scp $($scpBaseArgs -join ' ') `"$($entry.SidecarPath)`" `"${rHost}:${mPart}`""
            Write-Host "  [DryRun] ssh $($sshBaseArgs -join ' ') $rHost `"chmod 644 '$zPart' '$mPart' && mv -f '$mPart' '$mFinal' && mv -f '$zPart' '$zFinal'`""
        } else {
            & scp @scpBaseArgs $entry.ZipPath "${rHost}:${zPart}"
            if ($LASTEXITCODE -ne 0) { throw "scp failed for $($entry.ZipPath)" }

            & scp @scpBaseArgs $entry.SidecarPath "${rHost}:${mPart}"
            if ($LASTEXITCODE -ne 0) { throw "scp failed for $($entry.SidecarPath)" }

            # Move manifest first, then archive into place atomically so readers never see a zip without its manifest
            & ssh @sshBaseArgs $rHost "chmod 644 '$zPart' '$mPart' && mv -f '$mPart' '$mFinal' && mv -f '$zPart' '$zFinal'"
            if ($LASTEXITCODE -ne 0) { throw "Remote atomic finalize failed for $zName" }
        }

        if ($KeepLast -gt 0) {
            $slug = $entry.Slug
            $pruneCmd = "cd '$rDir' && ls -1t RustMUSH_TacSim-$slug-*.zip 2>/dev/null | tail -n +$($KeepLast + 1) | while read -r old; do [ `"`$old`" = '$zName' ] || rm -f `"`$old`" `"`$old.json`"; done"
            if ($DryRun) {
                Write-Host "  [DryRun] ssh $($sshBaseArgs -join ' ') $rHost `"$pruneCmd`""
            } else {
                & ssh @sshBaseArgs $rHost $pruneCmd
            }
        }
    }
} else {
    Write-Host "`n[4/5] Skipping server deploy (pass -DeployTarget 'user@conclav.io:/opt/rustmush/clients')." -ForegroundColor DarkGray
}

# 5. Optional GitHub Release upload
if ($Upload) {
    Write-Host "`n[5/5] Publishing to GitHub Release '$ReleaseTag'..." -ForegroundColor Cyan
    $title = if ([string]::IsNullOrWhiteSpace($ReleaseTitle)) {
        "Unity 3D Client ($ReleaseTag @ $HeadShortSha)"
    } else {
        $ReleaseTitle
    }
    $notes = "Built locally with Unity $UnityVersion from commit ``$HeadShortSha`` ($BranchName) at $TimestampUtc."
    $uploadFiles = @($BuiltEntries | ForEach-Object { $_.ZipPath }) + @($ChecksumFile)

    if ($DryRun) {
        Write-Host "  [DryRun] gh release view `"$ReleaseTag`" || gh release create `"$ReleaseTag`" --title `"$title`" $(if ($Prerelease) { '--prerelease' } else { '' })"
        Write-Host "  [DryRun] gh release upload `"$ReleaseTag`" $($uploadFiles -join ' ') --clobber"
    } else {
        $gh = Get-Command gh -ErrorAction SilentlyContinue
        if (-not $gh) {
            throw "GitHub CLI (`gh`) not found in PATH. Install `gh` or run without -Upload."
        }
        & gh release view $ReleaseTag *> $null
        if ($LASTEXITCODE -ne 0) {
            $createArgs = @("release", "create", $ReleaseTag, "--target", $HeadFullSha, "--title", $title, "--notes", $notes)
            if ($Prerelease) { $createArgs += "--prerelease" }
            & gh @createArgs
            if ($LASTEXITCODE -ne 0) { throw "gh release create failed (exit $LASTEXITCODE)." }
        } else {
            & gh release edit $ReleaseTag --title $title --notes $notes
        }
        & gh release upload $ReleaseTag @uploadFiles --clobber
        if ($LASTEXITCODE -ne 0) { throw "gh release upload failed (exit $LASTEXITCODE)." }
    }
} else {
    Write-Host "`n[5/5] Skipping GitHub Release upload (pass -Upload to publish via gh)." -ForegroundColor DarkGray
}

Write-Host "`nDone! Release artifacts:" -ForegroundColor Green
foreach ($entry in $BuiltEntries) {
    Write-Host "  $($entry.ZipPath)"
}
