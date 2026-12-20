#Requires -Version 7.0
param([string]$Cache=(Join-Path $PSScriptRoot '.build'),[switch]$Test,[switch]$Package)
$ErrorActionPreference='Stop'
if($Test -and $Package){throw 'Build tests separately'}
$Cache=[IO.Path]::GetFullPath($Cache)
Set-Location -LiteralPath $PSScriptRoot
$null=New-Item -ItemType Directory -Path $Cache -Force
$fx="$env:windir\Microsoft.NET\Framework64\v4.0.30319"
if((Get-Content Main.cs -Raw) -notmatch 'AssemblyInformationalVersion\("([0-9]+\.[0-9]+\.[0-9]+(?:-beta\.[0-9]+)?)"\)'){throw "Version not found"}
$version=$Matches[1]
$product="随手投屏 Air v$version"
$exe=Join-Path $Cache "$product.exe"
$opt=@('/nologo','/platform:x64','/optimize+','/codepage:65001',"/r:$fx\WPF\WindowsBase.dll","/r:$fx\WPF\PresentationCore.dll","/r:$fx\WPF\PresentationFramework.dll","/r:$fx\System.Xaml.dll","/r:$fx\System.IO.Compression.dll","/r:$fx\System.IO.Compression.FileSystem.dll",'/resource:Main.xaml,air.xaml','/r:System.Windows.Forms.dll','/r:System.Drawing.dll')
$dns=Join-Path $Cache 'air-dnssd.dll'
& gcc -m64 -shared -Wall -Wextra -Werror -O2 '-Wl,--no-insert-timestamp' -o $dns air-dnssd.c -lws2_32
if($LASTEXITCODE){throw 'Windows DNS-SD adapter compilation failed'}
$airZip=Join-Path $Cache 'uxplay-windows.zip'
$airBase='https://github.com/mbologna/uxplay-windows/releases/download/v1.0.3%2Bup1.73.7'
if(!(Test-Path -LiteralPath $airZip)){Invoke-WebRequest "$airBase/uxplay-windows.zip" -OutFile $airZip}
if((Get-FileHash -LiteralPath $airZip).Hash -ne '4AD8D1D772687FCD0CBF0C5EBD0EE04FE7D9F09666545B185750413C440E3E55'){throw 'AirPlay runtime checksum mismatch'}
$md="$env:windir\System32\WinMetadata"
$opt+=@("/resource:$dns,air-dnssd.dll","/r:$fx\System.Runtime.dll","/r:$fx\System.Runtime.InteropServices.WindowsRuntime.dll","/r:$md\Windows.Foundation.winmd","/r:$md\Windows.Devices.winmd")
if(!$Test){$opt+="/resource:$airZip,air.zip"}
$opt+=@('/win32icon:Air.ico','/win32manifest:Air.manifest')
if($Test){$opt+=@('/define:TEST','/target:exe',"/out:$Cache\Check.exe","Tests.cs")}else{$opt+=@('/target:winexe',"/out:$exe")}
$opt+=@('BluetoothCheck.cs','AirReceiver.cs','AirPage.cs','Main.cs','Tray.cs')
& "$fx\csc.exe" @opt
if($LASTEXITCODE -ne 0){throw 'Compilation failed'}

if($Package){
 # Use a fresh folder and a fixed file list to avoid including stale binaries or personal data.
 $stage=Join-Path $Cache ("package-"+[Guid]::NewGuid().ToString('N'))
 $portable=Join-Path $stage '便携版'
 $null=New-Item -ItemType Directory -Path $portable -Force
 $hash=(Get-FileHash -LiteralPath $exe).Hash
 Copy-Item -LiteralPath $exe -Destination $portable
 Copy-Item -LiteralPath '.\iPhone 测试指南.txt' -Destination $portable
 $sources=Join-Path $portable 'AirPlay 组件资料'
 $null=New-Item -ItemType Directory -Path $sources
 $archives=@(
    @('UxPlay-1.73.7-source.tar.gz',"$airBase/UxPlay-1.73.7-source.tar.gz",'65FEB8732DE666A7161A9E562AA603A7F5FE0EBB890C2A30C5E1A9C85C76309F'),
    @('uxplay-windows-scripts.tgz','https://codeload.github.com/mbologna/uxplay-windows/tar.gz/refs/tags/v1.0.3%2Bup1.73.7','CF0A2602E531C76AF5D8E401C895E5D0D78AD561981D743E9928D75EACFE5F65')
 )
 foreach($src in $archives){
    $file=Join-Path $Cache $src[0]
    if(!(Test-Path -LiteralPath $file)){Invoke-WebRequest -Uri $src[1] -OutFile $file}
    if((Get-FileHash -LiteralPath $file).Hash -ne $src[2]){throw "Source checksum mismatch: $file"}
    Copy-Item -LiteralPath $file -Destination $sources
 }
 Copy-Item -LiteralPath '.\air-dnssd.c','.\LICENSE','.\AirPlay.md' -Destination $sources
 tar.exe -xf $airZip -C $sources LICENSE-UxPlay.txt README-UxPlay.md VERSIONS.txt
 if($LASTEXITCODE){throw 'Missing receiver license files'}
 Copy-Item -LiteralPath '.\第三方声明.txt' -Destination $portable
 [IO.File]::WriteAllText((Join-Path $portable 'SHA256.txt'),"$hash  $product.exe"+[Environment]::NewLine)
 $bundle=Join-Path $Cache "$product.zip"
 Compress-Archive -LiteralPath $portable -DestinationPath $bundle -Force
 Write-Output $bundle
}
