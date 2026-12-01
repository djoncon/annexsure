# Changes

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
