#Requires -Version 5.1
param([switch]$CheckOnly, [ValidateSet('All','Apps','Widgets','Proxy','Power','Privacy','Computer','Search')][string]$Scope = 'All', [switch]$Confirmed, [string]$ReportPath)

$encoding = [Text.UTF8Encoding]::new($false)
if ($ReportPath) {
    $script:wire = [IO.StreamWriter]::new($ReportPath, $false, $encoding)
} else {
    $script:wire = [IO.StreamWriter]::new([Console]::OpenStandardOutput(), $encoding)
}
$script:wire.AutoFlush = $true
function Write-Host {
    param([string]$Object, [ConsoleColor]$ForegroundColor, [switch]$NoNewline)
    if ($NoNewline) { $script:wire.Write($Object) } else { $script:wire.WriteLine($Object) }
}

function Read-Host([string]$Prompt) {
    $script:wire.Write($Prompt + ': ')
    [string][Console]::ReadLine()
}

$ErrorActionPreference = 'Stop'
$script:Step = 0
$script:Counts = @{ OK = 0; SKIP = 0; CHECK = 0; FAIL = 0 }
$identity = [Security.Principal.WindowsIdentity]::GetCurrent()
$principal = New-Object Security.Principal.WindowsPrincipal($identity)
$isAdmin = $principal.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)
$currentVersion = Get-ItemProperty 'HKLM:\SOFTWARE\Microsoft\Windows NT\CurrentVersion'
$isWorkstation = (Get-ItemProperty 'HKLM:\SYSTEM\CurrentControlSet\Control\ProductOptions').ProductType -eq 'WinNT'
if ([int]$currentVersion.CurrentBuildNumber -lt 22000 -or -not $isWorkstation) {
    Write-Host '이 프로그램은 Windows 11에서 실행할 수 있습니다.' -ForegroundColor Red
    exit 2
}

function Invoke-Step([string]$Title, [scriptblock]$Action) {
    $script:Step++
    $label = "[Step $script:Step] $Title "
    Write-Host ($label + ('.' * [Math]::Max(4, 57 - $label.Length))) -NoNewline
    try {
        $result = & $Action
    } catch {
        $result = @{ Status = 'FAIL'; Detail = $_.Exception.Message }
    }
    $script:Counts[$result.Status]++
    $color = @{ OK = 'Green'; SKIP = 'DarkGray'; CHECK = 'Yellow'; FAIL = 'Red' }[$result.Status]
    Write-Host (" [{0}]" -f $result.Status) -ForegroundColor $color
    if ($result.Detail) { Write-Host ("         " + $result.Detail) -ForegroundColor $color }
}

function Read-RegistryValue([string]$Path, [string]$Name) {
    if (Test-Path -LiteralPath $Path) {
        (Get-Item -LiteralPath $Path).GetValue($Name)
    }
}

function Disable-RegistrySetting([string]$Path, [string]$Name, $OffValue, [string]$Type, [switch]$Machine) {
    if ((Read-RegistryValue $Path $Name) -eq $OffValue) {
        return @{ Status = 'SKIP'; Detail = '이미 꺼져 있습니다.' }
    }
    if ($CheckOnly) { return @{ Status = 'CHECK'; Detail = '끄기 대상입니다.' } }
    if ($Machine -and -not $isAdmin) {
        $command = @"
`$ErrorActionPreference = 'Stop'
try {
    `$identity = [Security.Principal.WindowsIdentity]::GetCurrent()
    if (`$identity.User.Value -ne '$($identity.User.Value)') { exit 2 }
    `$null = New-ItemProperty -LiteralPath '$Path' -Name '$Name' -Value $OffValue -PropertyType '$Type' -Force
    exit 0
} catch { exit 1 }
"@
        $encoded = [Convert]::ToBase64String([Text.Encoding]::Unicode.GetBytes($command))
        $process = Start-Process -FilePath (Join-Path $PSHOME 'powershell.exe') -Verb RunAs -WindowStyle Hidden -Wait -PassThru -ArgumentList '-NoProfile', '-NonInteractive', '-EncodedCommand', $encoded
        if ($process.ExitCode -eq 2) { throw '현재 Windows 계정과 다른 계정으로 관리자 권한을 승인했습니다.' }
        if ($process.ExitCode -ne 0) { throw '관리자 권한으로 빠른 시작 설정을 변경하지 못했습니다.' }
    } else {
        $null = New-ItemProperty -LiteralPath $Path -Name $Name -Value $OffValue -PropertyType $Type -Force
    }
    if ((Read-RegistryValue $Path $Name) -ne $OffValue) { throw '변경된 값을 확인하지 못했습니다.' }
    @{ Status = 'OK'; Detail = '끄기 값을 확인했습니다.' }
}

