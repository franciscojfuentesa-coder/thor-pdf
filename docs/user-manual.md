# THOR PDF basic manual

[Versión en español](manual-usuario.md)

## Install

- **Microsoft Store** (recommended): search for “THOR PDF” and install it. It updates itself and is signed by Microsoft.
- **Portable (GitHub):** download the ZIP of the latest version, right-click › Properties › *Unblock*, extract it to a
  folder of yours and open `ThorPdf.exe`. It is not signed: Windows may warn you or block it.

## Everyday use

| I want to… | Where |
|---|---|
| Open a PDF | Home › Open (Ctrl+O), or drag the file into the window |
| Search for text | Ctrl+F. Below the box, the list of results with their page |
| Continue where I was | Open the file: it returns to the same place, with its zoom |
| Go back after following a link | Alt+←, the mouse side button or the arrow in the page bar |
| Highlight, comment, draw, add text boxes | Comment |
| Change the document's text or images | Edit › Edit text / Images |
| Sign with my handwritten signature | Comment › Sign |
| Fill in a form | Click the field, or use the Form tab of the side panel |
| Reorder, rotate, crop, duplicate, delete or insert pages | Organize › Organize with thumbnails |
| Split a PDF, by pages, by size or by its outline | Organize › Split |
| Join front and back sides scanned separately | Organize › Interleave |
| Save with comments | Ctrl+S · Save as (Ctrl+Shift+S) for PDF, Word, Excel, PowerPoint, text or images |
| Protect with a password | Protect › Set password |
| Remove hidden data before sharing | Protect › Clean hidden data |
| Permanently redact information | Protect › Mark areas, then Apply redaction |
| Recognize text in a scan | Tools › Recognize text (OCR) |
| Translate English ↔ Spanish | Translate tab of the side panel |
| Create a PDF from images or Office files | Convert › Create a PDF: From images / From Office |

## Reading with the keyboard

| Key | What it does |
|---|---|
| ↑ / ↓ | Scroll |
| ← / → | Previous or next page (on a zoomed page, it first moves across it) |
| PgUp / PgDn, or Shift+Space / Space | Back or forward one screen |
| Home / End | First or last page |
| Ctrl+wheel, Ctrl++ and Ctrl+− | Zoom |
| Ctrl+0 / Ctrl+1 / Ctrl+2 | Fit page / actual size / fit width |
| Ctrl+Tab / Ctrl+Shift+Tab | Next or previous tab |
| Ctrl+G | Go to a page |
| Alt+← / Alt+→ | Back and forward: returns to where you were before a link, the outline, a result or a page jump |
| F3 / Shift+F3 | Next or previous result |
| Ctrl+Shift+T | Reopen the last closed tab |
| Ctrl+Shift+Page Up / Page Down | Move the tab left or right |
| Ctrl+Y or Ctrl+Shift+Z | Redo what was undone: comments, text and images |
| Ctrl+W | Close the tab (also with the middle mouse button) |
| Ctrl+F1 | See all shortcuts |
| F4 | Collapse or expand the side panel |
| F11 | Full screen; Esc or F11 to exit |

## Page bar, panel and tabs

- **Tools:** they always take one row; the ones that don’t fit are under “More”. If a tool is dimmed, hover over it to see what is
  missing. The one in use stays highlighted.
- **Page bar:** it hides by itself after 3 seconds. Move the mouse near the bottom of the document to see it. The pin button keeps it
  below the document. The page, zoom and view mode are always shown in the status bar.
- **Side panel:** drag its right edge to change the width; double-click restores it.
- **Tabs:** a dot before the name means unsaved changes. Right-click to close several, copy the path or open the file location.
  Drag them to change their order (Esc cancels). Ctrl+Shift+T reopens the last one you closed, at the same place, but not the changes you chose not to save. THOR
  forgets closed tabs when you exit.
