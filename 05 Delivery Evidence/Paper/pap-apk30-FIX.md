# Paper bills, fix round 5 (APK v30 emulator report): D30-1 and D30-2

Branch `claude/fix5` (from `claude/sf3` at `3652354e`). Prototype only: one stylesheet and one new test file. No server, Android, migration or `main` change.
Evidence read first: `05 Delivery Evidence/Acceptance/APK_v30_Emulator_Report.md` (D30-1, D30-2, the "Known leftovers" list) and the previous round `pap-apk29-FIX.md`.

## Changes

| File | Change |
|---|---|
| `03 Prototype/src/styles/y-paper.css` | `.co-paper` rule rewritten (D30-1); one new `@media (orientation:landscape) and (max-height:500px)` block at the end (D30-2) |
| `03 Prototype/tests/sync-zz-pap-fix5.mjs` | 7 rule / markup tests (sorts last: after `sync-zz-pap-fix4.mjs`) |

No TypeScript file changed.

## D30-1 (S3): phone check-out, tick box "The guest was given a paper bill"

**What was wrong.** The label has `min-height:48px`, and the phone sheet (`.modal.m-sheet`) is a `display:flex; flex-direction:column; overflow:auto` box. A flex item with a minimum height is shrunk to that minimum when the sheet is shorter than its content, so the label was drawn 48 px high while its text needed 92 px (text 1.0) or 150 px (1.3): the sentence ran over the note below. Reproduced first, on the unfixed build, at 412 px: label 48 px, text 92 px, next note starting 28 px *inside* the text.
The desktop dialog is not a flex column, which is why it was fine.

**What changed** (`y-paper.css`): `.co-paper` is `flex:none; height:auto; min-height:48px` (it keeps the height of its text, never less than 48 px); the text span is `flex:1 1 0; min-width:0; padding:12px 0` and wraps. The tick box stays 24 px with 12 px margin all round: a 48 px target, and the whole label is the tap area as before. Text size and words are unchanged.

**Measured** (browser, built bundle, real phone check-out sheet of an in-house stay with an open outage; label box vs. text box vs. the next note; "overlap" = text bottom below the label bottom, or next note starting above the label bottom):

| Width | Text | Light | Dark | High contrast |
|---|---|---|---|---|
| 412 | 1.0 | label 118, no overlap | no overlap | no overlap |
| 412 | 1.3 | label 176, no overlap | no overlap | no overlap |
| 360 | 1.0 | label 118, no overlap | no overlap | no overlap |
| 360 | 1.3 | label 206, no overlap | no overlap | no overlap |

Tick-box target 24 + 2 x 12 = 48 px in every case; no sideways scroll at 360 px. Desktop `CheckoutModal` (1280 px, same box via the same hook): label 58 px at 1.0, 90 px at 1.3, no overlap in light, dark and high contrast.

## D30-2 (S2): Paper re-entry on a phone held sideways

**What was wrong.** At 866 x 364 the app bar (56), the breadcrumb row (60), the bottom bar (64) and the page tabs / sub-screen buttons used 300 of 364 px; every panel got 12 to 40 px. Reproduced first on the unfixed build: panel 24 px high with 249 px of content.

**What changed** (the new landscape block in `y-paper.css`). It applies only when the window is landscape and at most 500 px high (any width: the APK shows the phone shell in every rotation, so it also covers 900 to 915 px), only inside `.m-shell` and only on the paper page. Portrait phones, tablets (shorter side 744 px and more) and the desktop are not touched.
- The breadcrumb row and the bottom bar are hidden on the paper page (the app bar stays and names the page; the page takes the full window height, `100dvh`, no document scroll).
- The sub-screen buttons (list switch of Invoices / Numbers, the section buttons of the entry forms) become a 168 px left rail, one under the other, 48 px each; the rail scrolls inside itself when it is longer than the height.
- The form (or the list panel) takes all the remaining width and height; the list / form body scrolls inside its own box; the action bar (Cancel / Enter) stays visible at the bottom of the form.
- Panel titles are hidden (the tab and the rail already name the screen); the invoice Line screen puts Description, SAC, Qty and GST % on one row and the Amounts screen the four amounts on one row; wide fields take two grid columns.
- At 900 px and wider (the old rules only start below 900 px) the rail buttons get 48 px minimum height and the long foot note under Cancel / Enter is hidden, as in portrait. Both were found by the 915 px run (buttons 43 px; the note made the action bar 317 px high at text 1.3).
- Text is never shrunk; every control is 48 px.

