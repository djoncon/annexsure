# Security

Annexsure runs on one computer and makes no network connection. It reads the files it is pointed at
and writes new ones beside them. The ways it could do harm are therefore narrow, and they are the ones
worth hearing about:

- a bundle that leaves something readable which the list said to remove (text under a flattened page, a
  photograph's location or device details)
- a crafted PDF, picture, spreadsheet, or email that makes the program write outside its output folder,
  overwrite a file, or run something
- an attachment saved from an email in a way that lets Windows act on it, or without the mark of a file that
  came from the internet
- a PDF made from an email that leaves out, adds, or changes words, with nothing in the log to say so, in a
  way the README's limits do not already describe
- anything in the program that reaches the network, or that starts a program other than File Explorer

## What the program reads, and what it starts

Annexsure makes no network connection. The only other program it starts is Windows' own File Explorer, to
show a folder: the output folder when a run finishes, or its own folder when the defaults spreadsheet is made.
(`Annexsure setup` shows its own folder again when it is run later and finds the spreadsheet already there.)
File Explorer is started from the Windows folder by its full path, not through the shell, with one argument:
the folder's full path in quotation marks. A file is never handed over.

What it reads:

- **Spreadsheets** (the list, and the defaults spreadsheet), with its own code.
- **PDFs**, with PDFsharp. Where a page has to be turned into a picture, Windows' own PDF renderer draws it.
- **Pictures on a list** (.jpg, .png, .bmp), with PDFsharp, and with Windows' own picture reader where a
  smaller copy of a large one is made.
- **Emails** (.eml and .msg), with its own code: the parts of an email, the container an Outlook message is
  kept in, and the rich text Outlook packs into one. Nothing in an email is run, and nothing an email points
  to is fetched or opened.
- **Pictures inside an email**, with PDFsharp. A picture of a kind PDFsharp does not read (a GIF or a TIFF,
  say) is handed, as bytes in memory, to Windows' own picture reader. Before any reader is given a picture,
  the program reads the size a PNG, a GIF, or a bitmap declares, and turns away one of more than 32 million
  dots in all or 20,000 along a side, and a PNG that unpacks to more than it declares.
- **Fonts**, from the Windows fonts folder, including Windows' own emoji and symbol fonts.

Word documents are not opened or read. The program knows one by its name alone, and says to save it as a PDF
by hand.

PDFsharp, MigraDoc, and the parts of Windows named above are not this project's code, and have not been
reviewed as part of it.

## Attachments saved from an email

An email's attachments are saved as they are, in a folder beside the email's PDF. Two things are done to make
a saved attachment less likely to do harm:

- **Every saved attachment is marked as having come from the internet**, in the way Windows marks a download,
  so that Windows and other programs take the same care with it. Where the drive keeps no such marks, the log
  marks the file and says that the attachments could not be marked.
- **An attachment of a kind that Windows acts on** when the file is opened, or when its folder is merely
  looked at, **is saved with `.attachment` added to the end of its name**, so that Windows does nothing with
  it. Its contents are unchanged, and the log gives the name the email gave it.

The kinds given `.attachment`, by the last ending of the name, whatever its case:

- Shortcuts, and files the folder view itself reads:
  `.lnk` `.url` `.scf` `.library-ms` `.searchconnector-ms` `.search-ms` `.website` `.pif` `.theme`
  `.themepack` `.deskthemepack` `.contact` `.group` `.job` `.xnk` `.mcf` `.grp` `.desklink` `.mapimail`
  `.zfsendtotarget` `.appcontent-ms`
- Programs and their parts:
  `.exe` `.com` `.scr` `.dll` `.ocx` `.sys` `.drv` `.cpl` `.msc` `.gadget` `.jar` `.jnlp` `.xbap`
- Installers and packages:
  `.msi` `.msp` `.mst` `.msu` `.application` `.appref-ms` `.appx` `.appxbundle` `.msix` `.msixbundle`
  `.appinstaller` `.cab` `.diagcab` `.diagpkg` `.osd` `.webpnp` `.ppkg` `.vsto`
- Scripts:
  `.bat` `.cmd` `.ps1` `.ps1xml` `.ps2` `.ps2xml` `.psc1` `.psc2` `.psm1` `.psd1` `.cdxml` `.msh` `.msh1`
  `.msh2` `.mshxml` `.msh1xml` `.msh2xml` `.vb` `.vbs` `.vbe` `.js` `.jse` `.ws` `.wsf` `.wsc` `.wsh` `.sct`
  `.shb` `.shs` `.hta` `.py` `.pyc` `.pyo` `.pyw` `.pyz` `.pyzw` `.pl` `.bas` `.prg` `.fxp` `.vsmacros`
- Settings that Windows or another program applies, and certificates:
  `.reg` `.inf` `.ins` `.isp` `.settingcontent-ms` `.udl` `.prf` `.pcd` `.plg` `.ops` `.vsw` `.rdp` `.wsb`
  `.msrcincident` `.crt` `.cer` `.der`
- Help files that can run code:
  `.chm` `.hlp` `.its`
- Disk images:
  `.iso` `.img` `.vhd` `.vhdx`
- Office add-ins, data files that can fetch or run something, and Access and OneNote files:
  `.xll` `.wll` `.iqy` `.dqy` `.oqy` `.rqy` `.slk` `.one` `.onepkg` `.mad` `.maf` `.mag` `.mam` `.maq`
  `.mar` `.mas` `.mat` `.mau` `.mav` `.maw` `.mda` `.mdb` `.mde` `.mdt` `.mdw` `.mdz` `.ade` `.adp` `.accdb`
  `.accde` `.accdr` `.accda` `.accdt` `.accdc` `.accdu`
- By whole name: `desktop.ini`, `autorun.inf`, `thumbs.db`

Such a list will always trail what Windows can be made to act on. The mark on every saved attachment is the
defence that does not depend on the list. Office documents (including those with macros), PDFs, web pages,
archives, emails, and pictures are not on the list, and are saved under their own names with the mark.

Attachments are saved under names made safe: a name from an email cannot place a file outside the attachments
folder, or give it a name that Windows reserves.

## Reporting a problem

Please report it privately, through 'Report a vulnerability' on this repository's Security tab, and not as a
public issue. Say what you did and what happened, and attach a file that shows it if you can make one from
invented content. Please do not send a client's document or email.

This is maintained by one person in spare time. I will acknowledge a report as soon as I see it and say
plainly what I can and cannot do about it.

## Checking a download

Each release is built on GitHub from the tagged source, and lists the SHA-256 fingerprint of
`Annexsure.exe`. To check a copy, run this in PowerShell and compare the result with the release page:

    Get-FileHash Annexsure.exe -Algorithm SHA256

## Versions

Only the latest release is looked after.