- **Reading place:** when you reopen a PDF it continues where you left it. It is stored with the recent files: removing a file from the list, clearing it or not
  remembering it also deletes it. If the file changed, it opens from the start.
- **Search:** “pagina” also finds “página”; check “Match accents” for exact text. The letter ñ is never confused with n. The list shows a fragment of each result,
  and you can stop the search and keep what was found.
- **Recent files:** the search box on Home looks at the name and folder of the last 20 files. What you type is not saved.

## Notes and comments

- **Read or change a comment:** click the note, or choose the comment in the Comments panel. Ctrl+Enter applies, Esc cancels. If you click
  elsewhere, what you wrote is applied too; Ctrl+Z undoes it. The double arrow in the card enlarges it.
- **Move a note:** drag it.
- **Change a note’s color:** in its card. Author, replies and status are kept. Icons drawn by another program are not changed.
- **Sort the list:** by page, by date (newest or oldest first) or by author.
- **Resolve several together:** “Select several comments”, check the ones you want and press Resolve or Reopen. THOR says how many changed and whether any was
  locked. A single Ctrl+Z undoes them all.
- **Pending by page:** the thumbnail shows how many conversations are still unresolved.
- **Stop seeing comments:** “Hide comments” removes them from the screen only. They stay in the PDF, when printing and when sharing it: to remove them use Protect ›
  Clean hidden data.
- **Reply:** the Reply button, in the card or in the panel. Replies stay under the comment and can be collapsed, changed or deleted.
- **Resolve and reopen:** in the card or in the panel. On the page the comment keeps its color and gets a green mark (on screen only: it is
  not printed). “History” shows who changed the state and when. Closing the card does not resolve it.
- **Accept, reject or cancel:** with the arrow next to Resolve, or by right-clicking in the panel. Rejected and cancelled comments get a gray
  mark instead of a green one.
- **Delete:** the button in the card, or Del in the panel. If it has replies, THOR says how many and asks. Ctrl+Z brings everything back.
- **Pending and resolved:** pending are those with no state, accepted or reopened; resolved are those completed, rejected or cancelled. The
  arrows in the panel go to the previous and next pending one.
- **Hide resolved:** they disappear from the list and the page. They are not deleted, and the PDF does not change.
- **Search:** by text or author, replies included.
- **Your name:** in Preferences › Comments. It is optional, is written inside the PDF, and applies to new notes, replies, states, highlights,
  drawings, text boxes, stamps and handwritten signatures. It does not change the author of what already exists.
- **Locked comments** can be read and answered (unless they are read-only), not changed or deleted. If the PDF does not allow comments, they can only be read.

## Text boxes

- **Add one:** Comment › Text, then click on the page.
- **Change it:** double-click the box, also in a PDF you saved earlier. It opens with the text, size and color it has. The author and creation date do not change.
- **Resize it:** select it and drag a corner. The text wraps to the new width; the letters are not stretched.
- **Change your mind while dragging:** Esc leaves everything as it was. It works for boxes, notes, drawings, paragraphs and images.
- **Symbols:** if the box font does not have them (Ω, ≤, →), THOR tells you while you type and draws them with another Windows font.
- **Made in another program:** they can be changed, but THOR draws them its own way and says so. If they have a callout line or replies that would be lost, it does not change them.

A text box is a comment placed over the page. To correct the document's own text use Edit › Text.

## When a font is missing letters

Many PDFs only carry the letters they used. If you type one that is missing, THOR tells you **before** touching the document and shows how it would look in another font. You can choose:

- **Only those letters** (recommended): the rest of the paragraph keeps its font.
- **The whole paragraph:** even, but all of it changes.
- **Keep editing:** back to the paragraph; the document does not change.

## Organizing pages

In **Organize with thumbnails** nothing changes until you press “Save as new PDF…”, and the original file is not touched.