**Measured** (built bundle served with the project's `node serve.mjs`, opened in the in-app browser with the phone shell forced and the frame removed so the shell fills the window as in the APK; Manager signed in; outage declared; one in-house stay marked "waiting for a paper number" in the page's memory only, because no stay could be checked out on paper in the demo data at this date; text size set with `--hcc-text` 1.0 and 1.3). In each run a script clicked **every tab, every list switch and every section button of the invoice entry, the receipt form and the shift form (27 screens)** and read: panel / form body height, inner scroll, fields below the fold, action buttons inside the window, document scroll, controls under 48 px.

| Window (css px) | Text | Screens | Doc scroll | Actions off screen | Controls < 48 px | Smallest body | Screens that scroll inside their form / list | of those, a field below the fold |
|---|---|---|---|---|---|---|---|---|
| 866 x 364 | 1.0 | 27 | 0 | 0 | 0 | 165 | 10 | 0 |
| 866 x 364 | 1.3 | 27 | 0 | 0 | 0 | 140 | 12 | 5 |
| 915 x 364 | 1.0 | 27 | 0 | 0 | 0 | 165 | 10 | 0 |
| 915 x 364 | 1.3 | 27 | 0 | 0 | 0 | 140 | 18 | 13 |
| 640 x 364 | 1.0 | 27 | 0 | 0 | 0 | 165 | 14 | 7 |
| 640 x 364 | 1.3 | 27 | 0 | 0 | 0 | 140 | 20 | 15 |
| 866 x 320 | 1.0 | 27 | 0 | 0 | 0 | 120 | 21 | 5 |
| 866 x 320 | 1.3 | 27 | 0 | 0 | 0 | 96 | 26 | 21 |
| 915 x 320 | 1.0 | 27 | 0 | 0 | 0 | 120 | 19 | 13 |
| 915 x 320 | 1.3 | 27 | 0 | 0 | 0 | 96 | 19 | 17 |
| 640 x 320 | 1.0 | 27 | 0 | 0 | 0 | 120 | 21 | 16 |
| 640 x 320 | 1.3 | 27 | 0 | 0 | 0 | 96 | 26 | 21 |
| 866 x 412 | 1.0 | 27 | 0 | 0 | 0 | 213 | 0 | 0 |
| 866 x 412 | 1.3 | 27 | 0 | 0 | 0 | 189 | 7 | 0 |
| 915 x 412 | 1.0 | 27 | 0 | 0 | 0 | 213 | 0 | 0 |
| 915 x 412 | 1.3 | 27 | 0 | 0 | 0 | 189 | 8 | 0 |
| 640 x 412 | 1.0 | 27 | 0 | 0 | 0 | 213 | 7 | 4 |
| 640 x 412 | 1.3 | 27 | 0 | 0 | 0 | 189 | 13 | 7 |

Before: at 866 x 364 every panel was 12 to 40 px. After: 232 px (lists), 165 px (entry forms) at text 1.0; 96 px at the worst case (320 px high, text 1.3). On every screen of every size the page does not scroll as a whole, Cancel / Enter and the rail are on screen, nothing is under 48 px and nothing is cut sideways.

