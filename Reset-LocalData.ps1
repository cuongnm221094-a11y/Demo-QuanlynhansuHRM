[CmdletBinding()]
param(
    [switch]$Force
)

$ErrorActionPreference = 'Stop'
$dataDir = Join-Path ([Environment]::GetFolderPath('LocalApplicationData')) 'BaoLaiHR'

if (!(Test-Path -LiteralPath $dataDir)) {
    Write-Host "Khong co du lieu cuc bo tai: $dataDir"
    Write-Host 'Phan mem da o trang thai moi tinh.'
    exit 0
}

$running = Get-Process -Name 'BaoLai.HR', 'BaoLai.Server' -ErrorAction SilentlyContinue
if ($running) {
    throw 'Hay dong cua so Bao Lai HR truoc khi lam sach du lieu.'
}

if (!$Force) {
    Write-Host "Thao tac nay se xoa toan bo cau hinh dang nhap, phien Google va kho du lieu ngoai tuyen tai:" -ForegroundColor Yellow
    Write-Host "  $dataDir"
    Write-Host "(Du lieu tren Google Sheets/Drive cua ban KHONG bi anh huong.)"
    $answer = Read-Host 'Nhap YES de xac nhan lam sach'
    if ($answer -ne 'YES') {
        Write-Host 'Da huy thao tac.'
        exit 0
    }
}

Remove-Item -LiteralPath $dataDir -Recurse -Force
Write-Host "Da lam sach toan bo du lieu tai $dataDir."
Write-Host 'Mo BaoLai.HR.exe de thiet lap lai nhu moi.'
