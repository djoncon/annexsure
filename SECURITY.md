# Security

Annexsure runs on one computer and makes no network connection. It reads the files it is pointed at
and writes new ones beside the list. The ways it could do harm are therefore narrow, and they are the ones
worth hearing about:

- a bundle that leaves something readable which the list said to remove (text under a flattened page, a
  photograph's location or device details)
- a crafted PDF, picture, or spreadsheet that makes the program write outside its output folder, overwrite a
  file, or run something
- anything in the program that reaches the network

## Reporting a problem

Please report it privately, through 'Report a vulnerability' on this repository's Security tab, and not as a
public issue. Say what you did and what happened, and attach a file that shows it if you can make one from
invented content. Please do not send a client's document.

This is maintained by one person in spare time. I will acknowledge a report as soon as I see it and say
plainly what I can and cannot do about it.

## Checking a download

Each release is built on GitHub from the tagged source, and lists the SHA-256 fingerprint of
`Annexsure.exe`. To check a copy, run this in PowerShell and compare the result with the release page:

    Get-FileHash Annexsure.exe -Algorithm SHA256

## Versions

Only the latest release is looked after.