**What this does not make one-screen.** A 320 to 364 px high window at text 1.3 cannot show a whole form at 48 px controls and unshrunk text: the form body then shows one or two fields and scrolls *inside its own box* (the number of such screens is in the last two columns; a "field below the fold" is one that is reached by scrolling that box). 640 px wide (a narrow phone sideways) gives fewer columns and more scrolling than 866. At 412 px high and text 1.0 nothing scrolls at 866 / 915 px.

**Regression runs** (same script): phone portrait 412 x 780: 27 screens, 0 document scroll, 0 controls under 48, smallest body 318 (1.0) / 195 (1.3), inner-scroll screens 0 (1.0) / 3 (1.3), crumbs 93 px and bottom bar 82 px still shown (landscape rules inactive). Phone portrait 360 x 734: 17 screens at 1.0 (0 scroll), 22 at 1.3 (18 scroll inside, the known leftover list below), 0 under 48. Desktop shell 1280 x 744: panels 505 / 437 / 397 / 437 / 489 px (Outage / Invoices / Receipts / Numbers / Log), same as the v30 report's 450 px class. Desktop shell 800 x 1280: panels 1036 / 968 / 862 / 968 / 1020 px, document 1280 of 1280.

## The eleven screens that still scroll at 360 px, text 1.3 (asked: only if small and safe)

**Not fixed.** The v30 list: Outage > Restoration and Day totals, invoice Totals, paper shift Shift / Cash, Receipts and Paid-outs, Numbers > Bill books and Cancelled, Invoices > Confirmed list, Log (a list), plus Outage at 412 / 1.3. Each needs a screen to be cut into two more sub-screens (Restoration, Day totals, Totals, Paid-outs) or a list to stop being a list; that changes the sub-screen structure of the page and its tests, which is not small. Measured again here at 360 x 734, text 1.3: 18 of 22 screens scroll inside their box by 7 to about 100 px; at text 1.0 none does (17 of 17 fit). Nothing in this round makes these worse.

## Checks run (through `tools/Invoke-Serialized.ps1`, label fix5, one after another)

| Check | Result |
|---|---|
| `npx tsc --noEmit` | clean (no output), run on the committed head `0880d7a0` |
| `npm test` (4 processes) | **3864 / 3864 passed** (shard 1: 898, shard 2: 998, shard 3: 973, shard 4: 995; includes the 7 new `[PAP-FIX5]` tests); run after commit and push of `0880d7a0` |
| `npm run build` | built `dist/index.html` (5268 KB), run on the final CSS |
| `node tools/themes.mjs --check` | themes.css up to date |
| `node tools/rpt-catalogue.mjs --check` | catalogue up to date (128 reports) |

## Not fixed / not checked

- **Not fixed:** the eleven 360 px / text 1.3 screens above; D30-3 (controls under 48 px outside the paper page) and D30-4 (44 px controls on the tablet in landscape) as agreed; O30-2 (white strip left of the app in phone landscape: it is the app's framed preview in a desktop browser, not seen on a device and not touched).
- **Not checked:** no emulator or device run (the APK v30 build does not contain this change; the next APK will). Measured in a desktop browser with emulated window sizes, not with a real rotation, a real soft keyboard (P24) or touch swipes (P16). The Android system font size (as opposed to the in-app text size) was not used.
- The tick box was measured in the phone sheet and the desktop dialog; the invoice entry in a browser used a stay marked "waiting" in memory, not one put on paper through the check-out button (no stay of the demo data could be checked out at this date); the check-out button itself is unchanged and the earlier round tested it.
- Landscape with the app bar: the bottom bar (Home, Rooms, Approvals, Closing, Menu) and the breadcrumbs are hidden on the Paper page only while the phone is held sideways with a window 500 px high or less; the app bar's back arrow and menu remain. That is a design choice to give the form the height; the owner may prefer otherwise.
- 640 px wide sideways (a very narrow phone) is usable but scrolls more inside forms than 866 px.
- The first sweep right after a window resize can read a half-settled layout (it did twice and was re-run after a pause); the table shows the settled runs.
- A server, Android or tablet-landscape change was not made, and nothing was merged into another branch.
