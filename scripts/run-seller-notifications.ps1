param(
    [switch]$CheckOnly,
    [string]$ContentRoot = (Join-Path (Split-Path $PSScriptRoot -Parent) 'httpdocs')
)
$ErrorActionPreference = 'Stop'
$lock = $null
try {
    $settingsPath = Join-Path $PSScriptRoot 'notifications.json'
    $settings = Get-Content -LiteralPath $settingsPath -Raw | ConvertFrom-Json
    $content = (Resolve-Path -LiteralPath $ContentRoot).Path
    $assembly = Join-Path $content 'Window.Web.dll'
    $dotnet = Join-Path $env:ProgramFiles 'dotnet/dotnet.exe'
    if (!(Test-Path -LiteralPath $assembly) -or !(Test-Path -LiteralPath $dotnet)) { throw 'Required executable missing' }
    [xml]$config = Get-Content -LiteralPath (Join-Path $content 'web.config') -Raw
    $variables = @{}
    foreach ($item in $config.SelectNodes('//aspNetCore/environmentVariables/environmentVariable')) {
        $variables[$item.GetAttribute('name')] = $item.GetAttribute('value')
    }
    foreach ($required in @('ConnectionStrings__WindowConnection', 'kavenegar__recoveryApiKey')) {
        if ([string]::IsNullOrWhiteSpace($variables[$required])) { throw 'Required private setting missing' }
        [Environment]::SetEnvironmentVariable($required, $variables[$required], 'Process')
    }
    $kinds = @('SellerRegisteredAdmin', 'SellerReviewRequestedAdmin', 'SubscriptionExpiringSeller', 'SubscriptionExpiredSeller')
    foreach ($kind in $kinds) {
        $item = $settings.Templates.$kind
        if ($null -eq $item -or $item.Enabled -isnot [bool]) { throw 'Invalid notification setting' }
        if ($item.Enabled -and [string]::IsNullOrWhiteSpace($item.Template)) { throw 'Enabled template has no name' }
        [Environment]::SetEnvironmentVariable("SmsNotifications__${kind}__Enabled", $item.Enabled.ToString(), 'Process')
        [Environment]::SetEnvironmentVariable("SmsNotifications__${kind}__Template", [string]$item.Template, 'Process')
    }
    [Environment]::SetEnvironmentVariable('SmsNotifications__WorkerEnabled', 'false', 'Process')
    [Environment]::SetEnvironmentVariable('ASPNETCORE_ENVIRONMENT', 'Production', 'Process')
    if ($CheckOnly) {
        Write-Output "READY: runtime, deployed assembly, private settings and template configuration; zone=$([TimeZoneInfo]::Local.Id); masterSwitch=$($settings.Enabled). No database access or SMS."
        exit 0
    }
    if ($settings.Enabled -isnot [bool]) { throw 'Invalid master switch' }
    if (!$settings.Enabled) { Write-Output 'DISABLED: awaiting provider approval; no database access or SMS.'; exit 0 }
    try { $lock = [IO.File]::Open((Join-Path $PSScriptRoot 'runner.lock'), 'OpenOrCreate', 'ReadWrite', 'None') }
    catch [IO.IOException] { Write-Output 'SKIPPED: previous runner still active.'; exit 0 }
    $started = [DateTimeOffset]::UtcNow
    $process = Start-Process -FilePath $dotnet -ArgumentList ('"' + $assembly + '" --notifications-once=true') -WorkingDirectory $content -NoNewWindow -Wait -PassThru -RedirectStandardOutput (Join-Path $PSScriptRoot 'last-stdout.log') -RedirectStandardError (Join-Path $PSScriptRoot 'last-stderr.log')
    [ordered]@{ StartedUtc=$started.ToString('O'); FinishedUtc=[DateTimeOffset]::UtcNow.ToString('O'); ExitCode=$process.ExitCode } | ConvertTo-Json | Set-Content -LiteralPath (Join-Path $PSScriptRoot 'last-run.json') -Encoding UTF8
    Write-Output "Notification runner finished; exit=$($process.ExitCode)."
    exit $process.ExitCode
}
catch {
    Write-Error ('Notification runner failed: ' + $_.Exception.GetType().Name)
    exit 1
}
finally { if ($null -ne $lock) { $lock.Dispose() } }
