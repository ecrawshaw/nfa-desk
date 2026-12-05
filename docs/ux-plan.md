# NFA Desk: look and in-app help plan

Draft 2026-12-05. Covers the Windows app first (it looks plain today) and help features for both apps.
Screenshots of the current Windows screens: `windows/tools/screenshots.sh`.

## 1. What good looks like for this kind of app

NFA Desk is a guided interview: a long, high-stakes form filled once, plus a few short repeated tasks
(add items, file, check approvals). The closest models are tax software, government digital services and
the Windows 11 Settings app.

What the research says:

- **One topic per page.** GOV.UK starts from one question per page and merges pages only when research
  supports it. The Scottish Government reports fewer than 1% of users hit errors with that format. Long
  pages should use progressive disclosure for fields that only sometimes apply.
  ([GOV.UK question pages](https://design-system.service.gov.uk/patterns/question-pages),
  [form structure](https://www.gov.uk/service-manual/design/form-structure),
  [UK Parliament](https://designsystem.parliament.uk/how-tos/designing-forms/))
- **Simple progress.** "Step 3 of 12" beats elaborate progress bars
  ([GDS design notes](https://designnotes.blog.gov.uk/2015/07/03/one-thing-per-page/)).
- **Windows form layout.** Labels left-aligned above each input; title / subtitle / body type ramp; long
  forms split across pages; a 4 px spacing grid; settings grouped in cards under BodyStrong headers, at most
  4-5 per group, content width capped around 1000-1100 px.
  ([WinUI forms](https://learn.microsoft.com/windows/apps/design/controls/forms),
  [app settings](https://learn.microsoft.com/en-us/WINDOWS/APPS/design/app-settings/guidelines-for-app-settings),
  [spacing](https://learn.microsoft.com/windows/apps/design/style/spacing),
  [Fluent 2 layout](https://fluent2.microsoft.design/layout))
- **Help where the question comes up.** Most people skip instructions until they are stuck; help belongs
  next to the field, short, opened on demand. Sensitive fields (DOB, SSN) should say why they are asked.
  Help that only exists before a flow starts is a common failure.
  ([Baymard inline help](https://baymard.com/blog/inline-help), [UXPA](https://oldmagazine.uxpa.org/?p=5448),
  [WCAG 3.3.5](https://www.disabilityworld.org/toolkit/standards/wcag/3-3-5-help/))
- **Point-of-need answers.** TurboTax puts longer answers on the exact screen where the question arises
  ([Intuit content design](https://contentdesign.intuit.com/?p=157)).

## 2. Visual direction (Windows)

Keep Avalonia (builds and tests on the Mac). Add **FluentAvaloniaUI** (2.x line for Avalonia 11; check its
version table before pinning) for the real Windows 11 controls
([FluentAvalonia](https://github.com/amwx/FluentAvalonia)):

| Today | Change to |
|---|---|
| Plain sidebar list + File/Debug/Workflows menu bar | `NavigationView` left pane (Inventory, Approvals, CLEO packets, Presets, Documents; Settings at the bottom). Debug moves into Settings > Advanced. Mica window background. |
| Grey flat buttons, several equal-weight buttons in a row | One accent (primary) button per screen, the rest subtle; overflow "…" menu for rarely used actions. Rounded 4 px corners, hover/pressed states. |
| Headings and fields straight on white | Content in cards (`SettingsExpander` / card borders) on the tinted page background, max width ~1000 px, 24/16/8 px spacing on the 4 px grid. |
| Settings: one long scroll | Windows 11 Settings style: grouped cards (Who files, You, Trust, Other people, CLEO, Documents, Filing options, Backups, Advanced); each card collapses and shows a one-line summary ("3 people · all documents OK"). |
| Notices as plain coloured text | `InfoBar` (info / success / warning / error) with an action button ("Fix", "Open"). |
| Full `/var/folders/...` paths for documents | File "chips": icon, file name, status (✓ valid / ⚠ problem), Show / Replace. Full path only in a tooltip. Thumbnail for photo and PDFs. |
| Pop-up sheets as plain windows | `ContentDialog`-style dialogs for confirmations; larger tasks (file, add, builder) as full pages with Back. |
| Bold black headings | Fluent type ramp: Title 28 semibold, Subtitle 20 semibold, Body 14, Caption 12; secondary text in the theme's secondary colour. Segoe UI Variable on Windows. |
| Light only | Follow the Windows light/dark setting. |

Board: status columns as soft tinted cards with count badges; item cards with serial in monospace, caliber /
length chips, and a status pill. Empty columns say what to do next ("Approved items appear here. Check
approvals to look for new ones.").

## 3. Form structure

- **Setup wizard = interview.** One topic per page (keep today's 12 steps, split "You" into Name/contact,
  Birth & citizenship, Photo & fingerprints). Each page: step label, question as the heading, short hint,
  fields, Back / Continue. Conditional fields appear only when they apply (born abroad, individual vs trust).
- **Check your answers page** before saving setup and before filing: every answer grouped, each with
  "Change" that jumps to that page and back (GOV.UK pattern).
- **Errors:** a summary at the top linking to each field, plus the message under the field, saying what to
  do ("Enter the date as MM/DD/YYYY, for example 04/15/1980"). Accept forgiving input (4/5/80, 1980-04-05)
  and show it normalised.
- **Examples in place of jargon:** every field gets a placeholder or hint with a real-looking example.
- **One primary action** per page; destructive actions (remove item, re-file) in red, behind confirmation.

## 4. Built-in help

One shared help source for both apps: `Resources/help/*.md` (short articles with an id, title, keywords, and
which screens/fields they belong to). Both apps render the same content, offline. No network, no personal data.

1. **"What's this?" under fields.** A small link under each field that expands 1-3 sentences in place
   (keyboard accessible, Esc closes). Sensitive fields get **"Why we ask"** (DOB, place of birth, SSN box,
   race/ethnicity: "ATF asks this on the 5320.23 / Form 1; the app only puts it on the form").
2. **Help pane.** A "?" button (F1) opens a right-side pane showing the articles for the current page and
   focused field, with a search box over all articles. Stays open while the user works.
3. **Glossary terms.** Words like CLEO, responsible person, 5320.23, EFT/EBTS, UPIN, OAL, eForm ID, control
   number, pending, filed, approved are underlined where they appear; hover/click shows the definition.
4. **Status explains itself.** Every status pill and board column opens "What this means / what happens
   next / what you can do". Waits use the user's own history (the helper's `approval_waits`: median,
   shortest, longest), never a promise.
5. **Readiness checklist.** Before setup: "What you'll need" page (eForms account, .eft, photo, trust PDF,
   each person's details). Home shows a short checklist card until setup is complete ("3 of 5 ready · Fix").
   Check my setup becomes a checklist with a Fix button per line.
6. **Before filing: what will happen.** A short timeline on the confirmation page: browser opens → you log in
   → app fills each form and reads it back → you type the emailed code and PIN → app records the number.
   Plus "Practice run first?" if the user has never done one.
7. **Errors that tell you what to do.** Every error: plain sentence, likely cause, next step, and **Copy
   details for support**, which copies a report with names, serials and numbers removed (same screenshot-safe
   rule as the menu). Crash log button stays.
8. **Empty states teach.** Empty inventory: "Add your first serials" with Add items and Add from preset. No
   approvals yet: what Check approvals does and that it is read-only.
9. **What's new.** After an app update, a one-time card listing changes (from CHANGELOG).
10. **Later, optional: Ask a question.** A box that answers from the help articles only (search first; an
    AI answer later only if it can run without sending personal data anywhere). Not for legal advice; it
    links to ATF's instructions for anything legal.

## 5. Questions users will have (help article list)

Before starting
- Do I file as a trust or as an individual? What changes?
- What do I need before I start (eForms account, fingerprints .eft, photo, trust PDF)?
- Is this official / is it safe? What does the app never see (password, code, PIN, SSN)?
- Where is my data kept, and is it backed up?

Setup
- What is a 5320.23 and who needs one? Why does mine say serial TEMPLATE and caliber 00?
- What is the CLEO and how do I find mine (agency, official, title, address)?
- What is a responsible person? Do I add every trustee?
- What photo is acceptable? What is an .eft and where do I get one?
- What is a UPIN? What if I was born outside the US?
- Why are race/ethnicity and place of birth asked?
- My template says "doesn't stamp correctly": what now?

Adding items
- What serial format should I use? Can I add a range?
- What is overall length (OAL) and how do I measure it? Which caliber do I enter?
- What is a preset / design pack?
- Can I file an SBR, SBS or AOW? What do I need from the receiver markings?

Filing
- What happens when I click File? How long does it take per form?
- What is a practice run and does it submit anything?
- Should I enter my SSN? What happens if I don't?
- The browser asked for a code / PIN. Where does it come from?
- It stopped part way. Is anything submitted? What is "pending" and how do I resolve it?
- What do I mail to my CLEO, and when?

After filing
- How long do approvals take? (user's own history)
- How do I check for approvals? Does it change anything on eForms?
- An item was disapproved or returned. What now? How do I re-file?
- I filed some by hand. Will they show up?
- When can I build, and which serial should I use?

Troubleshooting
- eForms says I'm already logged in / session locked.
- The app can't find Python / Chromium; Install dependencies failed.
- Windows says it protected my PC.
- How do I send a useful bug report?

Legal and procedural answers are drafted from ATF's published instructions and must be reviewed by the maintainer
before shipping; each links to the ATF source.

## 6. Order of work

1. FluentAvalonia + theme: navigation pane, cards, buttons, InfoBar, type ramp, light/dark. Screens
   re-rendered and compared after each step.
2. Setup wizard as an interview: page split, hints/examples, error summary, check-your-answers.
3. Document chips with status and thumbnails.
4. Help system: articles format, "What's this?" + "Why we ask", help pane with search, glossary.
5. Status explanations, readiness checklist, filing timeline, support report.
6. Mac parity for the help features (the Mac look stays as it is).