- **Select several:** Ctrl+click, Shift+click or “Select” (all, odd, even, invert). Whatever you do applies to all the selected pages.
- **Undo and redo:** Ctrl+Z and Ctrl+Y, step by step, until you save.
- **Duplicate:** Ctrl+D. The copy is independent: changing a comment on one does not change the other.
- **Insert:** a blank page (same size as the selected one, letter, oficio 216 × 330 mm, A4…), a file, or pages from another tab. You can also copy
  them with Ctrl+C and paste them with Ctrl+V into another document. If a PDF does not allow its pages to be taken out, THOR respects it.
- **Crop or resize:** these are two different things. Cropping **hides** the margins, but what is in them stays inside the PDF: do not use it to remove
  data. Paper size changes the page dimensions and, if you wish, fits the content.
- **Split by size:** each file is created and actually measured. If a single page already exceeds the maximum, it stays on its own and you are told which one. Esc cancels.
- **Split by outline:** choose the level. Anything before the first heading goes into a file called “Beginning”.
- **Extracting, deleting and rotating a range** accept “even only” or “odd only” within that range.
- **Interleave:** alternates the pages of two documents. If the second one is reversed, tick the box. Extra pages go at the end.

## Moving and changing images

Edit › Images. Click an image to select it; its tools are in the second row.

- **Size:** drag a corner. Proportions are kept; hold Shift, or turn off the padlock, to change width and height separately. You can also type the width or height in
  millimeters and press Enter.
- **Move:** drag it, or use the arrow keys: 0.5 mm per press, 5 mm with Shift. While dragging it lines up with other images, paragraphs and the center of the page. Turn that
  off with “Align when moving”, or for a moment with Alt.
- **Rotation and transparency:** type the degrees or the percentage, or use the quarter-turn buttons. A tilted image can only be resized proportionally.
- **Crop:** drag the corners and press Enter; Esc cancels. Nothing else on the page moves. Cropping **hides**: the removed part may still be inside the file. To delete
  information use Protect › Mark areas.
- **Copy and paste:** Ctrl+C and Ctrl+V, to another page or to another open document that is also in Edit › Images. The first one doesn't change. It doesn't go through the
  Windows clipboard. A password-protected PDF can't be modified, and its images can't be copied either.

Ctrl+Z undoes each change.

## Compressing

Convert › Compress PDF, or the arrow next to Save › Save a lighter copy. Only the photos change: text and drawings stay the same, and the original isn't touched.

- **Three levels:** high quality (200 dpi), balanced (150) and maximum reduction (100).
- **Custom:** type the resolution (50 to 600 dpi) and the quality (20 to 95). An **estimate** appears below; the real size is known after compressing.
- **Smaller than…:** type the MB. THOR tries several qualities and keeps the best one that fits. If none fits, it shows the size you asked for, the original one and the smallest it reached, and you choose: save it
  anyway, adjust the settings or cancel. It never turns pages into photos to get there. Esc cancels.
- **Before and after:** it opens the page where the change is most noticeable. Zoom in to check small lettering inside photos. “Discard” saves nothing.

A photo that would change too much is left as it was. If the document was already well compressed, it may not get any smaller.

## Recognizing text (OCR)

Tools › Recognize text. It lets you search, select and copy in a scanned document. Everything happens on your computer and the look of the pages doesn't change.

1. Choose the language and the pages: the whole document, the current one or the ones you type, for example `1,3,8-10`.
2. Press “Recognize text”. You'll see the page in progress and how long is left. Cancel stops the work right away and leaves nothing half-done.
3. When it finishes you'll see how many words were recognized, which pages were skipped, which ones to review, and the PDF size before and after. Choose “Add to document” or “Discard”.

**Skip pages that already have text** is on by default. A scan with a digital header or page number is still recognized, and that digital text isn't repeated. If you turn it off, text from an earlier
OCR is replaced by the new one.

**What may be left unrecognized:** a page with digital text that also has a picture with letters, such as a table pasted as an image, is skipped and those letters can't be searched. Turn the option off
for those pages. OCR makes mistakes, especially with blurry scans or handwriting: check figures and names.

