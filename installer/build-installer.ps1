# Builds the offline Windows x64 installer. Run on a Windows 11/x64 build machine as Administrator.
# Produces release\customer\AAA Safety & Security Setup.exe plus SHA256SUMS.txt.
# Required offline payloads:
#   installer\postgres\postgresql-16.16-1-windows-x64-minimal.zip
#   installer\postgres\VC_redist.x64.exe
# Required owner verifier:
#   OWNER_CREDENTIAL_HASH_PATH points to the BCrypt hash created by the software owner.
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent (Split-Path -Parent $MyInvocation.MyCommand.Path)
Push-Location $root
try {
  $packageMetadata = Get-Content 'frontend\package.json' -Raw | ConvertFrom-Json
  $script:InstallerVersion = [string]$packageMetadata.version
  if ([string]::IsNullOrWhiteSpace($script:InstallerVersion) -or $script:InstallerVersion -notmatch '^\d+\.\d+\.\d+$') {
    throw "frontend\package.json has an invalid application version: '$script:InstallerVersion'."
  }
  if (-not (Get-Command iscc -ErrorAction SilentlyContinue) -and -not (Test-Path 'C:\Program Files (x86)\Inno Setup 6\ISCC.exe')) {
    throw 'Inno Setup 6 is required (https://jrsoftware.org/isdl.php). Install it on the build machine only.'
  }
  $pgZip = Join-Path $root 'installer\postgres\postgresql-16.16-1-windows-x64-minimal.zip'
  $vcRedist = Join-Path $root 'installer\postgres\VC_redist.x64.exe'
  if (-not (Test-Path $pgZip)) { throw "Bundled PostgreSQL payload not found: $pgZip" }
  if (-not (Test-Path $vcRedist)) { throw "Bundled VC++ runtime not found: $vcRedist" }
  if ((Get-FileHash -LiteralPath $pgZip -Algorithm SHA256).Hash.ToLowerInvariant() -ne 'd0d2a5f8eb5f001936cdb70a961da03664c53576656bb4b40ef831765bd900a7') { throw 'PostgreSQL payload hash mismatch.' }
  if ((Get-FileHash -LiteralPath $vcRedist -Algorithm SHA256).Hash.ToLowerInvariant() -ne 'cc0ff0eb1dc3f5188ae6300faef32bf5beeba4bdd6e8e445a9184072096b713b') { throw 'VC++ payload hash mismatch.' }
  foreach ($script in @('installer\windows\Install-AttendanceSystem.ps1','installer\windows\InstallerIntegrity.ps1','installer\windows\InstallerServices.ps1','installer\windows\Prepare-AttendanceSystem.ps1','installer\windows\Uninstall-AttendanceSystem.ps1','installer\windows\Launch-AttendanceSystem.ps1')) {
    if (-not (Test-Path $script)) { throw "Installer helper script is missing: $script" }
  }
  $iconPath = 'installer\branding\aaa-logo.ico'
  $wizardImagePath = 'installer\branding\aaa-logo-256.png'
  foreach ($brandingFile in @($iconPath, $wizardImagePath)) {
    if (-not (Test-Path $brandingFile)) { throw "Installer branding asset is missing: $brandingFile" }
  }
  $iconBytes = [System.IO.File]::ReadAllBytes((Resolve-Path $iconPath).Path)
  if ($iconBytes.Length -lt 6 -or [BitConverter]::ToUInt16($iconBytes, 2) -ne 1) { throw 'Installer icon is not a Windows ICO file.' }
  $iconCount = [int][BitConverter]::ToUInt16($iconBytes, 4)
  $iconSizes = @()
  for ($i = 0; $i -lt $iconCount; $i++) {
    $offset = 6 + ($i * 16)
    if ($offset + 16 -gt $iconBytes.Length) { throw 'Installer icon directory is truncated.' }
    $width = [int]$iconBytes[$offset]
    if ($width -eq 0) { $width = 256 }
    $iconSizes += $width
  }
  foreach ($requiredSize in @(16, 24, 32, 48, 64, 128, 256)) {
    if ($iconSizes -notcontains $requiredSize) { throw "Installer icon is missing the required $requiredSize x $requiredSize resolution." }
  }
  Add-Type -AssemblyName System.IO.Compression.FileSystem
  $pgArchive = [System.IO.Compression.ZipFile]::OpenRead($pgZip)
  try {
    foreach ($entryName in @('pgsql/bin/initdb.exe','pgsql/bin/pg_ctl.exe','pgsql/bin/pg_dump.exe','pgsql/bin/pg_restore.exe','pgsql/share/timezone/UTC')) {
      if ($null -eq $pgArchive.GetEntry($entryName)) { throw "PostgreSQL payload is missing required entry: $entryName" }
    }
  } finally { $pgArchive.Dispose() }
  Remove-Item 'release\customer\AAA Safety & Security Setup.exe' -Force -ErrorAction SilentlyContinue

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
  foreach ($requiredFile in @('publish/api/AttendanceSystem.Api.exe','publish/worker/AttendanceSystem.Worker.exe','publish/setup/AttendanceSystem.Setup.exe','publish/api/wwwroot/index.html','publish/api/appsettings.Production.json')) {
    if (-not (Test-Path $requiredFile)) { throw "Required published file is missing: $requiredFile" }
  }
  $skiaNative = @(Get-ChildItem -Path 'publish' -Recurse -File -Filter 'libSkiaSharp.dll' -ErrorAction SilentlyContinue)
  if ($skiaNative.Count -eq 0) { throw 'Refusing to build: the SkiaSharp Windows native library (libSkiaSharp.dll) is missing from the publish output.' }
  $nonWindowsSkia = @(Get-ChildItem -Path 'publish' -Recurse -File -Include 'libSkiaSharp.so','libSkiaSharp.dylib' -ErrorAction SilentlyContinue)
  if ($nonWindowsSkia.Count -gt 0) { throw "Refusing to build: non-Windows SkiaSharp native libraries were published: $($nonWindowsSkia.FullName -join ', ')" }
  $devSettings = @(Get-ChildItem -Path 'publish' -Recurse -File -Filter 'appsettings.Development.json' -ErrorAction SilentlyContinue)
  if ($devSettings.Count -gt 0) { throw "Refusing to build: development configuration was published: $($devSettings.FullName -join ', ')" }
  $mutableFolders = @(Get-ChildItem -Path 'publish' -Recurse -Directory -ErrorAction SilentlyContinue | Where-Object { $_.Name -in @('employee_photos','attendance_snapshots','backups','logs') })
  if ($mutableFolders.Count -gt 0) { throw "Refusing to build: mutable data directories were published under Program Files: $($mutableFolders.FullName -join ', ')" }

  & ./installer/windows/Collect-DependencyNotices.ps1 -PublishRoot 'publish' -FrontendRoot 'frontend' -Destination 'publish/dependency-notices'
  Write-Host 'Compiling installer...'
  $iscc = 'C:\Program Files (x86)\Inno Setup 6\ISCC.exe'
  if (Get-Command iscc -ErrorAction SilentlyContinue) { $iscc = (Get-Command iscc).Source }
  $innoVersion = [string](Get-Item -LiteralPath $iscc).VersionInfo.FileVersion
  $vcVersion = [string](Get-Item -LiteralPath $vcRedist).VersionInfo.FileVersion
  if ([string]::IsNullOrWhiteSpace($innoVersion) -or [string]::IsNullOrWhiteSpace($vcVersion)) { throw 'Dependency file version metadata unavailable.' }
  & $iscc ("/DAppVersion=" + $script:InstallerVersion) 'installer\AttendanceSystem.iss'
  if ($LASTEXITCODE -ne 0) { throw "Inno Setup failed with exit code $LASTEXITCODE" }

  $artifact = Join-Path $root 'release\customer\AAA Safety & Security Setup.exe'
  if (-not (Test-Path $artifact)) { throw 'Installer artifact was not produced.' }
  $version = [System.Diagnostics.FileVersionInfo]::GetVersionInfo($artifact).FileVersion
  $expectedFileVersion = $script:InstallerVersion + '.0'
  if (([string]$version).Trim() -ne $expectedFileVersion) { throw "Installer version is '$version'; expected $expectedFileVersion. Refusing to release an unidentifiable build." }
  $artifactHash = (Get-FileHash $artifact -Algorithm SHA256).Hash.ToLowerInvariant()
  $artifactLength = (Get-Item $artifact).Length
  $pgHash = (Get-FileHash $pgZip -Algorithm SHA256).Hash.ToLowerInvariant()
  $vcHash = (Get-FileHash $vcRedist -Algorithm SHA256).Hash.ToLowerInvariant()
  $sourceCommit = try { (git rev-parse HEAD).Trim() } catch { '' }
  $sourceBranch = try { (git branch --show-current).Trim() } catch { '' }
  $dotnetVersion = try { (dotnet --version).Trim() } catch { '' }
  $nodeVersion = try { (node --version).Trim() } catch { '' }
  $runtimeConfig = Get-Content 'publish\api\AttendanceSystem.Api.runtimeconfig.json' -Raw | ConvertFrom-Json
  $bundledRuntimeVersion = [string]$runtimeConfig.runtimeOptions.includedFrameworks[0].version
  $apiVersion = [string](Get-Item 'publish\api\AttendanceSystem.Api.exe').VersionInfo.FileVersion
  $workerVersion = [string](Get-Item 'publish\worker\AttendanceSystem.Worker.exe').VersionInfo.FileVersion
  $setupVersion = [string](Get-Item 'publish\setup\AttendanceSystem.Setup.exe').VersionInfo.FileVersion
  $manifest = [ordered]@{
    schemaVersion = 1
    product = 'AAA Attendance Management System'
    installerVersion = $script:InstallerVersion
    builtAtUtc = (Get-Date).ToUniversalTime().ToString('o')
    source = [ordered]@{ branch = $sourceBranch; commit = $sourceCommit; workingTreeDirty = [bool](git status --porcelain) }
    target = 'win-x64'
    installerTechnology = 'Inno Setup 6'
    innoCompilerVersion = $innoVersion
    workflow = [ordered]@{ runId = $env:GITHUB_RUN_ID; runAttempt = $env:GITHUB_RUN_ATTEMPT }
    codeSigning = 'not configured; artifact is unsigned unless the owner signs it and recomputes SHA256SUMS.txt'
    runtime = [ordered]@{ dotnet = 'net8.0 self-contained win-x64'; bundledRuntimeVersion = $bundledRuntimeVersion; dotnetSdk = $dotnetVersion; node = $nodeVersion; nodeRuntimeRequired = $false }
    components = [ordered]@{
      api = [ordered]@{ version = $apiVersion; installerBundle = $script:InstallerVersion; path = 'Api' }
      worker = [ordered]@{ version = $workerVersion; installerBundle = $script:InstallerVersion; path = 'Worker' }
      setup = [ordered]@{ version = $setupVersion; installerBundle = $script:InstallerVersion; path = 'Setup'; customerBuild = $true }
      frontend = [ordered]@{ path = 'Api/wwwroot'; server = 'same-origin static files' }
    }
    bundledDependencies = [ordered]@{
      postgresql = [ordered]@{ version = '16.16'; file = 'installer/postgres/postgresql-16.16-1-windows-x64-minimal.zip'; sha256 = $pgHash; contains = @('pgsql/bin','pgsql/lib','pgsql/share'); backupTools = @('pg_dump.exe','pg_restore.exe') }
      vcRuntime = [ordered]@{ version = $vcVersion; file = 'installer/postgres/VC_redist.x64.exe'; sha256 = $vcHash }
      skiaSharp = [ordered]@{ version = '2.88.8'; nativeAssets = @('SkiaSharp.NativeAssets.Win32'); nativeLibrary = 'libSkiaSharp.dll' }
    }
    network = [ordered]@{ defaultBind = '127.0.0.1'; lanExposure = 'explicit installer task only'; databaseBind = '127.0.0.1' }
    installer = [ordered]@{ path = 'release/customer/AAA Safety & Security Setup.exe'; bytes = $artifactLength; sha256 = $artifactHash; version = ($script:InstallerVersion + '.0') }
    customerPackage = 'generated by windows-installer workflow after acceptance'
    offline = $true
    notices = 'THIRD-PARTY-NOTICES.md'
  }
  $manifestPath = 'release\customer\build-manifest.json'
  $manifest | ConvertTo-Json -Depth 10 | Set-Content $manifestPath -Encoding UTF8
  $manifestHash = (Get-FileHash $manifestPath -Algorithm SHA256).Hash.ToLowerInvariant()
  @(
    ($artifactHash + '  AAA Safety & Security Setup.exe'),
    ($manifestHash + '  build-manifest.json')
  ) | Set-Content 'release\customer\SHA256SUMS.txt' -Encoding ASCII
  Write-Host "Installer: $artifact"
  Write-Host ("Installer size: " + (Get-Item $artifact).Length + " bytes")
} finally { Pop-Location }
