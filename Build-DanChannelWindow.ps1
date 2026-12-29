# Build-DanChannelWindow.ps1 - بناء نافذة Dan Channel v1.1 على جهاز شريف
# يجمّع DanChannelWindow.cs بجوار هذا السكريبت بمترجم .NET Framework المدمج في ويندوز.
# لا تنزيل ولا صلاحيات مدير. الناتج: DanChannelWindow.exe بجوار السكريبت.

[CmdletBinding()]
param()

$ErrorActionPreference = 'Stop'
$scriptDir = $PSScriptRoot
if ([string]::IsNullOrWhiteSpace($scriptDir)) { $scriptDir = (Get-Location).Path }
$sourcePath = Join-Path $scriptDir 'DanChannelWindow.cs'
$manifestPath = Join-Path $scriptDir 'app.manifest'
$exePath = Join-Path $scriptDir 'DanChannelWindow.exe'
$newExePath = Join-Path $scriptDir 'DanChannelWindow.new.exe'
$cscPath = 'C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe'

Write-Host 'بناء نافذة Dan Channel v1.1...'
Write-Host ('المصدر: ' + $sourcePath)
Write-Host ('الناتج: ' + $exePath)

if (-not (Test-Path -LiteralPath $sourcePath)) {
    Write-Host ('خطأ: ملف المصدر غير موجود: ' + $sourcePath)
    Write-Host 'ضع DanChannelWindow.cs بجوار هذا السكريبت ثم أعد المحاولة.'
    exit 1
}
if (-not (Test-Path -LiteralPath $manifestPath)) {
    Write-Host ('خطأ: ملف app.manifest غير موجود: ' + $manifestPath)
    Write-Host 'ضع app.manifest بجوار هذا السكريبت ثم أعد المحاولة (يحمل إعداد dpiAware).'
    exit 1
}
if (-not (Test-Path -LiteralPath $cscPath)) {
    Write-Host ('خطأ: مترجم C# غير موجود في المسار المتوقع: ' + $cscPath)
    Write-Host 'هذا المترجم جزء من .NET Framework على ويندوز. تحقق أن .NET Framework 4.x مثبت.'
    exit 1
}

$arguments = @(
    '/nologo'
    '/codepage:65001'
    '/target:winexe'
    ('/win32manifest:' + $manifestPath)
    ('/out:' + $newExePath)
    '/reference:System.Windows.Forms.dll'
    '/reference:System.Drawing.dll'
    '/reference:System.Security.dll'
    '/reference:System.Web.Extensions.dll'
    $sourcePath
)

# التجميع إلى ملف مؤقت أولًا: فشل التجميع لا يمس exe القديم أبدًا،
# ولا يُستبدل إلا بناتج ناجح كامل (حتى لا يبقى exe قديم يُظن جديدًا
# أو ناتج نصف مكتوب مكان العامل).
if (Test-Path -LiteralPath $newExePath) { Remove-Item -LiteralPath $newExePath -Force }
Write-Host 'جارٍ التجميع...'
& $cscPath @arguments
$exitCode = $LASTEXITCODE

if ($exitCode -ne 0) {
    if (Test-Path -LiteralPath $newExePath) { Remove-Item -LiteralPath $newExePath -Force }
    Write-Host ''
    Write-Host ('فشل التجميع. رمز خروج المترجم: ' + $exitCode)
    Write-Host 'رسائل المترجم أعلاه هي السبب. لم يُنتج ملف exe جديد صالح.'
    if (Test-Path -LiteralPath $exePath) {
        $oldItem = Get-Item -LiteralPath $exePath
        Write-Host ('تنبيه: ملف exe القديم لم يُحدَّث وبقي كما هو: ' + $exePath)
        Write-Host ('وقت آخر تعديل للقديم: ' + $oldItem.LastWriteTime.ToString('yyyy-MM-dd HH:mm:ss'))
    } else {
        Write-Host 'لا يوجد ملف exe قديم أصلًا في هذا المجلد.'
    }
    exit $exitCode
}
if (-not (Test-Path -LiteralPath $newExePath)) {
    Write-Host 'فشل التجميع: المترجم انتهى دون خطأ لكن ملف exe الجديد غير موجود.'
    if (Test-Path -LiteralPath $exePath) {
        $oldItem = Get-Item -LiteralPath $exePath
        Write-Host ('تنبيه: ملف exe القديم لم يُحدَّث وبقي كما هو، آخر تعديل: ' + $oldItem.LastWriteTime.ToString('yyyy-MM-dd HH:mm:ss'))
    }
    exit 1
}
try {
    Move-Item -LiteralPath $newExePath -Destination $exePath -Force
} catch {
    Write-Host ('نجح التجميع لكن تعذر استبدال exe القديم (ربما النافذة تعمل الآن): ' + $_.Exception.Message)
    Write-Host ('الملف الجديد جاهز هنا ولم يُمس القديم: ' + $newExePath)
    Write-Host 'أغلق النافذة ثم أعد تشغيل سكريبت البناء.'
    exit 1
}

$exeItem = Get-Item -LiteralPath $exePath
Write-Host ''
Write-Host 'نجح البناء.'
Write-Host ('الملف: ' + $exePath)
Write-Host ('الحجم: ' + $exeItem.Length + ' بايت')
Write-Host 'للتشغيل ضع النافذة بجوار config.json وtoken.dpapi وDanChannel.ps1 ثم شغّلها.'
exit 0
