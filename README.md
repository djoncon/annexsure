# Annexsure

Annexure bundles for affidavits, built from a folder and a list.

Annexsure builds the bundle of annexures behind an affidavit. Give it a folder of PDFs and pictures and a
short spreadsheet saying which is which, and it produces one paginated PDF in which each annexure is lettered,
headed with its identifying sentence, and listed in an index. It also turns emails into PDFs, so that they
can go into a bundle.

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

This writes a folder of invented documents with a filled-in list. One of the documents is an email with a
receipt attached, so the program first turns that email into a PDF, as it would if the email were dragged
onto it. It then builds the bundle and opens the result. The folder stays where it is, as a worked example to
copy from.

## Using it

- Drag a **folder** onto `Annexsure.exe`. It makes a `Bundle list.xlsx` in that folder, listing the PDFs
  and pictures it found, lettered A, B, C in name order.
- Or select **several PDFs and pictures** and drag them on together. The list holds just those.
- Open the list, check the order and the descriptions, fill in the Settings sheet, then save and close it.
- Drag the **spreadsheet** onto `Annexsure.exe`. It builds the bundle and opens the output folder.

The list has a 'How to use' sheet that covers the rest: page ranges, continuation rows, front documents, and
swapping in a signed page after the event.

Only PDFs and pictures can go on a list. An email is turned into a PDF first (see 'Emails'), and a Word
document is saved as a PDF by hand (see 'Word documents'). A folder dragged onto the program is listed, not
converted: the program names any emails and Word documents it found there, and says what to do with them.

## Emails

An email has to become a PDF before it can go into a bundle. The program does this for emails saved as
files: `.eml` files, and `.msg` files saved from Outlook.

- Select the emails and drag them onto `Annexsure.exe`.
- It makes a new folder beside them, named `Converted to PDF` with the date and time, and opens it.
- In that folder are a PDF of each email, a folder of attachments for each email that has any, and
  `Conversion log.txt`.

From a command prompt, `Annexsure convert` does the same, and can also be given a folder:

    Annexsure convert "path\folder or files"
    Annexsure convert "path\folder" --recursive
    Annexsure convert "path\folder" --timezone "Australia/Perth"

Given a folder, it converts the emails in that folder and makes the new folder inside it. `--recursive` takes
in the emails in the folders inside that folder as well, with one exception. A folder whose name begins
`Converted to PDF` or `Output ` (the word and a space), in capitals or not, is passed over, and nothing in it
is looked at. Those are the names this program gives the folders it makes, for converted emails and for a
bundle. A folder of your own whose name begins in either way is passed over with them. The log names each
folder that was passed over and says why. Where every email lies in a folder that was passed over, no email
is found: the folders are named on the screen, nothing is converted, and no log file is written.
`--timezone` is described under 'The time an email was sent' below.

### What a conversion makes

- **A PDF of each email**, named after it: `Reply from the agent.msg` becomes
  `Reply from the agent (from msg).pdf`. The top of the first page sets out who the email is from and to, with
  Sender, Reply-To, Cc, and Bcc where the email has them, then when it was sent, its subject, and its
  attachments by name. An email attached to an Outlook message, and a file that an Outlook message only links
  to, are named there too, each with a few words saying what it is. The body follows beneath a ruled line.
- **Its attachments**, saved as they are in a folder beside the PDF, named
  `Reply from the agent (from msg) - attachments`. They are not converted.
- **A conversion log**, `Conversion log.txt`, with an entry for each email: a SHA-256 fingerprint of the
  email, of its PDF, and of each attachment, which version of the body the page was drawn from, the result of
  the text check, and anything that needs checking.

A source email is never changed and nothing is ever overwritten: a second run makes a second folder. Where no
email at all could be converted, no folder is made, and the log is saved beside the emails as one file whose
name ends `(nothing converted).txt`.

### A converted PDF is a reading copy

The PDF is a plain setting-out of the email, made so that the email can be read, paginated, and put in a
bundle. It is not a picture of the email as a mail program shows it. The original email remains the record,
so keep it.

Check each PDF against its original before using it. Every conversion log ends by saying so. The ways in
which a converted page is known to differ from its email are set out under 'Limits worth knowing'.

### Putting a converted PDF into a bundle

1. Check the PDF against its email, and read its entry in the log.
2. Move the PDF into the folder that holds the bundle's other documents.
3. Drag that folder onto `Annexsure.exe` to start a list, or add a row for the PDF to the list you already
   have.

