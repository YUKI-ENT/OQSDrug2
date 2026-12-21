param([Parameter(Mandatory)][string]$PgBin)
# Requires the x86 Debug build and local PostgreSQL binaries. Never uses app DB settings.
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
$bin = Join-Path $root 'OQSDrug/bin/x86/Debug'
$msbuild = & "${env:ProgramFiles(x86)}/Microsoft Visual Studio/Installer/vswhere.exe" -latest -products * -requires Microsoft.Component.MSBuild -find 'MSBuild\**\Bin\MSBuild.exe' | Select-Object -First 1
$csc = Join-Path (Split-Path $msbuild) 'Roslyn/csc.exe'
$facades = "${env:ProgramFiles(x86)}/Reference Assemblies/Microsoft/Framework/.NETFramework/v4.8/Facades"
$tmp = New-Item -ItemType Directory -Path (Join-Path $env:TEMP ('OqsMapTest-' + [guid]::NewGuid()))
$data = Join-Path $tmp 'data'
$port = Get-Random -Minimum 49152 -Maximum 65000
$started = $false
try {
    Copy-Item "$bin/*.dll","$bin/OQSDrug.exe" -Destination $tmp
    Copy-Item "$bin/OQSDrug.exe.config" "$tmp/Test.exe.config"
    & $csc /nologo /platform:x86 "/out:$tmp/Test.exe" "/r:$facades/netstandard.dll" "/r:$tmp/OQSDrug.exe" "/r:$tmp/Npgsql.dll" "/r:$tmp/System.Threading.Tasks.Extensions.dll" "/r:$tmp/Microsoft.Bcl.AsyncInterfaces.dll" "$root/OQSDrug/DrugCodeMapUpdater.cs" "$PSScriptRoot/DrugCodeMapTests.cs"
    if ($LASTEXITCODE) { throw 'Compilation failed' }
    $pass = [guid]::NewGuid().ToString('N')
    Set-Content "$tmp/password" $pass -Encoding ascii
    & "$PgBin/initdb.exe" -D $data -U oqs_map_test -A scram-sha-256 "--pwfile=$tmp/password" --no-locale -E UTF8 --no-sync | Out-Null
    if ($LASTEXITCODE) { throw 'initdb failed' }
    & "$PgBin/pg_ctl.exe" -D $data -l "$tmp/server.log" -o "-h 127.0.0.1 -p $port" -w start
    if ($LASTEXITCODE) { Get-Content "$tmp/server.log"; throw 'Test server failed' }
    $started = $true
    $pass | & "$tmp/Test.exe" $port
    if ($LASTEXITCODE) { throw 'Drug code map tests failed' }
} finally {
    if ($started) {
        & "$PgBin/pg_ctl.exe" -D $data -m fast -w stop
        if ($LASTEXITCODE) { throw "Stop failed, check $data" }
    }
    if ($tmp.Parent.FullName -eq (Resolve-Path $env:TEMP).Path -and $tmp.Name -like 'OqsMapTest-*') {
        Remove-Item -LiteralPath $tmp.FullName -Recurse -Force
    }
}