function Find-App([string]$Pattern) {
    Get-AppxPackage -Name $Pattern -PackageTypeFilter Main,Bundle |
        Sort-Object -Property @{ Expression = 'IsBundle'; Descending = $true }, PackageFullName
}

function Remove-InstalledApp([string]$Pattern) {
    $packages = @(Find-App $Pattern)
    if ($packages.Count -eq 0) {
        return @{ Status = 'SKIP'; Detail = '현재 사용자에게 설치되어 있지 않습니다.' }
    }
    $protected = @($packages | Where-Object NonRemovable | Select-Object -ExpandProperty Name -Unique)
    $packages = @($packages | Where-Object { -not $_.NonRemovable })
    $protectedDetail = ''
    if ($protected.Count) { $protectedDetail = 'Windows에서 제거를 제한한 패키지: ' + ($protected -join ', ') }
    if (-not $packages.Count) { return @{ Status = 'SKIP'; Detail = $protectedDetail } }
    $names = ($packages.Name | Sort-Object -Unique) -join ', '
    if ($protectedDetail) { $names += ' / ' + $protectedDetail }
    if ($CheckOnly) { return @{ Status = 'CHECK'; Detail = $names } }
    $errors = @()
    foreach ($package in $packages) {
        try {
            if (@(Find-App $package.Name | Where-Object PackageFullName -eq $package.PackageFullName).Count) {
                Remove-AppxPackage -Package $package.PackageFullName
            }
        } catch {
            $errors += $_.Exception.Message
        }
    }
    $remaining = @(Find-App $Pattern | Where-Object { -not $_.NonRemovable })
    if ($remaining.Count) { throw ("남은 패키지: " + ($remaining.Name -join ', ') + '. ' + ($errors -join ' | ')) }
    @{ Status = 'OK'; Detail = $names }
}

$proxySource = @"
using System;
using System.ComponentModel;
using System.Runtime.InteropServices;

public static class WindowsOptimizerProxy {
    private const int PerConnectionOption = 75;
    private const int Flags = 1;
    private const int FlagsUi = 10;

    [StructLayout(LayoutKind.Sequential)]
    private struct Option {
        public int Kind;
        public IntPtr Value;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct OptionList {
        public int Size;
        public IntPtr Connection;
        public int Count;
        public int Error;
        public IntPtr Options;
    }

    [DllImport("wininet.dll", EntryPoint = "InternetQueryOptionW", SetLastError = true)]
    private static extern bool Query(IntPtr handle, int option, ref OptionList buffer, ref int size);

    [DllImport("wininet.dll", EntryPoint = "InternetSetOptionW", SetLastError = true)]
    private static extern bool Set(IntPtr handle, int option, ref OptionList buffer, int size);

    [DllImport("wininet.dll", EntryPoint = "InternetSetOptionW", SetLastError = true)]
    private static extern bool Notify(IntPtr handle, int option, IntPtr buffer, int size);

    public static int GetFlags() { return UseOption(false, FlagsUi, 0); }

    public static void SetFlags(int value) {
        UseOption(true, Flags, value);
        if (!Notify(IntPtr.Zero, 39, IntPtr.Zero, 0))
            throw new Win32Exception(Marshal.GetLastWin32Error());
        if (!Notify(IntPtr.Zero, 37, IntPtr.Zero, 0))
            throw new Win32Exception(Marshal.GetLastWin32Error());
    }

