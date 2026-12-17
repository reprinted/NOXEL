# Release verification

This guide explains what users can verify today and what each check does—and does not—establish.

## 1. Download from the official release repository

Official releases are published at:

https://github.com/reprinted/NOXEL-Releases/releases

Check that the release tag and version are the ones you intended to download. The matching source tag is available in:

https://github.com/reprinted/NOXEL

## 2. Verify the SHA-256 checksum

Each prepared release includes \`SHA256SUMS.txt\`. GitHub also exposes a SHA-256 digest for uploaded release assets.

In PowerShell, from the folder containing \`NOXEL.exe\` and \`SHA256SUMS.txt\`, run:

\`\`\`powershell
$expectedLine = Get-Content .\\SHA256SUMS.txt |
    Where-Object { $_ -match '\\s+NOXEL\\.exe$' } |
    Select-Object -First 1

if (-not $expectedLine) {
    throw "NOXEL.exe was not found in SHA256SUMS.txt"
}

$expected = ($expectedLine -split '\\s+')[0].ToLowerInvariant()
$actual = (Get-FileHash .\\NOXEL.exe -Algorithm SHA256).Hash.ToLowerInvariant()

if ($actual -ne $expected) {
    throw "SHA-256 mismatch. Do not run this file."
}

"SHA-256 matches."
\`\`\`

For the installer, replace \`NOXEL.exe\` with \`NOXEL-Setup.exe\` in the command.

A matching checksum confirms that the file matches the published digest. It does not independently identify the publisher if the checksum and file are obtained from the same compromised source.

## 3. Inspect a CI build and its provenance

The source repository's GitHub Actions workflow builds and tests NOXEL on a Windows runner. Builds triggered by a version tag also receive a GitHub artifact attestation.

1. Open the source repository's **Actions** tab.
2. Select the workflow run for the source tag you want to inspect.
3. Download the \`noxel-ci-<commit>\` artifact.
4. Extract \`NOXEL.exe\`.
5. Verify its provenance with GitHub CLI:

\`\`\`powershell
gh attestation verify .\\NOXEL.exe -R reprinted/NOXEL
\`\`\`

The verification should identify the source repository and workflow associated with the attestation. Review the reported source commit and workflow identity rather than treating a successful command as a general safety certificate.

**Important:** This attestation applies to the executable produced by the GitHub Actions workflow. It does not automatically attest the separately uploaded official release executable in \`NOXEL-Releases\`. The two files can be compared by SHA-256, but byte-for-byte equivalence is not currently guaranteed.

## 4. VirusTotal reports

VirusTotal reports are not yet published systematically for every NOXEL release. Do not assume a release has been scanned unless its release page links to a specific report for that exact file.

A future release should include a direct report link for each executable, with the file's SHA-256 shown beside it. A scan result is one source of information, not a guarantee that a file is harmless.

## 5. What verification currently means

| Evidence | What it can establish | What it cannot establish alone |
|---|---|---|
| Public source code | What the reviewed source contains | That a downloaded binary was built from it |
| CI build and test result | The source built and tests ran in the documented runner | That every machine behaves identically |
| SHA-256 checksum | A file matches a known digest | Publisher identity or absence of malware |
| GitHub artifact attestation | Which repository/workflow produced an attested CI artifact | That a different release file is identical |
| VirusTotal report | Results from the engines and analysis available at scan time | A guarantee of safety or absence of false positives |
| Code signing | Publisher identity and signed-file integrity, subject to certificate trust | That the signed program is vulnerability-free |

## Current limitations

NOXEL's builds have not yet been shown to be byte-for-byte reproducible. Official release binaries are not Authenticode-signed, VirusTotal links are not yet systematically published, and no independent security audit has been published. These limitations are tracked openly in the [security overview](SECURITY-OVERVIEW.md).