## Translating

Translate tab in the side panel, English ↔ Spanish, offline. It translates the selection or the current page and keeps paragraphs and columns. If a figure, an email or an address didn't stay the same as
in the original, it tells you. It is a machine translation: review it before using it.

## Converting to Word

Convert › Word, or Save as. It works without Microsoft Word and the PDF isn't changed. THOR asks how it should turn out:

- **Editable:** running text, to keep writing. Pages may break in a different place.
- **Balanced (recommended):** editable text, tables and images, with each page similar to the original.
- **Preserve layout:** as close as possible to the original. The text goes into boxes and is harder to edit. Scanned pages stay as images.

When it finishes, a report says what was converted and what to review: pages kept as images, text read by OCR (it may contain errors) and fonts your computer doesn't have. A scanned document needs
OCR first. Cancelling leaves no half-made file.

Whatever is covered, cropped or invisible in the PDF **does not go** into the Word document.

If you have Microsoft Word, Preferences › Convert with lets you choose who converts: automatic (uses Word if present), THOR PDF or Microsoft Word. If Word fails, THOR offers to do it. With Microsoft
Word, the result depends on Word: check that no text that was covered shows up.


**PDF that forbids copying:** if its author protected it that way, THOR does not convert it to Word, Excel, PowerPoint, text or images, and explains why. If you have the permissions password, first use
Protect › Remove password and convert that copy.

## Convert to Excel, PowerPoint or text

Convert › Export. Office is not needed. All of them show progress, can be cancelled without leaving anything half done, and end with a report of what to review.

**Excel** asks what you want to take:

- **One sheet per page (recommended):** all the text and tables.
- **Tables only:** each on its own sheet. The rest of the text is not included.
- **Tables only, joined:** a table that continues on another page ends up complete on one sheet.
- **Preserve layout:** the picture of each page, for viewing or printing. You cannot calculate with it.

Clear amounts, percentages and dates are kept as such and can be added up or sorted. Codes (001234), ID numbers and anything that could be read in two ways, such as 05/06/2026 without
other clues, stay as text, exactly as written. Formulas and links are never created.

**PowerPoint:** one slide per page, with its exact picture and its text in the notes. **Text:** in reading order, one column after the other.

## Pages to images, and images to PDF

- **Export images:** choose pages (3 · 1-5 · 1,3,8-10), PNG or JPEG with its quality, and 72, 150, 300, 600 dpi or another resolution from 36 to 1200. It tells you the size in pixels
  first. If you cancel, the finished ones stay, all complete.
- **Create a PDF from images:** sort them, rotate them and choose the sheet (A4, letter, oficio or the size of each image), orientation and margin. On the right you see how the chosen one
  will look. They are never cropped or stretched, and JPEG photos do not lose quality.

## Convert Office to PDF

Convert › From Office uses the Microsoft Office on your computer or, if it is missing, LibreOffice. THOR does not download or install them. You can cancel: the original document does not
change and the previous PDF, if any, stays as it was.

If Office needs an answer from you, its window comes to the front. At the bottom left THOR says so and offers “Show the Word window” (or Excel, or PowerPoint): use it if you cannot see it or if it ended up behind. “Cancel” stays
next to it and closes that question without touching your other documents. When converting a PDF to Word, Word always asks whether it may do so: press OK. You can tick “Don't show this message again” there.

A file with a password is not converted: open it with its own program, remove the password, save it and convert it again.

## Following the progress

Anything that takes a while appears at the bottom left: what is being done, the page, the percentage, the time and “Cancel”. If the bar moves without a percentage, the other program does not say how far it has got. When it ends, it
confirms it and goes away.

## Printing

Ctrl+P opens the choice of pages, with a preview of what will come out. Windows then asks for the printer, copies and sides.

