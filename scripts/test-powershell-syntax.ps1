$ErrorActionPreference = "Stop"

$scriptRoot = Split-Path -Parent $PSScriptRoot
$scriptRoots = @(
    (Join-Path $scriptRoot "scripts"),
    (Join-Path $scriptRoot "tests\installer")
)
$scriptFiles = foreach ($root in $scriptRoots) {
    if (Test-Path -LiteralPath $root -PathType Container) {
        Get-ChildItem -LiteralPath $root -Filter "*.ps1" -File -Recurse
    }
}
$parseFailures = New-Object System.Collections.Generic.List[string]

foreach ($file in $scriptFiles) {
    $tokens = $null
    $parseErrors = $null
    [System.Management.Automation.Language.Parser]::ParseFile(
        $file.FullName,
        [ref]$tokens,
        [ref]$parseErrors
    ) | Out-Null

    foreach ($parseError in $parseErrors) {
        $parseFailures.Add(("{0}({1},{2}): {3}" -f $file.FullName, $parseError.Extent.StartLineNumber, $parseError.Extent.StartColumnNumber, $parseError.Message))
    }
}

if ($parseFailures.Count -gt 0) {
    $parseFailures | ForEach-Object { Write-Error $_ }
    throw "$($parseFailures.Count) PowerShell parsing error(s) found."
}

Write-Host "Validated Windows PowerShell 5.1 syntax in $($scriptFiles.Count) scripts." -ForegroundColor Green
