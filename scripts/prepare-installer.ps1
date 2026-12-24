$ErrorActionPreference="Stop"
$ProgressPreference = "SilentlyContinue"
$root=Split-Path -Parent $PSScriptRoot
$publish=Join-Path $root "artifacts\publish"
$deps=Join-Path $root "artifacts\dependencies"
$out=Join-Path $root "artifacts\installer"
New-Item -ItemType Directory -Path $deps,$out -Force|Out-Null
foreach($relative in @("Server\GameNet.Accounts.Server.exe","Admin\GameNet.Accounts.Admin.exe","Client\GameNet.Accounts.Client.exe")){
 if(-not(Test-Path -LiteralPath (Join-Path $publish $relative) -PathType Leaf)){throw "Publish output missing: $relative"}
}
[Net.ServicePointManager]::SecurityProtocol=[Net.SecurityProtocolType]::Tls12
function Get-VerifiedDownload([string]$Url,[string]$Destination) {
 for ($attempt=1; $attempt -le 3; $attempt++) {
  try {
   if (Test-Path -LiteralPath $Destination) { Remove-Item -LiteralPath $Destination -Force }
   Invoke-WebRequest -Uri $Url -OutFile $Destination -UseBasicParsing -TimeoutSec 900 -MaximumRedirection 5
   if ((Test-Path -LiteralPath $Destination -PathType Leaf) -and (Get-Item -LiteralPath $Destination).Length -gt 1024) { return }
   throw "Downloaded file is missing or unexpectedly small."
  } catch {
   if ($attempt -eq 3) { throw }
   Start-Sleep -Seconds (5 * $attempt)
  }
 }
}
$pgName="postgresql-17.12-4-windows-x64.exe"
$pgPath=Join-Path $deps $pgName
$pgUrl="https://get.enterprisedb.com/postgresql/"+$pgName
if(-not(Test-Path -LiteralPath $pgPath -PathType Leaf)){Get-VerifiedDownload $pgUrl $pgPath}
$sum=Invoke-WebRequest -Uri ($pgUrl+".sha256") -UseBasicParsing
$m=[regex]::Match([string]$sum.Content,"(?i)\b[0-9a-f]{64}\b")
if(-not $m.Success){throw "Could not read the official PostgreSQL checksum."}
$actual=(Get-FileHash -LiteralPath $pgPath -Algorithm SHA256).Hash
if($actual -ne $m.Value){throw "PostgreSQL installer checksum does not match the official checksum."}
$pgChecksumPath=$pgPath+".sha256"
[IO.File]::WriteAllText($pgChecksumPath,$m.Value.ToUpperInvariant() + [Environment]::NewLine,(New-Object Text.UTF8Encoding($false)))
$sig=Get-AuthenticodeSignature -FilePath $pgPath
if($sig.Status -ne [Management.Automation.SignatureStatus]::Valid-or $sig.SignerCertificate.Subject -notmatch "EnterpriseDB"){throw "PostgreSQL installer signature is invalid."}
$pf86=[Environment]::GetEnvironmentVariable("ProgramFiles(x86)")
$compiler=Get-ChildItem -Path @((Join-Path $env:ProgramFiles "Inno Setup 7"),(Join-Path $pf86 "Inno Setup 7")) -Filter "ISCC.exe" -File -Recurse -ErrorAction SilentlyContinue|Select-Object -First 1
if($null -eq $compiler){
 $innoName="innosetup-7.1.1-x64.exe";$innoPath=Join-Path $deps $innoName
 if(-not(Test-Path -LiteralPath $innoPath -PathType Leaf)){Get-VerifiedDownload "https://github.com/jrsoftware/issrc/releases/download/is-7_1_1/innosetup-7.1.1-x64.exe" $innoPath}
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
$compilerArgs=@("/DSourceRoot=$root","/DPublishRoot=$publish","/DPostgreSqlInstallerPath=$pgPath","/DPostgreSqlChecksumPath=$pgChecksumPath","/DOutputRoot=$out",$iss)
& $compiler.FullName @compilerArgs
if($LASTEXITCODE -ne 0){throw "Inno Setup compilation failed."}
$setup=Join-Path $out "GameNet-Accounts-Setup.exe"
if(-not(Test-Path -LiteralPath $setup -PathType Leaf)){throw "The single Setup.exe was not created."}
Get-FileHash -LiteralPath $setup -Algorithm SHA256|Format-List
Get-Item -LiteralPath $setup|Select-Object FullName,Length