When the bundle is built, the build log points out each PDF whose name says it was converted from an email,
as a reminder to check it against its original.

### 'CHECK THIS FILE' and 'NOT CONVERTED'

Most lines in a conversion log are plain notes. Two marks ask for more.

**CHECK THIS FILE** means that a PDF was made, and that the program knows of something about it, or about
the email's attachments, that a person should look at. The line says what it is and, where it can, gives the
words concerned. The main reasons are:

- words were left out of the page, or are shown in another way: struck-through words, words in a part of the
  email this program does not draw, or an HTML body that is cut short
- the page may show as ordinary words what the email strikes through, hides, raises, or lowers: a style sheet
  in the email holds the setting that strikes text through, or the email's HTML is more than 401 elements deep
- the page was drawn from the email's plain-text version, because its HTML version could not be used in full
- a table was set out as paragraphs, because as a table it failed the text check
- a picture could not be drawn, or is too large to draw
- the email holds writing this program cannot set out properly: a script written from right to left, a script
  whose letters combine, or emoji that are several joined into one
- an attachment was not saved, was saved with `.attachment` added to its name, or could not be marked as
  having come from the internet
- the email does not agree with itself: it holds two HTML versions, or two plain-text versions, of its body
  that differ, the rich text of an Outlook message differs from the body drawn, or an Outlook message holds
  two sent times that differ. (A plain-text version that differs from the HTML gets a plain note, without the
  mark.)
- the email is encrypted, or its contents are held inside its digital signature, so they are not on the page
- the email file changed while it was being converted

**NOT CONVERTED** means that no PDF was made of that file, and the line says why: the text check failed, say,
or the file could not be read as an email. Open the email in a mail program, print it to a PDF from there,
and check that PDF against the email.

### The text check

After a PDF is drawn, the program reads the text back out of the finished file and compares it with the text
it gave the page. The check shows that the email's letters are in the PDF in order, within the page. It does
not show that they are visible.

- It catches text placed beyond the page edges. It does not catch text that begins on the page and runs off
  it, or text hidden by clipping.
- It compares the PDF with what the program read from the email, not with what a mail program shows. It
  cannot find a word that the program left out, or put in, when it read the email. Checking each PDF against
  its original is what finds that.
- Where the check fails, the page is drawn once more with every table set out as paragraphs, and the log
  marks the file. If the check fails again, no PDF is made of that email and its attachments are not saved.

### The time an email was sent

