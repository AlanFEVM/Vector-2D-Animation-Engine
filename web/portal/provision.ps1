param([switch]$Local)
$ErrorActionPreference = 'Stop'
Set-Location $PSScriptRoot
$mode = if ($Local) { 'local' } else { 'remote-163' }
$dir = Join-Path ([Environment]::GetFolderPath('LocalApplicationData')) "Vector2D-Portal/$mode"
New-Item $dir -ItemType Directory -Force | Out-Null
$statements = foreach ($id in 1,2) {
    $user = "studio$id"
    $file = Join-Path $dir "$user.xml"
    if (!(Test-Path $file)) {
        $password = [Convert]::ToBase64String([Security.Cryptography.RandomNumberGenerator]::GetBytes(24))
        $secure = ConvertTo-SecureString $password -AsPlainText -Force
        [pscredential]::new($user, $secure) | Export-Clixml -LiteralPath $file
    }
    $credential = Import-Clixml -LiteralPath $file
    $salt = [Text.Encoding]::UTF8.GetBytes("vector2d-admin-v1:$user")
    $derived = [Security.Cryptography.Rfc2898DeriveBytes]::Pbkdf2($credential.GetNetworkCredential().Password,$salt,600000,'SHA256',32)
    $proof = [Convert]::ToHexString($derived).ToLowerInvariant()
    $random = [Guid]::NewGuid().ToString('N')
    $digest = [Security.Cryptography.SHA256]::HashData([Text.Encoding]::UTF8.GetBytes("$random$proof"))
    $verifier = $random + [Convert]::ToHexString($digest).ToLowerInvariant()
    "INSERT OR IGNORE INTO admins(id,username,verifier) VALUES($id,'$user','$verifier');"
}
$sql = Join-Path $dir "init.sql"
try {
    Set-Content -LiteralPath $sql -Value $statements -Encoding utf8NoBOM
    & .\node_modules\.bin\wrangler.cmd d1 execute vector2d-portal $(if ($Local) { "--local" } else { "--remote" }) --file $sql --yes
    if ($LASTEXITCODE) {throw 'D1 initialization failed'}
    Write-Output $dir
} finally {
    Remove-Item -LiteralPath $sql -ErrorAction SilentlyContinue
}
