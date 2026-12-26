$ErrorActionPreference="Stop"
$ProgressPreference = "SilentlyContinue"
$root=Split-Path -Parent $PSScriptRoot
$publish=Join-Path $root "artifacts\publish"
$deps=Join-Path $root "artifacts\dependencies"
$out=Join-Path $root "artifacts\installer"
New-Item -ItemType Directory -Path $deps,$out -Force|Out-Null
foreach($relative in @("Server\GameNet.Accounts.Server.exe","Admin\GameNet.Accounts.Admin.exe","Client\GameNet.Accounts.Client.exe","LauncherInspector\GameNet.Accounts.LauncherInspector.exe")){
 $publishedFile=Join-Path $publish $relative
 if(-not(Test-Path -LiteralPath $publishedFile -PathType Leaf)){throw "Publish output missing: $relative"}
 if((Get-Item -LiteralPath $publishedFile).Length -le 0){throw "Publish output is empty: $relative"}
}
[Net.ServicePointManager]::SecurityProtocol=[Net.SecurityProtocolType]::Tls12
function Get-VerifiedDownload([string]$Url,[string]$Destination,[int]$MaximumSeconds = 900,[int]$MinimumBytes = 1024) {
    $curl = Get-Command curl.exe -ErrorAction Stop
    for ($attempt = 1; $attempt -le 3; $attempt++) {
        try {
            if (Test-Path -LiteralPath $Destination) {
                Remove-Item -LiteralPath $Destination -Force
            }

            Write-Host ("Downloading dependency (attempt {0}/3): {1}" -f $attempt, $Url)
            & $curl.Source --fail --location --show-error --silent --retry 2 --retry-all-errors --retry-delay 5 --connect-timeout 30 --max-time $MaximumSeconds --output $Destination $Url

            if ($LASTEXITCODE -ne 0) {
                throw "curl.exe failed with exit code $LASTEXITCODE."
            }
            if (-not (Test-Path -LiteralPath $Destination -PathType Leaf)) {
                throw "Downloaded file was not created."
            }
            if ((Get-Item -LiteralPath $Destination).Length -lt $MinimumBytes) {
                throw "Downloaded file is unexpectedly small."
            }

            Write-Host ("Download complete: {0:N0} bytes" -f (Get-Item -LiteralPath $Destination).Length)
            return
        }
        catch {
            if (Test-Path -LiteralPath $Destination) {
                Remove-Item -LiteralPath $Destination -Force -ErrorAction SilentlyContinue
            }
            if ($attempt -eq 3) {
                throw ("Download failed after 3 attempts: " + $_.Exception.Message)
            }
            Write-Warning $_.Exception.Message
            Start-Sleep -Seconds (5 * $attempt)
        }
    }
}


$pgName="postgresql-17.12-4-windows-x64-binaries.zip"
$pgPath=Join-Path $deps $pgName
$pgUrl="https://get.enterprisedb.com/postgresql/"+$pgName
if(-not(Test-Path -LiteralPath $pgPath -PathType Leaf)){Get-VerifiedDownload $pgUrl $pgPath 900 100000000}
# Obtain the publisher's SHA-256 sidecar from the exact same official EDB archive URL.
$pgChecksumUrl=$pgUrl+".sha256"
$pgChecksumDownload=Join-Path $deps ($pgName+".official.sha256")
Get-VerifiedDownload $pgChecksumUrl $pgChecksumDownload 120 64
$checksumText=(Get-Content -LiteralPath $pgChecksumDownload -Raw).Trim()
$checksumMatch=[regex]::Match($checksumText,"(?i)(?<![0-9a-f])[0-9a-f]{64}(?![0-9a-f])")
if(-not $checksumMatch.Success){throw "The official EDB PostgreSQL SHA-256 sidecar is invalid."}
$expectedPgHash=$checksumMatch.Value.ToUpperInvariant()
$actual=(Get-FileHash -LiteralPath $pgPath -Algorithm SHA256).Hash.ToUpperInvariant()
if($actual -ne $expectedPgHash){throw "PostgreSQL 17.12-4 portable binary ZIP SHA-256 does not match the official EDB sidecar."}
$pgChecksumPath=$pgPath+".sha256"
[IO.File]::WriteAllText($pgChecksumPath,$expectedPgHash + [Environment]::NewLine,(New-Object Text.UTF8Encoding($false)))
Write-Host "Verified official PostgreSQL 17.12-4 portable binary archive against EDB's SHA-256 sidecar."

