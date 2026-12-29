# DanChannel.ps1 - Dan Channel core v1.1 (console + GUI approval, PowerShell 5.1)
# قناة دان: أوامر مقيدة بقائمة سماح، موافقة صريحة للحساس، سجن مسارات داخل مجلد العمل.
# لا توجد أي وسيلة لتنفيذ أوامر حرة. التوكن لا يُطبع ولا يُسجل أبدًا.

[CmdletBinding()]
param(
    [switch]$Setup,
    [switch]$Once,
    [switch]$Loop,
    [switch]$SelfTestLocal,
    [switch]$ApproveSensitiveForTest
)

$ErrorActionPreference = 'Stop'
$script:Version = '1.1.0'
$script:ScriptDir = $PSScriptRoot
if ([string]::IsNullOrWhiteSpace($script:ScriptDir)) {
    $script:ScriptDir = (Get-Location).Path
}
$script:LogPath = Join-Path $script:ScriptDir 'danchannel.log'
$script:ConfigPath = Join-Path $script:ScriptDir 'config.json'
$script:StatePath = Join-Path $script:ScriptDir 'state.json'
$script:TokenPath = Join-Path $script:ScriptDir 'token.dpapi'
$script:HeartbeatPath = Join-Path $script:ScriptDir 'gui-heartbeat.json'
$script:ApprovalRequestPath = Join-Path $script:ScriptDir 'approval-request.json'
$script:ApprovalResponsePath = Join-Path $script:ScriptDir 'approval-response.json'

$script:NoApprovalActions = @('ping', 'list', 'tree', 'find', 'hash', 'diskfree')
$script:ApprovalActions = @('read-text', 'copy', 'move', 'delete', 'zip')
$script:TextExtensions = @('.txt', '.md', '.json', '.log', '.csv', '.xml', '.ini',
    '.ps1', '.bat', '.cmd', '.html', '.css', '.js', '.py', '.yml', '.yaml')
$script:MaxEntries = 500
$script:MaxReadBytes = 65536
$script:MaxFileBytes = 30720

# تفعيل TLS 1.2 (مطلوب لاتصال GitHub على PS5.1)
try {
    [System.Net.ServicePointManager]::SecurityProtocol = [System.Net.SecurityProtocolType]::Tls12
}
catch {
    Write-Host ("تحذير: تعذر ضبط TLS 1.2: " + $_.Exception.Message)
}

function Get-UtcNowText {
    return (Get-Date).ToUniversalTime().ToString('yyyy-MM-ddTHH:mm:ssZ')
}

function Write-Log {
    param(
        [string]$Level,
        [string]$Message
    )
    $cleanMessage = $Message -replace '[\r\n]+', ' '
    $line = '[' + (Get-UtcNowText) + '] [' + $Level + '] ' + $cleanMessage
    Write-Host $line
    try {
        $utf8NoBom = New-Object System.Text.UTF8Encoding($false)
        [System.IO.File]::AppendAllText($script:LogPath, $line + "`r`n", $utf8NoBom)
    }
    catch {
        Write-Host ('تعذر الكتابة في ملف السجل: ' + $_.Exception.Message)
    }
}

function Write-Utf8File {
    param(
        [string]$Path,
        [string]$Text
    )
    $utf8NoBom = New-Object System.Text.UTF8Encoding($false)
    [System.IO.File]::WriteAllText($Path, $Text, $utf8NoBom)
}

function Read-Utf8File {
    param([string]$Path)
    return [System.IO.File]::ReadAllText($Path, [System.Text.Encoding]::UTF8)
}

# ---------- الإعدادات والحالة ----------

