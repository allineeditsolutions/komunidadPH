param(
    [string]$PostgresBin = 'C:/Program Files/PostgreSQL/18/bin',
    [int]$Port = 55439,
    [ValidateSet('Debug', 'Release')][string]$Configuration = 'Debug',
    [string]$Filter
)

$ErrorActionPreference = 'Stop'
$repositoryRoot = Split-Path -Parent $PSScriptRoot
$testDirectory = Join-Path $repositoryRoot ('.local/pg-test-' + [Guid]::NewGuid().ToString('N'))
$dataDirectory = Join-Path $testDirectory 'data'
$passwordFile = Join-Path $testDirectory 'password.txt'
$started = $false
$previousConnection = $env:KOMUNIDAD_TEST_ADMIN_CONNECTION
$previousPostgresBin = $env:KOMUNIDAD_TEST_POSTGRES_BIN

New-Item -ItemType Directory -Path $testDirectory -Force | Out-Null
$password = [Guid]::NewGuid().ToString('N')
[IO.File]::WriteAllText($passwordFile, $password)
try {
    & (Join-Path $PostgresBin 'initdb.exe') -D $dataDirectory -U postgres --auth-host=scram-sha-256 --auth-local=scram-sha-256 --pwfile=$passwordFile --encoding=UTF8 --locale=C
    if ($LASTEXITCODE -ne 0) { throw 'Temporary PostgreSQL initialization failed.' }
    Remove-Item -LiteralPath $passwordFile
    & (Join-Path $PostgresBin 'pg_ctl.exe') -D $dataDirectory -l (Join-Path $testDirectory 'server.log') -o "-p $Port -h 127.0.0.1" -w start
    if ($LASTEXITCODE -ne 0) { throw 'Temporary PostgreSQL startup failed.' }
    $started = $true
    $env:KOMUNIDAD_TEST_ADMIN_CONNECTION = "Host=127.0.0.1;Port=$Port;Database=postgres;Username=postgres;Password=$password"
    $env:KOMUNIDAD_TEST_POSTGRES_BIN = (Resolve-Path -LiteralPath $PostgresBin).Path
    $testArguments = @('test', (Join-Path $repositoryRoot 'tests/Komunidad.IntegrationTests'), '-c', $Configuration,
        '--no-build', '--no-restore', '--logger', 'console;verbosity=normal')
    if ($Filter) { $testArguments += @('--filter', $Filter) }
    & dotnet @testArguments
    if ($LASTEXITCODE -ne 0) { throw 'PostgreSQL integration tests failed.' }
} finally {
    $env:KOMUNIDAD_TEST_ADMIN_CONNECTION = $previousConnection
    $env:KOMUNIDAD_TEST_POSTGRES_BIN = $previousPostgresBin
    if ($started) {
        & (Join-Path $PostgresBin 'pg_ctl.exe') -D $dataDirectory -m fast -w stop
        if ($LASTEXITCODE -ne 0) { Write-Warning "Could not stop PostgreSQL at $dataDirectory" }
    }
    if (Test-Path -LiteralPath $passwordFile) { Remove-Item -LiteralPath $passwordFile }
    # Retain the stopped cluster and server log for diagnosis. They contain synthetic data only.
}
