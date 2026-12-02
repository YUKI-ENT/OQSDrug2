[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$ServerName,
    [Parameter(Mandatory)][string]$OutputDirectory,
    [string]$OpenSsl = 'openssl'
)
$ErrorActionPreference = 'Stop'
$exe = (Get-Command $OpenSsl -CommandType Application).Source
$kind = [Uri]::CheckHostName($ServerName)
if ($kind -notin 'Dns','IPv4','IPv6' -or $ServerName -notmatch '^[A-Za-z0-9.:-]+$') {
    throw 'DNS名またはIPアドレスを指定してください。'
}
$san = if ($kind -eq 'Dns') { "DNS:$ServerName" } else { "IP:$ServerName" }
# A new directory prevents replacing a CA already trusted by workstations.
$dir = New-Item -ItemType Directory -Path $OutputDirectory -ErrorAction Stop
function Invoke-OpenSsl {
    & $exe @args
    if ($LASTEXITCODE -ne 0) { throw 'OpenSSLの処理に失敗しました。生成途中のファイルは配置しないでください。' }
}
Push-Location -LiteralPath $dir.FullName
try {
    Write-Host '施設CAの秘密鍵を保護するパスフレーズを設定してください。'
    Invoke-OpenSsl genrsa -aes256 -out ca.key 3072
    Invoke-OpenSsl req -new -x509 -sha256 -days 3650 -key ca.key -out root.crt -subj '/CN=OQSDrug PostgreSQL CA' -addext 'basicConstraints=critical,CA:TRUE,pathlen:0' -addext 'keyUsage=critical,keyCertSign,cRLSign'
    Invoke-OpenSsl genrsa -out server.key 3072
    Invoke-OpenSsl req -new -key server.key -out server.csr -subj "/CN=$ServerName"
    Set-Content -Encoding ascii -Path server.ext -Value 'basicConstraints=critical,CA:FALSE','keyUsage=critical,digitalSignature,keyEncipherment','extendedKeyUsage=serverAuth',"subjectAltName=$san"
    Invoke-OpenSsl x509 -req -in server.csr -CA root.crt -CAkey ca.key -CAcreateserial -days 365 -sha256 -extfile server.ext -out server.crt
    Invoke-OpenSsl verify -CAfile root.crt -purpose sslserver server.crt
    Write-Host 'サーバーには server.crt と server.key、各端末には root.crt を配置してください。'
} finally { Pop-Location }