An email records the time it was sent together with a time zone, which need not be yours. Each PDF gives the
time twice: in one chosen zone, with that zone's distance from UTC on the day (`Sent: 3 December 2026,
10:30 am (UTC+11:00)`), and beneath it exactly as the email records it (`As recorded in the email: Wed, 2 Dec
2026 23:30:00 +0000`).

The chosen zone is the computer's own, unless one is set:

- for a service, on the **Time zone** row of the Defaults sheet in `Annexsure defaults.xlsx` (see 'Setting it
  up for your service')
- for one run from a command prompt, with `--timezone`, which takes the place of that row

A zone can be given as the name Windows gives it (`AUS Eastern Standard Time`), as one of the places the
program knows by name (the Australian capital cities, such as `Australia/Perth`, and a few others), or as an
offset from UTC (`+10:00`). A zone the program does not know stops the run before anything is converted. The
log names the zone used and says who chose it. Where an email records a time with no zone, the time is shown
as written and is not moved.

### Attachments

- Attachments are saved exactly as the email holds them, and the log gives the size and fingerprint of each.
- Each is saved under its own name made safe: no folders, no names that Windows reserves, and a number added
  where two share a name. Where the saved name differs from the name in the email, the log gives both.
- Every saved attachment is marked as having come from the internet, as Windows marks a download, so that
  Windows and other programs take the same care with it. Where the drive keeps no such marks, the log says
  that the mark could not be made.
- An attachment of a kind that Windows acts on when the file is opened, or when its folder is merely looked
  at (a shortcut, a script, a program, and the like), is saved with `.attachment` added to the end of its
  name. Its contents are unchanged. Do not take the ending off unless the file is known to be safe. The kinds
  are listed in [SECURITY.md](SECURITY.md).
- An email attached to an `.eml` is saved as an `.eml`, and can be dragged onto the program to be converted in
  its turn. An email attached to an Outlook message (`.msg`) is not extracted: the page and the log name it,
  and it can be had by opening the original in Outlook.
- A picture shown in the body is drawn on the page, and is not saved again as an attachment. One that could
  not be drawn, or of which only the first frame is drawn, is saved with the attachments as well, where it
  came as a part of the email.

## Word documents

The program does not convert Word documents, and does not open or read them. Open each in Word and save it as
a PDF, then put the PDF with the bundle's other documents.

One caution: Word fills in an automatic date with today's date when it opens a document. Check every date in
the PDF against the original.

A Word document dragged onto the program with emails, or found in a folder, is named with the same advice and
left alone.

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
- **The time zone for emails is set here too.** The Defaults sheet has a 'Time zone' row, used when emails
  are turned into PDFs. It is empty as first made, so that each computer's own zone is used. See 'The time an
  email was sent'.

### Wording

The built-in wording is a New South Wales default, modelled on forms commonly used there. Treat it as a
placeholder rather than a statement of what any court requires, and check it against the requirements that
apply to your document before relying on it.

A sentence on the Wording sheet may use these placeholders, each replaced when the bundle is built:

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

Check the rules as in force, and those of your own court, before relying on any of this.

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
- On a list, pictures may be .jpg, .png, or .bmp. Everything else has to be a PDF: an email is turned into
  one first, and a Word document is saved as one by hand.
- Pages are A4.
- The program has had real use at one service. It has not been tested against every PDF a scanner or a
  phone can produce, which is the reason for the build log and for the advice to check each bundle.

### Emails turned into PDFs

These are the known ways in which a converted page differs from the email as a mail program shows it, and
the known limits on what is read. Where a line does not say that the log speaks up, the log says nothing, and
only a check against the original email will show the difference.

How the page looks:

- The page keeps headings, bold, slanted and underlined words, lists, quotations, simple tables, ruled lines,
  and pictures held inside the email. It does not keep colours, fonts, sizes of type, backgrounds, or words
  set to the centre or the right.
- Emoji are drawn on the page in outline, but copying or searching for them in the PDF is unreliable, so they
  should be checked against the original email. Emoji that are several joined into one (a skin tone, a
  family, a flag) are drawn part by part, and the log marks the file.
- Struck-through text is not drawn with a line through it. It is shown between marks, as
  `[struck through: $500]`, and the log marks the file and gives the words. That is done where the element
  itself strikes the text through, by its tag (`<s>`, `<strike>`, `<del>`) or by its own style. Text that a
  style sheet strikes through is drawn as ordinary words, with no marks around it. The program looks for the
  setting that strikes text through (`line-through`) as it is plainly written in a style sheet. Where it
  finds the setting, the log marks the file and says that this program cannot tell which words, if any, are
  struck through in that way. It says so whether or not the style sheet strikes through any words that are
  shown. It does not find the setting in every case: not where it is written in an escaped form
  (`line\2d through`), and not where the style sheet sits inside an element that this program does not draw
  (an `<svg>`, say). Without the note, such text is on the page as ordinary words.
- Scripts written from right to left (Hebrew, Arabic) are set down from left to right with their letters
  unjoined, and scripts whose letters combine (Hindi, Tamil, Thai) are not combined, so those words will not
  read as they should. The log marks the file.
- A mark that makes a mail program show letters in the opposite order is dropped, and the letters are written
  in the order the email stores them. A note in the log counts the places.
- A table that is only there to arrange the page is read out cell by cell. A table with a cell too long for a
  page, or one that fails the text check as a table, is set out as paragraphs with a line between rows.
- A numbered list is numbered 1, 2, 3 whatever numbering the email asks for (letters, Roman numerals,
  counting down). Where a list starts, and an item's own number, are kept.
- Raised and lowered figures are written after `^` and `_` (`m^2`, `H_2O`), so that they do not run into the
  figures beside them. A note in the log says so. That is done where the element itself raises or lowers the
  figure, by its tag (`<sup>`, `<sub>`) or by its own style (`vertical-align: super` or `sub`). The style is
  read on an element within a line, such as a `<span>`. On a paragraph, a heading, a list item, a table cell,
  or another block it is passed over, and the words of the block are written as they are. A figure that a
  style sheet raises or lowers, or that is raised or lowered in another way (by a length, say), is drawn as
  an ordinary figure and runs into the one beside it: `$5` with a raised `00` reads `$500`. Nothing in the log
  says so.
- Links cannot be followed from the PDF. Where a link leads is written out after its words, unless the words
  already say it.
- A character written in the email's HTML by a name the program does not know is shown as written, not as the
  character.

Words that are hidden, or that only some readers see:

- Words the email itself marks as not to be displayed are left out, as a mail program leaves them out. A note
  in the log counts them and gives the first of them. That is done where the element that holds the words
  marks them so itself, to the depth given below. Where every word of an email's only body is hidden in that
  way, and nothing else in the body is drawn, the page reads `[The email has no body.]`, and the note in the
  log gives the hidden words, or the first of them where there are many. The note carries the mark,
  CHECK THIS FILE, only where a hidden element holds a block of its own (a paragraph inside a hidden block,
  say) or is never closed in the email. Otherwise it is a plain note.
- Style sheets are not read: whether words are hidden, struck through, raised, or lowered is judged from each
  element by itself, its tag and its own style, alone. Words that a style sheet hides are drawn as ordinary
  words, with no note. So are figures that a style sheet raises or lowers. Words that a style sheet strikes
  through are drawn as ordinary words too, and the only sign of it is the mark in the log described above,
  where the program finds the setting.
- HTML is read to a depth of 401 elements, one inside another. Each block, table, row, cell, and quoted reply
  counts as one. An element that lies inside more than 400 others is passed over, so the first one passed
  over is the 402nd. Of an element that is passed over, only the words are read. Text that the email hides,
  strikes through, raises, or lowers there is on the page as ordinary words, where a link there leads is not
  written, and the page may differ from the email in other ways from that place on. So what this list says of
  hidden, struck-through, raised, and lowered text holds to that depth only. The log marks the file, counts
  the elements that were passed over, and gives the words that follow the first of them.
- Words in white, or in the colour of what lies behind them, are drawn as ordinary black words, with no note.
  So are words hidden by other means, such as a box of no height or words moved off the screen.
- What a form's box holds as its value is not drawn, and nothing says so. Words in buttons, text areas, lists
  of choices, and labels are drawn.
- Words inside a drawing, an embedded page or object, a video, and the like are not drawn. Nor are words
  written for one mail program only. The log marks the file and counts them.

Pictures:

- Pictures the email keeps somewhere else (a web address, a file, a network share) are never fetched. A line
  on the page marks where each belongs, and the log counts them. A picture given as a background is not shown
  at all, and nothing says so.
- Of a moving picture only the first frame is drawn. The log names it.
- A picture that has to be unpacked to be drawn (a PNG, a GIF, a bitmap, and the like) is drawn only up to 32
  million dots in all and 20,000 along a side. A larger one is not drawn and is not scaled down: a line marks
  its place and the log marks the file. A photograph (a JPEG) is not subject to this.
- That limit is on each picture by itself. Nothing limits the pictures of one email taken together, and an
  email with many large pictures can need several gigabytes of memory. In a trial, an invented email of under
  3 MB that holds twenty pictures, each just under the limit, was converted, and the program held more than
  4 GB while it worked. What happens on a computer with less memory to spare has not been tried.
- A photograph in the body of an email is drawn as it is stored, so one the camera stored on its side is on
  its side on the page. (A bundle turns such a photograph the right way up. An email's page does not.) The
  camera's notes are left off the copy on the page. The same photograph saved as an attachment is saved
  exactly as it came, camera notes and all.
- A picture of a kind PDFsharp does not read (a GIF or a TIFF, say) is read by Windows' own picture reader, so
  whether it can be drawn depends on what Windows on that computer can read. One that cannot be drawn has its
  place marked on the page, and the log marks the file.

What is read of an email:

- An email attached to an Outlook message (`.msg`) is not extracted. The page and the log name it.
- Where an Outlook message holds only a link to an attachment (a path or an address) and not the file itself,
  nothing is saved, and what the link points to is not opened. The page names the attachment as a linked file
  that is not held in the message. The log marks the file and gives the link.
- An encrypted email is not decrypted. Its page says that the email is encrypted and that its contents could
  not be read, the log marks the file, and the encrypted part is saved with the attachments, still encrypted.
- A digital signature is not checked. A note in the log says that the email carries one, and the signature is
  saved with the attachments. Where an email's contents are held inside its signature, not beside it, they
  are not read: the page says so, and the log marks the file. The same is done for an Outlook message
  (`.msg`) that is marked as signed and holds no body of its own.
- Encrypted or signed text that is written into the body itself (an OpenPGP message set out as lines of
  letters) is shown on the page as it is written. The log says nothing about it.
- What is said here of encrypted and signed emails has been tried on invented emails and messages only, not
  on ones that a mail program encrypted or signed.
- Where an `.eml` holds several versions of its body, the page is drawn from the last HTML version, or from
  the last plain-text version if there is no HTML. Differences between the versions are noted in the log.
  Where two HTML versions, or two plain-text versions, differ, the log marks the file. Where the plain-text
  version differs from the HTML, the note does not carry the mark.
- A version of the body that is neither HTML nor plain text (one written for a single mail program, say, or a
  calendar entry) is not drawn. It is saved with the attachments and listed on the page: under its own name
  where the email gives it one (`invite.ics`, say), and as `unnamed attachment` where it does not. It is not
  compared with the version drawn, so where it says something else, the log does not say so.
- An Outlook message can hold its body as HTML, as rich text, and as plain text. The page is drawn from the
  HTML where there is one, and the others are compared with it word by word. A difference in the rich text
  marks the file. A difference in the plain text gets a note without the mark. A body held only as rich text
  is shown as plain text, without its formatting, and the log marks the file. A picture, a drawing, or an
  object in rich text is not drawn. Where the only body is rich text that holds one of those and no words,
  the page says so where the body would be, and the log marks the file.
- The comparison of one version of a body with another, in an `.eml` and in an Outlook message alike, is new
  and has been tried on invented emails only. It goes by words alone: letters and figures, with a currency
  mark or a minus sign only where one stands directly before a figure. A point, a comma, or an apostrophe is
  kept only where it stands inside a word or a figure, between two letters or figures: `5,000` is told from
  `5000`, `1.5` from `15`, and `tenant's` from `tenants`. All other punctuation, and every other mark, is
  left out. So the comparison may speak up where nothing is wrong, and it may stay silent where two versions
  differ: it does not tell `(500)` from `500`, `- $500` from `$500`, `50%` from `50`, or `agree.` from
  `agree?`. The page shows what the version drawn says.
