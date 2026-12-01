# Annexsure

Annexure bundles for affidavits, built from a folder and a list.

Annexsure builds the bundle of annexures behind an affidavit. Give it a folder of PDFs and pictures and a
short spreadsheet saying which is which, and it produces one paginated PDF in which each annexure is lettered,
headed with its identifying sentence, and listed in an index.

It was written with community legal services in mind, where the people assembling a bundle are working on
borrowed time, and where a page number that is out by one comes back from the registry a week later. It runs
on one Windows computer, needs nothing installed, and makes no internet connection. It does one small job
rather than everything a commercial bundling tool does.

None of this is written for, or intended as, legal advice. The program arranges pages; whether a document
is in proper form for filing is a decision for the solicitor responsible for it, and the finished bundle
should always be opened and checked before it is filed or served.

## What it makes

From one list, in a new output folder beside it:

- the bundle: any front documents (a signed affidavit, submissions) unchanged, then the annexures,
  each scaled onto an A4 page under its heading, with continuous page numbers
- the annexures on their own
- an index of the annexures, with page ranges
- with the two Certificate heading styles, a PDF of just the pages that need signing
- a build log recording what was done to each file, the page number of each annexure, and a SHA-256
  fingerprint of every file written

Nothing is ever overwritten, and a source file is never changed.

## Getting it

Download `Annexsure.exe` from the latest release and put it in a folder of its own. That one file is the
whole program.

The program is not code-signed, so the first time it runs Windows may show a blue 'Windows protected your PC'
panel. Choose 'More info', then 'Run anyway'. If your organisation manages your computer, that choice may not be
offered, and whoever looks after it will need to allow the program.

Each release is built on GitHub from the tagged source and lists the SHA-256 fingerprint of the file, so a
download can be checked against it (see [SECURITY.md](SECURITY.md)).

It needs Windows 10 or 11. To build it yourself instead, see 'Building from source' below.

## Trying it

From a command prompt in the program's folder:

    Annexsure sample

This writes a folder of invented documents with a filled-in list, builds the bundle from it, and opens the
result. The folder stays where it is, as a worked example to copy from.

## Using it

- Drag a **folder** onto `Annexsure.exe`. It makes a `Bundle list.xlsx` in that folder, listing the PDFs
  and pictures it found, lettered A, B, C in name order.
- Or select **several PDFs and pictures** and drag them on together. The list holds just those.
- Open the list, check the order and the descriptions, fill in the Settings sheet, then save and close it.
- Drag the **spreadsheet** onto `Annexsure.exe`. It builds the bundle and opens the output folder.

The list has a 'How to use' sheet that covers the rest: page ranges, continuation rows, front documents, and
swapping in a signed page after the event. Word documents and emails have to be converted to PDF first.

## Setting it up for your service

A service tends to use the same place, the same heading style, and the same witness, and to have a settled
view on wording. Those can be set once.

1. Double-click `Annexsure.exe` with nothing dragged onto it. The first time, it makes
   `Annexsure defaults.xlsx` beside itself and says so. (`Annexsure setup` from a command prompt
   does the same, and finds the spreadsheet again later.)
2. On the **Defaults** sheet, fill in what your service nearly always uses.
3. On the **Wording** sheet, change a sentence only if your court's rules or your practice call for different
   words.
4. Save and close. Every list made from then on starts from those values.

A few points follow from how this works:

- **One copy can serve everyone.** Put the program and its defaults spreadsheet in a shared folder, and each
  person who uses that copy starts from the same settings.
- **A list carries its own wording.** Where a service has changed the wording, each new list gets a Wording
  sheet of its own. The build reads only the list, so it comes out the same on any computer.
- **Existing lists are never changed,** and any setting can still be changed on a list for one matter.
- **It is optional.** Without a defaults spreadsheet, or with it left as first made, the program uses its
  built-in settings and wording.

### Wording

The built-in wording follows New South Wales practice. A sentence on the Wording sheet may use these
placeholders, each replaced when the bundle is built:

| Placeholder | Replaced by |
|---|---|
| `{annexure}` | The 'Annexure word' setting, in lower case |
| `{letter}` | The annexure's letter or number |
| `{document}` | The 'Document' setting, such as affidavit or statement |
| `{deponent}` | The 'Deponent' setting |
| `{sworn}` | The 'Sworn or affirmed' setting |
| `{place}`, `{date}` | The 'Place' and 'Date' settings |

Anything inside `[square brackets]` is left out when a placeholder inside it is blank. Outside brackets, a
blank `{place}` or `{date}` becomes a line to write on. So the built-in sentence for a letter,

    This is the {annexure} marked '{letter}' referred to in the {document}[ from {deponent}][ dated {date}].

prints `referred to in the letter from Example Legal Centre dated 1 December 2026.` when both are given,
and `referred to in the letter.` when neither is. A misspelt placeholder or an unpaired bracket stops the
build with a message naming the row.

## Heading styles

Set 'Heading style' on the Settings sheet.

| Style | What the first page of each annexure carries | Use it for |
|---|---|---|
| Label | `This is the annexure marked 'A' referred to in the affidavit of X affirmed at P on D.` | An affidavit where the annexures are not separately signed |
| Certificate | The same sentence ending `before me:`, and a signature line for the witness | Annexures the witness signs |
| Certificate (both sign) | As Certificate, with signature lines for the deponent and the witness | Annexures both sign |
| Reference | `This is the attachment marked 'A' referred to in the letter from X dated D.` Nothing sworn, nothing to sign | Documents collated behind a letter |
| None | The letter only, such as `Annexure 'A'` | Anything else |