function Assert-WorkDirSafe {
    param([string]$WorkDir)
    if (-not [System.IO.Path]::IsPathRooted($WorkDir)) {
        throw 'مجلد العمل يجب أن يكون مسارًا مطلقًا كاملًا مثل D:\DanChannel'
    }
    $full = ([System.IO.Path]::GetFullPath($WorkDir)).TrimEnd('\', '/')
    if ($full -match '^[A-Za-z]:$' -or $full -match '^\\\\[^\\]+\\[^\\]+$') {
        throw 'مجلد العمل لا يمكن أن يكون جذر قرص أو جذر مشاركة شبكة'
    }
    $scriptFull = ([System.IO.Path]::GetFullPath($script:ScriptDir)).TrimEnd('\', '/')
    if ($scriptFull.Equals($full, [System.StringComparison]::OrdinalIgnoreCase) -or
        $scriptFull.StartsWith($full + '\', [System.StringComparison]::OrdinalIgnoreCase)) {
        throw 'مجلد العمل لا يمكن أن يحتوي مجلد السكريبت نفسه (فيه التوكن وملف الحالة)'
    }
}

function Load-Config {
    if (-not (Test-Path -LiteralPath $script:ConfigPath)) {
        throw 'ملف config.json غير موجود. شغّل الإعداد أولًا بوضع -Setup'
    }
    $config = (Read-Utf8File -Path $script:ConfigPath) | ConvertFrom-Json
    if ([string]::IsNullOrWhiteSpace([string]$config.owner)) { throw 'config.json: owner فارغ' }
    if ([string]::IsNullOrWhiteSpace([string]$config.repo)) { throw 'config.json: repo فارغ' }
    if ([string]::IsNullOrWhiteSpace([string]$config.workdir)) { throw 'config.json: workdir فارغ' }
    if ($null -eq $config.pollSeconds) { $config | Add-Member -NotePropertyName pollSeconds -NotePropertyValue 45 }
    if ($null -eq $config.approvalTimeoutSeconds) { $config | Add-Member -NotePropertyName approvalTimeoutSeconds -NotePropertyValue 120 }
    if ([string]$config.owner -notmatch '^[A-Za-z0-9_.-]+$') { throw 'config.json: owner غير صالح' }
    if ([string]$config.repo -notmatch '^[A-Za-z0-9_.-]+$') { throw 'config.json: repo غير صالح' }
    try { $pollValue = [long]$config.pollSeconds } catch { throw 'config.json: pollSeconds ليس رقمًا' }
    if ($pollValue -lt 15 -or $pollValue -gt 3600) { throw 'config.json: pollSeconds يجب أن يكون بين 15 و3600' }
    try { $approvalValue = [long]$config.approvalTimeoutSeconds } catch { throw 'config.json: approvalTimeoutSeconds ليس رقمًا' }
    if ($approvalValue -lt 5 -or $approvalValue -gt 600) { throw 'config.json: approvalTimeoutSeconds يجب أن يكون بين 5 و600' }
    Assert-WorkDirSafe -WorkDir ([string]$config.workdir)
    return $config
}

function Load-State {
    $state = @{
        v            = 1
        seenIssueIds = (New-Object System.Collections.ArrayList)
        lastPollUtc  = ''
        counters     = @{ processed = [long]0; done = [long]0; rejected = [long]0; failed = [long]0; unsupported = [long]0 }
    }
    if (Test-Path -LiteralPath $script:StatePath) {
        $raw = (Read-Utf8File -Path $script:StatePath) | ConvertFrom-Json
        if ($null -ne $raw.seenIssueIds) {
            foreach ($seenId in @($raw.seenIssueIds)) {
                # تُحفظ المعرفات نصوصًا في JSON حتى لا تضيع دقة الأرقام الكبيرة،
                # وتُتحقق هنا بتحويلها إلى [long].
                $parsedId = [long]$seenId
                [void]$state.seenIssueIds.Add($parsedId.ToString())
            }
        }
        if ($null -ne $raw.lastPollUtc) { $state.lastPollUtc = [string]$raw.lastPollUtc }
        if ($null -ne $raw.counters) {
            foreach ($name in @('processed', 'done', 'rejected', 'failed', 'unsupported')) {
                $value = $raw.counters.PSObject.Properties[$name]
                if ($null -ne $value) { $state.counters[$name] = [long]$value.Value }
            }
        }
    }
    return $state
}

function Save-State {
    param([hashtable]$State)
    $json = ConvertTo-Json -InputObject $State -Depth 6
    $tempPath = $script:StatePath + '.tmp.' + $PID
    Write-Utf8File -Path $tempPath -Text $json
    try {
        # كتابة ذرية: ملف مؤقت في نفس المجلد ثم استبدال فوري
        Move-Item -LiteralPath $tempPath -Destination $script:StatePath -Force
    }
    catch {
        Write-Log -Level 'ERROR' -Message ('فشل استبدال state.json: ' + $_.Exception.Message)
        try {
            if (Test-Path -LiteralPath $tempPath) { Remove-Item -LiteralPath $tempPath -Force }
        }
        catch {
            Write-Log -Level 'ERROR' -Message ('تعذر حذف ملف الحالة المؤقت: ' + $_.Exception.Message)
        }
        throw
    }
}

# ---------- التوكن (DPAPI، لا يُطبع ولا يُسجل) ----------

function Save-Token {
    param([System.Security.SecureString]$SecureToken)
    $encrypted = ConvertFrom-SecureString -SecureString $SecureToken
    Write-Utf8File -Path $script:TokenPath -Text $encrypted
}

function Load-Token {
    if (-not (Test-Path -LiteralPath $script:TokenPath)) {
        throw 'ملف token.dpapi غير موجود. شغّل الإعداد أولًا بوضع -Setup'
    }
    $encrypted = (Read-Utf8File -Path $script:TokenPath).Trim()
    $secure = ConvertTo-SecureString -String $encrypted
    $bstr = [System.Runtime.InteropServices.Marshal]::SecureStringToBSTR($secure)
    try {
        return ([System.Runtime.InteropServices.Marshal]::PtrToStringBSTR($bstr)).Trim()
    }
    finally {
        [System.Runtime.InteropServices.Marshal]::ZeroFreeBSTR($bstr)
        $secure.Dispose()
    }
}

# ---------- سجن المسارات ----------

function Resolve-JailPath {
    param(
        [string]$InputPath,
        [string]$WorkDir,
        [switch]$MustExist
    )
    if ([string]::IsNullOrWhiteSpace($InputPath)) {
        throw 'المسار فارغ'
    }
    if ($InputPath.Contains('*') -or $InputPath.Contains('?')) {
        throw ('المسار يحتوي رموز بحث غير مسموحة: ' + $InputPath)
    }
    foreach ($part in ($InputPath -split '[\\/]')) {
        if ($part.Contains(':') -and $part -notmatch '^[A-Za-z]:$') {
            throw ('مكوّن مسار غير مسموح (نقطتان): ' + $part)
        }
        if ($part.EndsWith('.') -and $part -ne '.' -and $part -ne '..') {
            throw ('مكوّن مسار ينتهي بنقطة غير مسموح: ' + $part)
        }
        if ($part.EndsWith(' ') -and $part.Trim() -ne '') {
            throw ('مكوّن مسار ينتهي بمسافة غير مسموح: ' + $part)
        }
    }

    $workFull = [System.IO.Path]::GetFullPath($WorkDir)
    $workTrim = $workFull.TrimEnd('\', '/')
    if ($workTrim -match '^[A-Za-z]:$') { $workTrim = $workTrim + '\' }
    if ($workTrim.EndsWith('\')) { $workPrefix = $workTrim } else { $workPrefix = $workTrim + '\' }

    if ([System.IO.Path]::IsPathRooted($InputPath)) {
        $candidate = [System.IO.Path]::GetFullPath($InputPath)
    }
    else {
        $candidate = [System.IO.Path]::GetFullPath((Join-Path $workTrim $InputPath))
    }
    $candidateTrim = $candidate.TrimEnd('\', '/')
    if ($candidateTrim -match '^[A-Za-z]:$') { $candidateTrim = $candidateTrim + '\' }

    $inside = $false
    if ($candidateTrim.Equals($workTrim, [System.StringComparison]::OrdinalIgnoreCase)) {
        $inside = $true
    }
    elseif ($candidate.StartsWith($workPrefix, [System.StringComparison]::OrdinalIgnoreCase)) {
        # فحص البادئة مع الفاصل يمنع خدعة الشقيق مثل D:\DanChannelEvil
        $inside = $true
    }
    if (-not $inside) {
        throw ('المسار خارج مجلد العمل ومرفوض: ' + $InputPath)
    }

    # رفض نقاط إعادة التوجيه (junction/symlink) في سلسلة المكونات الموجودة
    if (-not $candidateTrim.Equals($workTrim, [System.StringComparison]::OrdinalIgnoreCase)) {
        $relative = $candidate.Substring($workPrefix.Length)
        $current = $workTrim
        foreach ($part in ($relative -split '[\\/]')) {
            if ([string]::IsNullOrWhiteSpace($part)) { continue }
            $current = Join-Path $current $part
            if (Test-Path -LiteralPath $current) {
                $item = Get-Item -LiteralPath $current -Force
                if (($item.Attributes -band [System.IO.FileAttributes]::ReparsePoint) -ne 0) {
                    throw ('المسار يمر بنقطة إعادة توجيه (رابط) ومرفوض: ' + $current)
                }
            }
        }
    }

    if ($MustExist -and -not (Test-Path -LiteralPath $candidateTrim)) {
        throw ('المسار غير موجود: ' + $InputPath)
    }
    return $candidateTrim
}

function Assert-NoReparseDescendants {
    param([string]$RootFull)
    $stack = New-Object System.Collections.ArrayList
    [void]$stack.Add($RootFull)
    while ($stack.Count -gt 0) {
        $dir = [string]$stack[$stack.Count - 1]
        $stack.RemoveAt($stack.Count - 1)
        $children = @()
        try {
            $children = @(Get-ChildItem -LiteralPath $dir -Force)
        }
        catch {
            Write-Log -Level 'ERROR' -Message ('تعذر فحص مجلد قبل عملية حساسة: ' + $dir + ' - ' + $_.Exception.Message)
            throw
        }
        foreach ($child in $children) {
            if (($child.Attributes -band [System.IO.FileAttributes]::ReparsePoint) -ne 0) {
                throw ('المجلد يحتوي نقطة إعادة توجيه (رابط) داخلية ومرفوض: ' + $child.FullName)
            }
            if ($child.PSIsContainer) { [void]$stack.Add($child.FullName) }
        }
    }
}

function Get-RelativeDisplay {
    param(
        [string]$FullPath,
        [string]$WorkDir
    )
    $workTrim = ([System.IO.Path]::GetFullPath($WorkDir)).TrimEnd('\', '/')
    if ($FullPath.Equals($workTrim, [System.StringComparison]::OrdinalIgnoreCase)) { return '.' }
    if ($FullPath.StartsWith($workTrim + '\', [System.StringComparison]::OrdinalIgnoreCase)) {
        return $FullPath.Substring($workTrim.Length + 1)
    }
    return $FullPath
}

# ---------- الموافقة ----------


# ---------- موافقة النافذة (GUI) ----------
# النافذة تكتب gui-heartbeat.json كل 10 ثوانٍ. الحداثة تُقاس بوقت تعديل الملف
# (mtime) لا بالطابع داخل المحتوى: أقل اعتمادًا على ضبط الساعة داخل الملف،
# ووقت التعديل يكتبه نظام التشغيل عند كل كتابة ذرية من النافذة.
function Test-GuiHeartbeatFresh {
    if (-not (Test-Path -LiteralPath $script:HeartbeatPath)) { return $false }
    try {
        $item = Get-Item -LiteralPath $script:HeartbeatPath -Force
        $ageSeconds = ((Get-Date) - $item.LastWriteTime).TotalSeconds
        return ($ageSeconds -ge -5 -and $ageSeconds -lt 30)
    }
    catch {
        Write-Log -Level 'WARN' -Message ('تعذر فحص نبض النافذة: ' + $_.Exception.Message)
        return $false
    }
}

function Write-AtomicJsonFile {
    param(
        [string]$Path,
        $InputObject
    )
    $json = ConvertTo-Json -InputObject $InputObject -Depth 6
    $tempPath = $Path + '.tmp.' + $PID
    Write-Utf8File -Path $tempPath -Text $json
    try {
        Move-Item -LiteralPath $tempPath -Destination $Path -Force
    }
    catch {
        Write-Log -Level 'ERROR' -Message ('فشل الاستبدال الذري لملف ' + $Path + ': ' + $_.Exception.Message)
        try {
            if (Test-Path -LiteralPath $tempPath) { Remove-Item -LiteralPath $tempPath -Force }
        }
        catch {
            Write-Log -Level 'ERROR' -Message ('تعذر حذف الملف المؤقت ' + $tempPath + ': ' + $_.Exception.Message)
        }
        throw
    }
}

function Remove-ApprovalFiles {
    foreach ($path in @($script:ApprovalRequestPath, $script:ApprovalResponsePath)) {
        try {
            if (Test-Path -LiteralPath $path) { Remove-Item -LiteralPath $path -Force }
        }
        catch {
            Write-Log -Level 'ERROR' -Message ('تعذر حذف ملف موافقة ' + $path + ': ' + $_.Exception.Message)
        }
    }
}


# تنقية عرض لوحدة التحكم/البطاقة: رموز bidi والتحكم تُستبدل بـ _ حتى لا
# يخدع نص وارد العين أو يحرّك مؤشر وحدة التحكم. النسخة متعددة الأسطر تبقي
# الأسطر الجديدة والتبويب فقط (للمُلخص)؛ نسخة السطر الواحد تجرّد الكل.
function Get-SafeDisplayText {
    param([string]$Text)
    if ([string]::IsNullOrEmpty($Text)) { return '' }
    $clean = $Text -replace '[\x00-\x08\x0b\x0c\x0e-\x1f\x7f]', '_'
    $clean = $clean -replace '[\u200e\u200f\u202a-\u202e\u2066-\u2069\ufeff]', '_'
    return $clean
}
function Get-SafeDisplaySingleLine {
    param([string]$Text)
    if ([string]::IsNullOrEmpty($Text)) { return '' }
    $clean = $Text -replace '[\x00-\x1f\x7f]', '_'
    $clean = $clean -replace '[\u200e\u200f\u202a-\u202e\u2066-\u2069\ufeff]', '_'
    return $clean
}

# JSON قانوني (canonical) لحساب commandHash: مفاتيح مرتبة تصاعديًا (Sort-Object)
# في كل مستوى، بلا مسافات، نصوص مهرّبة كما ConvertTo-Json، أعداد بصيغة
# invariant (الصحيح بلا كسر)، true/false/null صغيرة. الوسائط كما استُلمت
# بعد فك JSON من جسم القضية (normalized)، لا كما أُرسلت نصيًا.
function ConvertTo-CanonicalJson {
    param($Value)
    if ($null -eq $Value) { return 'null' }
    if ($Value -is [bool]) { if ($Value) { return 'true' } else { return 'false' } }
    if ($Value -is [string]) { return (ConvertTo-Json -InputObject $Value -Compress) }
    if ($Value -is [System.Collections.IDictionary]) {
        $keys = @($Value.Keys | ForEach-Object { [string]$_ } | Sort-Object)
        $parts = @()
        foreach ($k in $keys) {
            $parts += ((ConvertTo-Json -InputObject $k -Compress) + ':' + (ConvertTo-CanonicalJson -Value $Value[$k]))
        }
        return ('{' + ($parts -join ',') + '}')
    }
    if ($Value -is [System.Collections.IEnumerable]) {
        $parts = @()
        foreach ($item in $Value) { $parts += (ConvertTo-CanonicalJson -Value $item) }
        return ('[' + ($parts -join ',') + ']')
    }
    if ($Value -is [pscustomobject]) {
        $keys = @($Value.PSObject.Properties | ForEach-Object { $_.Name } | Sort-Object)
        $parts = @()
        foreach ($k in $keys) {
            $parts += ((ConvertTo-Json -InputObject $k -Compress) + ':' + (ConvertTo-CanonicalJson -Value $Value.PSObject.Properties[$k].Value))
        }
        return ('{' + ($parts -join ',') + '}')
    }
    if ($Value -is [byte] -or $Value -is [int16] -or $Value -is [int] -or $Value -is [long] -or
        $Value -is [uint16] -or $Value -is [uint32] -or $Value -is [uint64]) {
        return ([System.Convert]::ToString($Value, [System.Globalization.CultureInfo]::InvariantCulture))
    }
    if ($Value -is [double] -or $Value -is [single] -or $Value -is [decimal]) {
        $d = [double]$Value
        if ($d -eq [System.Math]::Floor($d) -and [System.Math]::Abs($d) -lt 9007199254740992) {
            return ([System.Convert]::ToString([long]$d, [System.Globalization.CultureInfo]::InvariantCulture))
        }
        return $d.ToString('R', [System.Globalization.CultureInfo]::InvariantCulture)
    }
    return (ConvertTo-Json -InputObject ([string]$Value) -Compress)
}

# commandHash = SHA256 hex (حروف صغيرة) لنص قانوني UTF-8 بالضبط:
#   "v1`n" + action + "`n" + canonicalJson(args)
# لأمر command: args كائن الوسائط كما فُك من القضية (null يُعامل {}).
# لملف file: action='file' وargs = {contentSha256,size,name} حيث name
# الاسم بعد التنقية وcontentSha256 بصمة بايتات الملف المفكوكة، فيرتبط
# القرار بالمحتوى نفسه لا بالاسم فقط.
function Get-CommandHash {
    param(
        [string]$Action,
        $CmdArgs
    )
    $argsObject = $CmdArgs
    if ($null -eq $argsObject) { $argsObject = [pscustomobject]@{} }
    $canonical = 'v1' + "`n" + $Action + "`n" + (ConvertTo-CanonicalJson -Value $argsObject)
    $bytes = [System.Text.Encoding]::UTF8.GetBytes($canonical)
    $sha = [System.Security.Cryptography.SHA256]::Create()
    try { $hashBytes = $sha.ComputeHash($bytes) }
    finally { $sha.Dispose() }
    return ([System.BitConverter]::ToString($hashBytes).Replace('-', '').ToLowerInvariant())
}

function Get-BytesSha256Hex {
    param([byte[]]$Bytes)
    $sha = [System.Security.Cryptography.SHA256]::Create()
    try { $hashBytes = $sha.ComputeHash($Bytes) }
    finally { $sha.Dispose() }
    return ([System.BitConverter]::ToString($hashBytes).Replace('-', '').ToLowerInvariant())
}

# يطلب الموافقة من النافذة. الافتراضي رفض في كل مسار غير موافقة صريحة
# مطابقة للـ nonce: مهلة، عدم تطابق، JSON تالف، قرار غير معروف، أو خطأ كتابة.
function Request-ApprovalGui {
    param(
        [string]$Summary,
        [string]$Action,
        [long]$IssueNumber,
        [long]$TimeoutSeconds,
        [string]$Author = '',
        [string]$CommandHash = ''
    )
    $nonce = [System.Guid]::NewGuid().ToString()
    $expiresUtc = (Get-Date).ToUniversalTime().AddSeconds($TimeoutSeconds).ToString('yyyy-MM-ddTHH:mm:ssZ')
    try {
        # أي رد قديم متبقٍ يُحذف قبل الطلب الجديد حتى لا يُقرأ بالخطأ
        if (Test-Path -LiteralPath $script:ApprovalResponsePath) {
            Write-Log -Level 'WARN' -Message 'وُجد ملف رد موافقة قديم قبل طلب جديد: يُحذف ولا يُستخدم'
            Remove-Item -LiteralPath $script:ApprovalResponsePath -Force
        }
        $request = [ordered]@{
            v           = 1
            nonce       = $nonce
            issue       = $IssueNumber
            action      = $Action
            author      = $Author
            commandHash = $CommandHash
            argsSummary = $Summary
            expiresUtc  = $expiresUtc
        }
        Write-AtomicJsonFile -Path $script:ApprovalRequestPath -InputObject $request
        Write-Log -Level 'INFO' -Message ('أُرسل طلب موافقة إلى النافذة للإجراء ' + $Action + ' (قضية ' + $IssueNumber + ')، المهلة ' + $TimeoutSeconds + ' ثانية والافتراضي رفض')
        $deadline = (Get-Date).AddSeconds($TimeoutSeconds)
        while ((Get-Date) -lt $deadline) {
            if (Test-Path -LiteralPath $script:ApprovalResponsePath) {
                $response = $null
                try {
                    $response = (Read-Utf8File -Path $script:ApprovalResponsePath) | ConvertFrom-Json
                }
                catch {
                    Write-Log -Level 'WARN' -Message ('رد موافقة النافذة ليس JSON صالحًا (' + $_.Exception.Message + '): رفض')
                    return $false
                }
                if ([string]$response.nonce -cne $nonce) { # مقارنة حساسة لحالة الأحرف: nonce مطابق حرفيًا فقط
                    Write-Log -Level 'WARN' -Message 'رد موافقة النافذة لا يطابق nonce الطلب الحالي: رفض'
                    return $false
                }
                # ربط القرار بالأمر نفسه: بصمة مفقودة أو غير مطابقة = رفض،
                # حتى لو طابق nonce (رد على أمر آخر لا يصلح لهذا الأمر).
                $responseHash = ''
                if ($null -ne $response.PSObject.Properties['commandHash'] -and $null -ne $response.commandHash) {
                    $responseHash = ([string]$response.commandHash).Trim().ToLowerInvariant()
                }
                if ([string]::IsNullOrWhiteSpace($CommandHash) -or $responseHash -cne $CommandHash.ToLowerInvariant()) {
                    Write-Log -Level 'WARN' -Message 'رد موافقة النافذة بلا commandHash مطابق لبصمة الأمر الحالي: رفض'
                    return $false
                }
                $decision = [string]$response.decision
                if ($decision -ceq 'approve') { # قرار حرفي صغير فقط، غيره رفض
                    Write-Log -Level 'INFO' -Message 'وافق شريف صراحة من النافذة على الإجراء الحساس'
                    return $true
                }
                if ($decision -ceq 'reject') {
                    Write-Log -Level 'WARN' -Message 'رفض شريف من النافذة'
                    return $false
                }
                Write-Log -Level 'WARN' -Message ('قرار موافقة غير معروف من النافذة (' + $decision + '): رفض')
                return $false
            }
            Start-Sleep -Seconds 1
        }
        Write-Log -Level 'WARN' -Message 'انتهت مهلة موافقة النافذة دون قرار: رفض تلقائي'
        return $false
    }
    catch {
        Write-Log -Level 'ERROR' -Message ('خطأ في طلب موافقة النافذة (' + $_.Exception.Message + '): رفض تلقائي')
        return $false
    }
    finally {
        Remove-ApprovalFiles
    }
}

function Request-Approval {
    param(
        [string]$Summary,
        [long]$TimeoutSeconds,
        [string]$Action = '',
        [long]$IssueNumber = 0,
        [string]$Author = '',
        [string]$CommandHash = ''
    )
    if (Test-GuiHeartbeatFresh) {
        return Request-ApprovalGui -Summary $Summary -Action $Action -IssueNumber $IssueNumber -TimeoutSeconds $TimeoutSeconds -Author $Author -CommandHash $CommandHash
    }
    Write-Host ''
    Write-Host '================ طلب موافقة على إجراء حساس ================'
    if (-not [string]::IsNullOrWhiteSpace($Author)) { Write-Host ('الطالب (مؤلف القضية): ' + (Get-SafeDisplaySingleLine -Text $Author)) }
    Write-Host (Get-SafeDisplayText -Text $Summary)
    Write-Host 'للموافقة اكتب yes أو موافق ثم Enter. أي شيء آخر = رفض.'
    Write-Host ('المهلة: ' + $TimeoutSeconds + ' ثانية، وبعدها يُرفض تلقائيًا.')
    Write-Host '============================================================'

    $answer = $null
    $submitted = $false
    try {
        if ([Console]::IsInputRedirected) {
            throw 'الإدخال موجّه، لا توجد وحدة تحكم تفاعلية'
        }
        $deadline = (Get-Date).AddSeconds($TimeoutSeconds)
        $buffer = New-Object System.Text.StringBuilder
        Write-Host -NoNewline 'موافقتك: '
        while ((Get-Date) -lt $deadline) {
            if ([Console]::KeyAvailable) {
                $key = [Console]::ReadKey($true)
                if ($key.Key -eq [ConsoleKey]::Enter) {
                    $submitted = $true
                    break
                }
                elseif ($key.Key -eq [ConsoleKey]::Backspace) {
                    if ($buffer.Length -gt 0) {
                        [void]$buffer.Remove($buffer.Length - 1, 1)
                        Write-Host -NoNewline "`b `b"
                    }
                }
                elseif ($key.KeyChar -ne [char]0) {
                    [void]$buffer.Append($key.KeyChar)
                    Write-Host -NoNewline $key.KeyChar
                }
            }
            else {
                Start-Sleep -Milliseconds 100
            }
        }
        Write-Host ''
        if (-not $submitted) {
            Write-Log -Level 'WARN' -Message 'انتهت مهلة الموافقة دون إدخال: رفض تلقائي'
            return $false
        }
        $answer = $buffer.ToString()
    }
    catch {
        Write-Log -Level 'WARN' -Message ('لا وحدة تحكم تفاعلية للموافقة (' + $_.Exception.Message + '): رفض تلقائي. شغّل الحلقة في نافذة PowerShell عادية')
        return $false
    }

    $clean = ([string]$answer).Trim()
    if ($clean -eq 'yes' -or $clean -eq 'موافق') {
        Write-Log -Level 'INFO' -Message 'وافق شريف صراحة على الإجراء الحساس'
        return $true
    }
    Write-Log -Level 'WARN' -Message 'لم تأتِ موافقة صريحة: رفض'
    return $false
}

# ---------- أدوات الأوامر ----------

function Get-CmdArg {
    param(
        $CmdArgs,
        [string]$Name,
        $DefaultValue
    )
    if ($null -eq $CmdArgs) { return $DefaultValue }
    $prop = $CmdArgs.PSObject.Properties[$Name]
    if ($null -eq $prop -or $null -eq $prop.Value) { return $DefaultValue }
    return $prop.Value
}

function New-Result {
    param(
        [string]$Status,
        [string]$Action,
        [string]$Summary,
        $Data
    )
    if ($Action.Length -gt 64) { $Action = $Action.Substring(0, 64) + '...' }
    if ($Summary.Length -gt 1000) { $Summary = $Summary.Substring(0, 1000) + '...' }
    return [ordered]@{
        v       = 1
        type    = 'result'
        status  = $Status
        action  = $Action
        summary = $Summary
        data    = $Data
        timeUtc = (Get-UtcNowText)
    }
}

function Get-EntryInfo {
    param(
        $Item,
        [string]$WorkDir
    )
    $size = $null
    if (-not $Item.PSIsContainer) { $size = [long]$Item.Length }
    return [ordered]@{
        name      = $Item.Name
        path      = (Get-RelativeDisplay -FullPath $Item.FullName -WorkDir $WorkDir)
        isDir     = [bool]$Item.PSIsContainer
        sizeBytes = $size
        modifiedUtc = $Item.LastWriteTimeUtc.ToString('yyyy-MM-ddTHH:mm:ssZ')
    }
}

function Add-JailEntriesWalk {
    param(
        [string]$DirFull,
        [string]$WorkDir,
        [long]$Depth,
        [long]$MaxDepth,
        [string]$NamePattern,
        [System.Collections.ArrayList]$Entries,
        [hashtable]$WalkState
    )
    $children = @()
    try {
        $children = @(Get-ChildItem -LiteralPath $DirFull -Force | Sort-Object Name)
    }
    catch {
        Write-Log -Level 'WARN' -Message ('تعذر قراءة مجلد أثناء التجول: ' + $DirFull + ' - ' + $_.Exception.Message)
        return
    }
    foreach ($child in $children) {
        if ($Entries.Count -ge $script:MaxEntries) {
            $WalkState.truncated = $true
            return
        }
        $isReparse = (($child.Attributes -band [System.IO.FileAttributes]::ReparsePoint) -ne 0)
        if ([string]::IsNullOrWhiteSpace($NamePattern) -or $child.Name -like $NamePattern) {
            [void]$Entries.Add((Get-EntryInfo -Item $child -WorkDir $WorkDir))
        }
        if ($child.PSIsContainer -and -not $isReparse -and ($Depth + 1) -lt $MaxDepth) {
            Add-JailEntriesWalk -DirFull $child.FullName -WorkDir $WorkDir -Depth ($Depth + 1) -MaxDepth $MaxDepth -NamePattern $NamePattern -Entries $Entries -WalkState $WalkState
            if ($WalkState.truncated) { return }
        }
    }
}

function Get-JailEntriesRecursive {
    param(
        [string]$RootFull,
        [string]$WorkDir,
        [long]$MaxDepth,
        [string]$NamePattern
    )
    $entries = New-Object System.Collections.ArrayList
    $walkState = @{ truncated = $false }
    Add-JailEntriesWalk -DirFull $RootFull -WorkDir $WorkDir -Depth 0 -MaxDepth $MaxDepth -NamePattern $NamePattern -Entries $entries -WalkState $walkState
    return @{ entries = $entries; truncated = [bool]$walkState.truncated }
}

function Invoke-AllowlistedAction {
    param(
        [string]$Action,
        $CmdArgs,
        [string]$WorkDir
    )
    switch ($Action) {
        'ping' {
            return New-Result -Status 'done' -Action $Action -Summary 'pong - القناة تعمل' -Data ([ordered]@{
                pong = $true; version = $script:Version; workdir = $WorkDir; timeUtc = (Get-UtcNowText)
            })
        }
        'list' {
            $relPath = [string](Get-CmdArg -CmdArgs $CmdArgs -Name 'path' -DefaultValue '.')
            $full = Resolve-JailPath -InputPath $relPath -WorkDir $WorkDir -MustExist
            if (-not (Test-Path -LiteralPath $full -PathType Container)) { throw 'المسار ليس مجلدًا' }
            $entries = New-Object System.Collections.ArrayList
            $truncated = $false
            foreach ($child in @(Get-ChildItem -LiteralPath $full -Force | Sort-Object Name)) {
                if ($entries.Count -ge $script:MaxEntries) { $truncated = $true; break }
                [void]$entries.Add((Get-EntryInfo -Item $child -WorkDir $WorkDir))
            }
            return New-Result -Status 'done' -Action $Action -Summary ('عدد العناصر: ' + $entries.Count) -Data ([ordered]@{
                path = (Get-RelativeDisplay -FullPath $full -WorkDir $WorkDir); entries = $entries; truncated = $truncated
            })
        }
        'tree' {
            $relPath = [string](Get-CmdArg -CmdArgs $CmdArgs -Name 'path' -DefaultValue '.')
            $depth = [long](Get-CmdArg -CmdArgs $CmdArgs -Name 'depth' -DefaultValue 4)
            if ($depth -lt 1) { $depth = 1 }
            if ($depth -gt 8) { $depth = 8 }
            $full = Resolve-JailPath -InputPath $relPath -WorkDir $WorkDir -MustExist
            if (-not (Test-Path -LiteralPath $full -PathType Container)) { throw 'المسار ليس مجلدًا' }
            $found = Get-JailEntriesRecursive -RootFull $full -WorkDir $WorkDir -MaxDepth $depth -NamePattern ''
            return New-Result -Status 'done' -Action $Action -Summary ('عدد العناصر: ' + $found.entries.Count) -Data ([ordered]@{
                path = (Get-RelativeDisplay -FullPath $full -WorkDir $WorkDir); depth = $depth
                entries = $found.entries; truncated = [bool]$found.truncated
            })
        }
        'find' {
            $pattern = [string](Get-CmdArg -CmdArgs $CmdArgs -Name 'pattern' -DefaultValue '')
            if ([string]::IsNullOrWhiteSpace($pattern)) { throw 'find يحتاج pattern' }
            if ($pattern.Contains('\') -or $pattern.Contains('/')) { throw 'pattern يجب أن يكون اسمًا فقط دون مسارات' }
            $relPath = [string](Get-CmdArg -CmdArgs $CmdArgs -Name 'path' -DefaultValue '.')
            $full = Resolve-JailPath -InputPath $relPath -WorkDir $WorkDir -MustExist
            if (-not (Test-Path -LiteralPath $full -PathType Container)) { throw 'المسار ليس مجلدًا' }
            $found = Get-JailEntriesRecursive -RootFull $full -WorkDir $WorkDir -MaxDepth 32 -NamePattern $pattern
            return New-Result -Status 'done' -Action $Action -Summary ('عدد المطابقات: ' + $found.entries.Count) -Data ([ordered]@{
                pattern = $pattern; entries = $found.entries; truncated = [bool]$found.truncated
            })
        }
        'hash' {
            $relPath = [string](Get-CmdArg -CmdArgs $CmdArgs -Name 'path' -DefaultValue '')
            $full = Resolve-JailPath -InputPath $relPath -WorkDir $WorkDir -MustExist
            if (-not (Test-Path -LiteralPath $full -PathType Leaf)) { throw 'المسار ليس ملفًا' }
            $hash = Get-FileHash -LiteralPath $full -Algorithm SHA256
            $item = Get-Item -LiteralPath $full -Force
            return New-Result -Status 'done' -Action $Action -Summary 'تم حساب SHA-256' -Data ([ordered]@{
                path = (Get-RelativeDisplay -FullPath $full -WorkDir $WorkDir)
                sha256 = $hash.Hash; sizeBytes = [long]$item.Length
            })
        }
        'diskfree' {
            $root = [System.IO.Path]::GetPathRoot([System.IO.Path]::GetFullPath($WorkDir))
            $drive = New-Object System.IO.DriveInfo($root)
            return New-Result -Status 'done' -Action $Action -Summary 'مساحة القرص' -Data ([ordered]@{
                drive = $root
                freeBytes = [long]$drive.AvailableFreeSpace
                totalBytes = [long]$drive.TotalSize
            })
        }
        'read-text' {
            $relPath = [string](Get-CmdArg -CmdArgs $CmdArgs -Name 'path' -DefaultValue '')
            $full = Resolve-JailPath -InputPath $relPath -WorkDir $WorkDir -MustExist
            if (-not (Test-Path -LiteralPath $full -PathType Leaf)) { throw 'المسار ليس ملفًا' }
            $ext = [System.IO.Path]::GetExtension($full).ToLowerInvariant()
            if ($script:TextExtensions -notcontains $ext) {
                throw ('امتداد غير مسموح للقراءة النصية: ' + $ext)
            }
            $item = Get-Item -LiteralPath $full -Force
            $totalBytes = [long]$item.Length
            $toRead = $totalBytes
            $truncated = $false
            if ($toRead -gt $script:MaxReadBytes) { $toRead = [long]$script:MaxReadBytes; $truncated = $true }
            $stream = [System.IO.File]::OpenRead($full)
            try {
                $bytes = New-Object byte[] $toRead
                $readSoFar = 0
                while ($readSoFar -lt $toRead) {
                    $chunk = $stream.Read($bytes, $readSoFar, ($toRead - $readSoFar))
                    if ($chunk -le 0) { break }
                    $readSoFar = $readSoFar + $chunk
                }
            }
            finally {
                $stream.Dispose()
            }
            $text = [System.Text.Encoding]::UTF8.GetString($bytes, 0, $readSoFar)
            return New-Result -Status 'done' -Action $Action -Summary ('قُرئ ' + $readSoFar + ' بايت من ' + $totalBytes) -Data ([ordered]@{
                path = (Get-RelativeDisplay -FullPath $full -WorkDir $WorkDir)
                text = $text; bytesRead = [long]$readSoFar; totalBytes = $totalBytes; truncated = $truncated
            })
        }
        'copy' {
            $srcRel = [string](Get-CmdArg -CmdArgs $CmdArgs -Name 'source' -DefaultValue '')
            $dstRel = [string](Get-CmdArg -CmdArgs $CmdArgs -Name 'destination' -DefaultValue '')
            $src = Resolve-JailPath -InputPath $srcRel -WorkDir $WorkDir -MustExist
            if (-not (Test-Path -LiteralPath $src -PathType Leaf)) { throw 'المصدر ليس ملفًا (نسخ المجلدات غير مدعوم في v1)' }
            $dst = Resolve-JailPath -InputPath $dstRel -WorkDir $WorkDir
            if (Test-Path -LiteralPath $dst -PathType Container) {
                $dst = Join-Path $dst ([System.IO.Path]::GetFileName($src))
                $dst = Resolve-JailPath -InputPath $dst -WorkDir $WorkDir
            }
            if (Test-Path -LiteralPath $dst) { throw 'الوجهة موجودة بالفعل، لا كتابة فوق ملف' }
            $parent = [System.IO.Path]::GetDirectoryName($dst)
            if (-not (Test-Path -LiteralPath $parent -PathType Container)) { throw 'مجلد الوجهة غير موجود' }
            Copy-Item -LiteralPath $src -Destination $dst
            return New-Result -Status 'done' -Action $Action -Summary 'تم النسخ' -Data ([ordered]@{
                source = (Get-RelativeDisplay -FullPath $src -WorkDir $WorkDir)
                destination = (Get-RelativeDisplay -FullPath $dst -WorkDir $WorkDir)
            })
        }
        'move' {
            $srcRel = [string](Get-CmdArg -CmdArgs $CmdArgs -Name 'source' -DefaultValue '')
            $dstRel = [string](Get-CmdArg -CmdArgs $CmdArgs -Name 'destination' -DefaultValue '')
            $src = Resolve-JailPath -InputPath $srcRel -WorkDir $WorkDir -MustExist
            $workTrim = ([System.IO.Path]::GetFullPath($WorkDir)).TrimEnd('\', '/')
            if ($src.Equals($workTrim, [System.StringComparison]::OrdinalIgnoreCase)) { throw 'لا يمكن نقل مجلد العمل نفسه' }
            $dst = Resolve-JailPath -InputPath $dstRel -WorkDir $WorkDir
            if (Test-Path -LiteralPath $dst -PathType Container) {
                $dst = Join-Path $dst ([System.IO.Path]::GetFileName($src))
                $dst = Resolve-JailPath -InputPath $dst -WorkDir $WorkDir
            }
            if (Test-Path -LiteralPath $dst) { throw 'الوجهة موجودة بالفعل، لا كتابة فوق ملف' }
            if ((Test-Path -LiteralPath $src -PathType Container) -and
                $dst.StartsWith($src + '\', [System.StringComparison]::OrdinalIgnoreCase)) {
                throw 'لا يمكن نقل مجلد إلى داخل نفسه'
            }
            $parent = [System.IO.Path]::GetDirectoryName($dst)
            if (-not (Test-Path -LiteralPath $parent -PathType Container)) { throw 'مجلد الوجهة غير موجود' }
            Move-Item -LiteralPath $src -Destination $dst
            return New-Result -Status 'done' -Action $Action -Summary 'تم النقل' -Data ([ordered]@{
                source = (Get-RelativeDisplay -FullPath $src -WorkDir $WorkDir)
                destination = (Get-RelativeDisplay -FullPath $dst -WorkDir $WorkDir)
            })
        }
        'delete' {
            $relPath = [string](Get-CmdArg -CmdArgs $CmdArgs -Name 'path' -DefaultValue '')
            $full = Resolve-JailPath -InputPath $relPath -WorkDir $WorkDir -MustExist
            $workTrim = ([System.IO.Path]::GetFullPath($WorkDir)).TrimEnd('\', '/')
            if ($full.Equals($workTrim, [System.StringComparison]::OrdinalIgnoreCase)) { throw 'لا يمكن حذف مجلد العمل نفسه' }
            $recursive = ((Get-CmdArg -CmdArgs $CmdArgs -Name 'recursive' -DefaultValue $false) -eq $true)
            if (Test-Path -LiteralPath $full -PathType Container) {
                Assert-NoReparseDescendants -RootFull $full
                $children = @(Get-ChildItem -LiteralPath $full -Force)
                if ($children.Count -gt 0 -and -not $recursive) {
                    throw 'المجلد غير فارغ ويحتاج recursive=true صراحة'
                }
                Remove-Item -LiteralPath $full -Recurse:$recursive -Force
            }
            else {
                Remove-Item -LiteralPath $full -Force
            }
            return New-Result -Status 'done' -Action $Action -Summary 'تم الحذف' -Data ([ordered]@{
                path = (Get-RelativeDisplay -FullPath $full -WorkDir $WorkDir); recursive = $recursive
            })
        }
        'zip' {
            $srcRel = [string](Get-CmdArg -CmdArgs $CmdArgs -Name 'source' -DefaultValue '')
            $dstRel = [string](Get-CmdArg -CmdArgs $CmdArgs -Name 'destination' -DefaultValue '')
            $src = Resolve-JailPath -InputPath $srcRel -WorkDir $WorkDir -MustExist
            $workTrim = ([System.IO.Path]::GetFullPath($WorkDir)).TrimEnd('\', '/')
            if ($src.Equals($workTrim, [System.StringComparison]::OrdinalIgnoreCase)) { throw 'لا يمكن ضغط مجلد العمل كله' }
            $dst = Resolve-JailPath -InputPath $dstRel -WorkDir $WorkDir
            if ([System.IO.Path]::GetExtension($dst).ToLowerInvariant() -ne '.zip') { throw 'وجهة الضغط يجب أن تنتهي بـ .zip' }
            if (Test-Path -LiteralPath $dst) { throw 'ملف الوجهة موجود بالفعل' }
            if ((Test-Path -LiteralPath $src -PathType Container) -and
                $dst.StartsWith($src + '\', [System.StringComparison]::OrdinalIgnoreCase)) {
                throw 'لا يمكن وضع الأرشيف داخل المجلد المضغوط نفسه'
            }
            if (Test-Path -LiteralPath $src -PathType Container) {
                Assert-NoReparseDescendants -RootFull $src
            }
            $parent = [System.IO.Path]::GetDirectoryName($dst)
            if (-not (Test-Path -LiteralPath $parent -PathType Container)) { throw 'مجلد الوجهة غير موجود' }
            Compress-Archive -LiteralPath $src -DestinationPath $dst
            $item = Get-Item -LiteralPath $dst -Force
            return New-Result -Status 'done' -Action $Action -Summary 'تم الضغط' -Data ([ordered]@{
                source = (Get-RelativeDisplay -FullPath $src -WorkDir $WorkDir)
                destination = (Get-RelativeDisplay -FullPath $dst -WorkDir $WorkDir)
                sizeBytes = [long]$item.Length
            })
        }
        default {
            return New-Result -Status 'unsupported' -Action $Action -Summary ('إجراء غير معروف وغير موجود في قائمة السماح: ' + $Action) -Data $null
        }
    }
}

function Get-ApprovalSummary {
    param(
        [string]$Action,
        $CmdArgs,
        [string]$WorkDir
    )
    $argsJson = ConvertTo-Json -InputObject $CmdArgs -Depth 6 -Compress
    $truncationWarning = ''
    if ($argsJson.Length -gt 4000) {
        # سقف عرض 4000 حرف للوسائط: ما بعده لا يراه شريف في بطاقة
        # الموافقة ولا وحدة التحكم، فالتحذير في أول الملخص وآخره معًا
        # حتى لا يفوت، والتوجيه الصريح: ارفض ما لا تراه كاملًا.
        $argsJson = $argsJson.Substring(0, 4000) + "`r`n" + '[تحذير: الوسائط أطول من أن تُعرض كاملة هنا، الأفضل الرفض]'
        $truncationWarning = 'تنبيه: الوسائط مقصوصة في هذا العرض عند 4000 حرف ولا ترى باقيها - الرفض هو الخيار الآمن' + "`r`n"
    }
    return ($truncationWarning + 'الإجراء: ' + $Action + "`r`n" + 'مجلد العمل: ' + $WorkDir + "`r`n" + 'الوسائط: ' + $argsJson)
}


# ---------- رسائل chat / code / file ----------

function Get-TextPreview {
    param(
        [string]$Text,
        [long]$MaxLength
    )
    $clean = ($Text -replace '[\r\n]+', ' ').Trim()
    $clean = $clean -replace '[\x00-\x1f\x7f\u200e\u200f\u202a-\u202e\u2066-\u2069\ufeff]', '_'
    if ($clean.Length -gt $MaxLength) { return $clean.Substring(0, $MaxLength) + '...' }
    return $clean
}

# تنقية اسم ملف مرفق: اسم فقط، بلا مسار ولا ADS ولا أسماء محجوزة ولا ذيل نقطة/مسافة.
function Get-SafeFileName {
    param([string]$Name)
    if ([string]::IsNullOrWhiteSpace($Name)) { throw 'اسم الملف فارغ' }
    # قص أي مسار: يبقى المكوّن الأخير فقط
    $safe = ($Name -split '[\\/]')[-1]
    # قص مجرى ADS: كل ما بعد أول نقطتين يُحذف (مثل name.txt:hidden)
    if ($safe.Contains(':')) { $safe = $safe.Split(':')[0] }
    foreach ($bad in @('<', '>', '"', '|', '?', '*')) {
        $safe = $safe.Replace($bad, '_')
    }
    $safe = $safe -replace '[\x00-\x1f]', '_'
    # رموز اتجاه ثنائي bidi: تمنع خداع الامتداد (report<U+202E>gnp.exe)
    $safe = $safe -replace '[\u200e\u200f\u202a-\u202e\u2066-\u2069\ufeff]', '_'
    while ($safe.Contains('..')) { $safe = $safe.Replace('..', '_') }
    $safe = $safe.Trim().TrimStart('.', ' ').TrimEnd('.', ' ')
    if ([string]::IsNullOrWhiteSpace($safe)) { throw 'اسم الملف غير صالح بعد التنقية' }
    $baseName = $safe.Split('.')[0].ToUpperInvariant()
    $reserved = @('CON', 'PRN', 'AUX', 'NUL',
        'COM1', 'COM2', 'COM3', 'COM4', 'COM5', 'COM6', 'COM7', 'COM8', 'COM9',
        'LPT1', 'LPT2', 'LPT3', 'LPT4', 'LPT5', 'LPT6', 'LPT7', 'LPT8', 'LPT9')
    if ($reserved -contains $baseName) { $safe = '_' + $safe }
    if ($safe.Length -gt 100) {
        $ext = [System.IO.Path]::GetExtension($safe)
        if ($ext.Length -gt 20) { $ext = '' }
        $stemLength = 100 - $ext.Length
        $safe = $safe.Substring(0, $stemLength).TrimEnd('.', ' ') + $ext
    }
    if ([string]::IsNullOrWhiteSpace($safe) -or $safe -eq '.' -or $safe -eq '..') {
        throw 'اسم الملف غير صالح بعد التنقية'
    }
    return $safe
}

# حفظ مرفق file داخل workdir\inbox بعد الموافقة. لا كتابة فوق موجود أبدًا.
function Save-InboxFile {
    param(
        [string]$SafeName,
        [byte[]]$Bytes,
        [string]$WorkDir
    )
    $inboxFull = Resolve-JailPath -InputPath 'inbox' -WorkDir $WorkDir
    if (Test-Path -LiteralPath $inboxFull -PathType Leaf) {
        throw 'inbox موجود كملف وليس مجلدًا، لا يمكن الحفظ'
    }
    if (-not (Test-Path -LiteralPath $inboxFull -PathType Container)) {
        [void](New-Item -ItemType Directory -Path $inboxFull -Force)
        Write-Log -Level 'INFO' -Message ('أُنشئ مجلد المرفقات: ' + $inboxFull)
    }
    # إعادة التحقق بعد الإنشاء: نفس فحوص السجن ورفض إعادة التوجيه
    $inboxFull = Resolve-JailPath -InputPath 'inbox' -WorkDir $WorkDir -MustExist
    $destination = Resolve-JailPath -InputPath ('inbox/' + $SafeName) -WorkDir $WorkDir
    if (Test-Path -LiteralPath $destination) {
        throw ('الملف موجود بالفعل في inbox ولا كتابة فوقه: ' + $SafeName)
    }
    $stream = $null
    try {
        # CreateNew: يفشل إن ظهر الملف بين الفحص والكتابة، فلا كتابة فوق أي شيء
        $stream = New-Object System.IO.FileStream($destination, [System.IO.FileMode]::CreateNew, [System.IO.FileAccess]::Write, [System.IO.FileShare]::None)
        $stream.Write($Bytes, 0, $Bytes.Length)
        $stream.Flush()
    }
    finally {
        if ($null -ne $stream) { $stream.Dispose() }
    }
    return $destination
}


# رسالة file: إجراء حساس يحتاج موافقة، ثم حفظ داخل workdir\inbox فقط.
# التحقق الكامل (فك، حجم، اسم، وجود سابق) قبل طلب الموافقة حتى لا يوافق
# شريف على عملية محكوم عليها بالفشل.
function Invoke-FileMessage {
    param(
        $Command,
        [string]$WorkDir,
        [string]$Mode,
        [switch]$ApproveSensitive,
        [long]$ApprovalTimeoutSeconds,
        [long]$IssueNumber = 0,
        [string]$IssueAuthor = ''
    )
    try {
        $rawName = [string](Get-CmdArg -CmdArgs $Command -Name 'name' -DefaultValue '')
        $base64 = [string](Get-CmdArg -CmdArgs $Command -Name 'contentBase64' -DefaultValue '')
        if ([string]::IsNullOrWhiteSpace($base64)) { throw 'رسالة file بلا contentBase64' }
        # حد طول base64 قبل الفك: 30KB مفكوكة تعني نحو 40KB نصًا مشفرًا
        if ($base64.Length -gt 45056) { throw 'المرفق أكبر من الحد الأقصى 30 كيلوبايت' }
        $bytes = $null
        try {
            $bytes = [System.Convert]::FromBase64String($base64)
        }
        catch {
            throw ('contentBase64 ليس base64 صالحًا: ' + $_.Exception.Message)
        }
        if ($bytes.Length -gt $script:MaxFileBytes) {
            throw ('المرفق ' + $bytes.Length + ' بايت، أكبر من الحد الأقصى 30720 بايت (30 كيلوبايت)')
        }
        $declaredSize = Get-CmdArg -CmdArgs $Command -Name 'size' -DefaultValue $null
        if ($null -ne $declaredSize -and [long]$declaredSize -ne [long]$bytes.Length) {
            throw ('حجم المرفق المعلن ' + [string]$declaredSize + ' لا يطابق الحجم الفعلي ' + $bytes.Length)
        }
        $safeName = Get-SafeFileName -Name $rawName
        $destinationPreview = Resolve-JailPath -InputPath ('inbox/' + $safeName) -WorkDir $WorkDir
        if (Test-Path -LiteralPath $destinationPreview) {
            throw ('الملف موجود بالفعل في inbox ولا كتابة فوقه: ' + $safeName)
        }

        $summary = ('حفظ مرفق في مجلد العمل' + "`r`n" +
            'الاسم الأصلي: ' + (Get-TextPreview -Text $rawName -MaxLength 120) + "`r`n" +
            'الاسم بعد التنقية: ' + $safeName + "`r`n" +
            'الحجم: ' + $bytes.Length + ' بايت' + "`r`n" +
            'الوجهة: inbox/' + $safeName + ' داخل ' + $WorkDir)
        if ($Mode -eq 'local') {
            if (-not $ApproveSensitive) {
                Write-Log -Level 'WARN' -Message ('رفض تلقائي في الاختبار المحلي لحفظ مرفق: ' + $safeName)
                return New-Result -Status 'rejected' -Action 'file' -Summary 'حفظ مرفق مرفوض تلقائيًا في الاختبار المحلي (يحتاج -ApproveSensitiveForTest)' -Data $null
            }
            Write-Log -Level 'WARN' -Message ('حفظ مرفق في الاختبار المحلي بموافقة مفتاح الاختبار: ' + $safeName)
        }
        else {
            $fileHashArgs = [ordered]@{
                name = $safeName
                size = [long]$bytes.Length
                contentSha256 = (Get-BytesSha256Hex -Bytes $bytes)
            }
            $approved = Request-Approval -Summary $summary -TimeoutSeconds $ApprovalTimeoutSeconds -Action 'file' -IssueNumber $IssueNumber -Author $IssueAuthor -CommandHash (Get-CommandHash -Action 'file' -CmdArgs $fileHashArgs)
            if (-not $approved) {
                return New-Result -Status 'rejected' -Action 'file' -Summary 'رفض شريف أو انتهت مهلة الموافقة على حفظ المرفق' -Data $null
            }
        }

        $savedPath = Save-InboxFile -SafeName $safeName -Bytes $bytes -WorkDir $WorkDir
        Write-Log -Level 'INFO' -Message ('حُفظ المرفق في inbox: ' + $safeName + ' (' + $bytes.Length + ' بايت)')
        return New-Result -Status 'done' -Action 'file' -Summary ('حُفظ المرفق: inbox/' + $safeName) -Data ([ordered]@{
            messageType = 'file'; name = $safeName
            path = (Get-RelativeDisplay -FullPath $savedPath -WorkDir $WorkDir)
            sizeBytes = [long]$bytes.Length
        })
    }
    catch {
        Write-Log -Level 'ERROR' -Message ('فشل معالجة رسالة file: ' + $_.Exception.Message)
        return New-Result -Status 'failed' -Action 'file' -Summary $_.Exception.Message -Data $null
    }
}

function Process-Command {
    param(
        $Command,
        [string]$WorkDir,
        [string]$Mode,
        [switch]$ApproveSensitive,
        [long]$ApprovalTimeoutSeconds,
        [long]$IssueNumber = 0,
        [string]$IssueAuthor = ''
    )
    try {
    if ($null -eq $Command) {
        return New-Result -Status 'failed' -Action '' -Summary 'الأمر فارغ أو JSON غير صالح' -Data $null
    }
    $type = [string](Get-CmdArg -CmdArgs $Command -Name 'type' -DefaultValue '')
    $version = Get-CmdArg -CmdArgs $Command -Name 'v' -DefaultValue $null
    if ($null -eq $version -or [long]$version -ne 1) {
        return New-Result -Status 'unsupported' -Action '' -Summary ('نسخة بروتوكول غير مدعومة: ' + [string]$version) -Data $null
    }
    if ($type -eq 'chat') {
        $chatText = [string](Get-CmdArg -CmdArgs $Command -Name 'text' -DefaultValue '')
        if ([string]::IsNullOrWhiteSpace($chatText)) {
            return New-Result -Status 'failed' -Action 'chat' -Summary 'رسالة chat بلا نص' -Data $null
        }
        $preview = Get-TextPreview -Text $chatText -MaxLength 200
        Write-Log -Level 'INFO' -Message ('رسالة chat للعرض فقط: ' + $preview)
        return New-Result -Status 'done' -Action 'chat' -Summary ('chat للعرض فقط: ' + $preview) -Data ([ordered]@{
            messageType = 'chat'; textPreview = $preview; textLength = [long]$chatText.Length
        })
    }
    if ($type -eq 'code') {
        $codeText = [string](Get-CmdArg -CmdArgs $Command -Name 'text' -DefaultValue '')
        if ([string]::IsNullOrWhiteSpace($codeText)) {
            return New-Result -Status 'failed' -Action 'code' -Summary 'رسالة code بلا نص' -Data $null
        }
        $language = Get-TextPreview -Text ([string](Get-CmdArg -CmdArgs $Command -Name 'language' -DefaultValue '')) -MaxLength 40
        $title = Get-TextPreview -Text ([string](Get-CmdArg -CmdArgs $Command -Name 'title' -DefaultValue '')) -MaxLength 120
        $preview = Get-TextPreview -Text $codeText -MaxLength 200
        Write-Log -Level 'INFO' -Message ('رسالة code للعرض فقط (' + $language + '): ' + $preview)
        return New-Result -Status 'done' -Action 'code' -Summary ('code للعرض فقط (' + $language + '): ' + $preview) -Data ([ordered]@{
            messageType = 'code'; language = $language; title = $title
            textPreview = $preview; textLength = [long]$codeText.Length
        })
    }
    if ($type -eq 'file') {
        return Invoke-FileMessage -Command $Command -WorkDir $WorkDir -Mode $Mode -ApproveSensitive:$ApproveSensitive -ApprovalTimeoutSeconds $ApprovalTimeoutSeconds -IssueNumber $IssueNumber -IssueAuthor $IssueAuthor
    }
    if ($type -ne 'command') {
        Write-Log -Level 'WARN' -Message ('نوع رسالة غير منفذ: ' + $type)
        return New-Result -Status 'unsupported' -Action '' -Summary ('نوع الرسالة "' + $type + '" غير منفذ في core v1.1') -Data $null
    }
    $action = [string](Get-CmdArg -CmdArgs $Command -Name 'action' -DefaultValue '')
    $cmdArgs = Get-CmdArg -CmdArgs $Command -Name 'args' -DefaultValue $null

    $isNoApproval = ($script:NoApprovalActions -contains $action)
    $isApproval = ($script:ApprovalActions -contains $action)
    if (-not $isNoApproval -and -not $isApproval) {
        Write-Log -Level 'WARN' -Message ('إجراء خارج قائمة السماح: ' + $action)
        return New-Result -Status 'unsupported' -Action $action -Summary ('إجراء غير موجود في قائمة السماح: ' + $action) -Data $null
    }

    if ($isApproval) {
        if ($Mode -eq 'local') {
            if (-not $ApproveSensitive) {
                Write-Log -Level 'WARN' -Message ('رفض تلقائي في الاختبار المحلي لإجراء حساس: ' + $action)
                return New-Result -Status 'rejected' -Action $action -Summary 'إجراء حساس مرفوض تلقائيًا في الاختبار المحلي (يحتاج -ApproveSensitiveForTest)' -Data $null
            }
            Write-Log -Level 'WARN' -Message ('تنفيذ حساس في الاختبار المحلي بموافقة مفتاح الاختبار: ' + $action)
        }
        else {
            $approved = Request-Approval -Summary (Get-ApprovalSummary -Action $action -CmdArgs $cmdArgs -WorkDir $WorkDir) -TimeoutSeconds $ApprovalTimeoutSeconds -Action $action -IssueNumber $IssueNumber -Author $IssueAuthor -CommandHash (Get-CommandHash -Action $action -CmdArgs $cmdArgs)
            if (-not $approved) {
                return New-Result -Status 'rejected' -Action $action -Summary 'رفض شريف أو انتهت مهلة الموافقة' -Data $null
            }
        }
    }

    try {
        $result = Invoke-AllowlistedAction -Action $action -CmdArgs $cmdArgs -WorkDir $WorkDir
        Write-Log -Level 'INFO' -Message ('نتيجة ' + $action + ': ' + $result.status + ' - ' + $result.summary)
        return $result
    }
    catch {
        Write-Log -Level 'ERROR' -Message ('فشل تنفيذ ' + $action + ': ' + $_.Exception.Message)
        return New-Result -Status 'failed' -Action $action -Summary $_.Exception.Message -Data $null
    }
    }
    catch {
        Write-Log -Level 'ERROR' -Message ('خطأ غير متوقع أثناء معالجة الأمر: ' + $_.Exception.Message)
        return New-Result -Status 'failed' -Action '' -Summary ('خطأ غير متوقع: ' + $_.Exception.Message) -Data $null
    }
}

# ---------- GitHub ----------

function Invoke-GitHubApi {
    param(
        [string]$Method,
        [string]$Path,
        [string]$Token,
        $Body
    )
    $headers = @{
        Authorization = ('Bearer ' + $Token)
        Accept = 'application/vnd.github+json'
        'User-Agent' = 'DanChannel'
        'X-GitHub-Api-Version' = '2022-11-28'
    }
    $uri = 'https://api.github.com' + $Path
    if ($null -ne $Body) {
        $bodyJson = ConvertTo-Json -InputObject $Body -Depth 8
        # بايتات UTF-8 صريحة: جسم نصي في PS5.1 قد يُرسل بترميز يفسد العربية
        $bodyBytes = [System.Text.Encoding]::UTF8.GetBytes($bodyJson)
        return Invoke-RestMethod -Method $Method -Uri $uri -Headers $headers -Body $bodyBytes -ContentType 'application/json; charset=utf-8'
    }
    return Invoke-RestMethod -Method $Method -Uri $uri -Headers $headers
}

function Get-ResultCommentBody {
    param($Result)
    $json = ConvertTo-Json -InputObject $Result -Depth 8
    if ($json.Length -gt 60000) {
        $trimmed = [ordered]@{
            v = 1; type = 'result'; status = $Result.status; action = $Result.action
            summary = ($Result.summary + ' [البيانات مقصوصة لحجم التعليق]')
            data = $null; timeUtc = $Result.timeUtc
        }
        $json = ConvertTo-Json -InputObject $trimmed -Depth 8
    }
    $safeJson = $json.Replace('```', '`` `')
    # سطر الملخص بلا backticks ولا أسطر جديدة: لا كتلة json مزيفة قبل الحقيقية
    $safeSummary = (([string]$Result.summary) -replace '[\r\n]+', ' ').Replace('`', '')
    return ('نتيجة Dan Channel: ' + $Result.status + ' - ' + $safeSummary + "`r`n`r`n" + '```json' + "`r`n" + $safeJson + "`r`n" + '```')
}

function Poll-Once {
    $config = Load-Config
    $workDir = [string]$config.workdir
    if (-not (Test-Path -LiteralPath $workDir -PathType Container)) {
        throw ('مجلد العمل غير موجود: ' + $workDir)
    }
    $token = Load-Token
    $state = Load-State
    $state.lastPollUtc = Get-UtcNowText
    Save-State -State $state

    $path = '/repos/' + [string]$config.owner + '/' + [string]$config.repo + '/issues?state=open&per_page=100&sort=created&direction=asc'
    Write-Log -Level 'INFO' -Message ('فحص قائمة القضايا المفتوحة في ' + [string]$config.owner + '/' + [string]$config.repo)
    $rawIssues = Invoke-GitHubApi -Method 'Get' -Path $path -Token $token -Body $null
    if ($null -eq $rawIssues) { $issues = @() } else { $issues = @($rawIssues) }

    $realIssues = @($issues | Where-Object { $null -eq $_.PSObject.Properties['pull_request'] })
    $ordered = @($realIssues | Sort-Object created_at)
    Write-Log -Level 'INFO' -Message ('قضايا مفتوحة (دون طلبات سحب): ' + $ordered.Count)

    foreach ($issue in $ordered) {
        $issueId = [long]$issue.id
        $issueNumber = [long]$issue.number
        if ($state.seenIssueIds.Contains($issueId.ToString())) {
            Write-Log -Level 'INFO' -Message ('تخطي قضية شوهدت من قبل رقم ' + $issueNumber)
            continue
        }

        # تعليم "شوهدت" وحفظ الحالة قبل التنفيذ: يمنع إعادة تنفيذ حساس عند انهيار،
        # وثمنه أن انهيارًا بعدها قد يضيّع النتيجة (القضية تبقى مفتوحة للمراجعة اليدوية).
        [void]$state.seenIssueIds.Add($issueId.ToString())
        $state.counters.processed = [long]$state.counters.processed + 1
        Save-State -State $state
        Write-Log -Level 'INFO' -Message ('معالجة قضية رقم ' + $issueNumber + ': ' + (Get-SafeDisplaySingleLine -Text ([string]$issue.title)))

        $command = $null
        try {
            $command = ([string]$issue.body) | ConvertFrom-Json
        }
        catch {
            Write-Log -Level 'ERROR' -Message ('جسم القضية ' + $issueNumber + ' ليس JSON صالحًا: ' + $_.Exception.Message)
            $command = $null
        }

        $issueAuthor = ''
        if ($null -ne $issue.user -and $null -ne $issue.user.login) { $issueAuthor = [string]$issue.user.login }
        # قائمة سماح المؤلف: لا يُقبل أي نوع رسالة (command/chat/code/file)
        # إلا من حساب المالك config.owner نفسه (مقارنة بلا حساسية لحالة
        # الأحرف). غيره: نتيجة rejected مسجلة وتُغلق القضية كغيرها،
        # ولا تنفيذ ولا حفظ ولا عرض كأمر. الاختبار المحلي لا يتأثر.
        if (-not [string]::Equals($issueAuthor, [string]$config.owner, [System.StringComparison]::OrdinalIgnoreCase)) {
            $rejectedType = ''
            if ($null -ne $command) { $rejectedType = [string](Get-CmdArg -CmdArgs $command -Name 'type' -DefaultValue '') }
            Write-Log -Level 'WARN' -Message ('رفض قضية ' + $issueNumber + ' من مؤلف غير المالك: ' + (Get-SafeDisplaySingleLine -Text $issueAuthor) + ' (المالك المسموح: ' + [string]$config.owner + ') - لا تنفيذ')
            $result = New-Result -Status 'rejected' -Action $rejectedType -Summary ('مؤلف القضية ليس مالك المستودع المسموح، رُفضت دون تنفيذ (المؤلف: ' + (Get-SafeDisplaySingleLine -Text $issueAuthor) + ')') -Data $null
        }
        else {
            $result = Process-Command -Command $command -WorkDir $workDir -Mode 'github' -ApprovalTimeoutSeconds ([long]$config.approvalTimeoutSeconds) -IssueNumber $issueNumber -IssueAuthor $issueAuthor
        }
        $state.counters[[string]$result.status] = [long]$state.counters[[string]$result.status] + 1
        Save-State -State $state

        $commentOk = $false
        try {
            $commentPath = '/repos/' + [string]$config.owner + '/' + [string]$config.repo + '/issues/' + $issueNumber + '/comments'
            [void](Invoke-GitHubApi -Method 'Post' -Path $commentPath -Token $token -Body @{ body = (Get-ResultCommentBody -Result $result) })
            $commentOk = $true
            Write-Log -Level 'INFO' -Message ('نُشرت النتيجة تعليقًا على القضية ' + $issueNumber)
        }
        catch {
            Write-Log -Level 'ERROR' -Message ('فشل نشر تعليق النتيجة على القضية ' + $issueNumber + ': ' + $_.Exception.Message + ' - القضية تبقى مفتوحة ولن تُعاد معالجتها')
        }

        if ($commentOk) {
            try {
                $closePath = '/repos/' + [string]$config.owner + '/' + [string]$config.repo + '/issues/' + $issueNumber
                [void](Invoke-GitHubApi -Method 'Patch' -Path $closePath -Token $token -Body @{ state = 'closed' })
                Write-Log -Level 'INFO' -Message ('أُغلقت القضية ' + $issueNumber)
            }
            catch {
                Write-Log -Level 'ERROR' -Message ('فشل إغلاق القضية ' + $issueNumber + ': ' + $_.Exception.Message + ' - معرفها محفوظ فلن تُعاد معالجتها')
            }
        }
    }
}

# ---------- أوضاع التشغيل ----------

function Invoke-Setup {
    Write-Host 'إعداد Dan Channel'
    Write-Host 'ملاحظة: أنشئ أولًا مستودعًا خاصًا وتوكنًا دقيقًا (fine-grained) لهذا المستودع فقط بصلاحية Issues قراءة وكتابة.'
    $owner = Read-Host 'مالك المستودع على GitHub (owner)'
    $repo = Read-Host 'اسم المستودع [dan-channel]'
    if ([string]::IsNullOrWhiteSpace($repo)) { $repo = 'dan-channel' }
    $workDir = Read-Host 'مجلد العمل (سجن المسارات) [D:\DanChannel]'
    if ([string]::IsNullOrWhiteSpace($workDir)) { $workDir = 'D:\DanChannel' }
    $pollText = Read-Host 'فاصل الفحص بالثواني [45]'
    if ([string]::IsNullOrWhiteSpace($pollText)) { $pollText = '45' }
    $pollSeconds = [long]$pollText
    if ($pollSeconds -lt 15 -or $pollSeconds -gt 3600) { throw 'فاصل الفحص يجب أن يكون بين 15 و3600 ثانية' }

    if ($owner -notmatch '^[A-Za-z0-9_.-]+$') { throw 'اسم المالك غير صالح' }
    if ($repo -notmatch '^[A-Za-z0-9_.-]+$') { throw 'اسم المستودع غير صالح' }

    Assert-WorkDirSafe -WorkDir $workDir.Trim()
    if (-not (Test-Path -LiteralPath $workDir)) {
        [void](New-Item -ItemType Directory -Path $workDir -Force)
        Write-Log -Level 'INFO' -Message ('أُنشئ مجلد العمل: ' + $workDir)
    }

    $secureToken = Read-Host 'الصق التوكن (لن يظهر ولن يُسجل)' -AsSecureString
    if ($secureToken.Length -eq 0) { throw 'التوكن فارغ، لم يُحفظ شيء' }
    Save-Token -SecureToken $secureToken

    $config = [ordered]@{
        v = 1
        owner = $owner.Trim()
        repo = $repo.Trim()
        workdir = $workDir.Trim()
        pollSeconds = $pollSeconds
        approvalTimeoutSeconds = 120
    }
    Write-Utf8File -Path $script:ConfigPath -Text (ConvertTo-Json -InputObject $config -Depth 4)
    Write-Log -Level 'INFO' -Message ('حُفظ الإعداد في config.json (دون أي سر) والتوكن مشفرًا في token.dpapi')
    Write-Host 'تم الإعداد. جرّب دورة واحدة بوضع -Once ثم الحلقة بوضع -Loop'
}

function Invoke-SelfTestLocal {
    $workDir = Join-Path $script:ScriptDir 'work'
    $inbox = Join-Path $script:ScriptDir 'selftest-inbox'
    $outbox = Join-Path $script:ScriptDir 'selftest-outbox'
    $doneDir = Join-Path $script:ScriptDir 'selftest-done'
    foreach ($dir in @($workDir, $inbox, $outbox, $doneDir)) {
        if (-not (Test-Path -LiteralPath $dir)) {
            [void](New-Item -ItemType Directory -Path $dir -Force)
        }
    }
    $samplePath = Join-Path $workDir 'sample.txt'
    if (-not (Test-Path -LiteralPath $samplePath)) {
        Write-Utf8File -Path $samplePath -Text 'ملف عينة لاختبار Dan Channel المحلي'
    }
    $deleteMePath = Join-Path $workDir 'sample-delete-me.txt'
    if (-not (Test-Path -LiteralPath $deleteMePath)) {
        Write-Utf8File -Path $deleteMePath -Text 'هذا الملف يجب أن يبقى: الحذف الحساس يُرفض تلقائيًا في الاختبار المحلي'
    }

    $inboxFiles = @(Get-ChildItem -LiteralPath $inbox -Filter '*.json' -File)
    $outboxFiles = @(Get-ChildItem -LiteralPath $outbox -Filter '*.json' -File)
    if ($inboxFiles.Count -eq 0 -and $outboxFiles.Count -eq 0) {
        Write-Log -Level 'INFO' -Message 'أول تشغيل محلي: إنشاء أوامر عينة في selftest-inbox'
        Write-Utf8File -Path (Join-Path $inbox '01-ping.json') -Text '{"v":1,"type":"command","action":"ping","args":{}}'
        Write-Utf8File -Path (Join-Path $inbox '02-list.json') -Text '{"v":1,"type":"command","action":"list","args":{"path":"."}}'
        Write-Utf8File -Path (Join-Path $inbox '03-delete-sensitive.json') -Text '{"v":1,"type":"command","action":"delete","args":{"path":"sample-delete-me.txt"}}'
        Write-Utf8File -Path (Join-Path $inbox '04-chat.json') -Text '{"v":1,"type":"chat","text":"رسالة كلام عادي للعرض فقط"}'
        # عينة file حساسة: تُرفض تلقائيًا في الوضع المحلي دون -ApproveSensitiveForTest،
        # فلا يُحفظ شيء في work\inbox بالتشغيل الافتراضي
        Write-Utf8File -Path (Join-Path $inbox '05-file-sensitive.json') -Text '{"v":1,"type":"file","name":"selftest-file.txt","size":5,"contentBase64":"aGVsbG8="}'
        $inboxFiles = @(Get-ChildItem -LiteralPath $inbox -Filter '*.json' -File)
    }

    if ($inboxFiles.Count -eq 0) {
        Write-Log -Level 'INFO' -Message 'لا أوامر في selftest-inbox. ضع ملفات JSON هناك وأعد التشغيل.'
        return
    }

    foreach ($file in @($inboxFiles | Sort-Object Name)) {
        Write-Log -Level 'INFO' -Message ('اختبار محلي: معالجة ' + $file.Name)
        $command = $null
        try {
            $command = (Read-Utf8File -Path $file.FullName) | ConvertFrom-Json
        }
        catch {
            Write-Log -Level 'ERROR' -Message ('ملف الأمر ' + $file.Name + ' ليس JSON صالحًا: ' + $_.Exception.Message)
            $command = $null
        }
        $result = Process-Command -Command $command -WorkDir $workDir -Mode 'local' -ApproveSensitive:$ApproveSensitiveForTest -ApprovalTimeoutSeconds 0
        $resultName = [System.IO.Path]::GetFileNameWithoutExtension($file.Name) + '.result.json'
        Write-Utf8File -Path (Join-Path $outbox $resultName) -Text (ConvertTo-Json -InputObject $result -Depth 8)
        $donePath = Join-Path $doneDir $file.Name
        if (Test-Path -LiteralPath $donePath) {
            $stamp = (Get-Date).ToString('yyyyMMddHHmmss')
            $donePath = Join-Path $doneDir ([System.IO.Path]::GetFileNameWithoutExtension($file.Name) + '.' + $stamp + '.json')
        }
        Move-Item -LiteralPath $file.FullName -Destination $donePath
        Write-Log -Level 'INFO' -Message ('النتيجة في selftest-outbox\' + $resultName + ' والحالة: ' + $result.status)
    }
    Write-Host 'انتهى الاختبار المحلي. النتائج في مجلد selftest-outbox بجوار السكريبت.'
}

function Invoke-Loop {
    $config = Load-Config
    $pollSeconds = [long]$config.pollSeconds
    Write-Log -Level 'INFO' -Message ('بدء حلقة الفحص كل ' + $pollSeconds + ' ثانية. للإيقاف اضغط Ctrl+C')
    $errorStreak = [long]0
    while ($true) {
        try {
            Poll-Once
            $errorStreak = [long]0
            Start-Sleep -Seconds $pollSeconds
        }
        catch {
            $errorStreak = $errorStreak + 1
            $backoff = $pollSeconds * [Math]::Pow(2, [Math]::Min($errorStreak, 4))
            if ($backoff -gt 600) { $backoff = 600 }
            Write-Log -Level 'ERROR' -Message ('خطأ في دورة الفحص (مرة ' + $errorStreak + '): ' + $_.Exception.Message + ' - انتظار ' + $backoff + ' ثانية قبل المحاولة التالية')
            Start-Sleep -Seconds $backoff
        }
    }
}

# ---------- نقطة البداية ----------

$modeCount = 0
if ($Setup) { $modeCount = $modeCount + 1 }
if ($Once) { $modeCount = $modeCount + 1 }
if ($Loop) { $modeCount = $modeCount + 1 }
if ($SelfTestLocal) { $modeCount = $modeCount + 1 }

try {
    if ($ApproveSensitiveForTest -and -not $SelfTestLocal) {
        throw 'مفتاح -ApproveSensitiveForTest مسموح فقط مع -SelfTestLocal'
    }
    if ($modeCount -ne 1) {
        Write-Host 'Dan Channel core v1.1 - اختر وضعًا واحدًا بالضبط:'
        Write-Host '  -SelfTestLocal   اختبار محلي دون شبكة (ابدأ به)'
        Write-Host '  -Setup           إعداد المستودع ومجلد العمل والتوكن'
        Write-Host '  -Once            دورة فحص واحدة من GitHub'
        Write-Host '  -Loop            فحص متكرر'
        exit 1
    }
    if ($Setup) { Invoke-Setup }
    elseif ($Once) { Poll-Once }
    elseif ($Loop) { Invoke-Loop }
    elseif ($SelfTestLocal) { Invoke-SelfTestLocal }
}
catch {
    Write-Log -Level 'ERROR' -Message ('توقف بخطأ: ' + $_.Exception.Message)
    exit 1
}
