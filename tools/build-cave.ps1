# Assembles src\DL2Trainer.Core\Native\cave.asm into cave.bin, which is embedded in the app.
$ErrorActionPreference = 'Stop'
$native = Join-Path $PSScriptRoot '..\src\DL2Trainer.Core\Native'
$vswhere = "${env:ProgramFiles(x86)}\Microsoft Visual Studio\Installer\vswhere.exe"
$vs = & $vswhere -products * -latest -property installationPath
$ml64 = Get-ChildItem "$vs\VC\Tools\MSVC\*\bin\Hostx64\x64\ml64.exe" | Sort-Object FullName | Select-Object -Last 1
if (-not $ml64) { throw 'ml64.exe not found. Install the C++ build tools.' }
$obj = Join-Path ([IO.Path]::GetTempPath()) 'dl2-cave.obj'
& $ml64.FullName /nologo /c "/Fo$obj" (Join-Path $native 'cave.asm')
if ($LASTEXITCODE -ne 0) { throw 'Assembly failed.' }
$b = [IO.File]::ReadAllBytes($obj)
$sections = [BitConverter]::ToUInt16($b, 2)
for ($i = 0; $i -lt $sections; $i++) {
    $h = 20 + 40 * $i
    $name = [Text.Encoding]::ASCII.GetString($b, $h, 8).TrimEnd([char]0)
    $size = [BitConverter]::ToInt32($b, $h + 16)
    if ($name -notlike '_TEXT*' -and $name -notlike '.text*' -or $size -eq 0) { continue }
    $code = New-Object byte[] $size
    [Array]::Copy($b, [BitConverter]::ToInt32($b, $h + 20), $code, 0, $size)
    # The assembler leaves references inside the block for a linker. Fill them in here.
    $table = [BitConverter]::ToInt32($b, 8)
    $relocs = [BitConverter]::ToInt32($b, $h + 24)
    for ($r = 0; $r -lt [BitConverter]::ToUInt16($b, $h + 32); $r++) {
        $e = $relocs + 10 * $r
        $at = [BitConverter]::ToInt32($b, $e)
        $sym = $table + 18 * [BitConverter]::ToInt32($b, $e + 4)
        $type = [BitConverter]::ToUInt16($b, $e + 8)
        if ([BitConverter]::ToInt16($b, $sym + 12) -ne $i + 1 -or $type -lt 4 -or $type -gt 9) {
            throw "Reference at $at points outside the block, so it could not run at any address."
        }
        $value = [BitConverter]::ToInt32($code, $at) + [BitConverter]::ToInt32($b, $sym + 8) - ($at + $type)
        [Array]::Copy([BitConverter]::GetBytes([int]$value), 0, $code, $at, 4)
    }
    [IO.File]::WriteAllBytes((Join-Path $native 'cave.bin'), $code)
    Write-Output "cave.bin: $size bytes"
}
Remove-Item $obj
