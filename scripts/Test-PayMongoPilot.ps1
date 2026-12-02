param(
    [Parameter(Mandatory)][uri]$PublicOrigin,
    [Parameter(Mandatory)][guid]$AssociationId
)

$ErrorActionPreference = 'Stop'
if (-not $PublicOrigin.IsAbsoluteUri -or $PublicOrigin.Scheme -ne 'https' -or
    $PublicOrigin.HostNameType -ne [UriHostNameType]::Dns -or $PublicOrigin.IsLoopback -or
    $PublicOrigin.PathAndQuery -ne '/' -or $PublicOrigin.Fragment -or $PublicOrigin.UserInfo -or
    $AssociationId -eq [guid]::Empty) {
    throw 'Provide the pilot HTTPS DNS origin and a nonempty association UUID.'
}

function Invoke-PilotProbe {
    param([string]$Path, [hashtable]$Request = @{})

    $uri = [uri]::new($PublicOrigin, $Path)
    Invoke-WebRequest -Uri $uri -TimeoutSec 15 -MaximumRedirection 0 -SkipHttpErrorCheck @Request
}

$ready = Invoke-PilotProbe '/health/ready'
$context = Invoke-PilotProbe '/api/v1/association-context'
$routing = switch ([int]$context.StatusCode) {
    204 { 'Shared host' }
    200 {
        $configured = ($context.Content | ConvertFrom-Json).tenantId
        if ($configured -eq $AssociationId.ToString('D')) { 'Association host' }
        else { 'Association mismatch' }
    }
    default { "Unexpected HTTP $($context.StatusCode)" }
}

$webhook = Invoke-PilotProbe "/webhooks/paymongo/sandbox/$($AssociationId.ToString('D'))" @{
    Method = 'Post'
    ContentType = 'application/json'
    Body = '{}'
}
$webhookReady = ([int]$webhook.StatusCode -eq 401) -and
    ($webhook.Headers['Cache-Control'] -contains 'no-store') -and
    (-not $webhook.Headers['WWW-Authenticate'])

[pscustomobject]@{
    Origin = $PublicOrigin.GetLeftPart([UriPartial]::Authority)
    Association = $AssociationId
    ReadinessHttpStatus = [int]$ready.StatusCode
    Routing = $routing
    WebhookHttpStatus = [int]$webhook.StatusCode
    WebhookRejectedUnsignedProbe = $webhookReady
}
if ([int]$ready.StatusCode -ne 200 -or $routing -notin 'Association host', 'Shared host' -or -not $webhookReady) {
    throw 'Pilot preflight failed. Check readiness, association routing, and sandbox webhook configuration.'
}
