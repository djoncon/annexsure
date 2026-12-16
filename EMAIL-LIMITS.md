# Emails turned into PDFs: the known limits

This file goes with the [README](README.md) of Annexsure, and is the full list behind its section
'A converted PDF is a reading copy'. Read that section first: it says what a converted PDF is for, and why
each one is to be checked against its original email.

These are the known ways in which a converted page differs from the email as a mail program shows it, and
the known limits on what is read. Where a line does not say that the log speaks up, the log says nothing, and
only a check against the original email will show the difference.

How the page looks:

- The page keeps headings, bold, italic and underlined words, lists, quotations, simple tables, ruled lines,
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
  million pixels in all and 20,000 along a side. A larger one is not drawn and is not scaled down: a line
  marks its place and the log marks the file. A photograph (a JPEG) is not subject to this.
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
