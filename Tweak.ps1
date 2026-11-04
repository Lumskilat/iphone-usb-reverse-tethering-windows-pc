param([switch]$Revert)

$lan  = 'Ethernet'      # adapter Realtek (LAN ke router)
$kws  = 'Energy Efficient Ethernet','Green Ethernet','Power Saving Mode','Advanced EEE'
$base = 'HKLM:\SYSTEM\CurrentControlSet\Control\Class\{4d36e972-e325-11ce-bfc1-08002be10318}'

function Get-RealtekKeys {
    Get-ChildItem $base -ErrorAction SilentlyContinue | Where-Object {
        (Get-ItemProperty $_.PSPath -ErrorAction SilentlyContinue).DriverDesc -like '*Realtek PCIe GbE*'
    }
}

if (-not $Revert) {
    # 1. Power plan High performance
    powercfg /setactive SCHEME_MIN

    # 2. Matikan USB selective suspend
    powercfg /setacvalueindex SCHEME_CURRENT 2a737441-1930-4402-8d77-b2bebba308a3 48e6b7a6-50f5-4782-a5d4-53bb8f07e226 0
    powercfg /setactive SCHEME_CURRENT

    # 3. Cegah Windows mematikan adapter LAN untuk hemat daya
    Get-RealtekKeys | ForEach-Object { Set-ItemProperty $_.PSPath -Name PnPCapabilities -Value 24 -Type DWord }

    # 4. LAN Realtek: matikan fitur hemat daya (nama bisa beda per driver)
    foreach ($kw in $kws) {
        Get-NetAdapterAdvancedProperty -Name $lan -ErrorAction SilentlyContinue |
            Where-Object DisplayName -like "*$kw*" |
            ForEach-Object { Set-NetAdapterAdvancedProperty -Name $lan -DisplayName $_.DisplayName -DisplayValue 'Disabled' -ErrorAction SilentlyContinue }
    }

    # 5. LAN jadi rute utama
    Set-NetIPInterface -InterfaceAlias $lan -InterfaceMetric 5

    Restart-NetAdapter -Name $lan
    Write-Host 'Tweak diterapkan.' -ForegroundColor Green
}
else {
    powercfg /setactive SCHEME_BALANCED
    Get-RealtekKeys | ForEach-Object { Remove-ItemProperty $_.PSPath -Name PnPCapabilities -ErrorAction SilentlyContinue }
    foreach ($kw in $kws) {
        Get-NetAdapterAdvancedProperty -Name $lan -ErrorAction SilentlyContinue |
            Where-Object DisplayName -like "*$kw*" |
            ForEach-Object { Reset-NetAdapterAdvancedProperty -Name $lan -DisplayName $_.DisplayName -ErrorAction SilentlyContinue }
    }
    Set-NetIPInterface -InterfaceAlias $lan -AutomaticMetric Enabled
    Restart-NetAdapter -Name $lan
    Write-Host 'Pengaturan dikembalikan.' -ForegroundColor Yellow
}