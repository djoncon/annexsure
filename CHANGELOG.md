# Changes

## 2.3.0 - 16 December 2026

- **Emails become PDFs.** Emails saved as `.eml` files, and `.msg` files saved from Outlook, are turned into
  PDFs when they are dragged onto the program: one PDF for each email, in a new `Converted to PDF` folder
  beside them. Each PDF sets out who the email is from and to, when it was sent, its subject, and its
  attachments, then its body. `Annexsure convert` does the same from a command prompt, for files or for a
  folder. With `--recursive` it takes in the folders inside a folder, passing over any whose name begins
  `Converted to PDF` or `Output `. The log names each folder passed over. Where no email is found outside
  those folders, they are named on the screen, and no log file is written.
- **A reading copy, with a log.** A converted PDF is a reading copy: the email remains the record, and each
  PDF is to be checked against its original. A conversion log records a fingerprint of each email, each PDF,
  and each attachment, and marks a file `CHECK THIS FILE` where the page or the attachments may differ from
  the email. `EMAIL-LIMITS.md` lists the known limits.
- **Limits to know before relying on a page.** Style sheets are not read: text that a style sheet hides,
  strikes through, raises, or lowers is drawn as ordinary words. The log marks an email where the setting
  that strikes text through is plainly written in a style sheet, and not where it is written in an escaped
  form or inside an element that is not drawn. HTML is read to a depth of 401 elements, one inside another,
  and the log marks an email that goes deeper. The page is drawn with a fixed list of the fonts that come with
  Windows, and an email with a character outside them fails the text check and is not converted. Two versions
  of a body are compared by their words alone, with no punctuation but a point, a comma, or an apostrophe
  inside a word or a figure, so the comparison can stay silent where they differ. An email with many large
  pictures can need several gigabytes of memory, and one with a very long table can take several minutes and
  more than 1 GB. `EMAIL-LIMITS.md` sets these out with the others.
- **A text check.** After a PDF is drawn, its text is read back from the file and compared with what was given
  to the page. A PDF that fails the check is not handed over.
- **Attachments.** An email's attachments are saved as they are in a folder beside its PDF, under names made
  safe, each marked as having come from the internet. One of a kind that Windows acts on is saved with
  `.attachment` added to its name. An email attached to an Outlook message, and a file that an Outlook
  message only links to, are named on the page and are not saved.
- **The time an email was sent** is shown in one chosen time zone, with the time as the email records it
  beneath. The zone is the computer's own unless one is set on the new 'Time zone' row of the defaults
  spreadsheet, or with `--timezone`.
- Nothing an email points to is fetched or opened. A picture kept at a web address is not shown, and a line
  on the page marks where it belongs.
- Word documents are not converted. Where the program meets one, it says to save it as a PDF in Word and to
  check every date, because Word fills in an automatic date with today's date when it opens a document.
- A PDF whose name says it was converted from an email is pointed out in the build log of a bundle it goes
  into.
- The sample and the self-test include an invented email with an attachment, and the 'How to use' sheet of a
  new list says how emails and Word documents become PDFs.
- MigraDoc 6.2.4, under the MIT licence, is now in the program file, to set out an email's page. A library
  that its package brings and the program does not use, `MigraDoc.RtfRendering`, is left out. The third-party
  notices now also cover the colour profile inside PDFsharp.
- The tests and the self-test read the program's own code as it was built, and fail if it names anything of
  the network or the registry, or starts a program other than File Explorer. `2 Build program.cmd` runs the
  tests before it builds.
- The third-party notices list every package in the program file with its version, and the workflows fail if
  the built program file and that list disagree. The version of Microsoft's Windows package is held in the
  project file, so that a build with a later .NET SDK holds the same one. The .NET runtime is not held: each
  release takes in the fixes to .NET 10 that are current when it is built, and the notices name it as
  .NET 10.0.
- The build and release workflows use versions of GitHub's checkout and .NET setup actions that run on
  Node.js 24.

## 2.2.1 - December 2026

- Three libraries that PDFsharp's package brings with it, and which the program does not use, are no longer
  included in the program file: `PdfSharp.WPFonts`, `PdfSharp.Snippets`, and `PdfSharp.Quality`. The font files
  inside them are no longer included either. Nothing the program does has changed.
- The third-party notices now set out the notice for BigGustave, the PNG reader inside PDFsharp, and name every
  .NET library that PDFsharp needs.

## 2.2 - December 2026

The first public release, and the first under the name Annexsure (earlier versions were called Annexure Tools).

- **Service defaults.** Started with nothing dragged onto it, the program makes `Annexsure defaults.xlsx`
  beside itself. Every new list starts from the settings filled in there. `Annexsure setup` makes it, or
  finds it again.
- **Editable wording.** The heading sentences, the signature labels, and the index title can be changed on a
  Wording sheet, using placeholders and optional parts in square brackets. A list made where a service has its
  own wording carries that wording with it. The built-in wording is unchanged.
- **A sample to try.** `Annexsure sample` writes a folder of invented documents with a filled-in list,
  builds the bundle, and opens it.
- Third-party notices, a security policy, and releases built on GitHub with a published fingerprint.

## 2.1 - December 2026

- Pages carrying form fields, comments, or stamps are turned into pictures automatically so that they show.
- Cropped and sideways pages are shown as a PDF reader shows them.
- Photographs are drawn the right way up, with the camera's notes removed.
- The index at the front of a bundle is clickable.
- `check` finds everything `build` would, and reports it all at once.
- A build that fails part-way removes the files it had written.

## 2.0 - November 2026

- The bundle builder rewritten in C#, as one program with nothing to install.
- Automatic start page, the 'pages to sign' set, replacing a page by annexure and page, starting a list from a
  folder, and Annexure or Exhibit with letters or numbers.
