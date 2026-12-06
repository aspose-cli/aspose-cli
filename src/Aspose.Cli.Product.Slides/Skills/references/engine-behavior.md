# Engine behavior

The CLI makes the engine's calls and reports what the engine did. These are behaviors of
Aspose.Slides an edit runs into; the CLI passes each on unchanged.

## replace_text

- It leaves the text of notes, unless `includeNotes` is true, and of charts, layouts and masters
  as it is.
- Text split into several runs matches, and the replacement takes the format of the first run.
- An empty `oldText` is the engine's `ArgumentException`, reported as `ENGINE_ERROR`.

## Footers, slide numbers and dates

- Setting `footerVisible`, `slideNumberVisible` or `dateTimeVisible` to true on a slide whose
  layout has no such placeholder changes nothing: the row still reads false.
- Setting the text of a date or slide number placeholder replaces its field with plain text.

## Charts

- A point's value that comes from the chart's workbook names its cell in `value.source`; setting
  the cell (`…/data/<worksheet>/<row>/<column>`) changes the point. A series' name is read only:
  set the cell its `name.source` names.
- A category axis set to `Date` reads back as `Text` after the save.

## Positions

An address with a position (`paragraph/0`, `run/1`, `cell/1/2`, `series/0`, `point/2`) names
whatever is at that position. An edit reads each address after the whole batch, from the saved
file: when a later operation inserted or deleted before it, the entry shows the object now there.