- Where part of an email names no character set and is not UTF-8, it is read as Western European
  (Windows-1252). A note in the log says so, names the part, and says how many bytes were dropped because
  they are no letter in that set, if any. Where an email does name its character set, a byte that is no
  letter in that set is dropped, as in Western European and Latin-1, or is shown as the mark for an
  unreadable character, as in UTF-8. Either way a note in the log counts them.
- Where an email names a character set this program does not know, for its body, its subject, a name, or an
  attachment's name, that text is read as UTF-8 if it is UTF-8 and as Western European if not. Some letters
  may then be wrong, and the log marks the file.
- Of two From, Subject, or Date lines the page shows the first, and a note in the log gives the other.
- The page is drawn with a fixed list of the fonts that come with Windows, not with every font on the
  computer: Arial, Courier New, and one font each for Chinese and Japanese, for Korean, for Thai, for Hindi
  and the scripts like it, for emoji, and for symbols. A character that none of them has a shape for fails
  the text check, so the email is not converted, and the log says so and shows the place. That is so even
  where another font on the computer has the character.
- An attachment with nothing in it is not saved and is not listed on the page. The log marks the file. The
  same is so of an object that another program placed in an Outlook message (a sheet of figures, say), which
  is not a file.
- A saved attachment that another program holds open (security software, say) is waited for, for three
  seconds for one email in all. After that it is left out, and the log marks the file.