    private static int UseOption(bool write, int kind, int value) {
        // The native union also contains a FILETIME, so it needs eight bytes on x86.
        int unionOffset = IntPtr.Size == 8 ? 8 : 4;
        int optionSize = Math.Max(Marshal.SizeOf(typeof(Option)), unionOffset + 8);
        IntPtr memory = Marshal.AllocHGlobal(optionSize);
        try {
            for (int i = 0; i < optionSize; i++) Marshal.WriteByte(memory, i, 0);
            Marshal.WriteInt32(memory, kind);
            Marshal.WriteInt32(memory, unionOffset, value);
            int size = Marshal.SizeOf(typeof(OptionList));
            OptionList list = new OptionList { Size = size, Count = 1, Options = memory };
            bool ok = write
                ? Set(IntPtr.Zero, PerConnectionOption, ref list, size)
                : Query(IntPtr.Zero, PerConnectionOption, ref list, ref size);
            if (!ok) throw new Win32Exception(Marshal.GetLastWin32Error());
            return Marshal.ReadInt32(memory, unionOffset);
        } finally {
            Marshal.FreeHGlobal(memory);
        }
    }
}
"@

if ($Scope -eq 'Computer') {
    Invoke-Step '호스트 이름' {
        @{ Status = 'OK'; Detail = [Environment]::MachineName }
    }
    Invoke-Step '사용자' {
        @{ Status = 'OK'; Detail = $identity.Name }
    }
    Invoke-Step '메인보드' {
        $boards = @(Get-CimInstance -ClassName Win32_BaseBoard)
        if (-not $boards.Count) { throw '메인보드 정보를 찾을 수 없습니다.' }
        @{ Status = 'OK'; Detail = (($boards | ForEach-Object { "$($_.Manufacturer) $($_.Product)".Trim() }) -join ' / ') }
    }
    Invoke-Step 'BIOS/UEFI 펌웨어' {
        $bios = Get-CimInstance -ClassName Win32_BIOS | Select-Object -First 1
        if (-not $bios -or -not $bios.SMBIOSBIOSVersion) {
            return @{ Status = 'CHECK'; Detail = 'Windows에서 펌웨어 버전을 확인할 수 없습니다.' }
        }
        $detail = "$($bios.Manufacturer) $($bios.SMBIOSBIOSVersion)".Trim()
        if ($bios.ReleaseDate) { $detail += ' · ' + $bios.ReleaseDate.ToString('yyyy-MM-dd') }
        @{ Status = 'OK'; Detail = $detail }
    }
    Invoke-Step 'RAM' {
        $modules = @(Get-CimInstance -ClassName Win32_PhysicalMemory)
        if (-not $modules.Count) { throw 'RAM 정보를 찾을 수 없습니다.' }
        $total = ($modules | Measure-Object -Property Capacity -Sum).Sum
        $detail = '{0:0.##} GiB · 모듈 {1}개' -f ($total / 1GB), $modules.Count
        $rates = @($modules | ForEach-Object { $_.ConfiguredClockSpeed } | Where-Object { $_ -gt 0 } | Sort-Object -Unique)
        if ($rates.Count) {
            $detail += ' · 현재 설정 속도 ' + (($rates | ForEach-Object { "$_ MT/s" }) -join ', ')
            if (@($modules | Where-Object { -not $_.ConfiguredClockSpeed }).Count) { $detail += ' (일부 모듈 확인 불가)' }
        } else {
            $detail += ' · 현재 설정 속도 확인 불가'
        }
        @{ Status = 'OK'; Detail = $detail }
    }
    Invoke-Step 'CPU' {
        $processors = @(Get-CimInstance -ClassName Win32_Processor)
        if (-not $processors.Count) { throw 'CPU 정보를 찾을 수 없습니다.' }
        @{ Status = 'OK'; Detail = (($processors | ForEach-Object {
            '{0} · {1}코어 / {2}논리 프로세서' -f $_.Name.Trim(), $_.NumberOfCores, $_.NumberOfLogicalProcessors
        }) -join ' / ') }
    }
}
else {
Write-Host ('#' * 72) -ForegroundColor Cyan
Write-Host '                       Windows 11 최적화 안내' -ForegroundColor Cyan
Write-Host ('#' * 72) -ForegroundColor Cyan
Write-Host ("Windows 계정: " + $identity.Name)
if ($CheckOnly) {
    Write-Host '점검 모드입니다. 앱과 설정을 읽기만 합니다.' -ForegroundColor Cyan
} else {
    Write-Host '현재 사용자의 대상 앱을 제거하고 Windows 설정을 변경합니다.'
    if (-not $isAdmin) {
        Write-Host '빠른 시작이 켜져 있으면 변경 단계에서 관리자 권한을 요청합니다.' -ForegroundColor Yellow
    }
    if (-not $Confirmed -and (Read-Host '진행할까요? (y/N)').Trim() -ne 'y') {
        Write-Host '작업을 취소했습니다.'
        exit 0
    }
}
Write-Host ''

if ($Scope -in 'All','Widgets') {
Invoke-Step '작업 표시줄 위젯 끄기' {
    if (-not @(Find-App 'MicrosoftWindows.Client.WebExperience').Count) {
        return @{ Status = 'SKIP'; Detail = 'Windows Web Experience Pack이 설치되어 있지 않습니다.' }
    }
    $policy = 'HKLM:\SOFTWARE\Policies\Microsoft\Dsh'
    if ((Read-RegistryValue $policy 'AllowNewsAndInterests') -eq 0) {
        return @{ Status = 'SKIP'; Detail = 'Windows 정책에서 위젯이 꺼져 있습니다.' }
    }
    $path = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced'
    Disable-RegistrySetting $path 'TaskbarDa' 0 'DWord'
}
}

if ($Scope -in 'All','Widgets') {
    Invoke-Step 'Windows Web Experience Pack 제거' { Remove-InstalledApp 'MicrosoftWindows.Client.WebExperience' }

    $lockScreenPath = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Lock Screen'
    $lockScreenSettings = @(
        @{ Title = '잠금 화면 위젯 끄기'; Name = 'LockScreenWidgetsEnabled' }
        @{ Title = '잠금 화면에 사용할 위젯 제안 끄기'; Name = 'LockScreenWidgetsSystemCurationEnabled' }
    )
    foreach ($setting in $lockScreenSettings) {
        Invoke-Step $setting.Title {
            if (-not $CheckOnly -and -not (Test-Path -LiteralPath $lockScreenPath)) {
                $null = New-Item -Path $lockScreenPath -Force
            }
            Disable-RegistrySetting $lockScreenPath $setting.Name 0 'DWord'
        }
    }
}

if ($Scope -in 'All','Apps') {
$appSteps = @(
    @{ Title = 'Xbox Game Bar 제거'; Name = 'Microsoft.XboxGamingOverlay' }
    @{ Title = 'Xbox 관련 앱 제거'; Name = '*Xbox*' }
    @{ Title = 'Clipchamp 제거'; Name = 'Clipchamp.Clipchamp' }
    @{ Title = '날씨 앱 제거'; Name = 'Microsoft.BingWeather' }
    @{ Title = '뉴스 앱 제거'; Name = 'Microsoft.BingNews' }
    @{ Title = '지도 앱 제거'; Name = 'Microsoft.WindowsMaps' }
    @{ Title = '피드백 허브 제거'; Name = 'Microsoft.WindowsFeedbackHub' }
    @{ Title = 'Microsoft Bing 제거'; Name = 'Microsoft.BingSearch' }
)
foreach ($app in $appSteps) {
    Invoke-Step $app.Title { Remove-InstalledApp $app.Name }
}
}

if ($Scope -in 'All','Proxy') {
Invoke-Step '프록시 확인 및 자동 검색 끄기' {
    if (-not ('WindowsOptimizerProxy' -as [type])) { Add-Type -TypeDefinition $proxySource }
    $flags = [WindowsOptimizerProxy]::GetFlags()
    $autoDetect = 8
    $detail = "수동 프록시: $(if ($flags -band 2) {'켜짐'} else {'꺼짐'}) / 설정 스크립트: $(if ($flags -band 4) {'켜짐'} else {'꺼짐'})"
    if (-not ($flags -band $autoDetect)) {
        return @{ Status = 'SKIP'; Detail = "자동 검색이 이미 꺼져 있습니다. $detail" }
    }
    if ($CheckOnly) { return @{ Status = 'CHECK'; Detail = "자동 검색이 켜져 있습니다. $detail" } }
    $newFlags = $flags -band (-bnot $autoDetect)
    if (-not ($newFlags -band 7)) { $newFlags = $newFlags -bor 1 }
    [WindowsOptimizerProxy]::SetFlags($newFlags)
    $verified = [WindowsOptimizerProxy]::GetFlags()
    if (($verified -band $autoDetect) -or (($verified -band 6) -ne ($flags -band 6))) {
        throw '변경 후 프록시 상태가 예상과 다릅니다.'
    }
    @{ Status = 'OK'; Detail = "자동 검색을 껐습니다. $detail" }
}
}

if ($Scope -in 'All','Power') {
Invoke-Step '빠른 시작 끄기' {
    $power = 'HKLM:\SYSTEM\CurrentControlSet\Control\Power'
    if ((Read-RegistryValue $power 'HibernateEnabled') -eq 0) {
        return @{ Status = 'SKIP'; Detail = '최대 절전 기능이 꺼져 있어 빠른 시작을 사용할 수 없습니다.' }
    }
    if ((Read-RegistryValue 'HKLM:\SOFTWARE\Policies\Microsoft\Windows\System' 'HiberbootEnabled') -eq 1) {
        throw 'Windows 정책에서 빠른 시작을 사용하도록 지정했습니다.'
    }
    $path = 'HKLM:\SYSTEM\CurrentControlSet\Control\Session Manager\Power'
    Disable-RegistrySetting $path 'HiberbootEnabled' 0 'DWord' -Machine
}
}

if ($Scope -in 'All','Privacy') {
Invoke-Step '텍스트 및 이미지 생성 끄기' {
    $privacy = 'HKLM:\SOFTWARE\Policies\Microsoft\Windows\AppPrivacy'
    $policy = Read-RegistryValue $privacy 'LetAppsAccessSystemAIModels'
    if ($policy -eq 2) { return @{ Status = 'SKIP'; Detail = 'Windows 정책에서 사용을 차단했습니다.' } }
    if ($policy -eq 1) { throw 'Windows 정책에서 사용을 허용하도록 지정했습니다.' }
    $suffix = 'SOFTWARE\Microsoft\Windows\CurrentVersion\CapabilityAccessManager\ConsentStore\systemAIModels'
    $path = "HKCU:\$suffix"
    $state = Read-RegistryValue $path 'Value'
    if ($null -eq $state) { $state = Read-RegistryValue "HKLM:\$suffix" 'Value' }
    if ($state -eq 'Deny') { return @{ Status = 'SKIP'; Detail = '이미 꺼져 있습니다.' } }
    if ($state -ne 'Allow') {
        return @{ Status = 'CHECK'; Detail = '설정 > 개인정보 보호 및 보안 > 텍스트 및 이미지 생성에서 지원 여부와 상태를 확인하세요.' }
    }
    if (-not $CheckOnly -and -not (Test-Path -LiteralPath $path)) { $null = New-Item -Path $path -Force }
    Disable-RegistrySetting $path 'Value' 'Deny' 'String'
}
}

if ($Scope -in 'All','Search') {
    $searchPath = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\SearchSettings'
    $build = [int]$currentVersion.CurrentBuildNumber
    $revision = [int]$currentVersion.UBR
    # The suggested-results controls are rolling out on these servicing branches.
    $supportsSuggestions = (($build -in 26100,26200) -and $revision -ge 9278) -or
        ($build -eq 26300 -and $revision -ge 9550) -or
        ($build -eq 28000 -and $revision -ge 3086) -or $build -gt 28000

    $settings = @(
        @{ Title = '이 장치의 검색 기록 끄기'; Name = 'IsDeviceSearchHistoryEnabled' }
        @{ Title = '추천 검색 결과 · 웹 검색 끄기'; Name = 'IsWebSuggestionsEnabled'; Suggestion = $true }
        @{ Title = '추천 검색 결과 · Microsoft Store 끄기'; Name = 'IsStoreSuggestionsEnabled'; Suggestion = $true }
        @{ Title = '내 계정 검색 · Microsoft 계정 끄기'; Name = 'IsMSACloudSearchEnabled' }
        @{ Title = '내 계정 검색 · 회사 또는 학교 계정 끄기'; Name = 'IsAADCloudSearchEnabled' }
    )
    foreach ($setting in $settings) {
        Invoke-Step $setting.Title {
            $state = Read-RegistryValue $searchPath $setting.Name
            if ($setting.Suggestion -and $null -eq $state -and -not $supportsSuggestions) {
                return @{ Status = 'CHECK'; Detail = '이 Windows 빌드에서 스위치 지원을 확인할 수 없습니다. 설정 > 개인 정보 및 보안 > 검색을 확인하세요.' }
            }
            if (-not $CheckOnly -and -not (Test-Path -LiteralPath $searchPath)) {
                $null = New-Item -Path $searchPath -Force
            }
            Disable-RegistrySetting $searchPath $setting.Name 0 'DWord'
        }
    }
}

if ($Scope -in 'All','Search') {
    $userSettings = 'HKCU:\Software\Microsoft\Windows\CurrentVersion'
    $privacyPath = Join-Path $userSettings 'Privacy'
    $personalizedOffers = 'PersonalizedOffersEnabled'
    $legacyOffers = 'TailoredExperiencesWithDiagnosticDataEnabled'
    if ($null -eq (Read-RegistryValue $privacyPath $personalizedOffers) -and
        ([int]$currentVersion.CurrentBuildNumber -lt 26200 -or
        $null -ne (Read-RegistryValue $privacyPath $legacyOffers))) {
        $personalizedOffers = $legacyOffers
    }

    $offersSettings = @(
        @{ Title = '개인 설정 제안 끄기'; Path = $privacyPath; Name = $personalizedOffers; Off = 0 }
        @{ Title = '웹 사이트의 언어 목록 액세스 끄기'; Path = 'HKCU:\Control Panel\International\User Profile'; Name = 'HttpAcceptLanguageOptOut'; Off = 1 }
        @{ Title = '시작 및 검색 결과 개선 끄기'; Path = (Join-Path $userSettings 'Explorer\Advanced'); Name = 'Start_TrackProgs'; Off = 0 }
        @{ Title = '설정에 알림 표시 끄기'; Path = (Join-Path $userSettings 'SystemSettings\AccountNotifications'); Name = 'EnableAccountNotifications'; Off = 0 }
        @{ Title = '설정의 권장 사항 및 제안 끄기'; Path = (Join-Path $userSettings 'ContentDeliveryManager'); Name = 'SubscribedContent-338393Enabled'; Off = 0 }
        @{ Title = '광고 ID 끄기'; Path = (Join-Path $userSettings 'AdvertisingInfo'); Name = 'Enabled'; Off = 0 }
    )
    foreach ($setting in $offersSettings) {
        Invoke-Step $setting.Title {
            if (-not $CheckOnly -and -not (Test-Path -LiteralPath $setting.Path)) {
                $null = New-Item -Path $setting.Path -Force
            }
            Disable-RegistrySetting $setting.Path $setting.Name $setting.Off 'DWord'
        }
    }
}

}

Write-Host ''
$summaryColor = 'Green'
if ($script:Counts.CHECK) { $summaryColor = 'Yellow' }
if ($script:Counts.FAIL) { $summaryColor = 'Red' }
Write-Host ("결과  [ OK ] {0}   [SKIP] {1}   [CHECK] {2}   [FAIL] {3}" -f
    $script:Counts.OK, $script:Counts.SKIP, $script:Counts.CHECK, $script:Counts.FAIL) -ForegroundColor $summaryColor
if ($script:Counts.FAIL) { exit 1 }
if (-not $CheckOnly -and $script:Counts.CHECK) { exit 3 }
exit 0
