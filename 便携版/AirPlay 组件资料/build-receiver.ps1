#Requires -Version 7.0
# Build the independent GPL-3.0 receiver in an MSYS2 UCRT64 toolchain.
param([Parameter(Mandatory)][string]$Cache)
$ErrorActionPreference='Stop'
$Cache=[IO.Path]::GetFullPath($Cache)
$archive=Join-Path $Cache 'UxPlay-1.73.7-source.tar.gz'
if((Get-FileHash -LiteralPath $archive).Hash -ne '65FEB8732DE666A7161A9E562AA603A7F5FE0EBB890C2A30C5E1A9C85C76309F'){throw 'Unexpected UxPlay source'}
$header=Join-Path $Cache 'dns_sd.h'
if(!(Test-Path -LiteralPath $header)){
    Invoke-WebRequest 'https://raw.githubusercontent.com/apple-oss-distributions/mDNSResponder/mDNSResponder-2881.120.11/mDNSShared/dns_sd.h' -OutFile $header
}
if((Get-FileHash -LiteralPath $header).Hash -ne '5D0CA50F207F6EB02E09D743F9B65D2ADE65E8F81862DCD3703845B4FE87A9C1'){throw 'Unexpected dns_sd.h'}
$work=Join-Path $Cache ('receiver-'+[Guid]::NewGuid().ToString('N'))
$null=New-Item -ItemType Directory -Path $work
tar.exe -xf $archive -C $work
if($LASTEXITCODE){throw 'Cannot extract UxPlay'}
$src=Join-Path $work 'UxPlay-1.73.7'
# Do not let git treat a cache under .build as part of the parent repository.
$ceiling=$env:GIT_CEILING_DIRECTORIES
try{
    $env:GIT_CEILING_DIRECTORIES=$work
    git -C $src apply "$PSScriptRoot/uxplay-pin.patch"
    if($LASTEXITCODE -or !(Select-String -LiteralPath "$src/lib/raop_handlers.h" -SimpleMatch 'proof[SRP_PROOF_SIZE]')){throw 'Cannot apply PIN patch'}
    git -C $src apply "$PSScriptRoot/uxplay-frame.patch"
    if($LASTEXITCODE){throw 'Cannot apply video size patch'}
}finally{$env:GIT_CEILING_DIRECTORIES=$ceiling}
Copy-Item -LiteralPath $header -Destination $src
$ucrt=Split-Path (Split-Path (Get-Command gcc.exe).Source)
$includes=@('-I.', '-Ilib/llhttp','-Ilib/playfair',"-I$ucrt/include/gstreamer-1.0","-I$ucrt/include/glib-2.0","-I$ucrt/lib/glib-2.0/include")
Push-Location $src
try{
    $files=Get-ChildItem lib,lib/llhttp,lib/playfair,renderers -Filter '*.c' -File |
        Sort-Object FullName | ForEach-Object { [IO.Path]::GetRelativePath($src,$_.FullName) }
    gcc.exe -O2 -DNDEBUG -DSTANDALONE -D__STDC_CONSTANT_MACROS -D__STDC_LIMIT_MACROS -DTARGET_POSIX -DPIC -D_REENTRANT -D_LARGEFILE64_SOURCE -D_FILE_OFFSET_BITS=64 -DNOHOLD -DPLIST_210 -DPLIST_230 @includes -c @files
    if($LASTEXITCODE){throw 'UxPlay C build failed'}
    $objects=Get-ChildItem -File -Filter '*.o' | Sort-Object Name
    g++.exe -O2 -DNDEBUG @includes -o "$Cache/uxplay.exe" uxplay.cpp $objects.Name '-Wl,--no-insert-timestamp' '-lgstapp-1.0' '-lgstvideo-1.0' '-lgstbase-1.0' '-lgstreamer-1.0' '-lgobject-2.0' '-lglib-2.0' '-lplist-2.0' -lcrypto -lpthread -lwsock32 -liphlpapi -lws2_32
    if($LASTEXITCODE){throw 'UxPlay link failed'}
}finally{Pop-Location}
