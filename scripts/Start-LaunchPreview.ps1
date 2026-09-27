param([ValidateRange(1024,65535)][int]$Port = 7288, [string]$DotNetPath = 'dotnet')
$ErrorActionPreference = 'Stop'
$repo = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
$previewDirectory = Join-Path $repo 'tmp\launch-preview'
if (Test-Path -LiteralPath (Join-Path $previewDirectory 'session.json')) { throw 'Run scripts/Stop-LaunchPreview.ps1 to clean the previous isolated preview first.' }
New-Item -ItemType Directory -Path $previewDirectory -Force | Out-Null
$databaseName = 'AlBarakaPreview_' + [Guid]::NewGuid().ToString('N')
if ($databaseName -notmatch '^AlBarakaPreview_[a-f0-9]{32}$') { throw 'Invalid preview database name' }
$connection = 'Server=(localdb)\MSSQLLocalDB;Database=' + $databaseName + ';Integrated Security=true;Encrypt=false;TrustServerCertificate=true'
$password = 'Preview-' + [Guid]::NewGuid().ToString('N') + '!9aA'
$fingerprintBytes = [byte[]]::new(32)
[Security.Cryptography.RandomNumberGenerator]::Fill($fingerprintBytes)
$variables = @{
    ShopSettings__PublicOrigin = "https://localhost:$Port";
    ASPNETCORE_ENVIRONMENT = 'Testing'; ASPNETCORE_URLS = "https://localhost:$Port";
    ConnectionStrings__DefaultConnection = $connection; Database__ApplyMigrationsOnStartup = 'true'; Database__SeedIdentityOnStartup = 'true';
    SuperAdmin__Email = 'preview-admin@example.test'; SuperAdmin__Password = $password;
    Students__FingerprintKey = [Convert]::ToBase64String($fingerprintBytes); Uploads__RequireMalwareScan = 'false';
    DataProtection__KeysPath = (Join-Path $previewDirectory 'keys')
}
$oldValues = @{}
try {
    foreach ($key in $variables.Keys) { $oldValues[$key] = [Environment]::GetEnvironmentVariable($key,'Process'); [Environment]::SetEnvironmentVariable($key,$variables[$key],'Process') }
    $process = Start-Process -FilePath (Get-Command $DotNetPath).Source -ArgumentList @('bin/Release/net9.0/EcommerceApp.dll') -WorkingDirectory $repo -WindowStyle Hidden -PassThru -RedirectStandardOutput (Join-Path $previewDirectory 'stdout.log') -RedirectStandardError (Join-Path $previewDirectory 'stderr.log')
    @{ ProcessId=$process.Id; StartedAtUtc=$process.StartTime.ToUniversalTime().ToString('O'); DatabaseName=$databaseName; Url="https://localhost:$Port"; Email='preview-admin@example.test'; Password=$password; ConnectionString=$connection } | ConvertTo-Json | Set-Content -LiteralPath (Join-Path $previewDirectory 'session.json') -Encoding utf8
    Write-Output "Preview process $($process.Id) started at https://localhost:$Port using a new isolated database. Session details are in tmp/launch-preview/session.json."
} finally {
    foreach ($key in $variables.Keys) { [Environment]::SetEnvironmentVariable($key,$oldValues[$key],'Process') }
}