$vcName="VC_redist.x64-14.44.35211.exe"
$vcPath=Join-Path $deps $vcName
$vcUrl="https://aka.ms/vs/17/release/14.44.35211/VC_redist.x64.exe"
if(-not(Test-Path -LiteralPath $vcPath -PathType Leaf)){Get-VerifiedDownload $vcUrl $vcPath 300 1000000}
$vcSig=Get-AuthenticodeSignature -FilePath $vcPath
if($vcSig.Status -ne [Management.Automation.SignatureStatus]::Valid -or $null -eq $vcSig.SignerCertificate -or $vcSig.SignerCertificate.Subject -notmatch "Microsoft Corporation"){throw "Microsoft Visual C++ Redistributable signature is invalid."}
$vcFileVersion=[string](Get-Item -LiteralPath $vcPath).VersionInfo.FileVersion
$vcVersionMatch=[regex]::Match($vcFileVersion,"\d+\.\d+\.\d+(?:\.\d+)?")
if(-not $vcVersionMatch.Success -or [version]$vcVersionMatch.Value -lt [version]"14.44.35211.0"){throw "Bundled Visual C++ x64 Redistributable is older than 14.44.35211.0."}
Write-Host ("Verified Microsoft Visual C++ x64 Redistributable {0}." -f $vcVersionMatch.Value)
$pf86=[Environment]::GetEnvironmentVariable("ProgramFiles(x86)")
$compiler=Get-ChildItem -Path @((Join-Path $env:ProgramFiles "Inno Setup 7"),(Join-Path $pf86 "Inno Setup 7")) -Filter "ISCC.exe" -File -Recurse -ErrorAction SilentlyContinue|Select-Object -First 1
$installDir=Join-Path $deps "InnoSetup7"
if($null -eq $compiler){
 $cachedCompiler=Get-ChildItem -LiteralPath $installDir -Filter "ISCC.exe" -File -Recurse -ErrorAction SilentlyContinue|Select-Object -First 1
 if($null -ne $cachedCompiler){
  $compiler=$cachedCompiler
  Write-Host ("Reusing cached Inno Setup compiler: {0}" -f $compiler.FullName)
 }
}
if($null -eq $compiler){
 $innoName="innosetup-7.1.1-x64.exe";$innoPath=Join-Path $deps $innoName
 if(-not(Test-Path -LiteralPath $innoPath -PathType Leaf)){Get-VerifiedDownload "https://github.com/jrsoftware/issrc/releases/download/is-7_1_1/innosetup-7.1.1-x64.exe" $innoPath 300}
 $innoSig=Get-AuthenticodeSignature -FilePath $innoPath
 if($innoSig.Status -ne [Management.Automation.SignatureStatus]::Valid-or $innoSig.SignerCertificate.Subject -notmatch "Pyrsys"){throw "Inno Setup installer signature is invalid."}
 if($null -eq (Get-ChildItem -LiteralPath $installDir -Filter "ISCC.exe" -File -Recurse -ErrorAction SilentlyContinue|Select-Object -First 1)){
  $proc=Start-Process -FilePath $innoPath -ArgumentList ('/VERYSILENT /SUPPRESSMSGBOXES /NORESTART /SP- /DIR="'+$installDir+'"') -Wait -PassThru
  if($proc.ExitCode -ne 0){throw "Inno Setup compiler installation failed."}
 }
 $compiler=Get-ChildItem -LiteralPath $installDir -Filter "ISCC.exe" -File -Recurse|Select-Object -First 1
}
if($null -eq $compiler){throw "Inno Setup compiler not found."}
$iss=Join-Path $root "installer\GameNet.iss"
Write-Host ("Compiling single offline installer with: {0}" -f $compiler.FullName)
$compilerArgs=@("/DSourceRoot=$root","/DPublishRoot=$publish","/DPostgreSqlArchivePath=$pgPath","/DPostgreSqlChecksumPath=$pgChecksumPath","/DVcRedistPath=$vcPath","/DOutputRoot=$out",$iss)
& $compiler.FullName @compilerArgs
if($LASTEXITCODE -ne 0){throw "Inno Setup compilation failed with exit code $LASTEXITCODE."}
$setup=Join-Path $out "GameNet-Accounts-Setup.exe"
if(-not(Test-Path -LiteralPath $setup -PathType Leaf)){throw "The single Setup.exe was not created."}
if((Get-Item -LiteralPath $setup).Length -lt 100000000){throw "The single Setup.exe is unexpectedly small; bundled dependencies may be missing."}
Get-FileHash -LiteralPath $setup -Algorithm SHA256|Format-List
Get-Item -LiteralPath $setup|Select-Object FullName,Length
