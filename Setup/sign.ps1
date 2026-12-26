# Signs the given files with a certificate made on this computer, whose private key is deleted afterwards.
# Nobody, including the author of this package, can sign anything else that this computer would trust.
# Prints the certificate's thumbprint. -NoTrust is for testing: it signs without trusting the certificate.
param([Parameter(Mandatory)][string]$Files, [string]$Store = 'LocalMachine', [switch]$NoTrust)
$ErrorActionPreference = 'Stop'
$trusted = 'Root', 'TrustedPublisher'

function Edit-Trust([string]$Action, $Public) {
    foreach ($name in $trusted) {
        $s = [Security.Cryptography.X509Certificates.X509Store]::new($name, 'LocalMachine')
        $s.Open('ReadWrite')
        try { $s.$Action($Public) } finally { $s.Close() }
    }
}

$cert = New-SelfSignedCertificate -Type CodeSigningCert -Subject 'CN=TrackpadMouse (made on this computer)' `
    -CertStoreLocation "Cert:\$Store\My" -KeyExportPolicy NonExportable -HashAlgorithm SHA256 -NotAfter (Get-Date).AddYears(10)
$public = [Security.Cryptography.X509Certificates.X509Certificate2]::new($cert.RawData)
try {
    if (-not $NoTrust) { Edit-Trust Add $public }
    foreach ($file in $Files.Split('|')) {
        $result = Set-AuthenticodeSignature -FilePath $file -Certificate $cert -HashAlgorithm SHA256
        if ($result.SignerCertificate.Thumbprint -ne $cert.Thumbprint) { throw "Not signed: $file $($result.StatusMessage)" }
        if (-not $NoTrust -and $result.Status -ne 'Valid') { throw "Signature not valid: $file $($result.StatusMessage)" }
    }
}
catch {
    if (-not $NoTrust) { Edit-Trust Remove $public }
    throw
}
finally { Remove-Item "Cert:\$Store\My\$($cert.Thumbprint)" -DeleteKey }
$cert.Thumbprint