- Some sizes are refused: an email with more than 1,000 attachments is not converted, and HTML of more than
  five million tags is cut short there, with the file marked in the log.
- A very long table is not refused, and an email that holds one is slow to convert. In a trial, an invented
  email with a table of 100,000 rows was converted and passed its text check. That took several minutes, and
  the program held more than 1 GB while it worked.
- Converting emails is new in version 2.3, and its tests are built from invented emails. It has not been
  tested against every email a mail program can produce, which is the reason for the log, its marks, and the
  advice to check each PDF against its original.

## Privacy

Annexsure makes no network connection. The only other program it starts is Windows' own File Explorer, to
show a folder: the output folder when a run finishes, or its own folder, where the defaults spreadsheet is
kept, when `Annexsure setup` is run.

Documents are read from where they sit. A bundle is written beside its list, and converted emails beside the
emails. Nothing an email points to is fetched or opened: not a picture at a web address, and not a file on a
disk or a network share.

While an email is being converted, its PDF and attachments are made in a working folder, `Annexsure working
copies`, in your temporary folder, and are moved beside the email when the PDF is finished. The working
folder is deleted as each email is done. If the program is ended by force part-way, or another program is
holding a file in that folder open, the folder can remain, with a copy of the email's PDF or attachments in
it. It is removed the next time the program runs, once nothing is holding it.

