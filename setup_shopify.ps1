$shop = Read-Host 'Store domain, such as example.myshopify.com'
if ($shop -notmatch '^[a-zA-Z0-9][a-zA-Z0-9-]*\.myshopify\.com$') {
    throw 'Enter the actual myshopify.com domain.'
}

$clientId = Read-Host 'Shopify app Client ID'
$secureSecret = Read-Host 'Shopify app Client secret' -AsSecureString
$secret = [System.Net.NetworkCredential]::new('', $secureSecret).Password

try {
    $response = Invoke-RestMethod -Method Post `
        -Uri "https://$shop/admin/oauth/access_token" `
        -Body @{
            grant_type    = 'client_credentials'
            client_id     = $clientId
            client_secret = $secret
        }

    $env:Shopify__AccessTokens__main = $response.access_token
    Write-Host "Token configured for this PowerShell session. Expires in $($response.expires_in) seconds."
}
finally {
    Remove-Variable secret, secureSecret, response -ErrorAction SilentlyContinue
}