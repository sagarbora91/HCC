# CTL1: touch targets of 48 px outside the paper page, and theme leftovers T-8…T-13 (22 Dec 2026)

Branch `claude/ctl1` (from `claude/sf3` c547dada). Prototype only. New sheet `03 Prototype/src/styles/y-ctl1.css` (picked up by name order; before `y-paper.css` / `y-scrfix.css`; tokens only, no hex, no font-size), new test file `03 Prototype/tests/sync-zz-ctl1.mjs` (7 tests). Nothing off-limits was touched (`features/paper`, `y-paper.css`, `features/folio`, `mobile/money/Checkout.tsx`, handlers, reports, decision register, `08 Production`, `04 Android`). `themes.css` was not touched (no colour changed, so `themes.mjs --write` was not needed).

## How it was measured
Built page of this branch (`npm run build`, served with the project's own `serve.mjs` on a spare port, stopped afterwards), Chrome driven by Playwright, signed in as the Owner with the fictional demo data. Pages: home, rooms (room board), arrivals, folios (guests & folios list), cashbook, closing (day closing), reports, customers, housekeeping, settings (masters hub = Master configuration), prefs. Sizes: **360 × 780, 412 × 915** (phone shell, touch), **800 × 1280** and **1280 × 744** (desktop shell shown on a tablet: touch + the Capacitor tablet mock the project's `fit-screen-check.mjs` uses), text size **1.0 and 1.3**. Themes: light (before and after), dark and high-contrast (after). Every visible `button`, `a[href]`, `[role=button|tab]`, `select`, `textarea`, `input` (a tick box counts as its label), `summary`, `.text-btn`, `.icon-btn` was measured; a control counts as small when its width or height is under 47.5 px. Also read: document scroll width (sideways) and, on the desktop shell, document scroll height (page scroll). The off-screen "Skip to main content" link (visible only on focus) and the 1 px visually hidden compare check boxes (`cmp-sr`) are excluded as not touch targets.

## Totals (small controls found, all 11 pages, text 1.0 / 1.3)
| Size | Before | After (light) | After (dark) | After (high contrast) |
|---|---|---|---|---|
| 360 × 780 | 21 / 21 | 0 / 0 | 0 / 0 | 0 / 0 |
| 412 × 915 | 10 / 10 | 0 / 0 | 0 / 0 | 0 / 0 |
| 800 × 1280 | 19 / 19 | 0 / 0 | 0 / 0 | 0 / 0 |
| 1280 × 744 | 359 / 358 | 0 / 0 | 0 / 0 | 0 / 0 |

(one exception everywhere: the Appearance page tick box "Follow the Android system font size" is a 22 × 22 glyph; its label is now a 48 px target and switches it, see "Not fixed".)
Sideways scroll: none, before or after, at any size, text size or theme (document scroll width = window width on all 88 runs per theme). Page scroll on the desktop shell: none before, none after (the DEC-213 layout still holds with the taller controls). The phone page scrolls as a whole by design, as before.

## Controls fixed (page, control, before → after, sizes)
| # | Page | Control | Before (w × h px) | After | Measured at |
|---|---|---|---|---|---|
| 1 | every page, tablet | top-bar Search icon `.search-btn` | 42 × 48 | 48 × 48 | 800 (1.0, 1.3) |
| 2 | every page, tablet | breadcrumb buttons (Front Desk, Cash & Billing, Accounts & Reports, Housekeeping & Maintenance) | 37.6–46 × 48 at text 1.3 (z-fit.css lets a crumb shrink to 0 for its ellipsis) | ≥ 48 × 48 | 800 (1.3) |
| 3 | Rooms, Folios | "All" filter chip | 40.1 × 48 (800); 44.1–50 × 44 (1280) | ≥ 48 × 48 | 800, 1280 |
| 4 | Folios, Reports, Customers, Housekeeping | "More" (fit-note-more) | 45.7 × 48 (800); 45.7 × 44 (1280) | ≥ 48 × 48 | 800, 1280 |
| 5 | Day closing | "Open" (3 rows) | 46.7 × 48 (800); 46.7 × 44 (1280) | ≥ 48 × 48 | 800, 1280 |
| 6 | Cash book, Day closing, Reports, Master config. | "Open day …" (`.btn.small-btn`, 40 instances at 1280) | 44 high | 48 high | 1280 |
| 7 | Cash book (phone) | "Payment methods…", "Bank accounts…" | 157 × 44, 131 × 44 | 48 high | 360, 412 |
| 8 | Rooms (phone) | "Manage list… · Floors" | 167 × 44 | 48 high | 360, 412 |
| 9 | Housekeeping (phone) | "Manage list… · task types / zones" | 298 × 44 | 48 high | 360, 412 |
| 10 | Customers (phone) | search field | 271 × 23 (36 on 412) | 48 high | 360, 412 |
| 11 | Master configuration (phone) | "Search settings" field | 276 × 46 | 48 high | 360, 412 |
| 12 | every phone page | "DEMO" pill in the app bar (thm T-11) | 34 × 48 | 48 × 48 | 360 |
| 13 | Appearance (phone) | Auto / Desktop / Mobile buttons | 81–104 × 44–45 | 48 high | 360, 412 |
| 14 | Reports (phone) | footer Print / Export Excel / Export CSV (thm T-9, see below) | Export CSV ran 13 px past the screen edge at 1.3 | wraps, all three whole, 48 high | 360 (1.3) |
| 15 | Split bill dialog (phone) | "Reason for the change" input | 380 × 22 (v30) | 48 high by the shared phone-sheet rule (`.modal.m-sheet input`), checked on injected copy of the markup at 360 / 412, text 1.0 / 1.3: 48 high. The real dialog was not opened (needs a split stay); no change in `src/features/folio/**` | 360, 412 |
| 16 | tablet landscape 1280 × 744, all pages swept (D30-4) | every control of the 44 px "dense" set: guest links (100 on Folios), row icon buttons (100), text buttons (49), `.btn.small-btn` (40), filter chips, selects (10), search inputs (9), "Show 100 more", report list items, "Start cleaning", "Back to list", "Show ID" | 44 high | 48 high (rule `pointer:coarse` and width ≥ 1024, same selectors as `z-tabfix.css` for < 1024) | 1280 (1.0, 1.3) |

