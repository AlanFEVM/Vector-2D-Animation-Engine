param(
    [Parameter(Mandatory)][string]$RepositoryRoot,
    [ValidateRange(0, 3600)][int]$LockTimeoutSeconds = 0
)

# The coordinator owns this mutex until all native processes and workers finish.
$normalizedRoot = [IO.Path]::GetFullPath($RepositoryRoot).TrimEnd([char[]]"\/").ToUpperInvariant()
$sha256 = [Security.Cryptography.SHA256]::Create()
try {
    $hashBytes = $sha256.ComputeHash([Text.Encoding]::UTF8.GetBytes($normalizedRoot))
} finally {
    $sha256.Dispose()
}
$hash = ([BitConverter]::ToString($hashBytes)).Replace("-", "").Substring(0, 24)
$mutex = [Threading.Mutex]::new($false, "Local\Vector2D.Validation.$hash")
$acquired = $false
try {
    try {
        $acquired = $mutex.WaitOne([TimeSpan]::FromSeconds($LockTimeoutSeconds))
    } catch [Threading.AbandonedMutexException] {
        $acquired = $true
        Write-Warning "Recovered abandoned validation mutex for repository: $RepositoryRoot"
    }
    if (-not $acquired) {
        throw "Validation is already running for '$RepositoryRoot'. Retry after it completes or increase -LockTimeoutSeconds (current: $LockTimeoutSeconds)."
    }
    return $mutex
} finally {
    if (-not $acquired) { $mutex.Dispose() }
}
