param([Parameter(Mandatory = $true)][string]$PostgresBin)
$ErrorActionPreference = 'Stop'
$repo = Split-Path $PSScriptRoot -Parent
$msbuild = & "${env:ProgramFiles(x86)}/Microsoft Visual Studio/Installer/vswhere.exe" -latest -products * -requires Microsoft.Component.MSBuild -find 'MSBuild\**\Bin\MSBuild.exe' | Select-Object -First 1
if (!$msbuild) { throw 'Visual Studio MSBuild was not found.' }
& $msbuild "$repo/OQSDrug/OQSDrug.csproj" /t:Build /p:Configuration=Debug /p:Platform=x86 /p:SignManifests=false /p:SignAssembly=false /v:quiet /nologo /clp:ErrorsOnly
if ($LASTEXITCODE -ne 0) { throw 'Build failed.' }
$output = Join-Path $repo 'OQSDrug/bin/x86/Debug'
$compiler = Join-Path (Split-Path $msbuild) 'Roslyn/csc.exe'
$netstandard = 'C:/Program Files (x86)/Reference Assemblies/Microsoft/Framework/.NETFramework/v4.8/Facades/netstandard.dll'
& $compiler /nologo /target:exe /platform:x86 /r:System.Data.dll /r:System.Windows.Forms.dll /r:System.Configuration.dll "/r:$netstandard" "/r:$output/Npgsql.dll" "/out:$output/AuthenticationTests.exe" "$repo/OQSDrug/Properties/Settings.Designer.cs" "$repo/OQSDrug/AuthenticationCrypto.cs" "$repo/OQSDrug/AuthenticationService.cs" "$PSScriptRoot/AuthenticationTests.cs"
if ($LASTEXITCODE -ne 0) { throw 'Test compilation failed.' }
Copy-Item -LiteralPath "$output/OQSDrug.exe.config" -Destination "$output/AuthenticationTests.exe.config"
$cluster = Join-Path ([System.IO.Path]::GetTempPath()) ('oqs-auth-tests-' + [guid]::NewGuid().ToString('N'))
$pgBinPath = (Resolve-Path -LiteralPath $PostgresBin).Path
$portProbe = [System.Net.Sockets.TcpListener]::new([System.Net.IPAddress]::Loopback, 0)
$portProbe.Start()
$port = $portProbe.LocalEndpoint.Port
$portProbe.Stop()
$started = $false
$previousConnection = $env:OQSDRUG_AUTH_TEST_CONNECTION
try {
    & "$pgBinPath/initdb.exe" -D $cluster -U oqs_auth_test -A trust --encoding=UTF8 --no-locale | Out-Null
    if ($LASTEXITCODE -ne 0) { throw 'Temporary cluster initialization failed.' }
    # Explicitly bind to loopback; this is synthetic test data only.
    $serverStart = Start-Process -FilePath "$pgBinPath/pg_ctl.exe" -ArgumentList @('-D', $cluster, '-l', "$cluster/server.log", '-o', "`"-p $port -h 127.0.0.1`"", '-w', 'start') -WindowStyle Hidden -PassThru -RedirectStandardOutput "$cluster/pgctl.out" -RedirectStandardError "$cluster/pgctl.err"
    $serverStart.WaitForExit()
    if ($serverStart.ExitCode -ne 0) { throw 'Temporary cluster failed to start.' }
    $started = $true
    $env:OQSDRUG_AUTH_TEST_CONNECTION = "Host=127.0.0.1;Port=$port;Username=oqs_auth_test;Database=oqs_auth_tests;SSL Mode=Disable"
    & "$output/AuthenticationTests.exe"
    if ($LASTEXITCODE -ne 0) { throw 'Authentication tests failed.' }
}
finally {
    $env:OQSDRUG_AUTH_TEST_CONNECTION = $previousConnection
    if ($started) { & "$pgBinPath/pg_ctl.exe" -D $cluster -m fast -w stop | Out-Null }
    # Keep the unique test cluster for diagnosis. Never touch an installed PostgreSQL service.
}
