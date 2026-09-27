$ErrorActionPreference = 'Stop'
$repo = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
$sessionPath = [IO.Path]::GetFullPath((Join-Path $repo 'tmp\launch-preview\session.json'))
if (!$sessionPath.StartsWith($repo + [IO.Path]::DirectorySeparatorChar, [StringComparison]::OrdinalIgnoreCase)) { throw 'Session path outside workspace' }
if (!(Test-Path -LiteralPath $sessionPath)) { Write-Output 'No isolated preview session exists.'; return }
$session = Get-Content -LiteralPath $sessionPath -Raw | ConvertFrom-Json
$database = [string]$session.DatabaseName
if ($database -notmatch '^AlBarakaPreview_[a-f0-9]{32}$') { throw 'Refusing to drop a database not created by this preview helper.' }
$process = Get-Process -Id $session.ProcessId -ErrorAction SilentlyContinue
if ($process) {
    # ConvertFrom-Json may already return a DateTime; parsing its formatted string loses the UTC kind.
    $savedStart = if ($session.StartedAtUtc) { ([DateTimeOffset]$session.StartedAtUtc).UtcDateTime } else { $null }
    if (!$session.StartedAtUtc -or $process.ProcessName -ne 'dotnet' -or
        [Math]::Abs(($process.StartTime.ToUniversalTime() - $savedStart).TotalSeconds) -gt 1) {
        throw 'Process identity does not match the preview session. Inspect it manually; no process was stopped.'
    }
    Stop-Process -Id $process.Id
    $process.WaitForExit(10000) | Out-Null
}
# Only this locally generated, strictly validated identifier is interpolated; never accept a supplied connection.
& sqlcmd -S '(localdb)\MSSQLLocalDB' -E -b -Q "IF DB_ID(N'$database') IS NOT NULL BEGIN ALTER DATABASE [$database] SET SINGLE_USER WITH ROLLBACK IMMEDIATE; DROP DATABASE [$database]; END;"
if ($LASTEXITCODE -ne 0) { throw 'Preview database cleanup failed; session retained for recovery.' }
Remove-Item -LiteralPath $sessionPath
Write-Output 'Isolated preview stopped and its temporary database removed.'
