# Builds the offline Windows x64 installer. Run on a Windows 11/x64 build machine as Administrator.
# Produces release\customer\AttendanceSystem-Setup-x64.exe plus SHA256SUMS.txt.
# Required offline payloads:
#   installer\postgres\postgresql-16.10-1-windows-x64-minimal.zip
#   installer\postgres\VC_redist.x64.exe
# Required owner verifier:
#   OWNER_CREDENTIAL_HASH_PATH points to the BCrypt hash created by the software owner.
$ErrorActionPreference = 'Stop'
$script:InstallerVersion = '1.1.0'
$root = Split-Path -Parent (Split-Path -Parent $MyInvocation.MyCommand.Path)
Push-Location $root
try {
  if (-not (Get-Command iscc -ErrorAction SilentlyContinue) -and -not (Test-Path 'C:\Program Files (x86)\Inno Setup 6\ISCC.exe')) {
    throw 'Inno Setup 6 is required (https://jrsoftware.org/isdl.php). Install it on the build machine only.'
  }
  $pgZip = Join-Path $root 'installer\postgres\postgresql-16.10-1-windows-x64-minimal.zip'
  $vcRedist = Join-Path $root 'installer\postgres\VC_redist.x64.exe'
  if (-not (Test-Path $pgZip)) { throw "Bundled PostgreSQL payload not found: $pgZip" }
  if (-not (Test-Path $vcRedist)) { throw "Bundled VC++ runtime not found: $vcRedist" }
  foreach ($script in @('installer\windows\Install-AttendanceSystem.ps1','installer\windows\Prepare-AttendanceSystem.ps1','installer\windows\Uninstall-AttendanceSystem.ps1')) {
    if (-not (Test-Path $script)) { throw "Installer helper script is missing: $script" }
  }
  Remove-Item 'release\customer\AttendanceSystem-Setup-x64.exe' -Force -ErrorAction SilentlyContinue

  Write-Host 'Publishing API, Worker and Setup (self-contained win-x64)...'
  Remove-Item -Path 'publish' -Recurse -Force -ErrorAction SilentlyContinue
  dotnet publish src/AttendanceSystem.Api/AttendanceSystem.Api.csproj -c Release -r win-x64 --self-contained true -p:DebugType=None -p:DebugSymbols=false -o publish/api
  if ($LASTEXITCODE -ne 0) { throw "API publish failed with exit code $LASTEXITCODE" }
  dotnet publish src/AttendanceSystem.Worker/AttendanceSystem.Worker.csproj -c Release -r win-x64 --self-contained true -p:DebugType=None -p:DebugSymbols=false -o publish/worker
  if ($LASTEXITCODE -ne 0) { throw "Worker publish failed with exit code $LASTEXITCODE" }
  dotnet publish tools/AttendanceSystem.Setup/AttendanceSystem.Setup.csproj -c Release -r win-x64 --self-contained true -p:DebugType=None -p:DebugSymbols=false -p:DefineConstants=CUSTOMER_BUILD -o publish/setup
  if ($LASTEXITCODE -ne 0) { throw "Setup publish failed with exit code $LASTEXITCODE" }

  Write-Host 'Publishing frontend and copying it into the API web root...'
  Push-Location frontend
  try {
    npm ci
    if ($LASTEXITCODE -ne 0) { throw "npm ci failed with exit code $LASTEXITCODE" }
    npm run build
    if ($LASTEXITCODE -ne 0) { throw "Frontend build failed with exit code $LASTEXITCODE" }
  } finally { Pop-Location }
  New-Item -ItemType Directory -Force -Path 'publish\api\wwwroot' | Out-Null
  Copy-Item -Path 'frontend\dist\*' -Destination 'publish\api\wwwroot' -Recurse -Force
  if (-not (Test-Path 'publish\api\wwwroot\index.html')) { throw 'Frontend index.html was not copied into publish\api\wwwroot.' }

  # The software owner creates this file interactively (only a BCrypt hash, never plaintext):
  #   AttendanceSystem.Setup.exe owner-credential set
  Write-Host 'Validating the owner activation credential hash...'
  $ownerHashPath = if ($env:OWNER_CREDENTIAL_HASH_PATH) { $env:OWNER_CREDENTIAL_HASH_PATH } else { Join-Path $root 'owner-credential.hash' }
  if (-not (Test-Path $ownerHashPath)) {
    throw "Owner activation credential hash not found. The software owner must create it with 'AttendanceSystem.Setup.exe owner-credential set', then set OWNER_CREDENTIAL_HASH_PATH to that file. Plaintext credentials are never accepted."
  }
  $ownerHash = (Get-Content $ownerHashPath -Raw).Trim()
  if ($ownerHash -notmatch '^\$2[aby]\$[0-9]{2}\$[./A-Za-z0-9]{53}$') {
    throw 'Refusing to package: the owner credential file is not a BCrypt hash. Never place the plaintext credential in the build.'
  }
  New-Item -ItemType Directory -Force -Path 'publish\secrets' | Out-Null
  Set-Content -Path 'publish\secrets\owner-credential.hash' -Value $ownerHash -Encoding ASCII -NoNewline
  # Restrict the staged hash to SYSTEM and Administrators until Inno Setup installs it under ProgramData.
  $sids = @('S-1-5-18', 'S-1-5-32-544') | ForEach-Object { New-Object System.Security.Principal.SecurityIdentifier($_) }
  $security = New-Object System.Security.AccessControl.FileSecurity
  $security.SetAccessRuleProtection($true, $false)
  foreach ($sid in $sids) {
    $security.AddAccessRule((New-Object System.Security.AccessControl.FileSystemAccessRule($sid, 'FullControl', 'Allow')))
  }
  Set-Acl -Path 'publish\secrets\owner-credential.hash' -AclObject $security

  Write-Host 'Writing customer licensing configuration (no plaintext secrets; runtime secrets are generated at install)...'
  $publicKeyPath = if ($env:VENDOR_PUBLIC_KEY_PATH) { $env:VENDOR_PUBLIC_KEY_PATH } else { Join-Path $root 'vendor\public.pem' }
  $publicKey = ''
  if (Test-Path $publicKeyPath) {
    $publicKey = (Get-Content $publicKeyPath -Raw).Trim()
    if ($publicKey -match 'PRIVATE KEY') { throw 'Refusing to package: the configured license key contains PRIVATE KEY material. Only the public key may be shipped.' }
  } else {
    Write-Warning 'No legacy vendor public key found; signed .lic import will be unavailable on this build. Owner-controlled activation is unaffected.'
  }
  $customerConfig = @{
    ConnectionStrings = @{ Default = '' }
    Jwt = @{ Issuer = 'AttendanceSystem'; Audience = 'AttendanceSystem.UI'; Key = ''; ExpiryMinutes = 480 }
    Security = @{ DeviceCredentialKeyPath = '' }
    License = @{
      PublicKeyPem = $publicKey
      ProductName = 'Attendance System'
      WarningDays = 15
      GraceDays = 7
      OwnerCredentialHashPath = ''
      AllowRemoteSignup = $false
    }
    Vendor = @{
      ProviderName = if ($env:VENDOR_PROVIDER_NAME) { $env:VENDOR_PROVIDER_NAME } else { 'Attendance System' }
      SupportEmail = if ($env:VENDOR_SUPPORT_EMAIL) { $env:VENDOR_SUPPORT_EMAIL } else { '' }
      SupportPhone = if ($env:VENDOR_SUPPORT_PHONE) { $env:VENDOR_SUPPORT_PHONE } else { '' }
      WhatsApp = if ($env:VENDOR_WHATSAPP) { $env:VENDOR_WHATSAPP } else { '' }
      Website = if ($env:VENDOR_WEBSITE) { $env:VENDOR_WEBSITE } else { '' }
      RenewalInstructions = if ($env:VENDOR_RENEWAL_INSTRUCTIONS) { $env:VENDOR_RENEWAL_INSTRUCTIONS } else { 'Contact your software provider for the confidential owner activation credential used at activation and renewal.' }
    }
  }
  $customerConfig | ConvertTo-Json -Depth 8 | Set-Content 'publish\api\appsettings.Production.json' -Encoding UTF8

  Write-Host 'Checking customer publication excludes vendor tooling, private keys and plaintext activation material...'
  $forbidden = Get-ChildItem -Path publish -Recurse -File -ErrorAction SilentlyContinue | Where-Object {
    $_.FullName -match 'VendorTool|vendor-private' -or $_.Name -match 'private.*\.pem$' -or $_.Name -match '\.lic$' -or $_.Name -eq 'attendance.lic'
  }
  if ($forbidden) { throw "Refusing to build: customer publish contains vendor or private material: $($forbidden.FullName -join ', ')" }
  if (Test-Path 'publish/vendor') { throw 'Refusing to build: vendor tooling must never be published into the customer installer.' }
  if (Test-Path 'publish/api/wwwroot/owner-credential.hash') { throw 'Refusing to build: the activation hash must never be inside the web root.' }
  if (Test-Path 'publish/api/secrets') { throw 'Refusing to build: activation material must not be published into the API folder.' }

  Write-Host 'Compiling installer...'
  $iscc = 'C:\Program Files (x86)\Inno Setup 6\ISCC.exe'
  if (Get-Command iscc -ErrorAction SilentlyContinue) { $iscc = 'iscc' }
  & $iscc 'installer\AttendanceSystem.iss'
  if ($LASTEXITCODE -ne 0) { throw "Inno Setup failed with exit code $LASTEXITCODE" }

  $artifact = Join-Path $root 'release\customer\AttendanceSystem-Setup-x64.exe'
  if (-not (Test-Path $artifact)) { throw 'Installer artifact was not produced.' }
  $version = [System.Diagnostics.FileVersionInfo]::GetVersionInfo($artifact).FileVersion
  if (([string]$version).Trim() -ne '1.1.0.0') { throw "Installer version is '$version'; expected 1.1.0.0. Refusing to release an unidentifiable build." }
  Get-FileHash $artifact -Algorithm SHA256 | ForEach-Object { "$($_.Hash)  $($_.Path)" } | Set-Content 'release\customer\SHA256SUMS.txt'
  Write-Host "Installer: $artifact"
  Write-Host ("Installer size: " + (Get-Item $artifact).Length + " bytes")
} finally { Pop-Location }
