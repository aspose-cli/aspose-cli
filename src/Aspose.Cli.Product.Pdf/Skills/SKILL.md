---
name: aspose-cli-pdf
description: Read, edit, fill, stamp, redact, encrypt, sign, merge, split, convert, validate and render PDF documents with the local Aspose CLI. Edits are batches of set, add, delete and do operations on the Aspose.PDF object model, each read back from the saved file.
---

# Aspose PDF

`aspose-cli pdf` reads and edits PDF through Aspose.PDF; `edit` writes PDF. An HTML page is read
only by `convert`, which imports it; Markdown is read by no PDF command (`words convert` reads it).
Shared platform mechanics (session start, object-table & batch contract, windows, secrets,
licensing, errors) are in `aspose-cli-platform`.

**Positions are the engine's, and they count from 1**: `page/1` is the first page, as are
`annotation/1`, `font/1`, `bookmark/1` and `attachment/1`. Only a page label counts from 0: it is
keyed by the engine's page index, so `pageLabel/0` starts at `page/1`. Rectangles are the engine's
`Rectangle`, written `LLX,LLY,URX,URY` in points, from the page's lower-left corner before any
rotation.

| Command | What it does |
|---|---|
| `pdf read` | Objects of the document, or of one subtree, with every row of the object table, and the document's inventory |
| `pdf search` | Matches the engine's `TextFragmentAbsorber` finds in the pages' text, each with the page's text address and the match's rectangle |
| `pdf edit` | One batch of operations; nothing is written when one fails |
| `pdf convert` | The engine's save to DOCX, XLSX, PPTX, HTML, EPUB, Markdown, XPS, text, TIFF, PDF or PDF/A; an HTML page to PDF |
| `pdf render` | The engine's image of each page |
| `pdf merge`, `pdf split` | `PdfFileEditor.Concatenate` of inputs; parts of page ranges, each `Pages.Add` of its pages into a new document |
| `pdf sign` | `PdfFileSignature.Sign` with the page, rectangle and texts you state |
| `pdf validate` | `Document.Validate` against a PDF/A profile: its return value and its log |
| `pdf extract` | Images, attachments, tables (CSV) or form data, one file each |
| `pdf create` | The engine's new document, which has no page, or a copy of `--template` |

## The object table

Schema vocabulary: `aspose-cli schema v4/pdf/ops/directory`, and one entry in full with
`ops/field`, `ops/add.page` or `ops/do.stamp_text`.

| Address | Object |
|---|---|
| `document` | The document: version, encryption, the document information's title, author and dates |
| `page/1` | A page: rotation, media box, crop box |
| `page/1/text`, `page/1/area/150,700,258,713.2` | A page's text; the text in a rectangle of it |
| `page/1/annotation/2`, `page/1/font/1`, `page/1/layer/oc1` | An annotation of any type, links and form widgets included; a font of the page; a layer by its id |
| `bookmark/1`, `bookmark/1/bookmark/2` | A bookmark and its children |
| `field/applicant`, `field/form.person.name` | A form field by its full name, a hierarchical one's with its dots; a radio group is one field |
| `attachment/1`, `pageLabel/0`, `info/Department`, `xmp/dc:title` | An embedded file; a page label by page index; a custom information entry; an XMP entry |
| `taggedContent` | The structure tree, read only by `--at` |

## Reading

```powershell
aspose-cli pdf read form.pdf
aspose-cli pdf read form.pdf --kind field
aspose-cli pdf read report.pdf --at page/3/text
aspose-cli pdf read report.pdf --kind text --max-objects 20
aspose-cli pdf search form.pdf --pattern "110101199003074518"
```

- A read without `--kind` lists the document, attachments, page labels, information and XMP
  entries; pages, page text, annotations, fonts, layers, bookmarks and fields are listed only when
  `--kind` names them (`window.notListedUnlessNamed`). `inventory.read.pages` is the page count.
- A page's text is `TextAbsorber.Text` with the engine's defaults; `--kind text` reads every
  page's. A form field's value is no page text: read it at `field/…`.
- A form field's controls on the pages are annotations of type `Widget`, with `fullName` naming
  the field; their rows are the control's own (rectangle, color). The value is the field's.

