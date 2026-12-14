# Windows MAUI release. Both the portable archive and the installer use the exact same app files.
param(
    [string]$OutDir = (Join-Path $PSScriptRoot 'dist'),
    [switch]$NoRestore,
    [string]$StageRoot = [IO.Path]::GetTempPath()
)
$ErrorActionPreference = 'Stop'
$OutDir = [IO.Path]::GetFullPath($OutDir)
$StageRoot = [IO.Path]::TrimEndingDirectorySeparator([IO.Path]::GetFullPath($StageRoot))
$stage = Join-Path $StageRoot ('shiju-build-' + [Guid]::NewGuid().ToString('N'))
$main = Join-Path $PSScriptRoot 'Desktop\Shiju.Desktop.csproj'
$setup = Join-Path $PSScriptRoot 'packaging\Installer.csproj'
$bundle = Join-Path $stage 'portable'
$publish = Join-Path $bundle 'app'
$compiler = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
if (-not (Test-Path -LiteralPath $compiler -PathType Leaf)) {throw 'Windows .NET Framework C# compiler is required.'}
$archive = Join-Path $stage 'Shiju-Desktop-win-x64-1.6.2.zip'
$flags = @('-c','Release','-p:DebugSymbols=false','-p:DebugType=None','-p:NuGetAudit=true','-p:NuGetAuditMode=all')
if($NoRestore){$flags += '--no-restore'}
New-Item -ItemType Directory -Path $stage,$OutDir -Force | Out-Null
try {
    dotnet publish $main @flags -f net10.0-windows10.0.19041.0 -p:RuntimeIdentifierOverride=win-x64 -p:WindowsPackageType=None -p:WindowsAppSDKSelfContained=true -p:SelfContained=true -p:PublishReadyToRun=false -p:CheckDesktop=false -o $publish
    if($LASTEXITCODE){throw 'MAUI publish failed.'}
    foreach ($item in @('Shiju.exe','Shiju.dll','coreclr.dll','Microsoft.Maui.dll','e_sqlite3.dll')){
        if(-not (Test-Path -LiteralPath (Join-Path $publish $item) -PathType Leaf)){throw "Missing $item"}
    }
    if([Text.Encoding]::UTF8.GetString([IO.File]::ReadAllBytes((Join-Path $publish 'Shiju.dll'))).Contains('RunDesktopChecks')){
        throw 'Test builds cannot be packaged.'
    }
    Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'LICENSE') -Destination $publish
    Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'Desktop/README.md') -Destination $publish
    $docs = (New-Item -ItemType Directory -Path (Join-Path $publish 'docs') -Force).FullName
    foreach ($name in @('third-party','THIRD-PARTY.md','PRIVACY.zh-CN.md','SYNC.zh-CN.md','SSH.zh-CN.md','sync-preview.png','storage.png','ssh-settings.png')){
        Copy-Item -LiteralPath (Join-Path $PSScriptRoot ('docs/'+$name)) -Destination $docs -Recurse
    }
    $readme = Join-Path $publish 'README.md'
    [IO.File]::WriteAllText($readme,([IO.File]::ReadAllText($readme).Replace('../docs/','docs/').Replace('../LICENSE','LICENSE')))

    # Keep native libraries together with the MAUI host. The root launcher and
    # the optional removal tool use the framework already included in Windows.
    $csc = @('/nologo','/target:winexe','/platform:x64','/optimize+','/codepage:65001',
             '/reference:System.Windows.Forms.dll',"/win32icon:$PSScriptRoot\src\Shiju.ico")
    & $compiler @csc "/out:$bundle\Shiju.exe" "$PSScriptRoot\portable\Launch.cs"
    if($LASTEXITCODE){throw 'Launcher compilation failed.'}
    # Embed only package-owned paths. Never take a deletion list from the user's disk.
    $fileList = Join-Path $stage 'portable-files.txt'
    $names = [IO.Directory]::EnumerateFiles($bundle,'*',[IO.SearchOption]::AllDirectories) |
        ForEach-Object { [IO.Path]::GetRelativePath($bundle,$_).Replace('\','/') } | Sort-Object
    [IO.File]::WriteAllLines($fileList,[string[]]$names,[Text.UTF8Encoding]::new($false))
    & $compiler @csc "/resource:$fileList,Shiju.PortableFiles.txt" "/out:$publish\移除便携版.exe" "$PSScriptRoot\portable\RemovePortable.cs"
    if($LASTEXITCODE){throw 'Portable removal tool compilation failed.'}

    [IO.Compression.ZipFile]::CreateFromDirectory($bundle,$archive,[IO.Compression.CompressionLevel]::Optimal,$false)
    Copy-Item -LiteralPath $archive -Destination $OutDir -Force
    dotnet publish $setup @flags -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true "-p:PayloadPath=$archive" -o (Join-Path $stage 'setup')
    if($LASTEXITCODE){throw 'Installer publish failed.'}
    Copy-Item -LiteralPath (Join-Path $stage 'setup\ShijuSetup.exe') -Destination $OutDir -Force
} finally {
    $resolved = (Resolve-Path -LiteralPath $stage).Path
    if([IO.Path]::GetDirectoryName($resolved) -eq $StageRoot -and [IO.Path]::GetFileName($resolved) -match '^shiju-build-[0-9a-f]{32}$'){
        Remove-Item -LiteralPath $resolved -Recurse -Force
    }
}
