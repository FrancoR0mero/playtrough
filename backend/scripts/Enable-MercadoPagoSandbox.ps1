[CmdletBinding(DefaultParameterSetName = 'Checkout')]
param(
    [Parameter(Mandatory, ParameterSetName = 'Webhook')]
    [switch]$WebhookOnly,

    [Parameter(Mandatory, ParameterSetName = 'Return')]
    [uri]$ReturnUrl
)

$ErrorActionPreference = 'Stop'
$project = Join-Path $PSScriptRoot '../src/Playtrough.Api/Playtrough.Api.csproj'

function Read-PrivateValue([string]$Prompt) {
    $value = Read-Host -Prompt $Prompt -AsSecureString
    try {
        return [System.Net.NetworkCredential]::new('', $value).Password
    } finally {
        $value.Dispose()
    }
}

$settings = @{}
try {
    if ($PSCmdlet.ParameterSetName -eq 'Return') {
        if (!$ReturnUrl.IsAbsoluteUri -or $ReturnUrl.Scheme -ne 'https' -or $ReturnUrl.IsLoopback -or
            $ReturnUrl.AbsolutePath -cne '/subscription' -or $ReturnUrl.Query -or $ReturnUrl.Fragment -or $ReturnUrl.UserInfo) {
            throw 'Ingresá una URL HTTPS de retorno que termine en /subscription.'
        }
        $settings['SubscriptionCheckout:ReturnUrl'] = $ReturnUrl.AbsoluteUri
    } elseif ($WebhookOnly) {
        $signature = (Read-PrivateValue 'Clave de firma del webhook de prueba').Trim()
        if ([string]::IsNullOrWhiteSpace($signature)) {
            throw 'Ingresá la clave de firma que muestra Mercado Pago en Webhooks.'
        }
        $settings['SubscriptionCheckout:WebhookSecret'] = $signature
    } else {
        $testToken = (Read-PrivateValue 'Access Token de prueba de Suscripciones').Trim()
        if ($testToken.Length -gt 512 -or $testToken -cnotmatch '\A(?:TEST-|APP_USR-)[A-Za-z0-9_-]+\z') {
            throw 'Ingresá un Access Token de prueba de Mercado Pago.'
        }
        if ($testToken.StartsWith('APP_USR-', [StringComparison]::Ordinal)) {
            try {
                $headers = @{ Authorization = "Bearer $testToken" }
                $seller = Invoke-RestMethod -Uri 'https://api.mercadopago.com/users/me' -Method Get -MaximumRedirection 0 -TimeoutSec 10 -Headers $headers
            } catch {
                throw 'Mercado Pago no pudo verificar la cuenta vendedora. Revisá el token y la conexión.'
            }
            if ($seller.id -le 0 -or $seller.tags -cnotcontains 'test_user') {
                throw 'El token APP_USR debe pertenecer a una cuenta vendedora de prueba.'
            }
        }
        $settings['SubscriptionCheckout:AccessToken'] = $testToken
        $settings['SubscriptionCheckout:ReturnUrl'] = 'http://localhost:4200/subscription'
        $settings['SubscriptionCheckout:Enabled'] = 'true'
    }

    $settings | ConvertTo-Json -Compress | dotnet user-secrets set --project $project | Out-Null
    if ($LASTEXITCODE -ne 0) {
        throw 'No se pudo guardar la configuración en User Secrets.'
    }
    Write-Host 'Configuración de prueba guardada. Reiniciá la API para aplicarla.'
} finally {
    $settings.Clear()
    Remove-Variable testToken, signature, headers -ErrorAction SilentlyContinue
}