## Editing

```json
{"ops": [
  {"set": "field/applicant", "props": {"value": "Li Lei"}},
  {"set": "field/approved", "props": {"checked": true}},
  {"delete": "page/2"},
  {"do": "stamp_text", "args": {"page": "page/1", "value": "- 1 -", "horizontalAlignment": "Center", "verticalAlignment": "Bottom"}},
  {"do": "redact_area", "args": {"page": "page/1", "rect": "150,700,258,713.2"}}
]}
```

```powershell
aspose-cli pdf edit form.pdf --ops ops.json --out form.edited.pdf
```

- Positions shift within a batch as earlier operations run: after `delete page/2`, the old
  `page/3` is `page/2`, and positional read-back reads the saved file after the whole batch.
- Omitted arguments use the engine's defaults (for a stamp: no alignment, margins 0, Helvetica 10,
  black).

Tasks, as the table does them:

- Fill a form: `set field/<name>` with `value`; a check box takes `checked` or one of its
  `allowedStates` as `value`, a radio group one of its `options`' names. The engine takes any
  text as a value.
- Reorder pages: there is no move. Copy the page where it should go, then delete the original:
  `{"add": "page", "in": "document", "args": {"pageNumber": 1, "page": "page/4"}}`, then
  `{"delete": "page/5"}`. A link that led to the deleted page then leads nowhere; bookmarks
  follow the engine's renumbering.
- Page numbers, headers, watermarks: one `stamp_text` per page, with the text you want on it.
- Redact text: `pdf search` gives each match's `rect`; one `redact_area` per rectangle. Its
  read-back is the text the engine still finds there; search the output again to see what is
  left. On a rotated page the engine's rectangle is in the unrotated page's space.
- Encrypt: the `encrypt` action with the passwords' environment variables, the `Permissions` it
  grants and the `CryptoAlgorithm`; `decrypt` removes it. `--encrypt` puts one password on the
  output instead; it cannot be given with these actions.
- Pages of another PDF: `import_pages` with its `file` and page numbers.

## Converting and other commands

```powershell
aspose-cli pdf convert report.pdf --out report.docx
aspose-cli pdf convert page.html --out page.pdf
aspose-cli pdf convert report.pdf --to pdfa-2b --convert-error-action Delete --out archive.pdf
aspose-cli pdf render report.pdf --pages 1-2 --out-dir pages
aspose-cli pdf merge cover.pdf body.pdf --out report.pdf
aspose-cli pdf split report.pdf --by pages --groups 1-3 --groups 4-6 --out-dir parts
aspose-cli pdf sign contract.pdf --page 1 --certificate signer.pfx --certificate-password-env PFX_PASSWORD --visible --rect 36,36,180,60
```

- An HTML page reads only the files beneath its folder; a network address is blocked and listed
  in `warnings`. The engine fails the import of a page whose `@font-face` font or `<object>` data
  is on the network or outside the folder; the error's `details.notSupplied` lists the references
  that got nothing.
- `--pages` applies to html and tiff outputs, whose save selects pages; other outputs hold the
  whole document.
- A Markdown output is a new `--out-dir` directory: the `.md` and each picture it links, as
  files the engine writes beside it; `outputs` lists them after the `.md`.
- A PDF/A output is `Document.Convert` with the `--convert-error-action` you state, then a save;
  the result holds what it returned (`converted`) and its log. `validate` gives the engine's
  `valid` and log; read them yourself.
- `sign --rect` is the engine's `System.Drawing.Rectangle`: `x,y,width,height` in whole points,
  `x,y` the lower-left corner.

## Evaluation mode

Without a PDF license (`aspose-cli-platform` describes the `license` marker), `read` lists and
`search` traverses only the first four pages while `pages` counts all of them, and an address past
the fourth, such as `page/5`, is `EVALUATION_LIMIT`.

## More

- [Engine behavior](references/engine-behavior.md): what the engine does with pages, forms,
  annotations, redaction and conversions, which the CLI passes on unchanged.
- [Fill and stamp a report](examples/fill-and-stamp/README.md): HTML pages converted, merged,
  their form filled and their pages stamped.
