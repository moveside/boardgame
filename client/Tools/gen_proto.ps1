# proto/*.proto 로 C# 코드를 생성해 Assets/Scripts/Protocol/Generated/ 에 둔다.
# 실행: powershell -ExecutionPolicy Bypass -File client\Tools\gen_proto.ps1  (어느 폴더에서 실행해도 된다)
# 필요: protoc 21.12 (PATH). Google.Protobuf 3.21.12 런타임, 서버 libprotobuf 3.21 과 버전을 맞춘다.

$ErrorActionPreference = 'Stop'

$expectedVersion = 'libprotoc 3.21.12'
$clientDir = Split-Path -Parent $PSScriptRoot
$protoDir = Join-Path (Split-Path -Parent $clientDir) 'proto'
$outDir = Join-Path $clientDir 'Assets\Scripts\Protocol\Generated'

if (-not (Get-Command protoc -ErrorAction SilentlyContinue)) {
    throw "protoc 를 찾을 수 없습니다. protoc 21.12 를 설치하고 PATH 에 추가하세요."
}
$version = (& protoc --version | Out-String).Trim()
if ($version -ne $expectedVersion) {
    throw "protoc 버전이 다릅니다: '$version' (필요: '$expectedVersion')"
}

$protoFiles = @(Get-ChildItem -Path $protoDir -Filter '*.proto' -File | Sort-Object Name)
if ($protoFiles.Count -eq 0) {
    throw "$protoDir 에 .proto 파일이 없습니다."
}

# 임시 폴더에 생성한 뒤 내용이 바뀐 파일만 옮긴다 (바뀌지 않은 파일은 Unity가 다시 import하지 않게).
$tempDir = Join-Path ([IO.Path]::GetTempPath()) ('gen_proto_' + [guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $tempDir | Out-Null
try {
    & protoc "--proto_path=$protoDir" "--csharp_out=$tempDir" @($protoFiles.FullName)
    if ($LASTEXITCODE -ne 0) {
        throw "protoc 실행 실패 (exit $LASTEXITCODE)"
    }

    New-Item -ItemType Directory -Path $outDir -Force | Out-Null
    $generated = @(Get-ChildItem -Path $tempDir -Filter '*.cs' -File)

    foreach ($file in $generated) {
        $dest = Join-Path $outDir $file.Name
        if ((Test-Path $dest) -and ((Get-FileHash $dest).Hash -eq (Get-FileHash $file.FullName).Hash)) {
            continue
        }
        Copy-Item -Path $file.FullName -Destination $dest -Force
        Write-Host "갱신: $($file.Name)"
    }

    # 없어진 .proto 의 생성물은 .meta 와 함께 지운다.
    $existing = @(Get-ChildItem -Path $outDir -Filter '*.cs' -File | Where-Object Extension -eq '.cs')
    foreach ($old in $existing) {
        if ($generated.Name -notcontains $old.Name) {
            Remove-Item -Path $old.FullName
            $meta = "$($old.FullName).meta"
            if (Test-Path $meta) {
                Remove-Item -Path $meta
            }
            Write-Host "삭제: $($old.Name)"
        }
    }
}
finally {
    Remove-Item -Path $tempDir -Recurse -Force -ErrorAction SilentlyContinue
}

Write-Host "완료: .proto $($protoFiles.Count)개 -> $outDir"