- **Pages:** all, the current one, the ones you type (`8,11` · `1-5` · `1-5,8,11`) or only those with comments. Of those, you can keep just the even or the odd ones.
- **Comments:** with or without them. It doesn't depend on “Hide comments”, which is for the screen only.
- **Summary:** adds sheets at the end with the text of the comments, their replies and their state.

If the author of a protected PDF doesn't allow printing, THOR won't print it. With the permissions password you can.

## Preferences (Ctrl+,)

Open them with the gear in the title bar or from Tools › Preferences.

- **Language:** same as Windows, Spanish or English. It changes immediately, with your documents open.
- **Theme:** same as Windows, light or dark. It changes immediately.
- **Document reading:** original, sepia, dark or soft gray (also in Home › Reading). Only the screen changes: the PDF,
  printing and exports do not. In dark mode, photographs are not inverted.
- **Accent color:** seven tones, all with verified contrast in light and dark.
- **Smooth scrolling:** the wheel, the touchpad and the arrow keys glide the page. It is off by default, and is not used if animations are turned off in Windows.
- **Comments:** the name new ones will carry (optional) and their size on screen: normal, large or extra large. The PDF does not change.
- **Conversion to Word:** what to convert with, and whether to tell you before doing it on a computer without Microsoft Word.
- **Recent files:** remember them or not, how many to show (5, 10, 15 or 20) and clear the list.

They are stored only on your computer. “Restore defaults” goes back to the initial settings.

## Security and privacy

- Everything happens on your computer; THOR PDF does not use the internet. Protect › Security and self-test shows the
  isolation and lets you check it.
- **Apply redaction** (Protect › Permanent) turns the marked pages into images and verifies that the text does not remain elsewhere.
- **Clean** and **Apply redaction** end with a report: what to check before sharing, what was removed, what was kept, what was verified and what was not
  checked (for example, visible text). No cleaning can guarantee that nothing is left.
  At the top it says whether the verification was full, partial or failed: in the last two cases, check the copy before sharing it.
- **Covering is not removing:** a black rectangle or highlight only covers the data. To remove it, use Apply redaction.
- **Digital signature:** comments are added after the signed part, without touching it; whoever verifies the signature will see that there were
  later changes. If saving would invalidate it, THOR asks first. Cleaning, redacting, protecting or editing text do invalidate it.
- **Save a copy** keeps the password, permissions, form and attachments. Extracting, splitting or merging pages creates a new document,
  and THOR tells you first what it would lose: attachments, form, hidden layers, internal links or bookmarks. Also in Process several files.

- **When saving**, THOR writes a separate file, checks the result and only then replaces the previous one.

## If something goes wrong

- **Another program changed the file** while you had it open: THOR does not replace it and offers to save your changes under another name.
- **Could not save** (full disk, disconnected drive, file in use or read-only): the message tells you why and, if space is missing, how much.
  Choose “Retry”, “Save as…” or “Cancel”. The previous file stays as it was, and your changes stay in the document.
- **The original file is gone:** if it was deleted, moved or renamed, THOR asks before creating it again.
- **The saved file did not pass the check:** the original is not touched. “Save a copy for review…” leaves a separate copy under a new name; your
  changes stay pending until you save properly.
- In these messages, Enter activates the highlighted button and Esc cancels. You can select and copy the file path.
- If a document stops responding, “Reopen document” appears: the rest of THOR keeps working.
- **Tools › Measure performance** shows, for each open document, the process number (PID) of its engine, its state (active, resting, stopped or
  recovering), its memory and its CPU. Use that PID to find it in Task Manager. It includes the file name, not its folder. The time spent
  typing a password, or that a tab was open without being looked at, is shown apart and not added to the opening time.
- Tools › Measure performance and Protect › Security and self-test › Copy report help you report problems (they do not
  include the content of your documents). Reports: <https://github.com/franciscojfuentesa-coder/thor-pdf/issues>.