Output PDFs carry a title and no author. The title of a PDF made from an email is the email's subject.

## Building from source

You need Windows and the .NET 10 SDK.

1. Double-click **1 Test.cmd**. It runs the tests of everything except the PDF engine, and should end with
   'ALL n TESTS PASSED'.
2. Double-click **2 Build program.cmd**. It runs the tests again, and builds only if every test passes. The
   first time, it downloads PDFsharp 6.2.4, MigraDoc 6.2.4, and the Microsoft support libraries they need from
   nuget.org. The result is `program\Annexsure.exe`.
3. Double-click **3 Self-test the program.cmd**. It builds a bundle from invented documents with the real PDF
   engine, turns invented emails into PDFs, checks all of it, and tells you which pages to look at.

| Folder | What it is |
|---|---|
| `src/Core` | Reads the spreadsheet, checks it, and works out every page: positions, headings, page numbers, index, signing set, replacements. Reads emails, and decides what goes on an email's page and into its log. Uses nothing outside .NET itself. |
| `src/Tests` | The tests for Core, run against a stand-in PDF engine and a stand-in page drawer. |
| `src/App` | The Windows program. It draws the pages with PDFsharp, sets out an email's page with MigraDoc, and turns pages into pictures using Windows. |

Core decides what goes on every page, and the App only carries those instructions out. The part the tests
cannot reach is therefore small and makes no layout decisions, and the self-test exists to cover it.

### If you change it

- **PDFsharp is pinned to 6.2.4, which is MIT-licensed. Version 6.5.0 is published under the AGPL.** Do not
  move to it without deciding that is acceptable for your use. MigraDoc comes from the same makers and must
  stay at the same version as PDFsharp.
- The .NET runtime that goes into the program file is not held at a version: it is the newest .NET 10 that
  the .NET SDK doing the build knows of. The workflows ask for the current .NET 10 SDK, so that each release
  takes in the fixes to .NET 10 that are current when it is built, and
  [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md) names the runtime as .NET 10.0, without a patch number.
- The version of Microsoft's Windows package that goes into the program file is held in `src/App/App.csproj`,
  as the versions of PDFsharp, MigraDoc, and `System.Security.Cryptography.Pkcs` are. To move one, change it
  there and in the table in the notices together. The tests hold those two files against each other, and a
  step in the workflows holds the built program file against the table: every package at the version the
  table gives, and the .NET runtime as a finished release of .NET 10.0. To run that step yourself after a
  build: `dotnet run --project src\Tests\Tests.csproj -- program-file program\Annexsure.exe THIRD-PARTY-NOTICES.md`
- The tests and the self-test read the program's own code as it was built, and fail if it names anything of
  the network or the registry, or starts any program other than File Explorer. The tests also scan the source
  for telltale words. That scan is a tripwire and can be walked around: the check that counts is the one on
  the built code.
- PDFsharp misplaces a page that is rotated, cropped, or whose sheet does not start at 0,0.
  `PdfSharpEngine.cs` corrects for this (see `Box` and `Drift`). The correction was found by measuring
  6.2.4's output, so re-check rotated and cropped pages (self-test annexures C and E) after any upgrade.
- After any change to `src/App`, rebuild, run the self-test again, and look at the pages it names.

## Questions and problems

Please open an issue. The tracker is public, so take out names, case titles, and file names first, and do not
attach a client's document or email: a build log or a conversion log with the names removed says most of
what is needed. Anything that looks like a security problem should go through the private route in
[SECURITY.md](SECURITY.md). I am not taking pull requests at the moment, though suggestions are welcome.

## Licence

MIT - see [LICENSE](LICENSE). The program file also contains PDFsharp 6.2.4, MigraDoc 6.2.4, and the .NET
runtime, each under its own MIT licence, and two libraries from Microsoft for reaching Windows. The notices
for all of them are in [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md).

Written and maintained by Daniel Cohn.