A mouse desktop is unchanged: the tablet rules sit in `@media (pointer:coarse)` (the project's own touch test, as `y-scrfix.css` and `z-tabfix.css` do), the phone rules under `.m-shell` / `.modal.m-sheet`.
Sweep result: the sweep found nothing else under 48 px beyond the rows above (the 1280 numbers are one rule hitting many instances).

## Theme items T-8…T-13 (from `thm-DONE.md`)
| Item | Before | After |
|---|---|---|
| T-8 Customers search, phone | 24 px high | **fixed**, 48 (row 10) |
| T-9 Reports phone, text 1.3: Export CSV and tabs run past the edge | Export CSV right edge 373 px in a 360 px window (clipped) | **fixed** for the footer buttons (row 14: they wrap). The report tab strip (Receipts · Expenses & cash · Occupancy …) is a chip strip that scrolls inside its own panel, as the room-board chips do; the document never scrolls sideways (scroll width 360) |
| T-10 breadcrumb and "Business date" cut with an ellipsis at text 1.3 | at 800 px, 1.3: crumbs show "Modules …", "H…" | **left**: the fit top bar truncates on purpose so the bar never wraps to a second line (DEC-213 / FIT); the page title below the bar names the page. Not reproduced at 1280. Changing it means redesigning the top bar, not a leftover; no colour or contrast involved |
| T-11 DEMO pill 33 × 48 | 34 × 48 | **fixed**, 48 × 48 (row 12) |
| T-12 dark theme secondary button border about 2.2:1 | — | **left on purpose, owner decision**: the border of every plain `.btn` in dark (needs a global token choice, thm listed it as possible decision); text and focus ring pass. Not guessed |
| T-13 Split-bill: Open-a-folio starts with Room ticked and disabled | — | **left**: it is logic in `src/features/folio/**` (off-limits for this session) and not presentation |
Contrast: no colour was written or changed (the sheet has no colour and no font size; a test asserts it), so no contrast value changed; light, dark and high-contrast were measured for size and scroll only.

## Checks (through the lock, after commit and push of the head)
Head at test time: `69593f0b` (CSS + tests, pushed before the run; this report is the next commit).
| Check | Result |
|---|---|
| `npx tsc --noEmit` | clean (exit 0) |
| `npm run build` | OK (dist 5272 KB) |
| `npm test` (4 processes) | **3871 / 3871 passed** (55 async); base 3864 (3748 at scrfix + later lanes) → +7 new `[CTL1]` tests in `tests/sync-zz-ctl1.mjs` (last shard 996/996) |
| `node tools/themes.mjs --check` | themes.css up to date |
| `node tools/rpt-catalogue.mjs --check` | Catalogue up to date (128 reports) |
Server projects were not run (prototype only, no server file touched).

## Not fixed or not checked
- Tick box glyph of Appearance "Follow the Android system font size" stays 22 × 22 (label is 48 high and toggles it); the 1 px hidden compare check boxes on Customers are screen-reader only.
- T-10 and T-12 and T-13 left (reasons above). T-12 needs the owner.
- The real split-bill dialog was not opened (the "Reason" input was checked on injected markup only).
- Not measured: modals and sheets other than the one above, other pages than the eleven listed, roles other than Owner, text sizes other than 1.0 / 1.3, phone landscape, a real device or the APK (browser only, not an emulator), server mode, the paper page (not touched).
- The phone page "Hotel with 1.3 text" other than the pages listed was not swept; "Open day …" and Reports "More" were measured as found on the pages listed.
