param([Parameter(Mandatory)][ValidateSet("studio1","studio2")][string]$Username, [switch]$Local)
$mode = if ($Local) { "local" } else { "remote-163" }
$path = Join-Path ([Environment]::GetFolderPath("LocalApplicationData")) "Vector2D-Portal/$mode/$Username.xml"
$credential = Import-Clixml -LiteralPath $path
Set-Clipboard -Value $credential.GetNetworkCredential().Password
Write-Host "Copied initial password for $Username. Replace it on first login."
