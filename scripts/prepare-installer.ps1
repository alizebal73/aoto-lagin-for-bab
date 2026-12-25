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


$pgName="postgresql-17.12-4-windows-x64.exe"
$pgPath=Join-Path $deps $pgName
$pgUrl="https://get.enterprisedb.com/postgresql/"+$pgName
if(-not(Test-Path -LiteralPath $pgPath -PathType Leaf)){Get-VerifiedDownload $pgUrl $pgPath}
# SHA-256 is pinned to the PostgreSQL 17.12-4 x64 installer manifest.
# Authenticode is independently verified below against EnterpriseDB.
$expectedPgHash="26F260324A9E78330F8D7B2D5CAC2E2AAB32C6662CF38A9F11BB78F1E20315E2"
$actual=(Get-FileHash -LiteralPath $pgPath -Algorithm SHA256).Hash.ToUpperInvariant()
if($actual -ne $expectedPgHash){throw "PostgreSQL 17.12-4 installer SHA-256 does not match the pinned official manifest."}
$pgChecksumPath=$pgPath+".sha256"
[IO.File]::WriteAllText($pgChecksumPath,$expectedPgHash + [Environment]::NewLine,(New-Object Text.UTF8Encoding($false)))
$sig=Get-AuthenticodeSignature -FilePath $pgPath
if($sig.Status -ne [Management.Automation.SignatureStatus]::Valid-or $sig.SignerCertificate.Subject -notmatch "EnterpriseDB"){throw "PostgreSQL installer signature is invalid."}
$pf86=[Environment]::GetEnvironmentVariable("ProgramFiles(x86)")
$compiler=Get-ChildItem -Path @((Join-Path $env:ProgramFiles "Inno Setup 7"),(Join-Path $pf86 "Inno Setup 7")) -Filter "ISCC.exe" -File -Recurse -ErrorAction SilentlyContinue|Select-Object -First 1
if($null -eq $compiler){
 $innoName="innosetup-7.1.1-x64.exe";$innoPath=Join-Path $deps $innoName
 if(-not(Test-Path -LiteralPath $innoPath -PathType Leaf)){Get-VerifiedDownload "https://github.com/jrsoftware/issrc/releases/download/is-7_1_1/innosetup-7.1.1-x64.exe" $innoPath 300}
 $innoSig=Get-AuthenticodeSignature -FilePath $innoPath
 if($innoSig.Status -ne [Management.Automation.SignatureStatus]::Valid-or $innoSig.SignerCertificate.Subject -notmatch "Pyrsys"){throw "Inno Setup installer signature is invalid."}
 $temp=$env:RUNNER_TEMP;if([string]::IsNullOrWhiteSpace($temp)){$temp=$env:TEMP}
 $installDir=Join-Path $temp "InnoSetup7"
 $proc=Start-Process -FilePath $innoPath -ArgumentList ('/VERYSILENT /SUPPRESSMSGBOXES /NORESTART /SP- /DIR="'+$installDir+'"') -Wait -PassThru
 if($proc.ExitCode -ne 0){throw "Inno Setup compiler installation failed."}
 $compiler=Get-ChildItem -LiteralPath $installDir -Filter "ISCC.exe" -File -Recurse|Select-Object -First 1
}
if($null -eq $compiler){throw "Inno Setup compiler not found."}
$iss=Join-Path $root "installer\GameNet.iss"
Write-Host ("Compiling single offline installer with: {0}" -f $compiler.FullName)
$compilerArgs=@("/DSourceRoot=$root","/DPublishRoot=$publish","/DPostgreSqlInstallerPath=$pgPath","/DPostgreSqlChecksumPath=$pgChecksumPath","/DOutputRoot=$out",$iss)
& $compiler.FullName @compilerArgs
if($LASTEXITCODE -ne 0){throw "Inno Setup compilation failed with exit code $LASTEXITCODE."}
$setup=Join-Path $out "GameNet-Accounts-Setup.exe"
if(-not(Test-Path -LiteralPath $setup -PathType Leaf)){throw "The single Setup.exe was not created."}
if((Get-Item -LiteralPath $setup).Length -lt 100000000){throw "The single Setup.exe is unexpectedly small; bundled dependencies may be missing."}
Get-FileHash -LiteralPath $setup -Algorithm SHA256|Format-List
Get-Item -LiteralPath $setup|Select-Object FullName,Length
