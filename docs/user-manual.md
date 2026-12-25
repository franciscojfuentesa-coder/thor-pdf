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
| Search for text | Ctrl+F |
| Highlight, comment, draw, add text boxes | Comment |
| Change the document's text or images | Edit › Edit text / Images |
| Sign with my handwritten signature | Comment › Sign |
| Fill in a form | Click the field, or use the Form tab of the side panel |
| Reorder, rotate, delete or insert pages | Organize › Organize with thumbnails |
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
- **Recent files:** the search box on Home looks at the name and folder of the last 20 files. What you type is not saved.

## Notes and comments

- **Read or change a comment:** click the note, or choose the comment in the Comments panel. Ctrl+Enter applies, Esc cancels. If you click
  elsewhere, what you wrote is applied too; Ctrl+Z undoes it. The double arrow in the card enlarges it.
- **Move a note:** drag it.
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

## Preferences (Ctrl+,)

Open them with the gear in the title bar or from Tools › Preferences.

- **Language:** same as Windows, Spanish or English. It changes immediately, with your documents open.
- **Theme:** same as Windows, light or dark. It changes immediately.
- **Document reading:** original, sepia, dark or soft gray (also in Home › Reading). Only the screen changes: the PDF,
  printing and exports do not. In dark mode, photographs are not inverted.
- **Accent color:** seven tones, all with verified contrast in light and dark.
- **Comments:** the name new ones will carry (optional).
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