- Leave **Place** and **Date** blank to get lines to write them in by hand.
- For a letter, set **Document** to `letter`, **Annexure word** to `Attachment` or `Enclosure`, **Deponent** to
  who the letter is from, and **Date** to its date.
- The two Certificate styles also write the 'pages to sign' PDF. After signing, scan those pages and list
  them on the 'Replace pages' sheet.
- **Witness details** are optional. Fill in 'Witness name', 'Witness capacity', and 'Witness address' to print
  them under the witness's signature line, or set 'Witness detail lines' to Yes for 'Name:' and 'Capacity:'
  with lines to write on.

In New South Wales, rule 35.6 of the Uniform Civil Procedure Rules 2005 has the certificate identifying an
annexure signed by the person before whom the affidavit is made, and rule 35.7A has a legal practitioner who
takes an affidavit add their name, their address, and 'barrister' or 'solicitor' below their signature. As I read
them, neither requires those details to be repeated on each annexure, which is why the program leaves that
choice open. Check the rules as in force, and those of your own court, before relying on any of this.

## What the program looks after

- **Forms, comments, and stamps.** A filled-in form field, a comment, a highlight, or a stamp is not part of
  the page itself and is lost when a page is placed on a new sheet. Pages that carry any are turned into
  pictures so that they show, and the log names them.
- **Redactions.** A black box drawn over text does not remove the text. Setting Flatten to Yes for a file
  turns each of its pages into a picture, so that no text or layer remains underneath. Check the result.
- **Cropped and sideways pages** are shown as a PDF reader shows them: only the visible part, the right way up.
- **Photographs** are drawn the right way up, and the camera's notes (location, device, date, thumbnail) are
  removed. The picture itself is not recompressed.
- **A size limit.** Give one in megabytes and, if the bundle is over it, a second, smaller copy is made.
- **Names in other alphabets.** Chinese, Japanese, and Korean are printed with the fonts that come with
  Windows. Scripts whose letters join or reorder (Arabic, Hebrew, Hindi, Thai, and the like) are attempted
  but cannot be relied on, and the log warns when it sees one.
- **Problems, all at once.** `Annexsure check "Bundle list.xlsx"` reports everything a build would stop
  on, in one pass, and builds nothing.
- **No half-made output.** If a build fails part-way, the files it had written are removed.

## Limits worth knowing

- Windows only. Turning a page into a picture uses Windows itself, so Flatten, the handling of forms and
  comments, and the size-limited copy need Windows 10 or 11.
- The size-limited copy is made of pictures, so its text cannot be selected.
- Pictures may be .jpg, .png, or .bmp. Everything else has to be a PDF.
- Pages are A4.
- The program has had real use at one service. It has not been tested against every PDF a scanner or a
  phone can produce, which is the reason for the build log and for the advice to check each bundle.

## Privacy

Nothing in the program makes a network connection: there is no networking code in it. Documents are read
from where they sit and the output is written beside the list. Output PDFs carry a title and no author.

## Building from source

You need Windows and the .NET 10 SDK.

1. Double-click **1 Test.cmd**. It runs the tests of everything except the PDF engine, and should end with
   'ALL n TESTS PASSED'.
2. Double-click **2 Build program.cmd**. The first time, it downloads PDFsharp 6.2.4 and the Microsoft support
   libraries it needs from nuget.org. The result is `program\Annexsure.exe`.
3. Double-click **3 Self-test the program.cmd**. It builds a bundle from invented documents with the real PDF
   engine, checks it, and tells you which pages to look at.

| Folder | What it is |
|---|---|
| `src/Core` | Reads the spreadsheet, checks it, and works out every page: positions, headings, page numbers, index, signing set, replacements. Uses nothing outside .NET itself. |
| `src/Tests` | The tests for Core, run against a stand-in PDF engine. |
| `src/App` | The Windows program. It draws the pages with PDFsharp and turns pages into pictures using Windows. |

Core decides what goes on every page, and the App only carries those instructions out. The part the tests
cannot reach is therefore small and makes no layout decisions, and the self-test exists to cover it.

### If you change it

- **PDFsharp is pinned to 6.2.4, which is MIT-licensed. Version 6.5.0 is published under the AGPL.** Do not
  move to it without deciding that is acceptable for your use.
- PDFsharp misplaces a page that is rotated, cropped, or whose sheet does not start at 0,0.
  `PdfSharpEngine.cs` corrects for this (see `Box` and `Drift`). The correction was found by measuring
  6.2.4's output, so re-check rotated and cropped pages (self-test annexures C and E) after any upgrade.
- After any change to `src/App`, rebuild, run the self-test again, and look at the pages it names.

## Questions and problems

Please open an issue. The tracker is public, so take out names, case titles, and file names first, and do not
attach a client's document: a build log with the names removed says most of what is needed. Anything that
looks like a security problem should go through the private route in [SECURITY.md](SECURITY.md). I am not
taking pull requests at the moment, though suggestions are welcome.

## Licence

MIT - see [LICENSE](LICENSE). The program file also contains PDFsharp 6.2.4 and the .NET runtime, each under
its own MIT licence. Their notices are in [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md).

Written and maintained by Daniel Cohn.
